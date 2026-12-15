using MingMo.Core;

internal static class ArrivalStatusReviewWorldChecks
{
    private const string Host="middle_yangtze";
    private const string Offer="arrival_status_review_offer";
    private const string Request="arrival_status_review_request";
    private const string Performed="arrival_status_review_performed";
    private const string Result="arrival_status_review_result";

    internal static void Run(string output,bool requireBooking=false)
    {
        var normal=Game.OpenNew(new WorldOptions{StartYear=1640,Seed=0});
        normal.AdvanceTo(360);
        var commonState=normal.State;
        var arrivals=commonState.Batches[7].SettledFlows.Select(id=>commonState.FlowPools[id])
            .Where(t=>t.Kind=="migration" && t.Destination==Host).ToArray();
        Check(arrivals.Select(t=>t.People).OrderBy(n=>n).SequenceEqual(new[]{8L,10L,10L}),
            "The natural common prefix must contain the actual three receiving tickets.");
        var target=arrivals.Single(t=>t.Origin=="central_plains");
        var targets=arrivals.Select(t=>t.Id).ToHashSet(StringComparer.Ordinal);
        var offered=commonState.SignalPools.Values.Where(s=>s.Topic==Offer && targets.Contains(s.Values.S("ticket"))).ToArray();
        Check(offered.Length==3 && offered.All(o=>o.SourceMonth==12 && o.Status=="pending" &&
            o.Values.N("verified_lower")==o.Values.N("known_lower")+1 &&
            commonState.SignalPools[o.Values.S("verification")].ReceivedMonth==12),
            "A same-batch change was mistaken for three losses or its offer was not on the native queue.");
        Check(commonState.Batches[12].Regions[Host].Deaths==1,"The one original local death did not post.");
        var targetOffer=offered.Single(o=>o.Values.S("ticket")==target.Id);
        var common=normal.Save();
        var withheld=Game.Restore(common);
        Check(withheld.Save()==common,"Native restore changed the pending scoped offers.");
        withheld.WithholdStatistic(targetOffer.Id,"p08-one-status-offer");

        normal.AdvanceTo(390);
        withheld.AdvanceTo(390);
        Check(Requests(normal.State,targets).Length==0 && Requests(withheld.State,targets).Length==0,
            "The offer delivery cutoff cannot publish the group's decision.");
        normal.AdvanceTo(391);
        withheld.AdvanceTo(391);
        string afterChoice=normal.Save();
        normal.AdvanceTo(391);
        Check(normal.Save()==afterChoice,"The same completed decision day cannot append another intent.");
        normal=Game.Restore(afterChoice);
        Check(normal.Save()==afterChoice && Requests(normal.State,targets).Length==3 &&
            Requests(normal.State,targets).All(r=>r.Status=="pending" && r.Values.N("sent_day")==391 &&
                r.Values.N("due_day")==392),
            "Restoring the closed decision day must preserve the already published request without delivery.");

        normal.AdvanceTo(450);
        withheld.AdvanceTo(450);
        Check(Requests(normal.State,targets).Length==3 && Requests(withheld.State,targets).Length==2 &&
            Requests(normal.State,targets).All(r=>r.SourceMonth==14 && r.ReceivedMonth==14 &&
                r.Values.N("sent_day")==391 && r.Values.N("received_day")==392 && r.Values.N("decision_day")==391 && r.Values.Refs.Contains(r.Values.S("decision_cut")) &&
                r.Values.Refs.Contains(r.Values.S("verification"))),
            "Only groups with both actual receipts should send a real request to the host.");
        Check(!Requests(withheld.State,targets).Any(r=>r.Values.S("ticket")==target.Id),
            "A withheld offer still generated the target group's request.");
        var normalRequests=Requests(normal.State,targets).ToDictionary(n=>n.Id,StringComparer.Ordinal);
        Check(Requests(withheld.State,targets).All(n=>normalRequests[n.Id].Values.S("intent")==n.Values.S("intent")),
            "Changing one recipient's inbox altered the other groups' decision identities.");
        normal.AdvanceTo(480);
        withheld.AdvanceTo(480);
        var n=normal.State;
        var h=withheld.State;
        var nWork=Reviews(n,targets);
        var hWork=Reviews(h,targets);
        Check(nWork.Length==3 && hWork.Length==2 && nWork.All(f=>f.N("office_hours")==1 &&
            f.N("evidence_day")<f.N("day") && f.N("guaranteed_present_at_execution")==f.N("people") &&
            f.N("prior_public_hours")+f.N("market_hours")<f.N("office_ceiling")) &&
            nWork.Select(f=>f.S("ticket")).Distinct(StringComparer.Ordinal).Count()==3 &&
            hWork.All(f=>f.S("ticket")!=target.Id),
            "Three real requests share original office capacity and are each processed only once.");
        int workedMonth=checked((int)nWork.Single(f=>f.S("ticket")==target.Id).N("day")/30);
        Check(workedMonth==14 && n.Batches[workedMonth].OfficeHoursUsed[Host]==h.Batches[workedMonth].OfficeHoursUsed[Host]+1 &&
            n.Batches[workedMonth].EconomyOfficeHoursUsed.GetValueOrDefault(Host)==h.Batches[workedMonth].EconomyOfficeHoursUsed.GetValueOrDefault(Host),
            "The first actual eligible staffed cutoff must consume the extra original office hour.");
        Check(normal.Conservation().Numbers.SequenceEqual(withheld.Conservation().Numbers),
            "A status review should conserve physical money, goods and people.");

        normal.AdvanceTo(510);
        withheld.AdvanceTo(510);
        string address="group:arrival/"+Uri.EscapeDataString(target.Id);
        var result=normal.View(address).Single(o=>o.Topic==Result);
        Check(result.SourceMonth==workedMonth && result.ReceivedMonth==workedMonth+1 && result.Values.S("performed")==nWork.Single(f=>f.S("ticket")==target.Id).Basis &&
            !withheld.View(address).Any(o=>o.Topic==Result) &&
            normal.View(address).Any(o=>o.Topic=="arrival_verification_result") &&
            withheld.View(address).Any(o=>o.Topic=="arrival_verification_result"),
            "The later closure must only deliver the case done before expiry, retaining the original verification in both arms.");
        Check(Reviews(normal.State,targets).Length==3 && Reviews(withheld.State,targets).Length==2,
            "Later deliveries repeated the original work.");
        if(output!=null)
        {
            Directory.CreateDirectory(output);
            File.WriteAllText(Path.Combine(output,"common-D360.mms"),common);
            File.WriteAllText(Path.Combine(output,"selected-D391.mms"),afterChoice);
            File.WriteAllText(Path.Combine(output,"normal-D510.mms"),normal.Save());
            File.WriteAllText(Path.Combine(output,"withheld-D510.mms"),withheld.Save());
        }
        Console.WriteLine($"Ordinary: original D391 request issued and D392 received; the first staffed cutoff M{workedMonth} used 3/2 hours. No second original work.");
    }

    private static Observation[] Requests(WorldState s,HashSet<string> tickets) => s.SignalPools.Values
        .Where(o=>o.Topic==Request && tickets.Contains(o.Values.S("ticket"))).ToArray();

    private static Fact[] Reviews(WorldState s,HashSet<string> tickets) => s.Batches.Values
        .SelectMany(b=>b.Facts.TryGetValue(Performed,out var fs)?fs:Enumerable.Empty<Fact>())
        .Where(f=>tickets.Contains(f.S("ticket"))).ToArray();

    private static void Check(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException(message);
    }
}
