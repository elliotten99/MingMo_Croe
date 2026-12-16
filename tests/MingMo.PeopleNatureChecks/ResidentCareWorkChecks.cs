using MingMo.Core;
using MingMo.Core.People.Decisions;
using MingMo.Core.People.Nature;

internal static class ResidentCareWorkChecks
{
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    internal static void CheckOrdinaryMissingAuthority()
    {
        const string region = "liaodong";
        const int day = 31;
        var world = Game.OpenNew(new WorldOptions { StartYear = 1640, Seed = 0, HistoryEnabled = true });
        world.AdvanceTo(day);
        var state = world.State;
        var batch = state.Batches[1];
        var monthly = batch.Facts["environment"].Single(f => f.Topic == "region_social_settled" && f.Subject == region);
        var daily = world.ReadDailyHouseholdRation(region)
            ?? throw new InvalidOperationException("Missing settled daily ration.");
        Require(daily.N("day") == day && daily.N("need") >= daily.N("consumed"),
            "The ordinary case must contain a genuinely settled daily ration.");
        var social = CommittedSociety.Read(batch.Id, monthly);
        Require(social.OrdinaryCareWorkerMonths == 1 &&
            monthly.S("household") == "" && monthly.S("work_basis") == "" &&
            daily.S("household") == "" && daily.S("work_basis") == "" &&
            !ResidentCareWork.HasHourlyCareSource(monthly) && !ResidentCareWork.HasHourlyCareSource(daily),
            "The ordinary region's settled social care or ration improperly created a household or granted daily hours.");
        Console.WriteLine($"Ordinary 1640/seed0 Liaodong D31: ration {daily.N("consumed")}/{daily.N("need")}, " +
            $"M1 ordinary care {social.OrdinaryCareWorkerMonths} worker-month. Neither receipt grants a household or work-hour window.");
    }

    internal static void Run()
    {
        const string region = "middle_yangtze", custody = "controlled/coverage", shift = "controlled/work/241";
        const int day = 241;
        var state = ArrivalJointPresenceChecks.Case(thirdCanBeAffected: false);
        var cutoff = state.Batches[8];
        cutoff.Regions[region].Births = 1;
        cutoff.Facts["environment"].Single().Numbers["births"] = 1;
        var birth = CommittedGroupLife.Read(cutoff, region, state.FlowPools).Single(f => f.Kind == GroupLifeKind.Birth);
        var resident = new ResidentPlacement("controlled/adult", "controlled/household", region, "", true, 239);
        var assignment = new Fact { Topic = "resident_birth_care_committed", Subject = "controlled/child",
            Basis = "controlled/accepted-duty" };
        assignment.Numbers["day"] = 240;
        assignment.Numbers["people"] = 1;
        assignment.Text["region"] = region;
        assignment.Text["household"] = resident.Household;
        assignment.Text["caregiver"] = resident.Person;
        assignment.Text["birth"] = birth.Id;
        assignment.Refs.AddRange(new[] { birth.Id, custody });
        var fulfilled = new Fact { Topic = ResidentCareWork.PerformedTopic, Subject = resident.Person,
            Basis = "controlled/care-performed" };
        fulfilled.Numbers["day"] = day;
        fulfilled.Numbers["work_hours"] = 2;
        fulfilled.Text["household"] = resident.Household;
        fulfilled.Text["region"] = region;
        fulfilled.Text["dependent"] = assignment.Subject;
        fulfilled.Text["assignment"] = assignment.Basis;
        fulfilled.Text["work_basis"] = shift;
        fulfilled.Refs.AddRange(new[] { assignment.Basis, shift, custody });

        ResidentWorkAvailability? Read(ResidentPlacement current, IReadOnlyList<Fact>? wholeShift,
            Fact? duty, string ledger = shift, long occupied = 1) =>
            ResidentCareWork.Read(current, custody, region, day, ledger, 5, occupied, birth, duty, wholeShift);
        var empty = Array.Empty<Fact>();
        var complete = new[] { fulfilled };
        Require(ResidentCareWork.HasHourlyCareSource(fulfilled),
            "The real-hour controlled source failed the same source-kind gate used on the ordinary facts.");
        var noDuty = Read(resident, empty, null);
        var result = Read(resident, complete, assignment);
        var replay = Read(resident, complete, assignment);
        Require(noDuty?.AvailableHours == 4 && noDuty.CareHours == 0 && result?.AvailableHours == 2 &&
            result.CareHours == 2 && result.CareReceipt == fulfilled.Basis && replay?.AvailableHours == result.AvailableHours,
            "The proved empty shift, completed care, or replay had inconsistent availability.");
        Require(Read(resident, null, null) == null && Read(resident, empty, assignment) == null,
            "Unknown care evidence or a duty pending verification authorized new work.");
        var another = new Fact { Topic = ResidentCareWork.PerformedTopic, Subject = resident.Person,
            Basis = "controlled/another-receipt" };
        Require(Read(resident, new[] { fulfilled, fulfilled }, assignment) == null &&
            Read(resident, new[] { fulfilled, another }, assignment) == null,
            "Two receipts exposed the same limited work budget to separate reads.");
        Require(Read(resident, complete, assignment, "wrong/shift") == null &&
            Read(resident, complete, assignment, occupied: 4) == null,
            "The same care was taken from another shift or exceeded actual remaining hours.");
        var different = new ResidentPlacement("controlled/other", resident.Household, region, "", true, 239);
        Require(Read(different, complete, assignment) == null, "Shared housing alone conferred the duty on another resident.");
        var areaOutcome = new Fact { Topic = "local_recovery_completed", Subject = region, Basis = "region/outcome" };
        Require(Read(resident, new[] { areaOutcome }, assignment) == null, "Regional service identified a personal caregiver.");

        CheckDecision(resident, day, noDuty!, result!);
        ResidentWorkAvailability? Recheck(int from, int through, int at, IReadOnlyList<Fact>? proof,
            Fact? duty, long occupied = 1) => ResidentCareWork.ReadWindow(resident, custody, region, day + 1,
                at, shift, from, through, 5, occupied, birth, duty, proof);
        var sameWindow = Recheck(day, day + 1, day, complete, assignment);
        Require(sameWindow?.AvailableHours == 2 && sameWindow.CareHours == 2 &&
            Recheck(day, day + 1, day, complete, assignment, occupied: 3)?.AvailableHours == 0 &&
            Recheck(day + 1, day + 1, day, complete, assignment) == null &&
            Recheck(day + 1, day + 1, day, empty, null)?.AvailableHours == 4 &&
            Recheck(day, day + 1, day - 1, complete, assignment) == null,
            "The next day spent the same work twice, borrowed yesterday's care for a new window, or read unclosed work.");
        var nextDayWithoutCare = Recheck(day, day + 1, day, empty, null);
        Require(sameWindow!.WorkBasis == shift && sameWindow.ExecutionDay == day + 1 &&
            sameWindow.LastCommittedDay == day && nextDayWithoutCare?.AvailableHours == 4,
            "The capacity read lost its physical budget ID or the latest committed day.");
        CheckDecision(resident, day + 1, nextDayWithoutCare!, sameWindow);
        fulfilled.Numbers["worker_months"] = 1;
        Require(Recheck(day, day + 1, day, complete, assignment) == null,
            "A receipt carrying worker-month units was admitted into the hour window.");
        fulfilled.Numbers.Remove("worker_months");
        HouseholdCareAttributionChecks.Run();

        var departure = new Fact { Topic = "resident_departure_committed", Subject = resident.Person,
            Basis = "controlled/committed-departure" };
        departure.Numbers["day"] = day;
        departure.Numbers["people"] = 1;
        departure.Text["region"] = region;
        departure.Text["household"] = resident.Household;
        departure.Text["ticket"] = "controlled/actual-travel";
        departure.Text["destination"] = "sichuan";
        departure.Refs.Add(departure.S("ticket"));
        var move = new FlowPool { Id = departure.S("ticket"), Kind = "migration", Origin = region,
            Destination = "sichuan", People = 1, StartMonth = 8, DueMonth = 9, Status = "in_transit" };
        var exited = ResidentLifecycle.ReadOutcome(resident, day, departure, move);
        var after = Read(exited, null, assignment);
        Require(after?.AtWorkSite == false && after.AvailableHours == 0 && assignment.N("day") == 240 &&
            fulfilled.N("work_hours") == 2, "Actual departure did not close local work or edited duty/work history.");
        departure.Topic = "region_environment_settled";
        var anonymous = ResidentLifecycle.ReadOutcome(resident, day, departure, move);
        Require(Read(anonymous, empty, null)?.AvailableHours == 4,
            "A regional or anonymous fact was accepted as proof of the person's departure.");
        Console.WriteLine("Controlled same-holder shift: 5 held minus 1 other job gives 4; completed care uses 2, leaving 2 at both initial and repeated reads.");
        Console.WriteLine("Unknown or pending care and duplicate or multiple receipts cannot make the same shift available again.");
        Console.WriteLine("Committed departure makes local work unavailable. Prior care charges and pending duty remain original; no binding from shared household or regional service.");
    }

    private static void CheckDecision(ResidentPlacement resident, int day,
        ResidentWorkAvailability before, ResidentWorkAvailability after)
    {
        const string employer = "controlled/employer", permissionId = "controlled/work-authority";
        const string offerId = "controlled/addressed-offer", offerTopic = "controlled-work-offer";
        string address = "person:" + resident.Person;
        var prior = new DecisionReadPoint("controlled/care-world", "controlled/notice-cut", 1, day - 1,
            DecisionReadPhase.DayClosed);
        var cut = new DecisionReadPoint(prior.WorldKey, "controlled/choice-cut", 2, day,
            DecisionReadPhase.DayClosed);
        var permission = new DecisionPermission { Id = permissionId, ActorId = resident.Person, Scope = "work",
            TargetId = employer, FromDay = day - 1, ThroughDay = day };
        var invitation = new CommittedDecisionNotice(prior, new DecisionNotice
        {
            Id = offerId, Source = employer, Recipient = address, Topic = offerTopic, SubjectId = "same-offer",
            SentDay = day - 2, ReceivedDay = day - 1, ThroughDay = day, Status = "received"
        });
        DecisionOpportunity Job(string id, int hours, int utility) => new()
        {
            Id = id, Action = "work", TargetId = employer, PlaceId = resident.LastRegion, Approach = "on_site",
            FromDay = day, ThroughDay = day, WorkHours = hours, Utility = utility, PermissionScope = permission.Scope,
            RequiredNoticeId = offerId, NoticeTopic = offerTopic, NoticeSource = employer, NoticeSubjectId = "same-offer"
        };
        var jobs = new[] { Job("full-shift", 4, 10), Job("short-shift", 2, 5) };
        DecisionResult Choose(ResidentWorkAvailability known)
        {
            // These controlled arms supply only what the caregiver has learned
            // about their own shift. An intent is not the executor's ledger.
            var actor = new PersonDecisionContext { ActorId = resident.Person, Address = address,
                ActorKind = DecisionActorKind.Person, Day = day, Resolution = "controlled-resident",
                Health = new HealthDecisionInput { PerceivedWorkHours = checked((int)known.AvailableHours) },
                Permissions = new[] { permission } };
            return DecisionCutoff.Bind(actor, cut, cut, new[] { prior }, new[] { invitation }).Select(cut, jobs);
        }

        var noCare = Choose(before);
        var knownCare = Choose(after);
        Require(noCare.Intent?.OpportunityId == "full-shift" && noCare.Intent.WorkHours == 4 &&
            knownCare.Intent?.OpportunityId == "short-shift" && knownCare.Intent.WorkHours == 2 &&
            knownCare.Evaluations.Single(row => row.OpportunityId == "full-shift").Reason == "perceived_work_limit" &&
            new[] { noCare.Intent, knownCare.Intent }.All(intent => intent.BasisIds.Contains(permissionId) &&
                                                               intent.BasisIds.Contains(offerId)),
            "The real INT choice did not change after reading committed care with the same authority and offer.");
        // An uninformed actor could still produce the old intent. Even then
        // the actual 2-hour remainder cannot fulfill its 4-hour demand.
        var unaware = Choose(before);
        Require(unaware.Intent?.WorkHours == 4 && unaware.Intent.WorkHours > after.AvailableHours &&
            knownCare.Intent!.WorkHours <= after.AvailableHours,
            "An uninformed intent was treated as authority to exceed the actual shift.");
        Console.WriteLine("INT: same person, authority and received offer; known free hours 4 -> 2 switched the intent to 2 hours. Stale knowledge still requests 4, exceeding the actual 2 hours; no work was settled.");
    }

}
