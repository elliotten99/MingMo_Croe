using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using MingMo.Core;

namespace MingMo.Cli
{
    internal static class Program
    {
        static int Main(string[] args)
        {
            Console.OutputEncoding=new UTF8Encoding(false);
            try { return Run(args); }
            catch (Exception e) { Console.Error.WriteLine(e.Message); return 2; }
        }

        static int Run(string[] args)
        {
            var options=new WorldOptions();
            string load=null, save=null, actor=null;
            int day=90;
            bool newOptions=false, provenance=false, audit=false, trajectory=false, contentPack=false;
            string evidenceRegion=null, recallTopic="";
            int? recallMonth=null;
            if (args.Length==2 && args[0]=="--inspect-legacy")
            {
                Print(LegacyInspection.Read(args[1]));
                return 0;
            }
            for (int i=0;i<args.Length;i++)
            {
                string flag=args[i];
                string Next()
                {
                    if (++i>=args.Length) throw new ArgumentException("Missing value after "+flag);
                    return args[i];
                }
                switch(flag)
                {
                    case "--seed": options.Seed=long.Parse(Next(),CultureInfo.InvariantCulture);newOptions=true;break;
                    case "--start-year": options.StartYear=int.Parse(Next(),CultureInfo.InvariantCulture);newOptions=true;break;
                    case "--opening-profile": options.Profile=Next();newOptions=true;break;
                    case "--building-assets":
                        options.Parameters["building_assets"]=new Record();
                        options.Parameters["building_assets"].Numbers["enabled"]=1;newOptions=true;break;
                    case "--repair-mode":
                        string repairMode=Next();
                        if(repairMode!="purchase" && repairMode!="gift" && repairMode!="refuse")
                            throw new ArgumentException("Repair mode must be purchase, gift or refuse.");
                        if(!options.Parameters.TryGetValue("repair_procurement",out var material))options.Parameters["repair_procurement"]=material=new Record();
                        material.Numbers["enabled"]=1;material.Text["mode"]=repairMode;newOptions=true;break;
                    case "--no-repair-funding":
                        if(!options.Parameters.TryGetValue("repair_procurement",out var payment))options.Parameters["repair_procurement"]=payment=new Record();
                        payment.Numbers["funding_enabled"]=0;newOptions=true;break;
                    case "--without-local-shelter-feedback":
                    case "--without-housing-uptake":
                        string domain=flag=="--without-local-shelter-feedback"?"local_recovery":"economy";
                        if(!options.Parameters.TryGetValue(domain,out var housing))
                            options.Parameters[domain]=housing=new Record();
                        housing.Numbers["shelter_feedback_enabled"]=0;newOptions=true;break;
                    case "--outcome-feedback":
                    case "--without-cabinet-receipt-order":
                        if(!options.Parameters.TryGetValue("outcome_feedback",out var feedback))
                            options.Parameters["outcome_feedback"]=feedback=new Record();
                        if(flag=="--outcome-feedback")feedback.Numbers["enabled"]=1;
                        else feedback.Numbers["cabinet_receipt_order"]=0;
                        newOptions=true;break;
                    case "--cabinet-opportunities":
                        options.Parameters["cabinet_opportunity"]=new Record();
                        options.Parameters["cabinet_opportunity"].Numbers["enabled"]=1;newOptions=true;break;
                    case "--no-history": options.HistoryEnabled=false;newOptions=true;break;
                    case "--no-market-register":
                        if(!options.Parameters.TryGetValue("economy",out var market))options.Parameters.Add("economy",market=new Record());
                        market.Numbers["market_register_review_enabled"]=0;newOptions=true;break;
                    case "--no-mutual-refusal":
                        if(!options.Parameters.TryGetValue("local_recovery",out var local))options.Parameters.Add("local_recovery",local=new Record());
                        local.Numbers["mutual_refusal_enabled"]=0;newOptions=true;break;
                    case "--no-diplomacy":
                        var diplomacy=new Record(); diplomacy.Numbers["negotiation_enabled"]=0;
                        options.Parameters.Add("diplomacy",diplomacy);newOptions=true;break;
                    case "--no-local-recovery":
                        if(!options.Parameters.TryGetValue("local_recovery",out var recovery))options.Parameters.Add("local_recovery",recovery=new Record());
                        recovery.Numbers["service_enabled"]=0;newOptions=true;break;
                    case "--recall-month": recallMonth=int.Parse(Next(),CultureInfo.InvariantCulture);break;
                    case "--topic": recallTopic=Next();break;
                    case "--no-strategic-provision":
                        var strategic=new Record(); strategic.Numbers["provision_enabled"]=0;
                        options.Parameters.Add("strategic",strategic); newOptions=true; break;
                    case "--no-bast-spinning":
                        var spinning=new Record(); spinning.Numbers["bast_spinning_enabled"]=0;
                        options.Parameters.Add("nonfarm",spinning); newOptions=true; break;
                    case "--no-register-funding":
                    case "--no-register-certification":
                        if(!options.Parameters.TryGetValue("regional_office",out var registration))
                            options.Parameters.Add("regional_office",registration=new Record());
                        registration.Numbers[flag=="--no-register-funding"?"funding_enabled":"certification_enabled"]=0;
                        newOptions=true; break;
                    case "--no-fiber-harvest":
                        string rawRegion=Next();
                        var restriction=new Record(); restriction.Numbers["harvest_capacity"]=0;
                        options.Parameters.Add("nonfarm/raw/"+rawRegion,restriction); newOptions=true; break;
                    case "--evidence-region": evidenceRegion=Next();break;
                    case "--no-civil-execution":
                        var justice=new Record(); justice.Numbers["execution_enabled"]=0;
                        options.Parameters.Add("justice",justice); newOptions=true; break;
                    case "--no-private-credit":
                        if(!options.Parameters.TryGetValue("economy",out var credit))options.Parameters.Add("economy",credit=new Record());
                        credit.Numbers["private_credit_enabled"]=0; newOptions=true; break;
                    case "--without-history-input":
                        var constituent=Next();
                        if (string.IsNullOrWhiteSpace(constituent))throw new ArgumentException("A historical input ID is required.");
                        var selection=new Record();selection.Numbers["enabled"]=0;
                        options.Parameters.Add("history_input/"+constituent,selection);newOptions=true;break;
                    case "--historical-pressure": options.Shock=true;newOptions=true;break;
                    case "--no-relief": options.Relief=false;newOptions=true;break;
                    case "--close-corridor":
                        string a=Next(), b=Next();
                        options.BlockedRoutes.Add(a+">"+b);options.BlockedRoutes.Add(b+">"+a);newOptions=true;break;
                    case "--day": day=int.Parse(Next(),CultureInfo.InvariantCulture);break;
                    case "--load": load=Next();break;
                    case "--save": save=Next();break;
                    case "--actor": actor=Next();break;
                    case "--trajectory": trajectory=true;break;
                    case "--content-pack": contentPack=true;break;
                    case "--provenance": provenance=true;break;
                    case "--audit": audit=true;break;
                    case "--help":
                        Console.WriteLine("MingMo.Cli [--seed N --start-year Y --opening-profile standard|jianghuai_limited_water|jianghuai_shallow_storage --historical-pressure --without-history-input ID --no-fiber-harvest REGION --no-bast-spinning --no-local-recovery --no-mutual-refusal --no-market-register --no-diplomacy --no-strategic-provision --no-register-funding --no-register-certification --no-civil-execution --no-private-credit --no-history --cabinet-opportunities --outcome-feedback --without-cabinet-receipt-order --without-local-shelter-feedback --without-housing-uptake --building-assets --repair-mode purchase|gift|refuse --no-repair-funding --no-relief --close-corridor A B] [--load FILE] [--day N] [--save FILE] [--actor ADDRESS [--recall-month MONTH --topic TOPIC] | --trajectory | --audit | --provenance | --content-pack | --evidence-region REGION]");
                        return 0;
                    default: throw new ArgumentException("Unknown option "+flag);
                }
            }
            if (load!=null && newOptions) throw new ArgumentException("An existing save fixes its opening options.");
            if((recallMonth.HasValue && actor==null) || (recallTopic.Length>0 && !recallMonth.HasValue))
                throw new ArgumentException("Actor recall needs --actor ADDRESS and --recall-month MONTH.");
            int views=(actor!=null?1:0)+(trajectory?1:0)+(audit?1:0)+(provenance?1:0)+
                (evidenceRegion!=null?1:0)+(contentPack?1:0);
            if(views>1)throw new ArgumentException("Select exactly one research, audit, trajectory or participant view.");
            if(contentPack)
            {
                if(load!=null || actor!=null || save!=null || audit || provenance || evidenceRegion!=null)
                    throw new ArgumentException("Content research uses an opening, without a save or actor view.");
                Print(new { rules_source=SourceIdentity.Sha256, opening=Geography.Create(options) });
                return 0;
            }
            World world;
            if (load!=null)
            {
                string text=File.ReadAllText(load);
                options=WorldSave.ReadOptions(text);
                world=Game.Restore(text);
            }
            else world=Game.Open(options);
            world.AdvanceTo(day);
            if (save!=null) SaveFile(save,world.Save());
            if(recallMonth.HasValue) Print(new {view="actor_recall",actor,as_of=recallMonth,records=world.Recall(actor,recallMonth.Value,recallTopic)});
            else if (actor!=null) Print(world.View(actor));
            else if (trajectory) Print(WorldTrajectory.Read(world,options));
            else if (evidenceRegion!=null)
            {
                var o=Geography.Create(options);
                Print(OpeningEvidence.Query(o,evidenceRegion,o.StartYear));
            }
            else if (provenance)
            {
                var o=Geography.Create(options);
                Print(new {o.Version,o.StartYear,o.StartMonth,o.Profile,o.Metadata,o.HistoryTemplates,o.Evidence});
            }
            else
            {
                var s=world.State;
                var totals=world.Conservation();
                var areas=s.Accounts.Where(p=>s.Jurisdictions.ContainsKey(p.Key))
                  .ToDictionary(p=>p.Key,p=>new {people=p.Value.People,grain=p.Value.Grain,silver=p.Value.Silver,
                      working_capital=p.Value.WorkingCapital,fiber=p.Value.Fiber,yarn=p.Value.Yarn,cloth=p.Value.Cloth,fiber_produced=p.Value.FiberProduced,
                      fiber_used=p.Value.FiberUsed,bast_fiber=p.Value.BastFiber,sector_stocks=p.Value.SectorStock,
                      supplied_food=p.Value.IndustryFoodProduced,provision_consumed=p.Value.ProvisionConsumed,
                      medicine_in_care=p.Value.CareMedicine,medicine_consumed=p.Value.MedicineConsumed,
                      bast_fiber_used=p.Value.BastFiberUsed,bast_fiber_produced=p.Value.BastFiberProduced,yarn_produced=p.Value.YarnProduced,yarn_used=p.Value.YarnUsed,
                      cloth_produced=p.Value.ClothProduced,cloth_used=p.Value.ClothUsed,
                      produced=p.Value.Produced,consumed=p.Value.Consumed,migration_in=p.Value.MigrationIn,migration_out=p.Value.MigrationOut,
                      collector=s.Jurisdictions[p.Key].Collector,controller=s.Jurisdictions[p.Key].Controller,legal_polity=s.Jurisdictions[p.Key].LegalPolity});
                var treasuries=s.Accounts.Where(p=>p.Key.StartsWith("treasury:",StringComparison.Ordinal)).ToDictionary(p=>p.Key.Substring(9),p=>p.Value.Silver);
                var privateHolders=s.Accounts.Where(p=>!s.Jurisdictions.ContainsKey(p.Key) && !p.Key.StartsWith("treasury:",StringComparison.Ordinal))
                    .ToDictionary(p=>p.Key,p=>new {region=p.Value.Location,silver=p.Value.Silver});
                object evidence=null;
                if (audit)
                    evidence=new {s.Batches,s.Domains,s.FlowPools,s.SignalPools,s.Known,s.AdminBonus,s.CapacityBonus,s.Credits,s.RentClaims,s.AwardDebits,s.Assets,s.AssetProjects,s.AssetExposures,s.AssetFundingUsed};
                Print(new {day=s.Day,month=s.Month,seed=options.Seed,start_year=options.StartYear,details=options.Details,
                    regions=areas,treasuries,private_holders=privateHolders,state_sha256=world.StateHash(),conservation=totals.Numbers,
                    settled=s.FlowPools.Values.Where(p=>p.Status=="settled").GroupBy(p=>p.Kind)
                        .ToDictionary(g=>g.Key,g=>new {cohorts=g.Count(),grain=g.Sum(p=>p.Grain),silver=g.Sum(p=>p.Silver),fiber=g.Sum(p=>p.Fiber),people=g.Sum(p=>p.People)}),
                    in_transit=s.FlowPools.Values.Count(p=>p.Status=="in_transit"),audit=evidence});
            }
            return 0;
        }

        static void Print(object value) => Console.WriteLine(JsonSerializer.Serialize(value,
            new JsonSerializerOptions { IncludeFields=true }));
        static void SaveFile(string name,string content)
        {
            string destination=Path.GetFullPath(name);
            string temp=Path.Combine(Path.GetDirectoryName(destination),".mingmo-"+Guid.NewGuid().ToString("N")+".tmp");
            try
            {
                using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    byte[] bytes=new UTF8Encoding(false).GetBytes(content);
                    stream.Write(bytes);stream.Flush(true);
                }
                File.Move(temp,destination,true);
            }
            finally { if(File.Exists(temp)) File.Delete(temp); }
        }
    }
}
