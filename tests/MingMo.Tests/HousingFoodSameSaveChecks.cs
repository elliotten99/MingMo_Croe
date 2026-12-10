using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Security.Cryptography;
using MingMo.Core;

namespace MingMo.Tests
{
    public static class HousingFoodSameSaveChecks
    {
        public static object Evidence;
        static JsonSerializerOptions Json=new JsonSerializerOptions{IncludeFields=true};
        static string Encode(object value)=>JsonSerializer.Serialize(value,Json);
        static string Hash(string text){using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-","").ToLowerInvariant();}
        static void Check(bool ok,string why){if(!ok)throw new InvalidOperationException("HousingFoodSameSaveChecks: "+why);}
        static WorldOptions Options(long seed)
        {
            var o=new WorldOptions{Seed=seed,StartYear=1627,HistoryEnabled=false};
            foreach(string key in new[]{"building_assets","outcome_feedback","cabinet_opportunity","repair_procurement"}){o.Parameters[key]=new Record();o.Parameters[key].Numbers["enabled"]=1;}
            o.Parameters["repair_procurement"].Text["mode"]="purchase";return o;
        }
        static Fact F(Batch b,string domain,string topic,string region)=>b.Facts[domain].Single(f=>f.Topic==topic&&f.Subject==region);
        static object Flow(FlowPool p)=>new{p.Id,p.Kind,p.Origin,p.Destination,p.Purpose,p.Grain,p.Silver,p.People,p.Fiber,p.StartMonth,p.DueMonth,p.SettledMonth,p.Status,p.Basis,p.Route};
        static string MoneyFood(WorldState s)=>Encode(s.Accounts.Select(x=>new{x.Key,x.Value.Grain,x.Value.Silver,x.Value.Produced,x.Value.Consumed,x.Value.Need,x.Value.LastYield,x.Value.Shortfall,x.Value.AbleWorkers,x.Value.NonfarmWorkers,x.Value.ServiceWorkers,x.Value.QualifiedWorkers,x.Value.QualifiedServiceWorkers,x.Value.CareMedicine,x.Value.MedicineConsumed,x.Value.TaxRemitted}));
        static string NativeCheckpoint(World w)
        {
            string save=w.Save(),hash=Hash(save),dir="tests/MingMo.Tests/obj/nat-native-checkpoints";
            Directory.CreateDirectory(dir);string path=Path.Combine(dir,hash+".mms");
            if(File.Exists(path))Check(File.ReadAllText(path)==save,"private checkpoint hash collision");else File.WriteAllText(path,save);
            return save;
        }
        static object Regional(WorldState s,int month,string target)
        {
            var b=s.Batches[month];var a=s.Accounts[target];
            return new{month,batch=b.Id,a.People,a.Grain,a.Silver,a.MigrationIn,a.MigrationOut,natural=b.Regions[target],shelter=F(b,"economy","regional_shelter_balance",target),actual_migration=s.FlowPools.Values.Where(p=>p.Kind=="migration"&&p.Destination==target&&p.StartMonth==month).Select(Flow).ToList(),arrival_this_month=s.FlowPools.Values.Where(p=>p.Destination==target&&p.SettledMonth==month).Select(Flow).ToList(),engineering=b.Facts.TryGetValue("admission_experiments",out var facts)?facts:new List<Fact>()};
        }
        static object Case(string save,int month,string target,bool requireGoods,bool replay)
        {
            var normal=Game.Restore(save);var limited=Game.Restore(save);
            Check(normal.Save()==save&&limited.Save()==save,"branches did not restore the exact same native checkpoint");
            var before=normal.State;var cargos=before.FlowPools.Values.Where(p=>p.Kind=="trade"&&p.Grain>0&&p.Destination==target&&p.DueMonth==month&&p.Status=="in_transit").ToList();
            if(requireGoods)Check(cargos.Count>0,"expected actual already-departed grain was not in the native checkpoint");
            string key="nat/receiving-room/"+target+"/"+month;
            limited.ReserveHousingRoomForExperiment(target,long.MaxValue,month,key);string once=limited.Save();limited.ReserveHousingRoomForExperiment(target,long.MaxValue,month,key);Check(limited.Save()==once,"same housing input was applied twice");
            var limitedBefore=limited.State;
            Check(Encode(before.Accounts)==Encode(limitedBefore.Accounts)&&Encode(before.Assets)==Encode(limitedBefore.Assets)&&Encode(before.FlowPools)==Encode(limitedBefore.FlowPools)&&Encode(before.Domains)==Encode(limitedBefore.Domains),"capacity diagnosis modified people, property, buildings, cargo or domain accounts before closing");
            normal.AdvanceTo(month*30);limited.AdvanceTo(month*30);var a=normal.State;var b=limited.State;
            bool sameNatural=Encode(a.Batches[month].Regions)==Encode(b.Batches[month].Regions),sameMoneyFood=MoneyFood(a)==MoneyFood(b),sameAssets=Encode(a.Assets)==Encode(b.Assets);
            var deliveries=new List<object>();
            foreach(var locked in cargos)
            {
                var x=a.FlowPools[locked.Id];var y=b.FlowPools[locked.Id];
                Check(x.Status=="settled"&&y.Status=="settled"&&x.SettledMonth==month&&y.SettledMonth==month&&x.Grain==locked.Grain&&y.Grain==locked.Grain&&x.Silver==y.Silver,"the original locked grain delivery changed");
                deliveries.Add(new{checkpoint=Flow(locked),normal=Flow(x),limited=Flow(y)});
            }
            var normalMoves=a.FlowPools.Values.Where(p=>p.Kind=="migration"&&p.Destination==target&&p.StartMonth==month).ToList();var limitedMoves=b.FlowPools.Values.Where(p=>p.Kind=="migration"&&p.Destination==target&&p.StartMonth==month).ToList();
            object nowNormal=Regional(a,month,target),nowLimited=Regional(b,month,target);
            var originalOffers=normalMoves.Select(p=>a.SignalPools.TryGetValue(p.Basis,out var o)?o:null).ToList();
            Check(sameNatural&&sameMoneyFood&&sameAssets,"not a matched same-batch production, money/food and building-stock control");
            if(requireGoods)Check(normalMoves.Count==0&&limitedMoves.Count==0,"the intended mature equal-zero intake case changed");
            else Check(normalMoves.Sum(p=>p.People)>0&&limitedMoves.Sum(p=>p.People)==0,"the positive existing housing window was not gated");
            object follow=null;
            if(replay)
            {
                normal.AdvanceTo((month+1)*30);limited.AdvanceTo((month+1)*30);string terminal=limited.Save();var restored=Game.Restore(terminal);Check(restored.Save()==terminal,"experiment native save did not replay identically");
                follow=new{month=month+1,normal=Regional(normal.State,month+1,target),limited=Regional(limited.State,month+1,target),native_experiment_header=terminal.Split('.')[0],replay_equal=true};
            }
            return new{target,month,checkpoint_sha256=Hash(save),checkpoint_header=save.Split('.')[0],same_native_restore=true,physical_before_unchanged=true,same_current_natural=sameNatural,same_current_money_food=sameMoneyFood,same_current_assets=sameAssets,locked_grain_deliveries=deliveries,normal_migrants=normalMoves.Sum(p=>p.People),limited_migrants=limitedMoves.Sum(p=>p.People),normal=nowNormal,limited=nowLimited,actual_received_offers=originalOffers,follow,limits=new[]{"reserved room is a test boundary, not evidence of an actually housed beneficiary","no new resident, physical destruction, commodity or production input","post-migration later quantities may diverge","case with no locked grain is an existing local-stock intake illustration, not a same-month grain-arrival claim"}};
        }
        static object Scan(WorldState state,Opening opening)
        {
            var positive=new List<object>();var summaries=new List<object>();var failed=new List<string>();
            foreach(string id in opening.Regions.Keys)
            {
                var months=new List<int>();int longest=0,run=0,last=-2;long peak=0;
                for(int m=1;m<=state.Month;m++)
                {
                    var report=state.SignalPools.Values.Single(o=>o.Source=="region:"+id&&o.Recipient=="region:"+id&&o.Topic=="regional_return"&&o.SourceMonth==m);
                    long places=report.Values.N("host_places");if(places<=0)continue;
                    var batch=state.Batches[m];var e=F(batch,"environment","region_environment_settled",id);var house=F(batch,"economy","regional_shelter_balance",id);var region=opening.Regions[id];
                    long ration=Math.Max(1,(region.NeedPerMonth+region.People-1)/region.People);
                    long inbound=state.FlowPools.Values.Where(p=>p.Kind=="migration"&&p.Destination==id&&p.StartMonth<m&&(p.Status=="in_transit"||p.SettledMonth>=m)).Sum(p=>p.People);
                    long protectedFood=checked(e.N("need")*region.SaleReserveMonths+inbound*ration+report.Values.N("food_kept_for_recovery"));
                    bool reserveProtected=house.N("grain_accessible")>=checked(protectedFood+places*ration),fed=e.N("consumed")==e.N("need");
                    if(!reserveProtected||!fed)failed.Add(id+"/"+m);
                    var flows=state.FlowPools.Values.Where(p=>p.Kind=="migration"&&p.Destination==id&&p.StartMonth==m).ToList();
                    positive.Add(new{region=id,month=m,batch=batch.Id,report.Id,report.SourceMonth,report.ReceivedMonth,report.Status,host_places=places,housing_room=house.N("housing_room"),grain_accessible=house.N("grain_accessible"),local_need=e.N("need"),actually_consumed=e.N("consumed"),reserve_months=region.SaleReserveMonths,already_inbound=inbound,recovery_food_kept=report.Values.N("food_kept_for_recovery"),protected_food=protectedFood,ration,reserve_protected=reserveProtected,residents_fed=fed,actual_migrations=flows.Select(Flow).ToList()});
                    months.Add(m);run=m==last+1?run+1:1;longest=Math.Max(longest,run);last=m;peak=Math.Max(peak,places);
                }
                summaries.Add(new{region=id,positive_months=months,longest_consecutive_positive_months=longest,peak_host_places=peak});
            }
            Check(failed.Count==0,"published capacity infringed an actual resident food reserve: "+string.Join(",",failed));
            return new{through_month=state.Month,positive,regions=summaries,failures=failed,scope="published finite local capacity after actual resident food and protected reserve; actual migrants are separately recorded; no promise of persistent admission or equal human route rights"};
        }
        public static void Run(bool sampling,long seed,int months,string origin,string receiver)
        {
            Check(!sampling&&seed==29&&months>=49,"declared ordinary fixed-source scan requires1627/29 and at least49 months, no composition sampling");
            var options=Options(seed);var opening=Geography.Create(options);var world=Game.Open(options);
            world.AdvanceTo(180);string early=NativeCheckpoint(world);world.AdvanceTo(1440);string mature=NativeCheckpoint(world);world.AdvanceTo(months*30);var scan=Scan(world.State,opening);
            var first=Case(early,7,"nanjing",false,true);var late=Case(mature,49,"shuntian",true,false);
            Evidence=new{source=SourceIdentity.Sha256,base_commit="2ad09e4",kind="native identical-checkpoint housing-only admission diagnosis plus ordinary-world food-protected capacity scan",seed,start_year=1627,months,options,opening_mode="ordinary; no population composition or sampling parameter",early=first,mature=late,capacity_scan=scan,limits=new[]{"new test-hook source is a separate descendant of fixed2ad; do not reinterpret earlier226/c88 save bytes","same already committed grain cargo is proved in the mature case; its intake is equal zero","early positive uses actual protected local stock and has no new locked grain due that same month","published spare room is not a permanent promise, actual resettlement or historical housing count"}};
            Console.WriteLine("HousingFoodSameSaveChecks: same native cargo/production/cash preserved; mature intake0/0, real early intake blocked, resident food reserves protected in ordinary scan");
        }
    }
}
