using System;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class SpeechFollowupChecks
{
    const long Day = World.SecondsPerDay;

    static (World w, TownAudit a) Open(bool cares = true, bool resolved = false,
        bool blind = false, bool masked = true, bool player = false, bool lost = false, bool pause = false)
    {
        var opening = new TownOpening();
        var owner = new Background(1, "住户");
        owner.Care("修补");
        owner.Experienced("修补", "渗水", 0);
        owner.ExpectTime(0, Day * 3);
        owner.Language.Recognize("窗纸", 21);
        owner.Language.Remember(2, "修补", true);
        var helper = new Background(2, "邻人");
        helper.Language.Learn("修补", cares, true, 10);
        helper.Language.Recognize("窗纸", 21);
        opening.Put(21, 1, "渗水", 1);
        opening.Add(owner, "owner", 1, player: player);
        opening.Add(helper, "helper", 1, blind: blind, masked: lost ? new[]{1} : masked ? new[]{2} : Array.Empty<int>());
        opening.Add(new Background(3, "路人"), "outside", 2);
        opening.Look(0, 1, 21);
        if (resolved)
        {
            opening.Change(100, 21, "渗水", 0);
            opening.Look(101, 1, 21);
        }
        if (pause) opening.Occupy(2, Day + 1, Day + 12, false);
        var w = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
        return (w, w.OpenTown(opening));
    }

    public static void Run(Action<bool,string> check)
    {
        foreach (bool resolved in new[]{false, true})
        {
            var (w, a) = Open(resolved: resolved);
            w.AdvanceToSecond(Day - 1);
            check(a.Spoken.Single().Kind == Saying.Ask && a.Witness(2).Count == 2, "only a fragment heard");
            w.AdvanceToSecond(Day + 6);
            var words = a.Spoken;
            check(words.Count == 3 && words[1].Kind == Saying.Clarify && words[1].Reference == words[0].Id &&
                words[2].Kind == (resolved ? Saying.Refuse : Saying.Confirm) && a.Kept.Count == 0 &&
                a.Witness(3).Count == 0, "local question meets an independently reassessed need");
            w.AdvanceToSecond(2 * Day + 10);
            check(a.Spoken.Count == 3, "no automatic replay");
        }
        foreach (var pair in new[]{ Open(cares:false), Open(blind:true), Open(lost:true) })
        {
            pair.w.AdvanceToSecond(Day + 8);
            check(pair.a.Spoken.Count == 1, "no follow-up without motive, sight or the action");
        }
        {
            var (w, a) = Open(masked:false);
            w.AdvanceToSecond(Day + 6);
            check(a.Spoken.Count == 4 && a.Spoken[1].Kind == Saying.Accept &&
                a.Spoken[2].Reference == a.Spoken[1].Id && !a.Kept.Any(), "pending undertaking survives clarification");
        }
        {
            var (w, a) = Open(player:true, masked:false);
            check(w.Ask(7,1,2,21,"窗纸","修补"), "player spoke");
            w.AdvanceToSecond(2);
            check(w.Withdraw(7,1) && w.ElapsedSeconds == 2 && a.Witness(2).Count == 2, "paid words remain");
            w.AdvanceToSecond(Day + 9);
            check(a.Spoken.Count == 2 && a.Spoken[1].Kind == Saying.Clarify, "player never auto-answers");
        }
        {
            var (w, a) = Open(player:true, masked:false);
            w.Ask(9,1,2,21,"窗纸","修补");
            w.AdvanceToSecond(2);
            w.Withdraw(9,1);
            w.Ask(10,1,2,21,"窗纸","修补", 6);
            w.AdvanceToSecond(Day + 8);
            check(a.Spoken.Count == 3 && a.Spoken.Last().Kind == Saying.Refuse,
                "a clear later request resolves the earlier fragment even after refusal");
        }
        {
            var (w, a) = Open(pause:true);
            w.AdvanceToSecond(Day * 2 + 3);
            check(a.Spoken.Count == 2 && a.Spoken[1].Parts.Count == 1 && !a.Spoken[1].Complete,
                "interruption retains time and audible words without replay");
        }
    }
}
