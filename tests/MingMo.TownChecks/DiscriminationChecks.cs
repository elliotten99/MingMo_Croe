using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class DiscriminationChecks
{
    public static void Run(Action<bool, string> check)
    {
        // Two possible causes of a change in pitch. Only the external
        // realization varies between the first three runs.
        const long day = World.SecondsPerDay;
        foreach (string mode in new[] { "length", "tension", "neither", "disturbed", "tie", "missing", "late" })
        {
            var town = new TownOpening();
            var player = new Background(1, "player");
            var tuner = new Background(2, "tuner");
            tuner.Care("harmony");
            tuner.Experienced("harmony", "pitch", 7);
            tuner.ExpectTime(10, 14);
            tuner.ExpectTime(day, day + 4);
            tuner.ExpectClose(11, "pitch", 14);
            tuner.ExpectClose(12, "pitch", 14);
            foreach (long id in new long[] { 10, 11, 12, 13, 14 })
            {
                town.Put(id, 1, "pitch", 3);
                town.Put(id, 1, "length", id == 14 || id == 11 && mode == "tie" ? 2 : 1);
                town.Put(id, 1, "tension", id == 12 || id == 13 ? 0 : 1);
                town.Put(id, 1, "cord", 1);
                var op = new Operation(100 + id, "wind", 4).Change(id, "cord", -1);
                if (id != 12 || mode != "tension")
                    op.Change(id, "pitch", id == 12 && mode == "neither" ? 2 : 4);
                if (id == 10) player.Learned(op);
                town.Define(op, 1);
                town.DescribeMotion(op.Id, "wind");
            }
            town.Add(player, "player", 1, player: true);
            town.Add(tuner, "tuner", 1);
            town.Look(0, 1, 10);
            if (mode != "missing") town.Look(0, 2, 10);
            town.Look(10, 2, 11);
            town.Look(10, 2, 12);
            town.Look(day, 2, 13);
            town.Look(day, 2, 14);
            if (mode == "disturbed") town.Change(12, 12, "tension", 2);
            if (mode == "late")
            {
                town.Change(2, 10, "length", 2);
                town.Look(3, 2, 10);
            }

            var w = Game.OpenWorld(new WorldOptions());
            var audit = w.OpenTown(town);
            check(w.TryTownWork(1, 1, 110), "demonstrate one physical motion");
            w.AdvanceToSecond(11);
            var decision = audit.Proposals.Last(x => x.Actor == 2).Intent;
            if (mode == "missing" || mode == "tie")
            {
                check(decision.Step == null && (mode == "missing" ? !decision.Explanations.Any() :
                    decision.Explanations.Count(p => p.Discriminates) == 2),
                    "no arbitrary trial without evidence or between equivalent tests");
                w.AdvanceToSecond(14);
                check(audit.Worked(2) == 0 && audit.Quantity(12, "cord") == 1,
                    "hesitation spends the opening but no material");
                continue;
            }
            if (mode == "late")
            {
                check(decision.Explanations.All(p => p.Hypotheses.All(h => h.Feature != "length")) &&
                    decision.Probe?.Object == 11, "a reading first seen mid-motion supplies no opening evidence");
                continue;
            }

            var plan = decision.Probe;
            bool Forecast(Probe p) => p?.Object == 12 && p.Discriminates &&
                p.Hypotheses.Single(h => h.Feature == "length").Prediction == 7 &&
                p.Hypotheses.Single(h => h.Feature == "tension").Prediction == 3;
            check(Forecast(plan) && decision.Explanations.Any(p => p.Object == 11 && !p.Discriminates)
                && audit.Quantity(12, "pitch") == 3, "choose the informative trial before hearing a result");
            w = World.RestoreTown(w.Save(), out audit);
            check(Forecast(audit.Proposals.Last(x => x.Actor == 2).Intent.Probe),
                "same forecasts inside the restored attempt");
            w.AdvanceToSecond(14);
            check(audit.Worked(2) == 4 && audit.Quantity(12, "cord") == 0 &&
                audit.Quantity(12, "pitch") == (mode == "neither" ? 5 : mode == "tension" ? 3 : 7),
                "a contrary or unexpected result still spends time and cord");
            w = World.RestoreTown(w.Save(), out audit);
            w.AdvanceToSecond(day + 4);
            var review = audit.Proposals.First(x => x.At == day && x.Actor == 2).Intent;
            var result = audit.Receipts.Single(x => x.Operation == 112).Attempt;
            var assessed = review.Explanations.Single(p => p.Object == 13);
            if (mode == "disturbed")
            {
                var length = assessed.Hypotheses.Single(h => h.Feature == "length");
                var tension = assessed.Hypotheses.Single(h => h.Feature == "tension" && h.Value == 1);
                check(length.Support.Contains(result) && tension.Unknown.Contains(result) &&
                    tension.Viable && !assessed.Confirmed && audit.Worked(2) == 4,
                    "a disturbed feature is unknown without erasing the other reading or forcing a choice");
                continue;
            }
            foreach (string feature in new[] { "length", "tension" })
            {
                var h = assessed.Hypotheses.Single(x => x.Feature == feature && x.Value == 1);
                check(h.RefutedBy.Contains(result) == (feature != mode) && h.Viable == (feature == mode),
                    "only a contradicted forecast loses standing");
            }
            check(audit.Quantity(13, "cord") == (mode == "length" ? 0 : 1) &&
                audit.Quantity(14, "cord") == (mode == "tension" ? 0 : 1) &&
                audit.Worked(2) == (mode == "neither" ? 4 : 8) && Forecast(plan),
                "next day action follows the remaining explanation, with the original forecast intact");
        }
    }
}
