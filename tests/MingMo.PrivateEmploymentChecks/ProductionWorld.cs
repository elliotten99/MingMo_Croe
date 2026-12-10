using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using MingMo.Core;

// Observe the existing world. Group output and the market's financial receipts
// remain separate throughout: this reader posts no production or prices.
internal static class ProductionWorld
{
    static readonly JsonSerializerOptions Json=new() {IncludeFields=true};
    static string Hash(byte[] data)=>Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    public static void Run(string[] args)
    {
        if(args.Length!=5)throw new ArgumentException("--factors options.mms months original|attribute new-output");
        var options=WorldSave.ReadOptions(File.ReadAllText(args[1]).Trim());
        int months=int.Parse(args[2]);string mode=args[3],dir=args[4];
        if(months<1 || Directory.Exists(dir) || !(mode=="original"||mode=="attribute"))throw new InvalidDataException("wrong horizon, mode or output");
        if(mode=="attribute")
        {
            if(!options.Parameters.TryGetValue("earned_livelihood",out var option) || option.N("enabled")!=1)
                throw new InvalidDataException("production attribution requires the existing verified earnings contract");
            option.Numbers["production_attribution_enabled"]=1;
        }
        var game=Game.Open(options);game.AdvanceTo(months*30);
        var s=game.State;var op=Geography.Create(options);
        var rows=new List<object>();
        foreach(var b in s.Batches.Values)
        {
            var end=s.Batches.TryGetValue(b.Month+1,out var next)?next.OpeningBalances:s.Accounts;
            var data=new SortedDictionary<string,object>(StringComparer.Ordinal);
            foreach(var id in op.Regions.Keys)
            {
                var a=b.OpeningBalances[id]; var c=end[id]; var ind=b.Industry[id];
                data[id]=new {start=new{a.Fiber,a.Yarn,a.Cloth,a.WorkingCapital,a.Silver,a.People},
                    end=new{c.Fiber,c.Yarn,c.Cloth,c.WorkingCapital,c.Silver,c.People},
                    ind.FiberProduced,ind.FiberUsed,ind.BastFiberUsed,ind.YarnProduced,ind.YarnUsed,ind.ClothProduced,ind.ClothUsed,
                    ind.WorkersUsed,ind.SectorWorkers};
            }
            var receipts=b.Facts.SelectMany(p=>p.Value.Where(f=>f.Topic=="private_wage_settled"||f.Topic=="production_attributed"||
                    f.Topic=="land_rent_assessed"||f.Topic=="land_planned"||f.Topic=="cloth_provided")
                .Select(f=>new{domain=p.Key,f})).ToArray();
            rows.Add(new {b.Month,regions=data,facts=receipts});
        }
        var real=s.FlowPools.Values.Where(p=>p.Kind=="fiber_trade"||p.Kind=="payment"&&p.UnderlyingFiber>0||
            p.Kind=="rent"||p.Kind=="loan"||p.Kind=="repayment"||p.Kind=="court_collection").ToArray();
        var totals=game.Conservation();
        var initial=s.Batches[1].OpeningBalances;
        if(totals.N("silver")!=initial.Values.Sum(a=>a.Silver)||totals.N("people")!=
            initial.Values.Sum(a=>a.People)+totals.N("births")-totals.N("deaths")||totals.N("grain")!=
            initial.Values.Sum(a=>a.Grain)+totals.N("produced")-totals.N("consumed"))throw new InvalidDataException("world conservation");
        var who=s.SignalPools.Values.Where(n=>n.Topic=="rent_settled"||n.Topic=="fiber_paid"||
            n.Topic=="loan_settled"||n.Topic=="repayment_settled").ToArray();
        Directory.CreateDirectory(dir);
        string save=game.Save();
        File.WriteAllText(Path.Combine(dir,"final.mms"),save);
        var source=(string)typeof(SourceIdentity).GetField("Sha256")!.GetRawConstantValue()!;
        using var stream=File.Create(Path.Combine(dir,"production-books.json.gz"));
        using var zipped=new GZipStream(stream,CompressionLevel.Optimal);
        JsonSerializer.Serialize(zipped,new {source,dll=Hash(File.ReadAllBytes(typeof(Game).Assembly.Location)),mode,months,
            options.StartYear,options.Seed,end_state=game.StateHash(),conservation=totals.Numbers,
            opening_holders=op.PrivateHolders.Values,rows,real,who},Json);
        Console.WriteLine($"{source} {mode} {months} {game.StateHash()}");
    }
}
