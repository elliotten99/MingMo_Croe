using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class TownSaveChecks
{
    const long Day = World.SecondsPerDay;

    public static void Run(Action<bool, string> check)
    {
        var t = new TownOpening();
        var keeper = new Background(1, "keeper");
        keeper.Care("relief");
        keeper.Experienced("relief", "thirst", 0);
        keeper.Experienced("signal", "raised", 1);
        keeper.ExpectTime(0, 4 * Day);
        keeper.Language.Recognize("旗", 12);
        keeper.Language.Learn("signal", true, true, 7);
        var sip = new Operation(1, "sip", 6).Change(10, "water", -2);
        var raise = new Operation(2, "raise", 7).Change(12, "raised", 1);
        t.Define(sip, 1, drinker: 1, intake: 2);
        t.Define(raise, 1);
        keeper.Learned(sip.Change(1, "thirst", -1));
        keeper.Learned(raise);
        t.Add(keeper, "keeper", 1, body: new Body(8, 12, 3, 1, Day, 2, 1, 1));
        t.SenseReserve(1, 8, "thirst");
        t.Add(new Background(2, "visitor"), "visitor", 1, player: true);
        t.Put(10, 1, "water", 6);
        t.Put(12, 1, "raised", 0);
        t.Look(0, 1, 10);
        t.Look(0, 1, 12);
        t.Look(0, 2, 12);
        t.Track(new ConditionWindow(11, 12, "raised", 1, 30, Day));
        t.Travel(2, 31, Day, 1);
        t.Look(Day, 2, 12);
        t.Change(Day + 1, 12, "raised", 0);
        t.Look(Day + 1, 1, 12);
        var w = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
        var ordinary = w.Save();
        var audit = w.OpenTown(t);
        // Editing the builder must not edit this life or its save.
        t.Change(4, 10, "water", 0);
        keeper.Care("signal");
        check(w.Save() != ordinary && !Game.Restore(ordinary).TownInMemory, "ordinary opening remains independent");

        void Resume(long at)
        {
            w.AdvanceToSecond(at);
            var save = w.Save();
            var next = World.RestoreTown(save, out var view);
            check(next.ElapsedSeconds == at && next.StateHash() == w.StateHash() &&
                next.Save() == save && next.ReadTownPage().SequenceEqual(w.ReadTownPage()) &&
                view.Worked(1) == audit.Worked(1) && view.Condition(1).Fraction == audit.Condition(1).Fraction &&
                view.Witness(1).SequenceEqual(audit.Witness(1)), "restore a live cut without delivering a second time");
            w = next;
            audit = view;
        }

        Resume(3);
        check(audit.Worked(1) == 2 && audit.Quantity(10, "water") == 6, "mid-drink, before actual intake");
        check(w.Ask(7, 2, 1, 12, "旗", "signal"), "visitor speaks during work");
        Resume(5);
        var partial = w.Save();
        check(w.Ask(7, 2, 1, 12, "旗", "signal") && !w.Ask(7, 2, 1, 12, "旗", "other") &&
            w.Save() == partial, "a retry is not a new utterance");
        var fork = Game.Restore(partial);
        check(fork.Withdraw(7, 2) && fork.Withdraw(7, 2), "withdraw the fragment once on an independent branch");
        fork = Game.Restore(fork.Save());
        Resume(7);
        Resume(10);
        w.AdvanceToSecond(31);
        fork.AdvanceToSecond(31);
        check(audit.Quantity(10, "water") == 4 && audit.Worked(1) == 13 &&
            audit.Quantity(12, "raised") == 1 && audit.Kept.Count == 1 &&
            w.StateHash() != fork.StateHash() && !fork.ReadTownPage().Contains("12/raised=1"),
            "the same opening can lead to different lives after the player stops speaking");
        Resume(Day);
        check(audit.ClosedConditions.Single().FirstUnmetAt == null, "agreement already met before midnight");
        var direct = Game.Restore(w.Save());
        Resume(Day + 2);
        Resume(2 * Day + 40);
        direct.AdvanceToSecond(2 * Day + 40);
        check(direct.Save() == w.Save() && audit.Quantity(10, "water") == 2 &&
            audit.Quantity(12, "raised") == 0 && audit.Kept.Count == 1,
            "the need returns but the old favour does not repeat");

        void Reject(string text)
        {
            bool failed = false;
            try { Game.Restore(text); } catch (InvalidDataException) { failed = true; }
            check(failed, "malformed or mismatched life must not load");
        }
        Reject(partial.Substring(0, partial.Length - 1));
        Reject(partial + ".");
        Reject(partial.Replace("MINGMOTOWN9.", "MINGMOTOWN1."));
        int payload = partial.IndexOf('.', partial.IndexOf('.') + 1) + 1;
        Reject(partial.Substring(0, payload) + (partial[payload] == 'A' ? 'B' : 'A') + partial.Substring(payload + 1));
        Reject(partial.Substring(0, partial.IndexOf('.', payload) + 1) + ordinary);

        string file = Path.Combine(Path.GetTempPath(), "town-" + Guid.NewGuid().ToString("N"));
        try
        {
            WorldSave.SaveAtomic(w, file);
            bool failed = false;
            try { WorldSave.SaveAtomic(fork, file, 1); } catch (IOException) { failed = true; }
            check(failed && Game.Restore(File.ReadAllText(file)).StateHash() == w.StateHash(),
                "an interrupted replacement retains the prior life");
        }
        finally { File.Delete(file); }
    }
}
