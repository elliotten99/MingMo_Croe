using MingMo.Core;
using MingMo.Core.People.Decisions;

internal static class RegionalShiftChecks
{
    private static void Check(bool value,string message)
    {
        if(!value)throw new InvalidOperationException(message);
    }

    internal static void Run(string output)
    {
        if(output!=null)Directory.CreateDirectory(output);
        void Archive(string name,string save)
        {
            if(output!=null)File.WriteAllText(Path.Combine(output,name+".mms"),save);
        }
        const string rid="jianghuai", holder="wage:jianghuai:textile_workers", address="group:"+holder;
        const string employer="region:"+rid, offerTopic=WageWorkDecision.OfferTopic;
        const string replyTopic="group_paid_work_response";
        var options=new WorldOptions{StartYear=1644,Seed=0,HistoryEnabled=false};
        options.Parameters[World.DailyPhaseCheckpointOption]=new Record{Numbers={["enabled"]=1}};
        var live=Game.OpenNew(options);
        live.AdvanceTo(180);
        var close=live.State;
        long silver=live.Conservation().N("silver");
        var prior=close.Batches[6].Facts["environment"].Single(f=>f.Subject==rid && f.Topic=="private_wage_labor_available");
        Check(prior.N("trial_workers")==1 && !close.SignalPools.Values.Any(o=>o.Topic==offerTopic && o.SourceMonth==7),
            "Not an ordinary unadvertised trial cohort.");
        live.AdvanceTo(181);
        var advert=live.State.SignalPools.Values.Single(o=>o.Topic==offerTopic && o.Recipient==address && o.SourceMonth==7);
        Check(advert.Status=="pending" && advert.Source==employer && advert.Values.N("sent_day")==181 &&
            advert.Values.N("due_day")==182 && advert.Values.N("valid_until")==210 &&
            advert.Values.N("hours")>0 && advert.Values.Refs.SequenceEqual(new[]{advert.Values.S("offer")}) &&
            !live.View(address).Any(o=>o.Id==advert.Id) && live.State.Accounts[holder].Silver==0 &&
            live.State.Accounts[rid].Silver==close.Accounts[rid].Silver,
            "Advertising cannot pay workers, expose employer finances or give early knowledge.");
        var common=live.Save();
        Archive("D181-pending",common);
        var cut=Game.Restore(common);
        cut.WithholdStatistic(advert.Id,"hold-only-the-jh-recruitment-notice");
        live.AdvanceTo(182);
        Check(live.View(address).Single(o=>o.Id==advert.Id).Values.N("received_day")==182 &&
            !live.View("group:wage:southeast:textile_workers").Any(o=>o.Id==advert.Id) &&
            !live.State.SignalPools.Values.Any(o=>o.Topic==replyTopic && o.Values.Refs.Contains(advert.Id)),
            "Only the addressee learns of work. Delivery alone is not a response.");
        var first=live.CommitDayPhase(183,"P1",live.DayPhaseToken());
        var open=live.Save();
        live=Game.Restore(open);
        Check(!live.State.SignalPools.Values.Any(o=>o.Topic==replyTopic && o.Values.Refs.Contains(advert.Id)),
            "An open phase cannot create a posted acceptance.");
        var posted=live.CommitDayPhase(183,"P2",first.ResultToken);
        var responded=live.Save();
        Archive("D183-conditional-response",responded);
        Check(live.CommitDayPhase(183,"P2",first.ResultToken).ResultToken==posted.ResultToken && live.Save()==responded,
            "Retry changed the conditional response.");
        var reply=live.State.SignalPools.Values.Single(o=>o.Topic==replyTopic && o.Values.Refs.Contains(advert.Id));
        Check(reply.Status=="pending" && reply.Source==address && reply.Recipient==employer &&
            reply.Values.N("hours")==1 && reply.Values.N("read_day")==182 && reply.Values.N("sent_day")==183 &&
            reply.Values.S("hour_basis")=="conditional_trial_ceiling" &&
            reply.Values.N("committed_hours",-1)==0 &&
            reply.Values.S("action")==WageWorkDecision.RequestAction && reply.Values.S("intent").Length>0 &&
            !live.View(employer).Any(o=>o.Id==reply.Id),"The employer acted before receiving a conditional reply.");
        var missed=Game.Restore(responded);
        missed.WithholdStatistic(reply.Id,"hold-only-the-jh-shift-response");
        live.AdvanceTo(184);
        Check(live.View(employer).Single(o=>o.Id==reply.Id).Values.N("received_day")==184 &&
            live.State.Accounts[holder].Silver==0,"Response delivery created an early wage.");
        Console.WriteLine($"1644 seed 0 {rid}: D181 advertise {advert.Values.N("hours")}, D182 known, " +
            $"D183 conditional {reply.Values.N("hours")}, D184 received. P1 reload and P2 retry matched.");
        live.AdvanceTo(210);
        var ordinary=live.State;
        foreach(var (label,arm) in new[]{("ordinary",live),("no_advert",cut),("no_response",missed)})
        {
            arm.AdvanceTo(210);
            var snapshot=arm.State;
            var batch=snapshot.Batches[7];
            var journal=batch.Facts["settlement"].Where(f=>f.Subject==rid).ToArray();
            var reserved=journal.Single(f=>f.Topic=="private_wage_reserved");
            var released=journal.Single(f=>f.Topic=="private_wage_released");
            var wage=journal.SingleOrDefault(f=>f.Topic=="private_wage_settled");
            var willingness=batch.Facts["environment"].Single(f=>f.Topic==prior.Topic && f.Subject==rid);
            long earned=wage?.N("paid_silver")??0;
            long expected=label=="ordinary"?1:0;
            Check(arm.View(address).Any(o=>o.Id==advert.Id)==(label!="no_advert") &&
                arm.View(employer).Any(o=>o.Id==reply.Id)==(expected>0) &&
                snapshot.SignalPools.ContainsKey(reply.Id)==(label!="no_advert") &&
                willingness.N("trial_workers")==1 && earned==expected &&
                reserved.N("eligible_hours")==expected && reserved.N("unidentified_trial")==1 &&
                reserved.N("distinct_trial")==0 && reserved.N("renewal_available")==0 &&
                reserved.S("allocation_identity")==(expected>0?"unidentified":"no_work") &&
                reserved.S("allocation_reason")==(expected>0?"trial_available":"no_response") &&
                snapshot.Accounts[holder].N("last_wage_unspent")==expected &&
                reserved.N("accepted_limit")==expected && reserved.N("reserved_silver")==2 &&
                released.N("released_silver")==2-expected && snapshot.Accounts[holder].Silver==earned &&
                arm.Conservation().N("silver")==silver,"An unreceived message or duplicate response paid the shift.");
            if(expected==1)Check(wage.Refs.Contains(reply.Id) && wage.Refs.Contains(advert.Id) &&
                wage.S("work_intent")==reply.Values.S("intent") && wage.N("worked_hours")==1 &&
                wage.N("trial_min")==1 && wage.N("renewal_max")==0 &&
                wage.S("allocation_identity")=="unidentified" &&
                wage.N("fiber_used")==1 && wage.N("output_units")==1,"Lost the causal payment link.");
            else Check(released.S("reason")=="no_received_applicable_response" && wage==null,
                "Missing response lost its release reason.");
            foreach(var pair in ordinary.Accounts.Where(k=>k.Key!=rid && k.Key!=holder))
            {
                var a=pair.Value;
                var b=snapshot.Accounts[pair.Key];
                Check((a.People,a.Grain,a.Fiber,a.Yarn,a.Cloth,a.Silver)==(b.People,b.Grain,b.Fiber,b.Yarn,b.Cloth,b.Silver),
                    "Withholding this notice displaced a different account: "+pair.Key);
            }
            var production=batch.Industry[rid];
            Console.WriteLine($"{label} D210 willing={willingness.N("workers")} accepted={reserved.N("accepted_limit")} " +
                $"worked={wage?.N("worked_hours")??0} paid={earned} released={released.N("released_silver")} " +
                $"total_yarn={production.YarnProduced} total_silver={silver}.");
            Archive(label+"-D210",arm.Save());
            arm.AdvanceTo(240);
            var next=arm.State.Batches[8];
            var choice=next.Facts["environment"].Single(f=>f.Topic==prior.Topic && f.Subject==rid);
            var payments=next.Facts.Values.SelectMany(f=>f).Where(f=>f.Subject==rid && f.Topic=="private_wage_settled")
                .Sum(f=>f.N("paid_silver"));
            Check(choice.N("renewal_willing_lower_bound")==expected && choice.N("trial_workers")==1-expected &&
                payments==0 && next.OpeningBalances[rid].Fiber==0,"Willingness cannot restore spent cotton or prove rehiring.");
            Console.WriteLine($"{label} D240 {choice.S("choice")} trial={choice.N("trial_workers")} " +
                $"renewal={choice.N("renewal_willing_lower_bound")} cotton={next.OpeningBalances[rid].Fiber} paid={payments}.");
            Archive(label+"-D240",arm.Save());
        }

        // Change the original finite trial policy only. The producer's terms
        // must still reach the group even though it will not offer a trial.
        var none=Game.PrepareNewOptions(options);
        none.Parameters["private_employment"].Numbers["trial_workers"]=0;
        var closed=Game.Open(none);
        closed.AdvanceTo(210);
        var end=closed.State;
        var invitation=closed.View(address).Single(o=>o.Id==advert.Id);
        var entry=end.Batches[7];
        var refused=entry.Facts["environment"].Single(f=>f.Topic==prior.Topic && f.Subject==rid);
        var entries=entry.Facts["settlement"].Where(f=>f.Subject==rid).ToArray();
        var hold=entries.Single(f=>f.Topic=="private_wage_reserved");
        var refund=entries.Single(f=>f.Topic=="private_wage_released");
        Check(invitation.Values.N("received_day")==182 && invitation.Values.N("hours")==advert.Values.N("hours") &&
            invitation.Values.N("unit_wage")==advert.Values.N("unit_wage") &&
            !end.SignalPools.ContainsKey(reply.Id) && refused.N("nonfarm_workers")==ordinary.Accounts[rid].NonfarmWorkers &&
            refused.N("trial_workers")==0 && hold.N("reserved_silver")==2 && hold.N("accepted_limit")==0 &&
            refund.N("released_silver")==2 && !entries.Any(f=>f.Topic=="private_wage_settled") &&
            end.Accounts[holder].Silver==0 && closed.Conservation().N("silver")==silver,
            "A delivered vacancy cannot bypass the group's zero trial limit.");
        Console.WriteLine("trial_limit=0 D182 same offer known, no response. D210 paid=0 released=2.");
    }
}
