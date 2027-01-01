using System.Diagnostics;
using System.Text.Json;
using MingMo.Core;
using MingMo.Core.Spatial;

internal static class CheckpointChecks
{
    private static void Check(bool condition,string reason)
    {
        if(!condition)throw new InvalidOperationException("District checkpoint: "+reason);
    }
    private static string Encode(object x) => JsonSerializer.Serialize(x,new JsonSerializerOptions { IncludeFields=true });

    private static void Conflict(World w,bool combine,string key)
    {
        string before=w.StateHash();
        bool rejected=false;
        try { w.SetDistrictReview(combine,key); }
        catch(InvalidOperationException) { rejected=true; }
        Check(rejected && w.StateHash()==before,"conflicting or premature intervention");
    }

    internal static void Run()
    {
        var w=Game.OpenWorld(new WorldOptions { StartYear=1627 });
        w.AdvanceTo(8);
        string snapshot=w.Save();
        var a=Game.Restore(snapshot);
        var b=Game.Restore(snapshot);
        const string key="control/single";
        Check(a.Save()==b.Save() && b.Save()==snapshot,"not the same input archive");
        b.SetDistrictReview(false,key);
        string changed=b.Save();
        b.SetDistrictReview(false,key);
        Check(changed==b.Save() && a.DayPhaseToken()!=b.DayPhaseToken(),"control retry or token");
        Conflict(b,true,key);
        b=Game.Restore(changed);
        b.CommitDayPhase(9,"P1",b.DayPhaseToken());
        Conflict(b,true,"next");
        b=Game.Restore(b.Save());
        bool contrast=false;
        long t1=0,t2=0;
        for(int m=1;m<=3;m++)
        {
            var timer=Stopwatch.StartNew();
            a.AdvanceTo(m*30);
            t1+=timer.ElapsedMilliseconds;
            timer.Restart();
            b.AdvanceTo(m*30);
            t2+=timer.ElapsedMilliseconds;
            var left=a.State;
            var right=b.State;
            var before=a.StateHash();
            var ledger=a.ReadDistrictClose(m).Rows;
            var other=b.ReadDistrictClose(m).Rows;
            Check(ledger["districts"].S("batch")==left.Batches[m].Id,"wrong cutoff");
            if(m<=2) Check(ledger["districts"].S("version")==other["districts"].S("version"),"early change");
            else contrast=ledger["districts"].S("version")!=other["districts"].S("version");
            var clearance=ledger.Where(p=>p.Key.StartsWith("district_clearance/",StringComparison.Ordinal)).Select(p=>p.Value).ToArray();
            var assigned=clearance.SelectMany(f=>f.Refs).ToArray();
            Check(assigned.Distinct().Count()==assigned.Length && left.Jurisdictions.Keys.All(assigned.Contains),
                "duplicate or missing settlement account");
            foreach(var c in clearance)
                foreach(var unit in new[]{"grain","people","silver","fiber"})
                    Check(c.N("reserved_"+unit,-1)>=0 && c.N("reserved_"+unit)<=c.N("available_"+unit,-1),
                          "reservation exceeds holder budgets");
            foreach(var id in left.Jurisdictions.Keys)
            {
                string decision="district_decision/"+id;
                string member="district_member/"+id;
                Check(ledger[member].Refs.Any(r=>r.StartsWith("site/",StringComparison.Ordinal)) &&
                    ledger[decision].S("group")==ledger[member].S("group"),"unlinked member "+id);
                foreach(string field in new[]{"account_sha256","market_sha256"})
                    Check(ledger[decision].S(field).Length==64 && ledger[decision].S(field)==other[decision].S(field),
                        "decision input diverged "+id+"/"+field);
                Check(Encode(a.View("region:"+id))==Encode(b.View("region:"+id)) &&
                    Encode(a.Recall("region:"+id,m,""))==Encode(b.Recall("region:"+id,m,"")),"knowledge "+id);
            }
            // Remove only the explicit intervention and the scheduling receipts
            // from detached copies. Compare every other committed field.
            Check(right.Interventions.Count==1 && right.Interventions[0] is DistrictReviewChange,"control lost on load");
            right.Interventions.Clear();
            foreach(var state in new[]{left,right})
                foreach(var batch in state.Batches.Values) Check(batch.Facts.Remove("districts"),"missing receipts");
            Check(Encode(left)==Encode(right),"non-district posting changed M"+m);
            ledger["districts"].Text.Clear();
            var observation=a.ReadSettlementMap().Rows;
            var map=a.ReadAdministrativeMap().Rows;
            Check(observation["custody/index"].N("account")==left.Accounts.Count-left.Jurisdictions.Count &&
                  observation["custody/index"].N("asset")==left.Assets.Count &&
                  observation["custody/index"].N("rent")==left.RentClaims.Count &&
                  observation["custody/index"].N("credit")==left.Credits.Count,"custody coverage");
            foreach(var id in left.Jurisdictions.Keys)
                Check(map["region/"+id].S("settlement_group")==observation["region/"+id].S("group"),
                    "different observation cutoff "+id);
            Check(observation.Any(p=>p.Key.StartsWith("admin/",StringComparison.Ordinal) &&
                p.Value.S("basis")=="textual_mention_only"),"unlinked administration");
            observation["districts"].Text.Clear();
            Check(a.StateHash()==before,"mutating observer result affected World");
        }
        Check(contrast && Game.Restore(b.Save()).Save()==b.Save(),"no real M3 partition contrast or failed restore");
        Console.WriteLine($"PASS same D8 save to D90, partition-only control, monthly inputs and complete account state. Timed advances {t1}/{t2} ms, saves {a.Save().Length}/{b.Save().Length} bytes");
    }
}
