using System.Text.Json;
using MingMo.Core;
using static MingMo.WorldFrame.Composition;

namespace MingMo.WorldFrame;

internal static class Smoke
{
    // Replays the host against a separate unmodified native execution. The fault
    // below is injected only in an observer step. No values are added to World.
    public static object Run()
    {
        var rejections = new List<string>();
        void Reject(string name, string reason, Action attempt)
        {
            try { attempt(); }
            catch (InvalidDataException e) when (e.Message.Contains(reason, StringComparison.Ordinal))
            {
                rejections.Add(name);
                return;
            }
            throw new Exception("did not reject " + name);
        }
        Step Copy(string name, string input) => new(new Port(name, 1, Cadence.Day, input), c => c[input]);
        Reject("duplicate", "duplicate", () => new Composition([Copy("work", "clock")]));
        Reject("missing", "missing", () => new Composition([Copy("a", "absent")]));
        Reject("cycle", "cycle", () => new Composition([Copy("a", "b"), Copy("b", "a")]));
        Reject("cadence", "slower", () => new Composition([Copy("a", "batch")]));
        var fault = new Step(new Port("fault", 1, Cadence.Day, "clock"),
            c => c.Day == 2 ? c["land"] : c["clock"]);
        var trial = WorldSession.Start(1627, 0, fault);
        const long day = World.SecondsPerDay;
        var original = trial.Current;
        Reject("undeclared read", "undeclared", () => trial.Advance(original.Checksum, 2 * day));
        Require(trial.Current == original, "failed window leaked a day");
        trial.Advance(original.Checksum, day);
        Reject("stale writer", "stale", () => trial.Advance(original.Checksum, day));
        Reject("rewind", "forward", () => trial.Advance(trial.Current.Checksum, 0));
        Reject("changed graph", "contract version", () => WorldSession.Resume(original));
        Reject("mismatched native save", "native checkpoint", () =>
            WorldSession.Resume(original with { Native = trial.Current.Native }, fault));

        var first = Copy("summary", "balances");
        var second = Copy("delivery", "summary");
        var linked = WorldSession.Start(1627, 0, second, first);
        var a = linked.Advance(linked.Current.Checksum, 29 * day + 12345);
        var checkpoint = JsonSerializer.Deserialize<Checkpoint>(JsonSerializer.Serialize(linked.Current))!;
        var resumed = WorldSession.Resume(checkpoint, first, second);
        var b = resumed.Advance(checkpoint.Checksum, 31 * day);
        var repeat = resumed.Advance(resumed.Current.Checksum, 31 * day);
        Require(repeat.Frames.Count == 0 && b.Through == repeat.Through, "repeated close");
        var frames = a.Frames.Concat(b.Frames).ToArray();
        var comparison = WorldSession.Start(1627, 0, first, second);
        var x = comparison.Advance(comparison.Current.Checksum, 30 * day);
        var y = comparison.Advance(comparison.Current.Checksum, 31 * day);
        Require(frames.Select(t => t.Digest).SequenceEqual(x.Frames.Concat(y.Frames).Select(t => t.Digest))
            && b.Through == y.Through, "restarting or permuting steps changed frames");
        var native = Game.OpenWorld(new WorldOptions { Seed = 0, StartYear = 1627 });
        var journal = native.AdvanceWithReceipts(31 * day);
        Require(frames.Length == 31 && journal.Count == frames.Length &&
            frames.Count(f => f.Products.ContainsKey("periodClose")) == 1, "cadence or coverage");
        for (int i = 0; i < frames.Length; i++)
        {
            var p = frames[i].Products;
            Require(Codec.Hash(journal[i]) == Codec.Hash(p["clock"]) && Codec.Hash(p["balances"]) == Codec.Hash(p["delivery"]),
                $"D{i+1} detached receipt or extension mismatch");
        }
        Require(native.StateHash() == b.Through.State && native.StateHash() == Game.Restore(resumed.Current.Native).StateHash(),
            "native result diverged");
        var address = "polity:ming";
        Require(Codec.Hash(native.View(address)) == Codec.Hash(resumed.Inbox(address)), "actor view diverged");
        return new { status = "passed", core = SourceIdentity.Sha256, native = native.StateHash(), through = b.Through,
            closedDays = frames.Length, checkpointAt = checkpoint.Cursor.Second, rejections,
            actor = address, visible = native.View(address).Count };
    }
}
