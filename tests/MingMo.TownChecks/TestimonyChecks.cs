using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class TestimonyChecks
{
    public static void Run(Action<bool, string> check)
    {
        foreach (var mode in new[] { "spoken", "partial", "different", "current", "silent", "question" })
        {
            var town = new TownOpening();
            var keeper = new Background(1, "watch");
            var guest = new Background(2, "guest");
            var witness = new Background(3, "neighbour");
            foreach (var p in new[] { keeper, guest, witness })
                p.Language.Recognize("后门", p == keeper && mode == "different" ? 11 : 10);
            witness.Language.Learn("latched", mode != "silent", false, 1);
            keeper.Care("secure");
            keeper.Experienced("secure", "latched", 1);
            keeper.ExpectTime(0, 200000);
            var latch = new Operation(17, "latch", 4).Change(10, "latched", 1);
            keeper.Learned(latch);
            town.Define(latch, 1);
            town.Put(10, 1, "latched", 1);
            town.Put(11, 1, "latched", 1);
            town.Add(keeper, "keeper", 1, masked: mode == "partial" ? new[] { 1 } : Array.Empty<int>());
            town.Add(guest, "guest", 1, player: true);
            town.Add(witness, "neighbour", 1);
            town.Look(0, 1, 10);
            town.Change(86400, 10, "latched", 0);
            town.Look(86401, 3, 10);
            bool question = mode is "question" or "silent";
            if (!question) town.Look(86401, 2, 10);
            if (mode == "current") town.Change(86406, 10, "latched", 1);
            var w = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
            var a = w.OpenTown(town);
            check(!w.ReportTown(41, 2, 1, 10, "latched"), "a name alone cannot support an eyewitness report");
            w.AdvanceToSecond(86402);
            check(question ? w.InquireTown(41, 2, 3, 10, "latched") :
                w.ReportTown(41, 2, 1, 10, "latched"), "a question and an observation use distinct speech");
            w.AdvanceToSecond(86404);
            check(!a.Inspections.Any() && !a.Witness(1).Contains("10/latched=0"), "partial speech is not sight");
            w = World.RestoreTown(w.Save(), out a);
            w.AdvanceToSecond(86407);
            w = World.RestoreTown(w.Save(), out a);
            w.AdvanceToSecond(86420);
            bool inspect = mode is "spoken" or "question" or "current";
            check(a.Inspections.Count == (inspect ? 1 : 0) && a.Kept.Count == 0,
                "own interpretation may prompt inspection but makes no promise");
            check(a.Receipts.Count == (mode is "spoken" or "question" ? 1 : 0),
                "the actual condition after checking, not what was said, permits work");
            if (mode == "question")
                check(w.ReadTownHearing().Single().Observation?.SeenAt == 86401 &&
                    !w.ReportTown(42, 2, 1, 10, "latched") && a.Receipts.Single().From == 86411,
                    "a bystander can follow the evidence but cannot claim someone else's experience");
            if (mode == "current") check(!a.Witness(1).Contains("10/latched=0"), "a report cannot overwrite sight");
        }
    }
}
