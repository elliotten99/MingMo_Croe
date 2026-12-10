using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using MingMo.Core;

// An observer of the real Game and its deterministic save. No production planner
// or payroll is reimplemented here.
internal static class WageWorld
{
    private static readonly JsonSerializerOptions Format = new() {IncludeFields=true};

    private static void Check(bool result,string message)
    {
        if(!result) throw new InvalidDataException(message);
    }

    private static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    private static string Custody(WorldState state) => Hash(JsonSerializer.SerializeToUtf8Bytes(
        new {state.Accounts,state.FlowPools,state.Assets,state.AssetProjects,state.Credits,state.RentClaims,
            state.Policies,state.Jurisdictions,state.ServiceAccounts},Format));

    private static void JsonFile(string name,object value)
    {
        using var output=new FileStream(name,FileMode.CreateNew);
        if(name.EndsWith(".gz",StringComparison.Ordinal))
        {
            using var zip=new GZipStream(output,CompressionLevel.Optimal);
            JsonSerializer.Serialize(zip,value,Format);
        }
        else JsonSerializer.Serialize(output,value,Format);
    }

    public static void Run(string[] args)
    {
        if(args.Length<5) throw new ArgumentException("--world release.mms months new-directory normal|hold|stop|no-payment|no-feedback [extra]");
        var options=WorldSave.ReadOptions(File.ReadAllText(args[1]).Trim());
        Check(options.Seed==0&&options.StartYear==1644&&!options.HistoryEnabled,"Expected the frozen 1644/0 ordinary opening");
        int months=int.Parse(args[2]); var directory=args[3]; string mode=args[4];
        Check(!Directory.Exists(directory)&&months>0,"Output must be new");
        var settings=new Record();
        settings.Numbers["enabled"]=1;
        if(mode=="stop") settings.Numbers["stop_new/"+args[5]]=int.Parse(args[6]);
        else if(mode=="no-payment") settings.Numbers["payment_enabled"]=0;
        else if(mode=="no-feedback") settings.Numbers["wage_feedback_enabled"]=0;
        else Check(mode=="normal"||mode=="hold","Unknown treatment");
        options.Parameters["private_employment"]=settings;
        var world=Game.Open(options);
        var opening=Geography.Create(options);
        Directory.CreateDirectory(directory);
        if(mode=="hold")
        {
            var month=int.Parse(args[5]);string id=args[6];
            Check(month<months,"The held observation must precede the endpoint");
            world.AdvanceTo(30*month);
            var historical=world.State;
            var source=historical.SignalPools[id];
            Check(source.Status=="pending"&&source.Topic=="fiber_paid"&&source.SourceMonth==month,"No matching actual unreceived seller receipt");
            var common=world.Save();string physical=Custody(historical);
            File.WriteAllText(Path.Combine(directory,"common.mms"),common);
            world=Game.Restore(common);
            world.WithholdStatistic(id,"private-spinning-income/"+id);
            string held=world.Save();
            File.WriteAllText(Path.Combine(directory,"one-held.mms"),held);
            world=Game.Restore(held);
            Check(Custody(world.State)==physical&&world.State.Interventions.Count==1,"Withholding changed physical accounts or rights");
            JsonFile(Path.Combine(directory,"fork.json"),new {month,source,physical,all_people=historical.Accounts.ToDictionary(x=>x.Key,x=>x.Value.People),
                common_sha=Hash(System.Text.Encoding.UTF8.GetBytes(common))});
        }
        world.AdvanceTo(months*30);
        var state=world.State;var totals=world.Conservation();var first=state.Batches[1].OpeningBalances;
        Check(totals.N("silver")==first.Values.Sum(a=>a.Silver) &&
            totals.N("people")==first.Values.Sum(a=>a.People)+totals.N("births")-totals.N("deaths") &&
            totals.N("grain")==first.Values.Sum(a=>a.Grain)+totals.N("produced")-totals.N("consumed"),"Money, population or food failed to reconcile");
        var rows=new List<object>();
        var references=new HashSet<string>(StringComparer.Ordinal);
        foreach(var b in state.Batches.Values)
        {
            var closing=state.Batches.TryGetValue(b.Month+1,out var later)?later.OpeningBalances:state.Accounts;
            var byRegion=new SortedDictionary<string,object>(StringComparer.Ordinal);
            var facts=b.Facts.SelectMany(store=>store.Value.Where(x=>x.Topic.Contains("private_wage",StringComparison.Ordinal))
                .Select(x=>new {domain=store.Key,fact=x})).ToArray();
            foreach(var f in facts)
            {
                foreach(var id in f.fact.Refs) references.Add(id);
                references.Add(f.fact.Basis);
            }
            foreach(var region in opening.Regions.Keys)
            {
                var a=b.OpeningBalances[region];var c=closing[region]; var i=b.Industry[region];
                var group="wage:"+region+":textile_workers";
                b.OpeningBalances.TryGetValue(group,out var start);closing.TryGetValue(group,out var end);
                var workload=b.Facts["nonfarm"].Single(f=>f.Subject==region&&f.Topic=="nonfarm_labor_requested");
                byRegion[region]=new {opening = new {a.People,a.Silver,a.WorkingCapital,a.Need,a.Fiber,a.Yarn,a.Cloth},
                    closing=new {c.People,c.Silver,c.WorkingCapital,c.Grain,c.Fiber,c.Yarn,c.Cloth,c.MigrationIn,c.MigrationOut},
                    opening_receipts=a.Numbers.Where(n=>n.Key.StartsWith("cotton_proceeds/",StringComparison.Ordinal)).ToDictionary(n=>n.Key,n=>n.Value),
                    closing_receipts=c.Numbers.Where(n=>n.Key.StartsWith("cotton_proceeds/",StringComparison.Ordinal)).ToDictionary(n=>n.Key,n=>n.Value),
                    wage_open=start?.Silver??0,wage_close=end?.Silver??0,b.Regions[region].NonfarmWorkers,
                    i.WorkersUsed,i.SectorWorkers,i.FiberUsed,i.YarnProduced,i.YarnUsed,i.ClothProduced,
                    next_labor=workload.N("workers"),b.Regions[region].Produced,b.Regions[region].Consumed};
            }
            rows.Add(new {month=b.Month,regions=byRegion,facts,b.Provisions});
        }
        var notes=state.SignalPools.Values.Where(o=>references.Contains(o.Id)||o.Topic.Contains("private_wage",StringComparison.Ordinal)||
            (o.Topic=="fiber_paid"||o.Topic=="fiber_received")&&o.SourceMonth<=months).ToArray();
        foreach(var o in notes) foreach(var id in o.Values.Refs) references.Add(id);
        var flows=state.FlowPools.Values.ToArray();
        var endState=world.StateHash();
        JsonFile(Path.Combine(directory,"world.json.gz"),new {rules=SourceIdentity.Sha256,dll=Hash(File.ReadAllBytes(typeof(Game).Assembly.Location)),
            mode,settings,months,endState,totals=totals.Numbers,rows,notes,flows,state.Interventions});
        File.WriteAllText(Path.Combine(directory,"final.mms"),world.Save());
        Console.WriteLine(mode+" "+months+" "+endState+" silver="+totals.N("silver"));
    }
}
