using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using MingMo.Core;

internal static class EarningsWorld
{
    static readonly JsonSerializerOptions Json = new() { IncludeFields = true };
    static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    static string Digest(object value) => Hash(JsonSerializer.SerializeToUtf8Bytes(value,Json));

    static string Custody(WorldState state) => Digest(new {state.Accounts,state.FlowPools,state.Credits,
        state.RentClaims,state.Assets,state.AssetProjects,state.Policies,state.Jurisdictions,state.ServiceAccounts});

    static bool Interest(Fact f) => f.Topic.Contains("reinvest",StringComparison.Ordinal) || f.Topic=="commodity_margin_settled" || f.Topic=="sale_inventory_basis" ||
        f.Topic.Contains("private_wage",StringComparison.Ordinal) || f.Topic.StartsWith("worker_food",StringComparison.Ordinal);

    static bool StockKey(string key) => new[]{"earn","cost","margin","proceeds","profit","business","turnover"}
        .Any(k=>key.Contains(k,StringComparison.Ordinal));

    static object AccountRow(Account a) => new {a.Id,a.Location,a.People,a.Grain,a.Silver,a.WorkingCapital,
        a.Need,a.Fiber,a.Yarn,a.Cloth,a.MigrationIn,a.MigrationOut,
        finance=a.Numbers.Where(p=>StockKey(p.Key)).ToDictionary(p=>p.Key,p=>p.Value)};

    public static void Run(string[] args)
    {
        if(args.Length!=5 && args.Length!=8)throw new ArgumentException("--earnings release.mms months new-directory normal|prior|hold [month seller customer]");
        var options=WorldSave.ReadOptions(File.ReadAllText(args[1]).Trim());
        int months=int.Parse(args[2]);string dir=args[3],mode=args[4];
        if(months<1||Directory.Exists(dir)||!new[]{"normal","prior","hold","release"}.Contains(mode)||
            (mode=="hold")!=(args.Length==8))throw new InvalidDataException("invalid treatment/output");
        var setting=new Record();
        setting.Numbers["enabled"]=1;
        if(mode!="release") options.Parameters["private_employment"]=setting;
        var livelihood=new Record();livelihood.Numbers["enabled"]=mode=="prior"?0:1;
        if(mode!="release") options.Parameters["earned_livelihood"]=livelihood;
        // SourceIdentity.Sha256 is a const: query the loaded runtime, not the
        // compiler's cached value when auditing a different official binary.
        var rules=(string)typeof(SourceIdentity).GetField("Sha256")!.GetRawConstantValue()!;
        var world=Game.Open(options);var opening=Geography.Create(options);
        Directory.CreateDirectory(dir);
        object fork=null;
        if(mode=="hold")
        {
            int month=int.Parse(args[5]);
            world.AdvanceTo(month*30);
            var before=world.State;string common=world.Save();File.WriteAllText(Path.Combine(dir,"common.mms"),common);
            var note=before.SignalPools.Values.Single(o=>o.Topic=="merchant_payment_received" &&
                o.Values.S("origin")==args[6] && o.Values.S("destination")==args[7] &&
                o.SourceMonth==month && o.Status=="pending" && o.ReceivedMonth==0);
            var legs=note.Values.Refs.Where(k=>before.FlowPools.ContainsKey(k)).Select(k=>before.FlowPools[k]).ToArray();
            if(!legs.Any(f=>f.Kind=="payment"&&f.Status=="settled"&&f.Destination==args[6]&&f.SettledMonth==month))
                throw new InvalidDataException("the pending notice lacks a real remittance");
            world=Game.Restore(common);
            string physical=Custody(world.State);
            world.WithholdStatistic(note.Id,"operating-return/"+note.Id);
            var held=world.Save();File.WriteAllText(Path.Combine(dir,"one-held.mms"),held);
            world=Game.Restore(held);
            if(Custody(world.State)!=physical || world.State.Interventions.Count!=1)
                throw new InvalidDataException("a physical holding, route, fiscal right or liability changed at intervention");
            fork=new {month,physical,common_sha=Hash(System.Text.Encoding.UTF8.GetBytes(common)),note,legs,source_balance=AccountRow(before.Accounts[args[6]])};
        }
        world.AdvanceTo(months*30);
        var s=world.State;var total=world.Conservation();var first=s.Batches[1].OpeningBalances;
        if(total.N("silver")!=first.Values.Sum(a=>a.Silver) ||
           total.N("people")!=first.Values.Sum(a=>a.People)+total.N("births")-total.N("deaths") ||
           total.N("grain")!=first.Values.Sum(a=>a.Grain)+total.N("produced")-total.N("consumed"))
            throw new InvalidDataException("physical assets or people did not reconcile");
        var refs=new HashSet<string>(StringComparer.Ordinal);
        var periodic=new List<object>();
        string[] firms=opening.PrivateHolders.Values.Where(h=>h.Role=="port_merchants").Select(h=>h.Id).ToArray();
        foreach(var b in s.Batches.Values)
        {
            var end=s.Batches.TryGetValue(b.Month+1,out var next)?next.OpeningBalances:s.Accounts;
            var facts=b.Facts.SelectMany(k=>k.Value.Where(Interest).Select(f=>new{domain=k.Key,f})).ToArray();
            foreach(var x in facts){refs.Add(x.f.Basis);foreach(var id in x.f.Refs)refs.Add(id);}
            periodic.Add(new {month=b.Month,footprint=b.InputHash,
                merchant_open=firms.Select(k=>AccountRow(b.OpeningBalances[k])),
                merchant_close=firms.Select(k=>AccountRow(end[k])),
                wage_close=end.Where(k=>k.Key.StartsWith("wage:")).ToDictionary(k=>k.Key,k=>new{k.Value.Silver,k.Value.Grain}),
                regions=opening.Regions.Keys.ToDictionary(k=>k,k=>new{end[k].People,b.Regions[k].Consumed,
                    b.Regions[k].Produced,b.Regions[k].NonfarmWorkers,b.Industry[k].WorkersUsed,
                    b.Industry[k].YarnProduced,b.Industry[k].FiberUsed,end[k].Grain,end[k].Silver,
                    end[k].MigrationIn,end[k].MigrationOut}), facts});
        }
        var notices=s.SignalPools.Values.Where(o=>refs.Contains(o.Id)||o.Topic=="merchant_payment_received"||
            o.Topic=="merchant_goods_received"||o.Topic=="worker_food_offer").ToArray();
        var flows=s.FlowPools.Values.Where(p=>firms.Contains(p.Origin)||firms.Contains(p.Destination)||
            refs.Contains(p.Id)||p.Kind=="migration").ToArray();
        using(var file=File.Create(Path.Combine(dir,"observations.json.gz")))
        using(var compressed=new GZipStream(file,CompressionLevel.Optimal))
            JsonSerializer.Serialize(compressed,new {rules,dll=Hash(File.ReadAllBytes(typeof(Game).Assembly.Location)),opening.Seed,
                opening.StartYear,mode,months,state=world.StateHash(),conservation=total.Numbers,fork,periodic,notices,flows,s.Interventions},Json);
        File.WriteAllText(Path.Combine(dir,"final.mms"),world.Save());
        Console.WriteLine($"{mode} {months} {rules} {world.StateHash()} silver={total.N("silver")}");
    }
}
