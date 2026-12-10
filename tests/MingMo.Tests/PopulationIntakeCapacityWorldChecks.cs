using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using MingMo.Core;

namespace MingMo.Tests
{
    // Only the receiving housing declaration differs. Every business handler is
    // taken from the original Game.Rules; no migration proposer is added here.
    public static class PopulationIntakeCapacityWorldChecks
    {
        public static object Evidence;
        static void Check(bool ok,string why){if(!ok)throw new InvalidOperationException("PopulationIntakeCapacityWorldChecks: "+why);}
        static IEnumerable<DomainRule> ExistingRules()
        {return (IEnumerable<DomainRule>)typeof(Game).GetMethod("Rules",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,null);}
        static WorldOptions Options(bool sampling,long seed,string source,string receiver)
        {
            var o=new WorldOptions{Seed=seed,StartYear=1627,HistoryEnabled=false};
            foreach(string key in new[]{"building_assets","outcome_feedback","cabinet_opportunity","repair_procurement"}){o.Parameters[key]=new Record();o.Parameters[key].Numbers["enabled"]=1;}
            o.Parameters["repair_procurement"].Text["mode"]="purchase";var opening=Geography.Create(o);var r=opening.Regions[source];
            long dependent=r.People*r.N("dependent_share_bp")/10000,qualified=(r.People-dependent)*r.N("initial_qualified_bp")/10000;
            var c=new Record();c.Numbers["enabled"]=1;c.Numbers["opening_year"]=1627;
            foreach(string rid in opening.Regions.Keys)c.Numbers["initial_clerical/"+rid]=rid=="central_plains"?4:2;
            c.Numbers["initial_clerical/"+source]=qualified;c.Numbers["initial_clerical/"+receiver]=1;
            if(sampling)c.Numbers["systematic_migration_sampling"]=1;o.Parameters["population_composition"]=c;return o;
        }
        static Fact F(Batch b,string domain,string topic,string region)
        {return b.Facts[domain].Single(f=>f.Topic==topic&&f.Subject==region);}
        static object Pool(FlowPool p)
        {return new{p.Id,p.Origin,p.Destination,p.People,p.PeopleGroups,p.StartMonth,p.DueMonth,p.SettledMonth,p.Route,p.Purpose,p.Basis,p.Status};}
        static void CheckBooks(WorldState s,Opening opening)
        {
            foreach(string rid in opening.Regions.Keys)
            {
                var a=s.Accounts[rid];Check(a.People==opening.Regions[rid].People+a.Births-a.Deaths+a.MigrationIn-a.MigrationOut,"local resident census does not reconcile");
                foreach(string group in new[]{"clerical","other_qualified","other_residents"})
                {
                    long departed=s.FlowPools.Values.Where(p=>p.Kind=="migration"&&p.Origin==rid).Sum(p=>p.PeopleGroups.GetValueOrDefault(group));
                    long arrived=s.FlowPools.Values.Where(p=>p.Kind=="migration"&&p.Destination==rid&&p.Status=="settled").Sum(p=>p.PeopleGroups.GetValueOrDefault(group));
                    Check(a.N("skill_out/"+group)==departed&&a.N("skill_in/"+group)==arrived,"a rejected or undelivered cohort appeared in skill custody");
                }
            }
        }
        static object Frame(WorldState s,string source,string receiver)
        {
            var b=s.Batches[s.Month];var a=s.Accounts[source];var h=s.Accounts[receiver];
            return new{month=s.Month,batch=b.Id,source_people=a.People,source_departed=a.MigrationOut,source_groups=b.Regions[source].ResidentGroups,
                source_pressure=F(b,"environment","group_pressure",source),source_moves=s.FlowPools.Values.Where(p=>p.Kind=="migration"&&p.Origin==source&&p.StartMonth==s.Month).Select(Pool).ToList(),
                source_wait=b.Facts["economy"].Where(f=>f.Topic=="regional_migration_wait"&&f.Subject==source).ToList(),
                receiver_people=h.People,receiver_arrived=h.MigrationIn,receiver_groups=b.Regions[receiver].ResidentGroups,
                receiver_capacity=F(b,"economy","regional_shelter_balance",receiver),
                receiver_admissions=b.Facts["economy"].Where(f=>f.Topic=="regional_migration_admission"&&f.Subject==receiver&&f.S("origin")==source).ToList(),
                in_transit=s.FlowPools.Values.Where(p=>p.Kind=="migration"&&p.Origin==source&&p.Status=="in_transit").Select(Pool).ToList()};
        }
        public static void Run(bool sampling,long seed,int months,string source,string receiver)
        {
            Check(source=="jianghuai"&&receiver=="nanjing","this controlled endpoint is declared only for Jianghuai/Nanjing");
            var options=Options(sampling,seed,source,receiver);var normalOpening=Geography.Create(options);var limitedOpening=Geography.Create(options);
            long original=normalOpening.Regions[receiver].N("asset/housing/opening");Check(original>0,"no measured receiving housing to vary");
            limitedOpening.Regions[receiver].Numbers["asset/housing/opening"]=original-1;OpeningEvidence.Apply(limitedOpening);
            foreach(string rid in normalOpening.Regions.Keys)
            {
                var a=normalOpening.Regions[rid];var b=limitedOpening.Regions[rid];
                Check(a.People==b.People&&a.Grain==b.Grain&&a.Silver==b.Silver,"input residents or disposable stocks changed");
                foreach(var p in a.Numbers)if(!(rid==receiver&&p.Key=="asset/housing/opening"))Check(b.N(p.Key)==p.Value,"a second numeric regional input changed");
            }
            var normal=new World(normalOpening,options,ExistingRules());var limited=new World(limitedOpening,options,ExistingRules());
            var left=new List<object>();var right=new List<object>();bool samePressure=true,sameSourceGroups=true;
            for(int month=1;month<=months;month++)
            {
                normal.AdvanceTo(month*30);limited.AdvanceTo(month*30);var a=normal.State;var b=limited.State;CheckBooks(a,normalOpening);CheckBooks(b,limitedOpening);
                if(month<=7)
                {
                    samePressure&=F(a.Batches[month],"environment","group_pressure",source).N("migration_pressure")==F(b.Batches[month],"environment","group_pressure",source).N("migration_pressure");
                    sameSourceGroups&=a.Batches[month].Regions[source].ResidentGroups.SequenceEqual(b.Batches[month].Regions[source].ResidentGroups);
                }
                left.Add(Frame(a,source,receiver));right.Add(Frame(b,source,receiver));
            }
            var l=normal.State;var r=limited.State;var admitted=l.FlowPools.Values.Single(p=>p.Kind=="migration"&&p.Origin==source&&p.Destination==receiver&&p.StartMonth==7);
            Check(admitted.Status=="settled"&&admitted.People==1,"the original actual admitted sample did not reproduce");
            var blocked=r.FlowPools.Values.Where(p=>p.Kind=="migration"&&p.Origin==source&&p.Destination==receiver&&p.StartMonth==admitted.StartMonth).ToList();
            Check(blocked.Count==0,"insufficient receiving housing still admitted the original group");
            Check(samePressure&&sameSourceGroups,"source conditions changed before the first actual departure; not the intended intake control");
            var normalOffer=l.SignalPools[admitted.Basis];var cutOffer=r.SignalPools[admitted.Basis];
            Check(normalOffer.Values.N("host_places")>0&&cutOffer.Values.N("housing_room")==0,"actual received offer did not expose the receiving capacity cut");
            Evidence=new{source=SourceIdentity.Sha256,kind="isolated explicit synthetic receiving capacity; existing Geography and original Game.Rules only",seed,start_year=1627,months,origin=source,receiver,sampling,same_source_pressure_through_departure=samePressure,same_source_groups_through_departure=sameSourceGroups,
                housing_units_normal=original,housing_units_limited=original-1,places_per_unit=normalOpening.Regions[receiver].N("asset/housing/capacity_per_unit"),
                original_actual_flow=Pool(admitted),normal_offer=normalOffer,limited_offer=cutOffer,
                normal=left,limited=right,normal_source_migrations=l.FlowPools.Values.Where(p=>p.Kind=="migration"&&p.Origin==source).Select(Pool).ToList(),limited_source_migrations=r.FlowPools.Values.Where(p=>p.Kind=="migration"&&p.Origin==source).Select(Pool).ToList(),
                normal_state=normal.StateHash(),limited_state=limited.StateHash(),limits=new[]{"only one initial synthetic housing unit is removed; this is not an historical stock or disaster","source demand is held; the blocked offer may prevent an application rather than reject one already sent","a legitimate alternative destination is reported if actually chosen","no delivered resident, skill, job or return is inferred from an invitation"}};
            Console.WriteLine("PopulationIntakeCapacityWorldChecks: original actual migration admitted1; limited host admitted0; all15-period regional census and actual skill-pool custody checked");
        }
    }
}
