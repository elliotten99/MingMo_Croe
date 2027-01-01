using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core;

static class DynamicChecks
{
    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException("Districts: " + reason);
    }

    private sealed class Cut
    {
        public readonly string Version;
        public readonly Dictionary<string, string> Groups;

        public Cut(World world, bool independent)
        {
            var rows = world.ReadDistricts().Rows;
            Version = rows["districts"].S("version");
            Check(!string.IsNullOrWhiteSpace(Version), "missing version at D" + world.Day);
            Groups = rows.Where(p => p.Key.StartsWith("region/", StringComparison.Ordinal))
                .ToDictionary(p => p.Key.Substring(7), p => p.Value.S("group"), StringComparer.Ordinal);
            var atoms = world.State.Jurisdictions.Keys;
            Check(atoms.Count > 0 && Groups.Count == atoms.Count && atoms.All(Groups.ContainsKey),
                "districts must cover exactly the active atoms at D" + world.Day);
            foreach (var pair in Groups)
            {
                const string prefix = "settlement/";
                Check(pair.Value.StartsWith(prefix, StringComparison.Ordinal) && pair.Value.Length > prefix.Length,
                    "missing settlement for " + pair.Key);
                string anchor = pair.Value.Substring(prefix.Length);
                Check(Groups.TryGetValue(anchor, out var home) && home == pair.Value,
                    "anchor is not a member of its own settlement: " + pair.Value);
                Check(!independent || anchor == pair.Key, "independent atom grouped: " + pair.Key);
            }
        }

        public bool SameGroups(Cut other) => Groups.Count == other.Groups.Count &&
            Groups.All(p => other.Groups.TryGetValue(p.Key, out var group) && group == p.Value);

        public void Same(Cut other, string reason) =>
            Check(Version == other.Version && SameGroups(other), reason);
    }

    // Recheck previous months too, so a later close cannot rewrite a prior membership.
    private static void VerifyChain(World world, List<Cut> cuts)
    {
        var state = world.State;
        Check(state.Month == cuts.Count - 1 && state.Batches.Count == state.Month &&
              state.Day / 30 == state.Month, "wrong number of closes at D" + state.Day);
        for (int m = 1; m <= state.Month; m++)
        {
            var from = cuts[m - 1];
            var to = cuts[m];
            var batch = state.Batches[m];
            var members = batch.Facts["districts"].Where(f => f.Topic == "district_member").ToArray();
            Check(batch.Month == m && members.Length == from.Groups.Count &&
                  members.Select(f => f.Subject).Distinct(StringComparer.Ordinal).Count() == members.Length &&
                  batch.Regions.Count == members.Length, "missing or repeated member M" + m);
            Check(from.SameGroups(to) || from.Version != to.Version, "changed groups without new version M" + m);
            foreach (var f in members)
            {
                Check(batch.Regions.ContainsKey(f.Subject) && f.Basis == from.Version &&
                      f.S("next_version") == to.Version && f.S("group") == from.Groups[f.Subject] &&
                      f.S("next_group") == to.Groups[f.Subject], "broken chain M" + m + "/" + f.Subject);
            }
        }
    }

    private static void SameCustody(World grouped, World independent)
    {
        var a = grouped.State;
        var b = independent.State;
        string at = " D" + a.Day;
        Check(a.Day == b.Day && a.Month == b.Month &&
              a.Accounts.Keys.SequenceEqual(b.Accounts.Keys), "account roster drift" + at);
        // Check each holder, including private accounts. National totals alone can hide a transfer.
        foreach (var pair in a.Accounts)
        {
            var x = pair.Value;
            var y = b.Accounts[pair.Key];
            Check(x.Location == y.Location && x.People == y.People && x.Grain == y.Grain &&
                  x.Silver == y.Silver && x.Fiber == y.Fiber && x.BastFiber == y.BastFiber &&
                  x.Yarn == y.Yarn && x.Cloth == y.Cloth && x.CareMedicine == y.CareMedicine &&
                  x.WorkingCapital == y.WorkingCapital && x.SectorStock.SequenceEqual(y.SectorStock),
                  "regrouping moved holdings of " + pair.Key + at);
        }
        Check(a.Assets.Keys.SequenceEqual(b.Assets.Keys), "asset roster drift" + at);
        foreach (var pair in a.Assets)
        {
            var x = pair.Value;
            var y = b.Assets[pair.Key];
            Check(x.Region == y.Region && x.Family == y.Family && x.Sound == y.Sound &&
                  x.Damaged == y.Damaged && x.Destroyed == y.Destroyed && x.Repairing == y.Repairing &&
                  x.Rebuilding == y.Rebuilding && x.NewBuilding == y.NewBuilding,
                  "asset changed under regrouping " + pair.Key + at);
        }
        Check(grouped.Conservation().Numbers.SequenceEqual(independent.Conservation().Numbers),
              "global custody including transit" + at);
    }

    private static World Reload(World world, string checkpoint)
    {
        var save = world.Save();
        var restored = Game.Restore(save);
        Check(save == restored.Save() && world.StateHash() == restored.StateHash(),
            "full restore differs at " + checkpoint);
        return restored;
    }

    private static void Retry(World world, int day, string phase, string token, string result)
    {
        string before = world.Save();
        Check(world.CommitDayPhase(day, phase, token).ResultToken == result && world.Save() == before,
            "duplicate posting " + day + "/" + phase);
        bool rejected = false;
        try { world.CommitDayPhase(day, phase, token + "-stale"); }
        catch (InvalidOperationException) { rejected = true; }
        Check(rejected && world.Save() == before, "conflicting retry accepted " + day + "/" + phase);
    }

    public static void Run()
    {
        var direct = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
        var replay = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
        var separate = new WorldOptions { StartYear = 1627 };
        separate.Parameters["v5/districts"] = new Record { Numbers = { ["enabled"] = 0 } };
        var independent = Game.OpenWorld(separate);
        var cuts = new List<Cut> { new Cut(direct, false) };
        var controls = new List<Cut> { new Cut(independent, true) };
        cuts[0].Same(new Cut(replay, false), "opening diverged");
        SameCustody(direct, independent);
        bool contrast = !cuts[0].SameGroups(controls[0]);
        for (int month = 1; month <= 2; month++)
        {
            int day = 30 * month;
            direct.AdvanceTo(day);
            independent.AdvanceTo(day);
            replay.AdvanceTo(day - 1);
            var previous = cuts[month - 1];
            previous.Same(new Cut(replay, false), "premature change D" + (day - 1));
            string token = replay.DayPhaseToken();
            string p1 = replay.CommitDayPhase(day, "P1", token).ResultToken;
            replay = Reload(replay, "P1 D" + day);
            Retry(replay, day, "P1", token, p1);
            Check(replay.Day == day - 1 && replay.OpenDayPhase == day, "P1 published close D" + day);
            previous.Same(new Cut(replay, false), "P1 published next groups D" + day);
            VerifyChain(replay, cuts);
            string p2 = replay.CommitDayPhase(day, "P2", p1).ResultToken;
            replay = Reload(replay, "P2 D" + day);
            Retry(replay, day, "P2", p1, p2);
            Check(replay.Day == day && replay.OpenDayPhase == 0 && replay.Save() == direct.Save(),
                  "resumed close differs from uninterrupted D" + day);
            cuts.Add(new Cut(direct, false));
            controls.Add(new Cut(independent, true));
            cuts[month].Same(new Cut(replay, false), "reloaded groups D" + day);
            contrast |= !cuts[month].SameGroups(controls[month]);
            VerifyChain(replay, cuts);
            VerifyChain(independent, controls);
            SameCustody(direct, independent);
        }
        Check(contrast, "no actual grouping difference in control window");
        Console.WriteLine($"PASS districts: {cuts[0].Groups.Count} atoms, D30/D60 version chain, P1/P2 retries, full saves and holder custody");
    }
}
