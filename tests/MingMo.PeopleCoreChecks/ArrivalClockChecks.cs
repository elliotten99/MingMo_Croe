using MingMo.Core;
using MingMo.Core.People.Decisions;
using MingMo.Core.People.LocalContact;
using MingMo.Core.People.Nature;

internal static class ArrivalClockChecks
{
    private const string Request = ResidentArrivalReview.RequestTopic;
    private const string Result = ArrivalVerification.ResultTopic;
    private const string Checked = "arrival_verification_performed";
    private const string Supplement = "arrival_qualification_attachment";
    private const string Outcome = "arrival_qualification_result";

    private static void Require(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    internal static void Run()
    {
        var options = new WorldOptions { StartYear = 1640, Seed = 0 };
        options.Parameters[World.DailyPhaseCheckpointOption] = new Record { Numbers = { ["enabled"] = 1 } };
        var world = Game.OpenNew(options, Game.QualificationBaseline);
        world.AdvanceTo(243);
        var retryWorld = Game.Restore(world.Save());
        var early = retryWorld.State;
        var original = early.FlowPools.Values.Single(t => t.Kind == "migration" && t.SettledMonth == 7 &&
            t.Origin == "central_plains" && t.Destination == "middle_yangtze");
        var withheld = early.SignalPools.Values.Single(m => m.Topic == Result && m.Values.S("ticket") == original.Id);
        retryWorld.WithholdStatistic(withheld.Id, "hold-early-result");
        retryWorld.AdvanceTo(331);
        Require(retryWorld.State.SignalPools.Values.Count(m => m.Topic == Request && m.Values.S("ticket") == original.Id) == 1,
            "An early retry escaped the reply window.");
        retryWorld.AdvanceTo(335);
        var retry = retryWorld.State;
        var copy = retryWorld.View(withheld.Recipient).Single(m => m.Topic == Result);
        Require(copy.Values.S("request") != withheld.Values.S("request") &&
            copy.Values.S("original_request") == withheld.Values.S("request") &&
            copy.Values.N("received_day") == 335 && ArrivalVerificationContact.Read(retry, original.Id, copy.Id) != null &&
            retry.Batches.Values.SelectMany(b => b.Facts.GetValueOrDefault(Checked, new List<Fact>()))
                .Count(f => f.S("ticket") == original.Id) == 1 &&
            !retry.Domains["public"].Rows.Any(kv => kv.Key.StartsWith(Checked + "/") && kv.Value.S("ticket") == original.Id),
            "The retry failed to return one original execution.");
        world.AdvanceTo(300);
        var start = world.State;
        var ticket = start.FlowPools.Values.Single(t => t.Kind == "migration" && t.SettledMonth == 9 &&
            t.Origin == "nanjing" && t.Destination == "jianghuai");
        string actor = "group:arrival/" + Uri.EscapeDataString(ticket.Id);
        bool Same(Record r) => r.S("ticket") == ticket.Id;
        Observation Mail(WorldState s, string topic) =>
            s.SignalPools.Values.SingleOrDefault(m => m.Topic == topic && Same(m.Values));
        IEnumerable<Record> Work(WorldState s) => s.Domains["public"].Rows.Where(kv =>
            kv.Key.StartsWith(Checked + "/", StringComparison.Ordinal) && Same(kv.Value)).Select(kv => kv.Value);
        Require(Mail(start, Request) == null && Mail(start, ArrivalVerification.OwnArrivalTopic)?.ReceivedMonth == 10,
            "The encounter and filing shared a cut.");
        for (int day = 301; day <= 311; day++)
        {
            string token = world.DayPhaseToken();
            var first = world.CommitDayPhase(day, "P1", token);
            var pending = world.Save();
            world = Game.Restore(pending);
            Require(world.Day == day - 1 && world.OpenDayPhase == day && pending == world.Save() &&
                world.CommitDayPhase(day, "P1", token).ResultToken == first.ResultToken,
                "A pending daily decision was not stable.");
            var second = world.CommitDayPhase(day, "P2", first.ResultToken);
            var done = world.Save();
            world = Game.Restore(done);
            Require(world.CommitDayPhase(day, "P2", first.ResultToken).ResultToken == second.ResultToken &&
                done == world.Save(), "A repeated close changed the docket.");
            var s = world.State;
            var request = Mail(s, Request);
            var result = Mail(s, Result);
            Require(request?.Values.N("sent_day") == 301 && request.Values.N("due_day") == 302 &&
                request.Values.N("received_day") == (day >= 302 ? 302 : 0) &&
                request.Values.S("qualification_attachment") == "", "The request was delayed or rewritten.");
            Require((day >= 303) == Work(s).Any() && (day >= 303) == (result != null), "Wrong review day.");
            if (result != null)
            {
                var review = Work(s).Single();
                Require(result.Values.S("response") == "verified" && result.Values.N("sent_day") == 303 &&
                    review.N("day") == 303 && review.Refs.Contains(request.Id) &&
                    (day >= 304) == (ArrivalVerificationContact.Read(s, ticket.Id, result.Id) != null),
                    "The reply was early or the current docket could not be read.");
            }
            Require((day >= 308) == (Mail(s, Supplement) != null) &&
                (day >= 310) == (Mail(s, Outcome) != null), "A supplement used an uncommitted receipt.");
            if (day == 304)
            {
                request.Values.Numbers["received_day"] = 301;
                Require(ArrivalVerificationContact.Read(s, ticket.Id, result.Id) == null,
                    "A backdated same-day handover passed as proof.");
                request.Values.Numbers["received_day"] = 302;
                Work(s).Single().Numbers["day"] = 302;
                Require(ArrivalVerificationContact.Read(s, ticket.Id, result.Id) == null,
                    "An execution in the intake cut passed as proof.");
            }
            if (day == 305)
            {
                // Detached copy: one exit before dispatch, then one more after.
                var account = s.Accounts[ticket.Destination];
                var row = Work(s).Single();
                long remaining = result.Values.N("people") - 1;
                var known = s.Known.Values.Single(n => n.Id == result.Id);
                account.Deaths++;
                account.People--;
                row.Numbers["people"] = remaining;
                foreach (var letter in new[] { known, result })
                    letter.Values.Numbers["present_at_send"] = letter.Values.Numbers["people"] = remaining;
                Require(ArrivalVerificationContact.Read(s, ticket.Id, result.Id)?.People == remaining,
                    "An exit already reflected at dispatch was charged again.");
                account.Deaths++;
                account.People--;
                Require(ArrivalVerificationContact.Read(s, ticket.Id, result.Id)?.People == remaining - 1,
                    "A later exit was ignored.");
            }
            if (day == 309)
            {
                var desk = s.Domains["public"].Rows[ticket.Destination];
                string report = Work(s).Single().Refs.Single(id => s.SignalPools[id].Topic == "migration_arrived");
                ArrivalOfficeQualification Read() => ArrivalOfficeQualification.Read(s, ticket.Id, request.Id, report,
                    result.Values.N("people"));
                Console.WriteLine($"D309 backlog={desk.N("backlog")} registrar={desk.N("registrar_backlog")} " +
                    $"slots={desk.N("slots")} decision={Read().Reason}");
                Require(Read().Reason == "no_open_selection_need", "An ordinary worker call created a public vacancy.");
                // A detached read checks the pre-existing selection rule only. No world is edited.
                desk.Numbers["backlog"] = desk.N("registrar_backlog") + 1;
                desk.Numbers["slots"] = 3;
                Require(Read().CanReconcile && Read().ReportedLower == 2, "A valid daily case was not readable.");
                s.Jurisdictions[ticket.Destination].ControllerSince = 10;
                Require(!Read().CanReconcile && ArrivalVerificationContact.Read(s, ticket.Id, result.Id) == null,
                    "A replacement authority inherited the original mandate.");
            }
            if (day == 301 || day == 303 || day == 306 || day == 308)
            {
                var held = Game.Restore(done);
                string topic = day == 301 ? Request : day == 303 ? Result :
                    day == 306 ? "arrival_qualification_disposition" : Supplement;
                held.WithholdStatistic(Mail(s, topic).Id, "withhold-" + topic);
                held.AdvanceTo(311);
                var denied = held.State;
                Require((day != 301) == Work(denied).Any() && Mail(denied, Outcome) == null &&
                    (day >= 306) == held.View(actor).Any(n => n.Topic == Result),
                    "A withheld letter was silently repaired or erased prior work.");
                if (day == 303)
                {
                    held.AdvanceTo(395);
                    var absent = held.State;
                    Require(ResidentArrivalPresence.Read(absent, ticket.Id, absent.Month).Lower == 0 &&
                        Mail(absent, Request).Id == request.Id && !held.View(actor).Any(m => m.Topic == Result) &&
                        Mail(absent, Supplement) == null,
                        "An unproven cohort retried or an expired invitation was revived.");
                }
            }
        }
        var live = world.State;
        var outcome = Mail(live, Outcome);
        Require(outcome.Values.N("received_day") == 311 && outcome.Values.S("response") == "no_open_selection_need" &&
            !outcome.Values.Numbers.ContainsKey("carried_qualified_lower") &&
            !live.Domains["public"].Rows.Any(kv => kv.Key.StartsWith("arrival_qualification_checked/") && Same(kv.Value)) &&
            outcome.Values.Refs.Contains(Mail(live, Supplement).Id), "Missing separate disposition.");
        world.AdvanceTo(360);
        var closed = world.State;
        Require(!Work(closed).Any() && closed.Batches[11].Facts[Checked].Single(Same).N("day") == 303 &&
            !closed.Batches[12].Facts.GetValueOrDefault(Checked, new List<Fact>()).Any(Same) &&
            ArrivalVerificationContact.Read(closed, ticket.Id, Mail(closed, Result).Id) != null,
            "Month close changed the original execution or made it unreadable.");
        Console.WriteLine($"D301 filing, D302 intake, D303 verified, D304 reached, D308 separate filing, " +
            $"D311 {outcome.Values.S("response")}, D360 one execution. P1/P2 retries and withheld links checked.");
    }
}
