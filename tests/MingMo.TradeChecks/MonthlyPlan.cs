using System;
using System.Linq;
using System.Reflection;
using MingMo.Core;

internal static partial class Program
{
    private const string Site = "songjiang";

    private static MonthInput TextileInput(string profile = "daily-world-v5", bool qualified = true)
    {
        var opening = new Opening();
        var region = new RegionSpec { Id = Site, People = 160 };
        region.Numbers["textile_frames"] = 3;
        opening.Regions.Add(Site, region);
        var input = new MonthInput { Month=1, MonthOfYear=1, Opening=opening, State=Nonfarm.Initial(opening) };
        input.Options.Parameters["world_baseline"] = new Record { Text = { ["version"]=profile } };
        if (qualified)
            input.Options.Parameters["v5/textile/songjiang"] = new Record
                { Text = { ["locality"]="synthetic_probe" }, Numbers = { ["qualified"]=1 } };
        input.Accounts[Site] = new Account { Id=Site, Location=Site, People=160, NonfarmWorkers=10, Yarn=1,
            Fiber=2, BastFiber=1, Cloth=2 };
        input.Environment.Row("region/"+Site).Numbers["bast_processing_water"]=1;
        return input;
    }

    private static void MonthlyPlan()
    {
        foreach(var baseline in new[]{Game.LegacyBaseline, Game.CurrentBaseline, Game.QualificationBaseline, Game.EmploymentBaseline})
        {
            var legacy=Nonfarm.Plan(TextileInput(baseline));
            Check(legacy.State.Rows[Site].Numbers.Keys.All(k=>!k.StartsWith("v5/", StringComparison.Ordinal)) &&
                legacy.Industry[Site].WorkersUsed==5 && legacy.Industry[Site].ClothUsed==2,
                "legacy behavior "+baseline);
        }
        var input=TextileInput();
        var first=Nonfarm.Plan(input);
        var row=first.State.Rows[Site];
        Check(row.N("v5/yarn/cotton")==2 && row.N("v5/yarn/bast")==1 && row.N("v5/yarn/unknown")==0,
            "actual spinning preserves cotton and bast");
        Check(row.N("v5/woven/coarse")==1 && row.N("v5/woven/named")==0 &&
            row.N("v5/home/unknown")==1 && row.N("v5/public/unknown")==1 &&
            row.N("v5/cloth/coarse")==1 && row.N("v5/sale/coarse")==0,
            "initial unclassified, prior use and current production separated");
        Check(first.Facts.Single(f=>f.Topic=="cloth_provided").N("v5/public/unknown")==1,
            "one auditable pending public grade");
        Check(input.Accounts[Site].Yarn==1 && input.Accounts[Site].Cloth==2 && input.State.Rows[Site].Numbers.Count==0,
            "plan cannot write account or prior state");
        var balance=input.Accounts[Site];
        input.Month=input.MonthOfYear=2;
        input.State=first.State;
        balance.Fiber=balance.BastFiber=0;
        balance.Yarn=3;
        balance.Cloth=1;
        var next=Nonfarm.Plan(input);
        row=next.State.Rows[Site];
        Check(next.Industry[Site].ClothProduced==3 && next.Industry[Site].WorkersUsed==4 &&
            row.N("v5/woven/named")==1 && row.N("v5/woven/coarse")==2 &&
            row.N("v5/cloth/named")==1 && row.N("v5/sale/named")==0,
            "old cotton, authorized inspected trial and real extra labor");
        input.Options.Parameters.Remove("v5/textile/songjiang");
        row=Nonfarm.Plan(input).State.Rows[Site];
        Check(row.N("v5/woven/named")==0 && row.N("v5/woven/fine")==1, "region alone cannot name cloth");
        balance.NonfarmWorkers=3;
        row=Nonfarm.Plan(input).State.Rows[Site];
        Check(row.N("v5/woven/coarse")==3 && row.N("v5/woven/fine")==0, "no spare finishing labor");
        balance.NonfarmWorkers=10;
        balance.Yarn=1;
        row=Nonfarm.Plan(input).State.Rows[Site];
        Check(row.N("v5/woven/coarse")==1 && row.N("v5/woven/fine")==0,"unattributed loss has no assured grade");
        input.State=next.State;
        balance.Yarn=0;
        balance.Cloth=3;
        row=Nonfarm.Plan(input).State.Rows[Site];
        Check(row.N("v5/home/coarse")==1 && row.N("v5/public/coarse")==1 && row.N("v5/sale/named")==1,
            "home and public before surplus");
        input=TextileInput();
        balance=input.Accounts[Site];
        balance.Fiber=0;
        balance.Numbers["contracted_spinning_frames"]=2;
        row=Nonfarm.Plan(input).State.Rows[Site];
        Check(row.N("v5/yarn/cotton")==2 && row.N("v5/yarn/bast")==1 &&
            row.N("v5/woven/named")==0,"paid yarn accounted once and unavailable until next window");
    }

    private static void WorldPost()
    {
        var ledger = typeof(Game).Assembly.GetType("MingMo.Core.Continuity.TextileLedger",true);
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        var transfer = ledger.GetMethod("Transfer", flags).CreateDelegate<Action<Record,string,long>>();
        var validate = ledger.GetMethod("Validate", flags).CreateDelegate<Action<Record,Account>>();
        var stock = new Record { Numbers = { ["v5/cloth/coarse"]=2, ["v5/sale/coarse"]=1 } };
        transfer(stock, "coarse", -1);
        transfer(stock, "coarse", 3);
        Check(stock.N("v5/cloth/coarse")==4 && stock.N("v5/sale/coarse")==0,"dispatch and unavailable receipts");
        try { transfer(stock,"coarse",-1); throw new Exception("resold fresh stock"); }
        catch (InvalidOperationException) { Check(stock.N("v5/cloth/coarse")==4,"atomic refusal"); }
        Invalid(()=>transfer(stock,"silk",1),"unknown grade");
        try { validate(stock,new Account { Cloth=1 }); throw new Exception("invalid projection"); }
        catch (InvalidOperationException) { checks++; }

        var options = Game.PrepareNewOptions(new WorldOptions{StartYear=1627}, Game.WorldBaseline);
        options.Parameters["v5/textile/songjiang"]=TextileInput().Options.Parameters["v5/textile/songjiang"];
        var world=Game.Open(options);
        for (int month=1; month<=4; month++)
        {
            world.AdvanceTo(month*30);
            var state=world.State;
            foreach (var pair in state.Batches[month].Industry)
            {
                var current=state.Domains["nonfarm"].Rows[pair.Key];
                var work=pair.Value;
                validate(current,state.Accounts[pair.Key]);
                Check(current.N("v5/woven/coarse")+current.N("v5/woven/fine")+current.N("v5/woven/named")==work.ClothProduced,
                    "regional World rollup "+pair.Key);
                Check(work.WorkersUsed>=work.ClothProduced+work.YarnProduced+work.SectorWorkers+current.N("v5/finishing_labor"),
                    "regional labor "+pair.Key);
            }
        }
        Check(Game.Restore(world.Save()).StateHash()==world.StateHash(),"trade projection replay");
    }
}
