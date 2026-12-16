using System.Collections;
using System.Reflection;
using MingMo.Core;

internal static class ArrivalOfficeBookingWorldChecks
{
    private const string Host="middle_yangtze";
    private const string Booking="arrival_status_review_booked";
    private const string Performed="arrival_status_review_performed";
    private const string Disposition="arrival_status_review_booking_disposition";
    private const BindingFlags Methods=BindingFlags.Static|BindingFlags.Instance|BindingFlags.NonPublic;
    private const BindingFlags Fields=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;

    internal static void Run(string output)
    {
        var options=Game.PrepareNewOptions(new WorldOptions{StartYear=1640,Seed=0},Game.LegacyBaseline);
        options.Parameters[World.DailyHouseholdFoodOption]=new Record {Numbers={["enabled"]=1}};
        options.Parameters["private_employment"]=new Record {Numbers={["enabled"]=1}};
        options.Parameters["earned_livelihood"]=new Record {Numbers={["enabled"]=1,["worker_group_delivery_enabled"]=1}};
        options.Parameters[World.DailyPhaseCheckpointOption]=new Record {Numbers={["enabled"]=1}};
        var opening=Geography.Create(options);
        var rules=OfficeRules(2);
        var world=new World(opening,options,rules);
        world.AdvanceTo(360);
        string common=world.Save();
        var earlyOffer=world.State.SignalPools.Values.Where(n=>n.Topic=="arrival_status_review_offer" &&
            n.Status=="pending" && n.Values.S("region")==Host)
            .OrderBy(n=>Uri.EscapeDataString(n.Recipient),StringComparer.Ordinal).First();
        var noEarlyRequest=World.Load(common,opening,options,rules);
        Check(noEarlyRequest.Save()==common,"The controlled common D360 must be the same native state.");
        noEarlyRequest.WithholdStatistic(earlyOffer.Id,"p10-one-original-invitation");
        world.AdvanceTo(390);
        const string request="arrival_status_review_request";
        Check(!world.State.SignalPools.Values.Any(n=>n.Topic==request && n.Values.S("region")==Host),
            "Receiving the status invitation cannot immediately send a request.");
        var p1=world.CommitDayPhase(391,"P1",world.DayPhaseToken());
        string open=world.Save();
        world=World.Load(open,opening,options,rules);
        Check(world.Save()==open && world.Day==390 && world.OpenDayPhase==391,
            "Restoring P1 must preserve the closed read cut and withhold the uncommitted decision.");
        var p2=world.CommitDayPhase(391,"P2",p1.ResultToken);
        string after=world.Save();
        world=World.Load(after,opening,options,rules);
        Check(world.Save()==after && world.Day==391 && world.OpenDayPhase==0 &&
            world.CommitDayPhase(391,"P2",p1.ResultToken).ResultToken==p2.ResultToken &&
            !world.State.SignalPools.Values.Any(n=>n.Topic==request && n.Values.S("region")==Host),
            "The explicit legacy monthly correspondence must not publish at its P2 boundary.");
        world.AdvanceTo(450);
        var native=world.Save();
        var loaded=World.Load(native,opening,options,rules);
        var oneHourDue=World.Load(native,opening,options,OfficeRules(1));
        var restoredCapacity=World.Load(native,opening,options,OfficeRules(null));
        Check(loaded.Save()==native && oneHourDue.Save()==native && restoredCapacity.Save()==native,
            "Loading the same materialized restricted office lost a reservation.");
        var closed=loaded.State;
        var held=closed.Batches[15].Facts[Booking].Where(f=>f.Subject==Host).ToArray();
        Check(held.All(f=>closed.SignalPools[f.S("request")].SourceMonth==14 &&
            closed.SignalPools[f.S("request")].ReceivedMonth==15),
            "The explicit legacy branch must continue to use its original monthly dispatch and receipt.");
        Check(held.Length==2 && held.All(f=>f.N("held_hours")==1 && f.N("due_month")==16),
            "Exactly two actual reservations must exist before comparing the same due resource.");

        loaded.AdvanceTo(480);
        var actual=loaded.State;
        var finish=actual.Batches[16];
        oneHourDue.AdvanceTo(480);
        var narrow=oneHourDue.State.Batches[16];
        var narrowResult=narrow.Facts[Disposition].Where(f=>f.Subject==Host).ToArray();
        Check(narrow.Regions[Host].QualifiedServiceWorkers==1 && narrowResult.Length==2 &&
            narrowResult.Count(f=>f.S("status")=="performed" && f.N("office_hours")==1)==1 &&
            narrowResult.Count(f=>f.S("status")=="released" && f.N("office_hours")==0 &&
                f.S("reason")=="insufficient_actual_hours")==1 &&
            narrow.OfficeHoursUsed[Host]==1 && narrow.EconomyOfficeHoursUsed.GetValueOrDefault(Host)==0 &&
            narrow.Facts[Performed].Count(f=>f.Subject==Host)==1 &&
            narrowResult.All(f=>held.Any(b=>f.Refs.Contains(b.Basis))),
            "The full World did not release one actual held hour when the same due office lost a staff hour.");
        string narrowerSave=oneHourDue.Save();
        oneHourDue.AdvanceTo(480);
        Check(oneHourDue.Save()==narrowerSave,"Repeating the due cutoff consumed or released a second time.");
        var performed=finish.Facts[Performed].Where(f=>f.Subject==Host).ToArray();
        Check(performed.Length==2 && finish.OfficeHoursUsed[Host]==2 &&
            finish.Regions[Host].QualifiedServiceWorkers==2,
            "The real controlled World must use the same two ordinary holds.");
        noEarlyRequest.AdvanceTo(480);
        var changed=noEarlyRequest.State;
        var changedM16=changed.Batches[16];
        var reallocated=changedM16.Facts[Performed].Where(f=>f.Subject==Host).ToArray();
        string omitted=earlyOffer.Values.S("ticket");
        var baselineTickets=performed.Select(f=>f.S("ticket")).ToHashSet(StringComparer.Ordinal);
        var otherApplicant=closed.SignalPools.Values.Single(n=>n.Topic==request && n.Values.S("region")==Host &&
            !baselineTickets.Contains(n.Values.S("ticket")));
        restoredCapacity.AdvanceTo(480);
        var expanded=restoredCapacity.State.Batches[16];
        var expandedWork=expanded.Facts[Performed].Where(f=>f.Subject==Host).ToArray();
        Check(expanded.Regions[Host].QualifiedServiceWorkers>=3 &&
            expanded.OfficeHoursUsed[Host]==3 && expandedWork.Length==3 &&
            expandedWork.Any(f=>f.S("ticket")==otherApplicant.Values.S("ticket")) &&
            expanded.Facts[Disposition].Where(f=>f.Subject==Host).Count()==2 &&
            expanded.Facts[Disposition].Where(f=>f.Subject==Host).All(f=>f.S("status")=="performed") &&
            restoredCapacity.Conservation().Numbers.SequenceEqual(loaded.Conservation().Numbers),
            "With the test cap removed at the due cutoff, the actual third applicant must use genuine existing free staff.");
        string expandedSave=restoredCapacity.Save();
        Check(World.Load(expandedSave,opening,options,OfficeRules(null)).Save()==expandedSave,
            "Restored capacity and the actual three completed cases must survive a native reload.");

        Check(baselineTickets.Contains(omitted) && reallocated.Length==2 &&
            reallocated.All(f=>f.S("ticket")!=omitted) &&
            reallocated.Any(f=>f.S("ticket")==otherApplicant.Values.S("ticket")) &&
            changedM16.OfficeHoursUsed[Host]==2 && finish.EconomyOfficeHoursUsed.SequenceEqual(changedM16.EconomyOfficeHoursUsed) &&
            changed.Batches[15].Facts[Booking].Where(f=>f.Subject==Host).Count()==2 &&
            changedM16.Facts[Disposition].Where(f=>f.Subject==Host).All(f=>f.S("status")=="performed") &&
            changed.SignalPools[earlyOffer.Id].Status=="withheld" &&
            loaded.Conservation().Numbers.SequenceEqual(noEarlyRequest.Conservation().Numbers),
            "Withholding one early notice must admit the original third applicant into the real two-hour office, without creating a release.");
        string reallocatedSave=noEarlyRequest.Save();
        Check(World.Load(reallocatedSave,opening,options,rules).Save()==reallocatedSave,
            "Replaying the closed office cannot book or consume its two hours again.");
        long oldPublic=finish.OfficeHoursUsed[Host]-performed.Sum(f=>f.N("office_hours"));
        long oldMarket=finish.EconomyOfficeHoursUsed.GetValueOrDefault(Host);
        string before=loaded.Save();
        var direct=Allocate(loaded,closed,oldPublic,oldMarket,null);
        string vetoed=held.First().S("request");
        var refused=Allocate(loaded,closed,oldPublic,oldMarket,vetoed);
        var original=performed.Select(f=>f.S("ticket")).OrderBy(s=>s,StringComparer.Ordinal).ToArray();
        Check(direct.Tickets.SequenceEqual(original) && direct.Used==finish.OfficeHoursUsed[Host] &&
            refused.Tickets.Length==2 && refused.Used==2 && refused.Released==1 &&
            !refused.Tickets.Contains(held.First().S("ticket")) && refused.Tickets.Except(original).Count()==1,
            "One excluded case did not release to the other genuine request on the same two-hour ledger.");
        Check(loaded.Save()==before,
            "Draft-only execution unexpectedly changed the persisted controlled World.");
        if(output!=null)
        {
            File.WriteAllText(Path.Combine(output,"controlled-common-D360.mms"),common);
            File.WriteAllText(Path.Combine(output,"controlled-no-early-invitation-D480.mms"),reallocatedSave);
            File.WriteAllText(Path.Combine(output,"controlled-open-D391-P1.mms"),open);
            File.WriteAllText(Path.Combine(output,"controlled-closed-D391-P2.mms"),after);
            File.WriteAllText(Path.Combine(output,"controlled-booked-D450.mms"),native);
            File.WriteAllText(Path.Combine(output,"controlled-two-D480.mms"),before);
            File.WriteAllText(Path.Combine(output,"controlled-recovered-office-D480.mms"),expandedSave);
            File.WriteAllText(Path.Combine(output,"controlled-one-D480.mms"),narrowerSave);
        }
        Console.WriteLine("Controlled World, same materialized D450: two held; M16 staff two -> two performed, staff one -> one performed and one released. No extra receipt or hour.");
        Console.WriteLine("Controlled World, same materialized D360 with two staff: withholding one original invitation before booking admitted the original third applicant. Two real hours per arm and no release.");
        Console.WriteLine("Controlled World, same materialized D450: removing only the due-period staff cap let the original third waiting case use one actual spare hour. No release in this arm.");
        Console.WriteLine("Controlled drafts of the real two-hour P09 docket: one already-held case excluded, its original waiting applicant used the freed hour; 2 real-ledger hours in both allocations. No forged mail or production control switch.");
    }

    private const string OfficeQueuePrefix="arrival-office-day-queue/";

    private static KeyValuePair<string,Record>[] OfficeQueue(WorldState cut) =>
        cut.Domains["public"].Rows.Where(row=>row.Key.StartsWith(OfficeQueuePrefix,StringComparison.Ordinal)).ToArray();

    private static string OriginalLetter(Observation note) =>
        System.Text.Json.JsonSerializer.Serialize(note,new System.Text.Json.JsonSerializerOptions{IncludeFields=true});

    internal static void RunDailyDocket(string output)
    {
        const string request="arrival_status_review_request";
        var options=Game.PrepareNewOptions(new WorldOptions{StartYear=1640,Seed=0});
        options.Parameters[World.DailyPhaseCheckpointOption]=new Record{Numbers={["enabled"]=1}};
        var opening=Geography.Create(options);
        var controlledRules=OfficeRules(null,13);
        var world=new World(opening,options,controlledRules);
        world.AdvanceTo(392);
        var arrived=world.State;
        var requests=arrived.SignalPools.Values.Where(n=>n.Topic==request && n.Values.S("region")==Host &&
            n.Values.N("received_day")==392).ToArray();
        Check(requests.Length==3 && OfficeQueue(arrived).Length==0 &&
            arrived.Batches[13].Regions[Host].QualifiedServiceWorkers==2,
            "The three genuine requests must be received before a day queue can use the two original roster places.");

        var prepared=world.CommitDayPhase(393,"P1",world.DayPhaseToken());
        string p1=world.Save();
        world=World.Load(p1,opening,options,controlledRules);
        Check(world.Save()==p1 && world.Day==392 && OfficeQueue(world.State).Length==0,
            "Open P1 or restart must not publish a day queue assignment.");
        var posted=world.CommitDayPhase(393,"P2",prepared.ResultToken);
        string common=world.Save();
        var restored=World.Load(common,opening,options,controlledRules);
        var reduced=World.Load(common,opening,options,OfficeRules(1,13));
        Check(restored.Save()==common && reduced.Save()==common &&
            restored.CommitDayPhase(393,"P2",prepared.ResultToken).ResultToken==posted.ResultToken,
            "The identical P2 retry and reload must preserve the original queue slots.");
        var p2BeforeReload=world.State;
        var p2AfterReload=restored.State;
        var waiting=OfficeQueue(p2AfterReload).Where(pair=>pair.Value.S("region")==Host).ToArray();
        var originalLetters=requests.ToDictionary(n=>n.Id,OriginalLetter,StringComparer.Ordinal);
        var originalKnown=arrived.Known.Where(row=>originalLetters.ContainsKey(row.Value.Id))
            .ToDictionary(row=>row.Key,row=>OriginalLetter(row.Value),StringComparer.Ordinal);
        foreach(var cut in new[]{p2BeforeReload,p2AfterReload,reduced.State})
        {
            Check(originalKnown.Count==3 &&
                originalLetters.All(row=>OriginalLetter(cut.SignalPools[row.Key])==row.Value) &&
                originalKnown.All(row=>OriginalLetter(cut.Known[row.Key])==row.Value),
                "D393 queueing, P2 retry and reopen must preserve every received envelope and its Known copy byte for byte.");
        }
        Check(waiting.Length==2 && waiting.All(pair=>pair.Value.N("day")==393 &&
            pair.Value.N("month")==14 && pair.Value.N("prior_limit")==2 &&
            pair.Value.S("prior_cut")==arrived.Batches[13].Id && originalLetters.ContainsKey(pair.Value.S("request"))) &&
            restored.State.Accounts[Host].JudicialHoursUsed==arrived.Accounts[Host].JudicialHoursUsed &&
            world.Conservation().Numbers.SequenceEqual(restored.Conservation().Numbers),
            "A day queue slot reserves order against the known prior roster, without charging a future work hour.");
        restored.AdvanceTo(419);
        reduced.AdvanceTo(419);
        Check(restored.State.Batches.Count==13 && reduced.State.Batches.Count==13,
            "The next authorized batch cannot perform early.");
        restored.AdvanceTo(420);
        reduced.AdvanceTo(420);
        Batch ordinaryCap=restored.State.Batches[14], shortCap=reduced.State.Batches[14];
        var ordinarySlots=ordinaryCap.Facts[Disposition].Where(f=>f.Subject==Host && f.S("queue_kind")=="day_docket_slot").ToArray();
        var shortSlots=shortCap.Facts[Disposition].Where(f=>f.Subject==Host && f.S("queue_kind")=="day_docket_slot").ToArray();
        Check(ordinarySlots.Length==2 && ordinarySlots.All(f=>f.S("status")=="performed") &&
            ordinaryCap.OfficeHoursUsed[Host]==3 &&
            ordinaryCap.Facts[Performed].Count(f=>f.Subject==Host)==3,
            "Restoring actual office capacity must let both queue slots and the genuine unqueued applicant work.");
        Check(shortSlots.Length==2 && shortSlots.Count(f=>f.S("status")=="performed" && f.N("office_hours")==1)==1 &&
            shortSlots.Count(f=>f.S("status")=="released" && f.N("office_hours")==0)==1 &&
            shortCap.OfficeHoursUsed[Host]==1 && shortCap.Facts[Performed].Count(f=>f.Subject==Host)==1 &&
            reduced.Conservation().Numbers.SequenceEqual(restored.Conservation().Numbers),
            "At the actual cutoff one paid work hour and one real queue release must replace two provisional slots.");
        string after=restored.Save(), limited=reduced.Save();
        restored.AdvanceTo(420);
        reduced.AdvanceTo(420);
        Check(restored.Save()==after && reduced.Save()==limited &&
            OfficeQueue(restored.State).Length==0 && OfficeQueue(reduced.State).Length==0,
            "The same cutoff retires each office entry and may neither consume nor release another slot.");
        var released=shortSlots.Single(f=>f.S("status")=="released");
        string originallyWaiting=requests.Single(n=>waiting.All(old=>old.Value.S("request")!=n.Id)).Values.S("ticket");
        reduced.AdvanceTo(450);
        var next=reduced.State;
        Check(next.Batches[15].Facts[Performed].Any(f=>f.S("ticket")==originallyWaiting) &&
            next.Batches.Values.SelectMany(batch=>batch.Facts.GetValueOrDefault(Performed) ?? new List<Fact>())
                .All(f=>f.S("ticket")!=released.S("ticket")) &&
            next.Batches.Values.SelectMany(batch=>batch.Facts.GetValueOrDefault(Disposition) ?? new List<Fact>())
                .Count(f=>f.Basis==released.Basis)==1,
            "A released position cannot consume new work or block another still-valid original application.");
        if(output!=null)
        {
            Directory.CreateDirectory(output);
            File.WriteAllText(Path.Combine(output,"released-next-D450.mms"),reduced.Save());
            File.WriteAllText(Path.Combine(output,"queue-P1-D393.mms"),p1);
            File.WriteAllText(Path.Combine(output,"queue-P2-D393.mms"),common);
            File.WriteAllText(Path.Combine(output,"due-restored-D420.mms"),after);
            File.WriteAllText(Path.Combine(output,"due-reduced-D420.mms"),limited);
        }
        Console.WriteLine("Controlled World: D392 three genuine files arrive, D393 books two positions from the M13 committed roster without charging. D420 real staff: restored three acts; reduced one acts, one position releases. Other legitimate work proceeds at the next funded cutoff and the retired case cannot debit it. Received mail unchanged byte for byte; P1/P2 reload and cutoff retry passed.");
    }

    private static DomainRule[] OfficeRules(long? dueCeiling,int priorMonth=15)
    {
        var rules=((IEnumerable<DomainRule>)typeof(Game).GetMethod("Rules",Methods)!.Invoke(null,null)!).ToArray();
        var index=Array.FindIndex(rules,r=>r.Id=="environment");
        var environment=rules[index];
        // A controlled resource ceiling through the existing test-host domain
        // entry. It changes only future staff availability after the saved hold.
        rules[index]=new DomainRule(environment.Id,environment.Version,environment.Initial,input=>
        {
            var plan=environment.Plan(input);
            if(input.Month==priorMonth || input.Month==priorMonth+1 && dueCeiling.HasValue)
            {
                var region=plan.Regions[Host];
                region.QualifiedServiceWorkers=Math.Min(input.Month==priorMonth?2:dueCeiling.Value,region.QualifiedServiceWorkers);
            }
            return plan;
        }){ImplementationId="existing-office-hours-ceiling-"+priorMonth,PublishesPopulationReceipts=true};
        return rules;
    }

    private static (string[] Tickets,long Used,int Released) Allocate(World world,WorldState closed,
        long oldPublic,long oldMarket,string vetoed)
    {
        var draft=world.State;
        var queue=(IList)typeof(World).GetMethod("ReadArrivalStatusQueue",Methods)!
            .Invoke(world,new object[]{closed,draft,16})!;
        for(int n=queue.Count-1;n>=0;n--)
        {
            var entry=queue[n];
            var ticket=(FlowPool)entry.GetType().GetField("Ticket",Fields)!.GetValue(entry)!;
            var request=(Observation)entry.GetType().GetField("Request",Fields)!.GetValue(entry)!;
            // Model one legitimate case losing execution eligibility after
            // booking. No committed mail or original hold is changed.
            if(ticket.Destination!=Host || request.Id==vetoed)queue.RemoveAt(n);
        }
        Check(queue.Count==(vetoed==null?3:2),"The copied queue did not retain the genuine waiting third request.");
        var office=new DomainPlan();office.OfficeHoursUsed[Host]=oldPublic;
        var market=new DomainPlan();market.OfficeHoursUsed[Host]=oldMarket;
        object[] args={closed,draft,16,office,market,queue,null};
        var work=(IEnumerable)typeof(World).GetMethod("AllocateArrivalStatusWork",Methods)!.Invoke(null,args)!;
        var tickets=work.Cast<object>().Select(w=>((Fact)w.GetType().GetField("Receipt",Fields)!.GetValue(w)!).S("ticket"))
            .OrderBy(t=>t,StringComparer.Ordinal).ToArray();
        var outcomes=(List<Fact>)args[6];
        return (tickets,office.OfficeHoursUsed[Host],outcomes.Count(f=>f.Subject==Host && f.S("status")=="released" &&
            f.N("office_hours")==0));
    }

    private static void Check(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException(message);
    }
}
