using MingMo.Core;

internal static class WageDecisionChecks
{
    internal static void Run()
    {
        var options = new WorldOptions { StartYear=1644, Seed=0, HistoryEnabled=false };
        options.Parameters["private_employment"]=new Record { Numbers={ ["enabled"]=1 } };
        var policy=new Record { Numbers={ ["enabled"]=1, ["worker_group_delivery_enabled"]=1 } };
        options.Parameters["earned_livelihood"]=policy;
        var world=Game.Open(options);
        var begin=world.Conservation();
        world.AdvanceTo(210);
        var first=world.State;
        string holder="wage:jianghuai:textile_workers";
        var pay=first.Batches[7].Facts["settlement"].Single(f=>f.Topic=="private_wage_settled" &&
            f.S("recipient")==holder);
        Check(pay.N("paid_silver")==1 && pay.N("worked_hours")==1 && first.Accounts[holder].Silver>=1,
            "The registered ordinary precursor lacks actual wages");
        Console.WriteLine("ordinary M7 paid "+pay.Basis+" to "+holder);
        Observation quote=null;
        for(int month=7;month<=13;month++)
        {
            world.AdvanceTo(month*30);
            var state=world.State;
            quote=state.SignalPools.Values.Where(o=>o.Topic=="worker_food_offer" && o.Status=="pending" &&
                o.SourceMonth==month && o.Recipient=="group:"+o.Values.S("buyer") &&
                state.Accounts.TryGetValue(o.Values.S("buyer"),out var wallet) &&
                wallet.N("last_wage_hours")>0 && wallet.Silver>=o.Values.N("unit_price"))
                .OrderBy(o=>o.Id,StringComparer.Ordinal).FirstOrDefault();
            if(quote!=null)break;
        }
        if(quote==null)
        {
            var current=world.State;
            var facts=current.Batches.Values.Where(b=>b.Month>=8).SelectMany(b=>b.Facts["environment"])
                .Where(f=>f.Topic=="wage_group_food_decision").ToArray();
            Check(facts.Any(f=>f.S("holder")==holder && f.S("action")=="wait"),"The actual wage group did not choose at the World cutoff.");
            Check(world.Conservation().N("silver")==begin.N("silver"),"Wage holder money stopped conserving.");
            Console.WriteLine("M7–M13 no pending quote for a paid and affordable worker group; actual group wait verified");
            return;
        }

        var source=world.Save();
        var normal=Game.Restore(source);
        var cut=Game.Restore(source);
        var group=quote.Recipient;
        string region=quote.Values.S("seller");
        Check(normal.Save()==cut.Save() && normal.View(group).All(o=>o.Id!=quote.Id) &&
            normal.View("region:"+region).All(o=>o.Id!=quote.Id),"Pending direct receipt leaked.");
        cut.WithholdStatistic(quote.Id,"wage-group-test-withhold");
        normal.AdvanceTo(quote.DueMonth*30);
        cut.AdvanceTo(quote.DueMonth*30);
        Check(normal.View(group).Any(o=>o.Id==quote.Id) && cut.View(group).All(o=>o.Id!=quote.Id) &&
            normal.View("region:"+region).All(o=>o.Id!=quote.Id),"Actual group delivery changed scope or timing.");
        Check(normal.Conservation().N("silver")==cut.Conservation().N("silver"),"Delivery created money.");
        int next=quote.DueMonth+1;
        normal.AdvanceTo(next*30);
        cut.AdvanceTo(next*30);
        foreach(var (name,arm) in new[]{("received",normal),("withheld",cut)})
        {
            var month=arm.State.Batches[next];
            var action=month.Facts["environment"].SingleOrDefault(f=>f.Topic=="wage_group_food_decision" && f.Subject==region);
            var actual=month.Facts.TryGetValue("settlement",out var rows)?
                rows.Where(f=>f.Topic=="worker_food_purchased" && f.Subject==region).Sum(f=>f.N("grain")):0;
            var body=month.Facts["environment"].SingleOrDefault(f=>f.Topic=="worker_food_choice" && f.Subject==region);
            Console.WriteLine($"{name} M{next} {group}: choice={action?.S("action")}, actual grain={actual}, quote={quote.Id}; " +
                $"precheck={body?.S("choice")}, present={body?.N("present_paid_workers_lower_bound")}, " +
                $"silver={body?.N("own_opening_silver")}, grain={body?.N("own_opening_grain")}, " +
                $"risk={body?.N("risk_shortfall")}, recognized={body?.N("received_quote")}, " +
                $"price={quote.Values.N("unit_price")}, through={quote.Values.N("valid_until")}");
            if(name=="withheld" && action!=null)
                Check(!action.Refs.Contains(quote.Id),"The next decision used an undelivered court or market observation.");
            if(name=="received")
            {
                var actualArrivals=arm.State.FlowPools.Values.Where(f=>f.Kind=="migration" && f.Status=="settled").ToArray();
                foreach(var f in actualArrivals)
                {
                    var anchor=arm.ReadResidentArrivalOrigin(f.Id);
                    Check(f.People==1 ? anchor!=null && anchor.Subject==f.Destination &&
                        anchor.Refs.Contains(f.Id) && anchor.S("household")=="unknown" : anchor==null,
                        "Whole-cohort or anonymous single-arrival provenance was not kept separate");
                }
                var earliest=actualArrivals.OrderBy(f=>f.SettledMonth).ThenBy(f=>f.Id,StringComparer.Ordinal).FirstOrDefault(f=>f.People==1);
                Console.WriteLine(earliest==null?"No actual single arrival in the ordinary short window":
                    $"ordinary arrival {earliest.Id} ({earliest.People}) M{earliest.SettledMonth}; anonymous source only");
            }
            Check(Game.Restore(arm.Save()).Save()==arm.Save(),"Scoped delivery or result was not replayable.");
        }
    }

    internal static void DailyPayment(string output)
    {
        if(output!=null)Directory.CreateDirectory(output);
        void Archive(string name,string saved)
        {
            if(output!=null)File.WriteAllText(Path.Combine(output,name+".mms"),saved);
        }
        var options=new WorldOptions{StartYear=1644,Seed=0,HistoryEnabled=false};
        options.Parameters[World.DailyPhaseCheckpointOption]=new Record{Numbers={["enabled"]=1}};
        var received=Game.OpenNew(options);
        const string holder="wage:jianghuai:textile_workers";
        const string address="group:"+holder;
        const string topic="wage_group_pay_received";
        received.AdvanceTo(150);
        var funding=received.State.SignalPools.Values.Single(o=>o.Status=="pending" &&
            o.Topic=="fiber_paid" && o.SourceMonth==5 && o.Source=="region:nanjing" &&
            o.Recipient=="region:jianghuai");
        var saleCut=received.Save();
        Archive("funding-pending-D150",saleCut);
        var alternate=Game.Restore(saleCut);
        alternate.WithholdStatistic(funding.Id,"hold-only-the-producers-sale-notice");
        var startSilver=received.Conservation().N("silver");
        foreach(var arm in new[]{received,alternate})arm.AdvanceTo(210);
        var paid=received.State.Batches[7];
        var pay=paid.Facts["settlement"].Single(f=>f.Topic=="private_wage_settled" && f.S("recipient")==holder);
        var mail=received.State.SignalPools.Values.Single(o=>o.Topic==topic && o.Recipient==address &&
            o.Values.Refs.Contains(pay.Basis));
        int deliveryDay=checked((int)mail.Values.N("due_day"));
        long silver=received.State.Accounts[holder].Silver;
        Check(silver>0 && pay.N("paid_silver")==1 && pay.N("worked_hours")==1 &&
            mail.BatchId==paid.Id && mail.Status=="pending" && mail.Values.N("sent_day")==paid.CutoffExclusive &&
            deliveryDay==paid.CutoffExclusive+1 && received.View(address).All(o=>o.Id!=mail.Id),
            "An actual monthly wage must exist before its own daily receipt can be known.");

        var reserved=paid.Facts["settlement"].Single(f=>f.Topic=="private_wage_reserved" && f.Basis==pay.Basis);
        var released=paid.Facts["settlement"].Single(f=>f.Topic=="private_wage_released" && f.Basis==pay.Basis);
        var work=paid.Facts["environment"].Single(f=>f.Topic=="private_wage_labor_available" && f.Subject==pay.Subject);
        var industrial=paid.Facts["environment"].Single(f=>f.Topic=="industrial_labor" && f.Subject==pay.Subject);
        var count=pay.N("cohort_workers");
        Check(reserved.N("cloth_unmet")>0 && reserved.N("yarn_needed")>=2 &&
            reserved.N("available_fiber")>=count && reserved.N("usable_frames")>=count &&
            reserved.N("funding/"+funding.Id)==2 && reserved.N("reserved_silver")==2 &&
            released.N("released_silver")==1 && pay.N("funding/"+funding.Id)==count &&
            paid.OpeningBalances[holder].Silver+count==silver && paid.OpeningBalances[holder].People==0 &&
            paid.Industry[pay.Subject].YarnProduced>=count && paid.Industry[pay.Subject].WorkersUsed>=count,
            "Real demand, reserved funding, production, release and wallet do not reconcile.");
        Check(industrial.N("workers")==6 && work.N("nonfarm_workers")==industrial.N("workers") &&
            work.N("trial_workers")==1 && work.N("workers")==1 && pay.S("labor_basis")==work.Basis &&
            pay.S("work_cohort").Length>0 && pay.S("qualification")=="qualification_unknown" &&
            count==1 && pay.N("trial_min")==count && pay.N("trial_max")==count && pay.N("renewal_max")==0,
            "Paid workers must be exactly the willing subset of the original industrial allocation.");
        var cutState=alternate.State;
        if(output!=null)Archive("alternative-D210",alternate.Save());
        var otherPay=cutState.Batches[7].Facts.Values.SelectMany(f=>f)
            .SingleOrDefault(f=>f.Subject==pay.Subject && f.Topic==pay.Topic);
        var substitute=cutState.SignalPools.Values.Single(o=>o.Topic=="fiber_paid" && o.SourceMonth==5 &&
            o.ReceivedMonth==6 && o.Source=="region:songjiang" && o.Recipient=="region:jianghuai");
        long alternative=otherPay?.N("paid_silver")??0;
        var fundingParts=otherPay?.Numbers.Where(kv=>kv.Key.StartsWith("funding/",StringComparison.Ordinal)).ToArray()
            ?? Array.Empty<KeyValuePair<string,long>>();
        Console.WriteLine($"D210 cut funding={cutState.SignalPools[funding.Id].Status}, alternative={alternative}, " +
            $"sources={string.Join(",",fundingParts.Select(x=>x.Key))}, total silver={startSilver}/" +
            $"{received.Conservation().N("silver")}/{alternate.Conservation().N("silver")}");
        Check(cutState.SignalPools[funding.Id].Status=="withheld" && cutState.Accounts[holder].Silver==alternative &&
            alternative==1 && otherPay.N("funding/"+substitute.Id)==alternative &&
            otherPay.S("labor_basis")==work.Basis && otherPay.N("cohort_workers")==count &&
            otherPay.N("fiber_used")==count && otherPay.N("output_units")==count &&
            cutState.Batches[7].Facts["environment"].Single(f=>f.Topic==work.Topic && f.Subject==pay.Subject).N("workers")==1 &&
            !cutState.Batches[7].Facts.Values.SelectMany(f=>f).Any(f=>f.Subject==pay.Subject &&
                (f.Topic==reserved.Topic || f.Topic==pay.Topic) && f.Refs.Contains(funding.Id)) &&
            fundingParts.Sum(kv=>kv.Value)==alternative &&
            fundingParts.All(kv=>cutState.SignalPools[kv.Key.Substring(8)].Status=="received" &&
                cutState.SignalPools[kv.Key.Substring(8)].ReceivedMonth<7 && kv.Value>0) &&
            startSilver==received.Conservation().N("silver") && startSilver==alternate.Conservation().N("silver"),
            "An unacknowledged sale supported work, or alternate wages lacked received proceeds.");
        Console.WriteLine($"D150: omit only {funding.Id}. D210 pool {industrial.N("workers")}, willing {work.N("workers")}, " +
            $"reserved {reserved.N("reserved_silver")}, paid {count}, returned {released.N("released_silver")}; " +
            $"without Nanjing notice pay {cutState.Accounts[holder].Silver}. Cohort {pay.S("work_cohort")}");
        string common=received.Save();
        Archive("common-D"+paid.CutoffExclusive,common);
        var withheld=Game.Restore(common);
        withheld.WithholdStatistic(mail.Id,"hold-only-the-jianghuai-wage-receipt");
        var p1=received.CommitDayPhase(deliveryDay,"P1",received.DayPhaseToken());
        Check(received.View(address).All(o=>o.Id!=mail.Id) && received.State.Accounts[holder].Silver==silver,
            "An open P1 must not deliver pay mail or repeat its credit.");
        var open=received.Save();
        Archive("P1-D"+deliveryDay,open);
        received=Game.Restore(open);
        Check(received.Save()==open,"The native first phase did not restore exactly.");
        var p2=received.CommitDayPhase(deliveryDay,"P2",p1.ResultToken);
        withheld.AdvanceTo(deliveryDay);
        var arrived=received.View(address).Single(o=>o.Id==mail.Id);
        Check(arrived.Values.N("received_day")==deliveryDay && arrived.Values.S("received_commit").Length>0 &&
            arrived.Values.Refs.SequenceEqual(new[]{pay.Basis}) &&
            arrived.Values.S("work_cohort")==pay.S("work_cohort") && arrived.Values.S("labor_basis")==work.Basis &&
            arrived.Values.N("cohort_workers")==count &&
            received.View("region:jianghuai").All(o=>o.Id!=mail.Id) &&
            received.View("group:wage:southeast:textile_workers").All(o=>o.Id!=mail.Id) &&
            withheld.View(address).All(o=>o.Id!=mail.Id) && withheld.State.SignalPools[mail.Id].Status=="withheld",
            "Only the intended wage holder should receive the exact due-day letter.");
        Check(received.State.Accounts[holder].Silver==silver && withheld.State.Accounts[holder].Silver==silver &&
            received.Conservation().N("silver")==withheld.Conservation().N("silver"),
            "Withholding the receipt changed actual ownership or deposited payroll twice.");
        var closed=received.Save();
        Archive("received-P2-D"+deliveryDay,closed);
        if(output!=null)Archive("withheld-P2-D"+deliveryDay,withheld.Save());
        received=Game.Restore(closed);
        var retry=received.CommitDayPhase(deliveryDay,"P2",p1.ResultToken);
        Check(received.Save()==closed && retry.ResultToken==p2.ResultToken &&
            received.View(address).Count(o=>o.Id==mail.Id)==1,"P2 replay duplicated or changed the received wage mail.");
        received.AdvanceTo(deliveryDay+1);
        withheld.AdvanceTo(deliveryDay+1);
        Check(received.View(address).Count(o=>o.Id==mail.Id)==1 && withheld.View(address).All(o=>o.Id!=mail.Id) &&
            received.State.Accounts[holder].Silver==withheld.State.Accounts[holder].Silver,
            "The local next-day handover repeated delivery or revived the withheld notice.");
        var knownQuotes=received.View(address).Where(o=>o.Topic=="worker_food_offer").ToArray();
        Console.WriteLine($"Ordinary {holder}: actual pay {pay.N("paid_silver")} silver at D{paid.CutoffExclusive}, " +
            $"direct receipt at D{deliveryDay}; one withheld receipt, same silver, P1/P2 restore and retry passed. " +
            $"At D{received.Day} received food quotes: {knownQuotes.Length}.");
        foreach(var quote in knownQuotes)
            Console.WriteLine($"Ordinary quote {quote.Id}: issued M{quote.SourceMonth}, received M{quote.ReceivedMonth}, " +
                $"expires M{quote.Values.N("valid_until")}, unit price {quote.Values.N("unit_price")}.");
        foreach(var (arm,world) in new[]{("received",received),("withheld",withheld)})
        {
            world.AdvanceTo(checked((paid.Month+1)*30));
            var next=world.State.Batches[paid.Month+1];
            if(output!=null)Archive(arm+"-D"+next.CutoffExclusive,world.Save());
            var response=next.Facts["environment"].Single(f=>f.Topic==work.Topic && f.Subject==pay.Subject);
            bool acknowledged=arm=="received";
            Check(response.N("read_day")==next.CutoffExclusive-1 && response.S("prior_shift")==work.Basis &&
                response.N("prior_shift_workers")==count && response.N("workers")==1 &&
                response.N("renewal_willing_lower_bound")== (acknowledged?1:0) &&
                response.N("trial_workers")== (acknowledged?0:1) &&
                response.S("choice")== (acknowledged?"renew_paid_work":"limited_trial") &&
                response.S("prior_work_cohort")== (acknowledged?pay.S("work_cohort"):"") &&
                response.S("payment_receipt")== (acknowledged?mail.Id:"") &&
                response.Refs.Contains(pay.Basis)==acknowledged,
                "Only acknowledged pay permits renewal. Both arms still know the actual completed shift.");
            var nextPay=next.Facts.Values.SelectMany(f=>f).Where(f=>f.Topic==pay.Topic && f.Subject==pay.Subject)
                .Sum(f=>f.N("paid_silver"));
            var employer=next.OpeningBalances[pay.Subject];
            Check(employer.Fiber==0 && nextPay==0 && world.State.Accounts[holder].Silver==silver,
                "A new willingness is not a second paid shift with no opening cotton.");
            Console.WriteLine($"D{next.CutoffExclusive} {arm} {response.S("choice")} renewal={response.N("renewal_willing_lower_bound")} " +
                $"trial={response.N("trial_workers")}, cotton={employer.Fiber}, yarn={employer.Yarn}, cloth={employer.Cloth}, " +
                $"actual pay={nextPay}, own wallet={world.State.Accounts[holder].Silver}.");
            var food=next.Facts["environment"].Single(f=>f.Topic=="worker_food_choice" && f.Subject=="jianghuai");
            var nextChoice=next.Facts["environment"].Single(f=>f.Topic=="wage_group_food_decision" && f.Subject=="jianghuai");
            long grain=next.Facts.TryGetValue("settlement",out var rows)?
                rows.Where(f=>f.Topic=="worker_food_purchased" && f.S("buyer")==holder).Sum(f=>f.N("grain")):0;
            Console.WriteLine($"Ordinary {arm} M{next.Month}: {nextChoice.S("action")}, old rules {food.S("choice")}, " +
                $"usable quote {food.N("received_quote")}, risk {food.N("risk_shortfall")}, " +
                $"original need {food.N("original_resident_need")}, present lower {food.N("present_paid_workers_lower_bound")}, " +
                $"actual purchased grain {grain}, own silver {world.State.Accounts[holder].Silver}.");
        }
        Check(received.Conservation().N("silver")==withheld.Conservation().N("silver"),
            "The ordinary follow-up changed total actual silver.");
    }

    internal static void ArrivalOrigin()
    {
        var world=Game.Open(new WorldOptions { StartYear=1644, Seed=0, HistoryEnabled=false });
        world.AdvanceTo(240);
        var routes=world.State.FlowPools.Values.Where(f=>f.Kind=="migration" &&
            f.Origin=="southwest" && f.Destination=="sichuan").ToArray();
        var earlier=routes.Single(f=>f.StartMonth==7);
        var single=routes.Single(f=>f.StartMonth==8);
        Check(earlier.People==7 && earlier.Status=="settled" && world.ReadResidentArrivalOrigin(earlier.Id)==null,
            "A seven-person aggregate was treated as an individual source.");
        Check(single.People==1 && single.Status=="in_transit" && world.ReadResidentArrivalOrigin(single.Id)==null,
            "Dispatch was treated as actual arrival.");
        var resumed=Game.Restore(world.Save());
        world.AdvanceTo(270);
        resumed.AdvanceTo(271);
        var origin=world.ReadResidentArrivalOrigin(single.Id);
        var recovered=resumed.ReadResidentArrivalOrigin(single.Id);
        Check(origin!=null && origin.Refs.SequenceEqual(new[]{single.Id}) && origin.N("day")==270 &&
              origin.S("holder")=="resident_group" && origin.S("name")=="unknown" &&
              origin.S("household")=="unknown" && recovered?.Basis==origin.Basis,
            "Actual anonymous source did not survive recovery without personal claims.");
        Check(world.State.SignalPools.Values.All(o=>o.Topic!=origin.Topic) &&
              world.State.FlowPools[single.Id].SettledMonth==9,
            "Internal developer evidence was disclosed or took effect before arrival.");
        Console.WriteLine($"M7 seven-person reject; M8 one-person dispatch -> D270 actual arrival {single.Id}; anonymous trace preserved");
    }

    private static void Check(bool ok,string text)
    {
        if(!ok)throw new InvalidOperationException(text);
    }
}
