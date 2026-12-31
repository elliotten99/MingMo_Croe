using System;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class PresenceSpeechChecks
{
    const long Day = World.SecondsPerDay;

    static (World Clock, TownAudit Audit) Open(long traveller, long from, long until,
        long destination = 1, bool autonomous = false)
    {
        var seed = new TownOpening();
        var owner = new Background(1, "住户");
        var helper = new Background(2, "邻人");
        helper.Language.Learn("补漏", true, true, 4);
        helper.Language.Recognize("东窗", 8);
        owner.Language.Recognize("东窗", 8);
        owner.Language.Remember(2, "补漏", true);
        owner.Care("补漏");
        owner.Experienced("补漏", "水迹", 0);
        owner.ExpectTime(0, 2 * Day);
        seed.Add(owner, "owner", 1, player: !autonomous);
        seed.Add(helper, "helper", 1);
        seed.Add(new Background(3, "过客"), "other", 2);
        seed.Put(8, 1, "水迹", 1);
        if (autonomous) seed.Look(0, 1, 8);
        seed.Travel(traveller, from, until, destination);
        var clock = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
        return (clock, clock.OpenTown(seed));
    }

    public static void Run(Action<bool,string> check)
    {
        {
            var (w, audit) = Open(1, 1, 5);
            check(w.Ask(1,1,2,8,"东窗","补漏"), "initial player request");
            w.AdvanceToSecond(1);
            check(audit.Witness(2).SequenceEqual(new[]{"东窗，"}) && !w.Ask(2,1,2,8,"东窗","补漏"),
                "last paid segment reaches its listener before departure");
            w.AdvanceToSecond(9);
            check(audit.Spoken.Single().Parts.Count == 1 && audit.Witness(2).Count == 1,
                "return cannot resume the unsaid suffix");
        }
        {
            var (w, audit) = Open(2, 1, 2);
            w.Ask(1,1,2,8,"东窗","补漏");
            w.AdvanceToSecond(10);
            check(audit.Witness(2).SequenceEqual(new[]{"东窗，","能劳你帮忙吗？"}) &&
                audit.Spoken.Count == 1, "arriving at second two does not deliver the second segment");
        }
        foreach (long traveller in new long[] {1,2})
        {
            var (w, audit) = Open(traveller, 3, 7);
            w.Ask(1,1,2,8,"东窗","补漏");
            w.AdvanceToSecond(10);
            check(audit.Witness(2).Count == 3 && audit.Spoken.Single().Complete,
                "the reply has no local pair at its start");
        }
        {
            var (w, audit) = Open(2, 4, 8);
            w.Ask(1,1,2,8,"东窗","补漏");
            w.AdvanceToSecond(10);
            check(audit.Spoken.Count == 2 && audit.Spoken.Last().Parts.Count == 1 &&
                !audit.Spoken.Last().Complete && w.ReadTownPage().Count == 1,
                "leaving during an answer preserves a fragment only");
        }
        foreach (long destination in new long[]{1,2})
        {
            var (w, audit) = Open(2, 2, Day + 8, destination, autonomous:true);
            w.AdvanceToSecond(Day + 8);
            check(audit.Spoken.Count == 1 && audit.Witness(2).Count == 2,
                "no day-boundary speech by a traveller or retroactive delivery");
            w.AdvanceToSecond(Day + 14);
            check(destination == 1
                ? audit.Spoken.Count == 3 && audit.Spoken[1].At == Day + 8 &&
                  audit.Spoken[1].Kind == Saying.Clarify && audit.Spoken[2].Kind == Saying.Confirm
                : audit.Spoken.Count == 1, "only reuniting with the relevant person prompts clarification");
        }
        {
            var (w, audit) = Open(2, 0, 20, autonomous:true);
            w.AdvanceToSecond(15);
            check(audit.Spoken.Count == 0 && audit.Witness(2).Count == 0,
                "an absent neighbour cannot be seen or approached");
        }
    }
}
