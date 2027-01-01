using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class ReviewChecks
{
    const long Day = World.SecondsPerDay;

    // A keeper has accepted losing a chance to shut the gate only if
    // smoke is visible. The message says where to look, not what is there.
    static (World, TownAudit) Alarm(string mode)
    {
        var t = new TownOpening();
        var p = new Background(1, "keeper");
        p.Care("warn");
        p.Care("secure");
        p.Experienced("warn", "rung", 1);
        p.Experienced("secure", "closed", 1);
        p.ExpectTime(0, 10);
        var bell = new Operation(20, "ring", 6).Change(11, "rung", 1);
        var shut = new Operation(21, "shut", 6).Change(12, "closed", 1);
        foreach (var op in new[] { bell, shut }) { p.Learned(op); t.Define(op, 1); }
        p.Reason(new Ground(4, 1, 20, 21, 8, true));
        if (mode != "unknown") p.Language.Recognize("roof", 13);
        t.Put(11, 1, "rung", 0);
        t.Put(12, 1, "closed", 0);
        t.Put(13, 1, "smoke", 0);
        t.Add(p, "keeper", 1);
        t.Look(0, 1, 11);
        t.Look(0, 1, 12);
        if (mode != "clear") t.Change(2, 13, "smoke", 1);
        var agreed = new ChoiceEvidence(8, 1, 20, 21, 0, mode == "late" ? 3 : 10, true)
            .When(13, "smoke", 1);
        if (mode != "absent") t.Deliver(1, 1, agreed);
        if (mode == "replay") t.Deliver(2, 1, agreed);
        if (mode == "retract")
            t.Deliver(2, 1, new ChoiceEvidence(8, 1, 20, 21, 0, 10, true, revoked: true));
        var w = Game.OpenWorld(new WorldOptions());
        return (w, w.OpenTown(t));
    }

    // Two possible repairs use different stock. The neighbour may have
    // first-hand news of only one of them. Nothing is supplied by a reply.
    static (World, TownAudit) Mend(string mode)
    {
        var t = new TownOpening();
        var p = new Background(1, "roofer");
        p.Care("dry");
        p.Experienced("dry", "sealed", 1);
        p.ExpectTime(0, 100);
        p.Remember(12, "tiles", 1);
        p.Remember(13, "straw", 1);
        p.Language.Recognize("shed", 12);
        p.Language.Remember(2, "tiles", true);
        var patch = new Operation(20, "patch", 6).Change(12, "tiles", -1).Change(11, "sealed", 1);
        var cover = new Operation(21, "thatch", 6).Change(13, "straw", -1).Change(11, "sealed", 1);
        foreach (var op in new[] { patch, cover }) { p.Learned(op); t.Define(op, 1); }
        var neighbour = new Background(2, "neighbour");
        neighbour.Language.Recognize("shed", 12);
        neighbour.Language.Learn("tiles", mode != "silent", false, 1);
        t.Put(11, 1, "sealed", 0);
        t.Put(12, 1, "tiles", 0);
        t.Put(13, 1, "straw", 1);
        t.Add(p, "roofer", 1, masked: mode == "miss" ? new[] { 1 } : Array.Empty<int>());
        t.Add(neighbour, "neighbour", 2, player: mode == "player");
        t.Look(0, 1, 11);
        t.Travel(2, 1, 5, 1);
        if (mode != "unseen") t.Look(5, 2, 12);
        if (mode == "changed") t.Change(12, 12, "tiles", 1);
        var w = Game.OpenWorld(new WorldOptions());
        return (w, w.OpenTown(t));
    }

    // Two tasks use the same pot. Checking it must still leave time
    // for both, or responsibility can change only by actual agreement.
    static (World, TownAudit) Kitchen(long amount, bool willing)
    {
        var t = new TownOpening();
        var cook = new Background(1, "cook");
        cook.Care("feed");
        cook.Care("wash");
        cook.Experienced("feed", "fed", 1);
        cook.Experienced("wash", "clean", 1);
        cook.ExpectTime(0, 60);
        cook.ExpectClose(11, "fed", 24);
        cook.ExpectClose(12, "clean", 40);
        cook.Remember(13, "water", 1);
        cook.Language.Recognize("bench", 12);
        cook.Language.Remember(2, "wash", true);
        var feed = new Operation(30, "cook", 5).Change(13, "water", -1).Change(11, "fed", 1);
        var wash = new Operation(31, "wash", 6).Change(13, "water", -1).Change(12, "clean", 1);
        var scrub = new Operation(32, "scrub", 5).Change(14, "ash", -1).Change(12, "clean", 1);
        cook.Learned(feed);
        cook.Learned(wash);
        var other = new Background(2, "visitor");
        other.ExpectTime(0, 60);
        other.Language.Recognize("bench", 12);
        other.Language.Learn("wash", willing, true, 5);
        other.Experienced("wash", "clean", 1);
        other.Learned(scrub);
        foreach (var op in new[] { feed, wash, scrub }) t.Define(op, 1);
        t.Add(cook, "cook", 1);
        t.Add(other, "visitor", 1);
        t.Put(11, 1, "fed", 0);
        t.Put(12, 1, "clean", 0);
        t.Put(13, 1, "water", amount);
        t.Put(14, 1, "ash", 1);
        t.Look(0, 1, 11);
        t.Look(0, 1, 12);
        t.Look(0, 2, 12);
        t.Look(0, 2, 14);
        var w = Game.OpenWorld(new WorldOptions());
        return (w, w.OpenTown(t));
    }

    static void Morning(Action<bool, string> check, bool changed)
    {
        var t = new TownOpening();
        var pilot = new Background(1, "pilot");
        pilot.Care("cross");
        pilot.Experienced("cross", "across", 1);
        pilot.ExpectTime(2, 3 * Day);
        var wade = new Operation(40, "wade", 5).Require(31, "depth", 0, 2).Change(32, "across", 1);
        var row = new Operation(41, "row", 5).Require(33, "oar", 1).Change(32, "across", 1);
        pilot.Learned(wade);
        pilot.Learned(row);
        t.Define(wade, 1);
        t.Define(row, 1);
        t.Add(pilot, "pilot", 1);
        t.Put(31, 1, "depth", 1);
        t.Put(32, 1, "across", 0);
        t.Put(33, 1, "oar", 1);
        foreach (var obj in new[] { 31, 32, 33 }) t.Look(0, 1, obj);
        t.Change(1, 31, "depth", 2);
        t.Look(1, 1, 31);
        if (changed) t.Change(30, 31, "depth", 4);
        var w = Game.OpenWorld(new WorldOptions());
        var a = w.OpenTown(t);
        w.AdvanceToSecond(Day);
        check(a.Receipts.Count == 0 && a.Inspections.Count == 0 &&
            a.Proposals.Last().Intent.ReconsiderAt == Day, "a hidden rise cannot wake the pilot");
        w.AdvanceToSecond(Day + 2);
        w = World.RestoreTown(w.Save(), out a);
        w.AdvanceToSecond(2 * Day + 20);
        var look = a.Inspections.Single();
        check(look.Object == 31 && look.From == Day && look.Until == Day + 3,
            "the pilot checks a condition known to vary, with no daily loop on a stable reading");
        check(changed ? a.Receipts.Single().Operation == 41 && a.Worked(1) == 5 :
            a.Worked(1) == 0 && a.Quantity(32, "across") == 0,
            "a new observation can eliminate wading, unchanged depth supplies no preference");
    }

    public static void Run(Action<bool, string> check)
    {
        foreach (bool changed in new[] { true, false }) Morning(check, changed);
        foreach (string mode in new[] { "smoke", "clear", "unknown", "absent", "replay", "late", "retract" })
        {
            var (w, a) = Alarm(mode);
            w.AdvanceToSecond(3);
            w = World.RestoreTown(w.Save(), out a);
            w.AdvanceToSecond(11);
            bool inspect = mode is "smoke" or "clear" or "replay" or "retract";
            bool acted = mode is "smoke" or "replay";
            check(inspect ? a.Inspections.Single() == (1L, 13L, 1L, 4L, InspectionResult.Seen) :
                a.Inspections.Count == 0, "checking a personal exception must still leave time to act");
            check(a.Quantity(11, "rung") == (acted ? 1 : 0) && a.Quantity(12, "closed") == 0 &&
                a.Worked(1) == (acted ? 6 : 0) && (!acted || a.Receipts.Single().From == 4),
                "unseen smoke, withdrawal and repeated evidence cannot authorize a sacrifice");
        }
        foreach (string mode in new[] { "answer", "changed", "unseen", "silent", "miss", "player" })
        {
            var (w, a) = Mend(mode);
            w.AdvanceToSecond(8);
            check(a.Spoken.Single().Kind == Saying.Inquire && a.Spoken.Single().At == 5 &&
                a.Inspections.Count == 0, "an encounter can distinguish one useful question");
            if (mode == "player")
            {
                check(w.ReportTown(1, 2, 1, 12, "tiles"), "a report begins");
                w.AdvanceToSecond(9);
                check(w.Withdraw(1, 2), "a player can stop before the observation is said");
                w.AdvanceToSecond(10);
                check(a.Inspections.Count == 0 && a.Spoken.Last().Parts.Count == 1 &&
                    w.ReportTown(2, 2, 1, 12, "tiles"), "a fragment cannot settle the choice");
            }
            w.AdvanceToSecond(10);
            w = World.RestoreTown(w.Save(), out a);
            w.AdvanceToSecond(21);
            if (mode == "player")
            {
                check(w.ReportTown(3, 2, 1, 12, "tiles"), "repeat the original observation");
                w.AdvanceToSecond(26);
            }
            bool chose = mode is "answer" or "player";
            check(a.Kept.Count == 0 && a.Quantity(11, "sealed") == (chose ? 1 : 0) &&
                a.Quantity(13, "straw") == (chose ? 0 : 1), "a question transfers no work and supplies no material");
            check(chose ? a.Inspections.Count == 1 && a.Receipts.Single().Operation == 21 &&
                a.Receipts.Single().From == (mode == "player" ? 16 : 14) :
                a.Inspections.Count == (mode == "changed" ? 2 : 0) && a.Worked(1) == 0,
                "hearing, checking and doing are separate, and an obsolete report can be contradicted");
        }
        foreach (var (amount, willing) in new[] { (1, true), (1, false), (2, true) })
        {
            var (w, a) = Kitchen(amount, willing);
            w.AdvanceToSecond(10);
            check(a.Inspections.Single().Until == 3 && a.Worked(1) == 0 && a.Kept.Count == 0,
                "count before offering work, never transfer a task on a partial reply");
            w = World.RestoreTown(w.Save(), out a);
            w.AdvanceToSecond(41);
            if (amount == 2)
                check(a.Spoken.Count == 0 && a.Receipts.Select(r => r.From).SequenceEqual(new long[] { 14, 19 }) &&
                    a.Quantity(13, "water") == 0 && a.Worked(1) == 11,
                    "the first loss of a joint ordering breaks the impasse in time to do both");
            else if (willing)
                check(a.Spoken.Last().Kind == Saying.Accept && a.Kept.Single() == a.Spoken.Last().Id &&
                    a.Receipts.Count == 2 && a.Receipts.All(r => r.From == 11) && a.Worked(2) == 5 &&
                    a.Quantity(13, "water") == 0 && a.Quantity(14, "ash") == 0,
                    "the helper uses an independent method after accepting");
            else
                check(a.Spoken.Last().Kind == Saying.Refuse && a.Kept.Count == 0 && a.Worked(2) == 0 &&
                    a.Quantity(14, "ash") == 1 && a.Receipts.Single().From == 20 && a.Quantity(11, "fed") == 0,
                    "a refusal leaves the conflict and the missed opportunity with the original actor");
        }
    }
}
