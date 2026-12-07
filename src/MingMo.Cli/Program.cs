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
            bool newOptions=false, provenance=false, audit=false;
            string evidenceRegion=null;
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
                    case "--no-history": options.HistoryEnabled=false;newOptions=true;break;
                    case "--no-fiber-harvest":
                        string rawRegion=Next();
                        var restriction=new Record(); restriction.Numbers["harvest_capacity"]=0;
                        options.Parameters.Add("nonfarm/raw/"+rawRegion,restriction); newOptions=true; break;
                    case "--evidence-region": evidenceRegion=Next();break;
                    case "--no-civil-execution":
                        var justice=new Record(); justice.Numbers["execution_enabled"]=0;
                        options.Parameters.Add("justice",justice); newOptions=true; break;
                    case "--no-private-credit":
                        var credit=new Record(); credit.Numbers["private_credit_enabled"]=0;
                        options.Parameters.Add("economy",credit); newOptions=true; break;
                    case "--historical-pressure": options.Shock=true;newOptions=true;break;
                    case "--no-relief": options.Relief=false;newOptions=true;break;
                    case "--close-corridor":
                        string a=Next(), b=Next();
                        options.BlockedRoutes.Add(a+">"+b);options.BlockedRoutes.Add(b+">"+a);newOptions=true;break;
                    case "--day": day=int.Parse(Next(),CultureInfo.InvariantCulture);break;
                    case "--load": load=Next();break;
                    case "--save": save=Next();break;
                    case "--actor": actor=Next();break;
                    case "--provenance": provenance=true;break;
                    case "--audit": audit=true;break;
                    case "--help":
                        Console.WriteLine("MingMo.Cli [--seed N --start-year Y --opening-profile standard|jianghuai_limited_water --historical-pressure --no-fiber-harvest REGION --no-civil-execution --no-private-credit --no-history --no-relief --close-corridor A B] [--load FILE] [--day N] [--save FILE] [--actor ADDRESS | --audit | --provenance | --evidence-region REGION]");
                        return 0;
                    default: throw new ArgumentException("Unknown option "+flag);
                }
            }
            if (load!=null && newOptions) throw new ArgumentException("An existing save fixes its opening options.");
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
            if (actor!=null) Print(world.View(actor));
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
                      fiber_used=p.Value.FiberUsed,yarn_produced=p.Value.YarnProduced,yarn_used=p.Value.YarnUsed,
                      cloth_produced=p.Value.ClothProduced,cloth_used=p.Value.ClothUsed,
                      produced=p.Value.Produced,consumed=p.Value.Consumed,migration_in=p.Value.MigrationIn,migration_out=p.Value.MigrationOut,
                      collector=s.Jurisdictions[p.Key].Collector,controller=s.Jurisdictions[p.Key].Controller,legal_polity=s.Jurisdictions[p.Key].LegalPolity});
                var treasuries=s.Accounts.Where(p=>p.Key.StartsWith("treasury:",StringComparison.Ordinal)).ToDictionary(p=>p.Key.Substring(9),p=>p.Value.Silver);
                var privateHolders=s.Accounts.Where(p=>!s.Jurisdictions.ContainsKey(p.Key) && !p.Key.StartsWith("treasury:",StringComparison.Ordinal))
                    .ToDictionary(p=>p.Key,p=>new {region=p.Value.Location,silver=p.Value.Silver});
                object evidence=null;
                if (audit)
                    evidence=new {s.Batches,s.Domains,s.FlowPools,s.SignalPools,s.Known,s.AdminBonus,s.CapacityBonus,s.Credits,s.RentClaims,s.AwardDebits};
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
