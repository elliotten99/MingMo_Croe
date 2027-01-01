using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using MingMo.Core;

internal static class PeriodicChecks
{
    // Use the opening network only to choose a feasible pair. These are synthetic
    // reconciliation requests, never a dispatch, a claim on room or a World fact.
    private const int Window = 2, Reviews = 12, Requests = 6;
    private sealed record Pair(string Member, string Home, string Alternative);
    private readonly record struct Work(int Crossings, int Switches)
    {
        // One extra handoff per external item and one mapping edit per reassignment.
        public int Operations => Crossings + Switches;
    }

    private static Pair Choose()
    {
        var options = Game.PrepareNewOptions(new WorldOptions { StartYear = 1627 }, Game.WorldBaseline);
        var world = Game.Open(options);
        var regions = Geography.Create(options).Regions;
        var rows = world.ReadDistricts().Rows;
        var map = world.ReadWorldMap().Rows;
        foreach (var (id, region) in regions)
        {
            var member = rows["region/" + id];
            if (member.S("reason") != "accessible_partner") continue;
            var available = new List<(string Group, long Days)>();
            foreach (string to in region.MarketContacts)
            {
                var centre = rows["region/" + to];
                if (centre.S("group") != "settlement/" + to || centre.S("reason") == "no_qualified_neighbour" ||
                    centre.S("controller") != member.S("controller") || centre.S("collector") != member.S("collector") ||
                    !map.TryGetValue("edge/" + id + ">" + to, out var a) ||
                    !map.TryGetValue("edge/" + to + ">" + id, out var b)) continue;
                long days = Math.Max(a.N("service_days"), b.N("service_days"));
                if (days <= 24 && a.N("disrupted") == 0 && b.N("disrupted") == 0 &&
                    a.N("free_at_close") > 0 && b.N("free_at_close") > 0)
                    available.Add((centre.S("group"), days));
            }
            // Six completed contacts saturate the existing partner preference.
            // Both endpoints must be able to win with the same volume.
            string home = member.S("group");
            if (!available.Any(p => p.Group == home)) continue;
            foreach (var alt in available.Where(p => p.Group != home))
                if (alt.Days - available.Min(p => p.Days) < 3 * Requests)
                    return new Pair(id, home, alt.Group);
        }
        throw new InvalidOperationException("Need an opening member with two eligible service partners.");
    }

    private static string TwoReviews(Fact current, Fact prior)
    {
        string active = current.S("group"), target = current.S("candidate");
        long streak = active == target ? 0 : target == prior.S("candidate") ? prior.N("consecutive") + 1 : 1;
        current.Numbers["consecutive"] = streak;
        return streak >= Window ? target : active;
    }

    private static Work Replay(Pair pair, string[] requests, string name, Func<Fact,Fact,string> confirm)
    {
        string active = pair.Home;
        var prior = new Fact { Subject = pair.Member,
            Text = { ["group"] = active, ["candidate"] = active, ["next_group"] = active },
            Numbers = { ["review_month"] = 0 } };
        int outside = 0, edits = 0;
        var trace = new List<string>();
        foreach (string partner in requests)
        {
            // Close this period on the opening mapping. Review can only affect the next one.
            int work = active == partner ? 0 : Requests;
            outside += work;
            var current = new Fact { Subject = pair.Member,
                Numbers = { ["review_month"] = prior.N("review_month") + 1 },
                Text = { ["group"] = active, ["candidate"] = partner } };
            string next = confirm(current, prior);
            if (next != active && (next != partner || prior.S("candidate") != partner))
                throw new InvalidOperationException("Switched without consecutive supporting reviews.");
            int switched = next != active ? 1 : 0;
            trace.Add($"{work}+{switched}");
            edits += switched;
            current.Text["next_group"] = next;
            prior = current;
            active = next;
        }
        var result = new Work(outside, edits);
        Console.WriteLine($"{name} [external+edit] {string.Join(" ", trace)} " +
            $"crossings={outside} switches={edits} operations={result.Operations}");
        return result;
    }

    internal static void Run()
    {
        var method = typeof(World).GetMethod("ConfirmDistrict", BindingFlags.NonPublic | BindingFlags.Static,
            null, new[] { typeof(Fact), typeof(Fact) }, null)
            ?? throw new MissingMethodException("World.ConfirmDistrict");
        var confirm = method.CreateDelegate<Func<Fact,Fact,string>>();
        var pair = Choose();
        Console.WriteLine($"Synthetic reviews {pair.Member} home={pair.Home} alternative={pair.Alternative}");
        foreach (string scenario in new[] { "alternating", "reversed", "persistent", "after-reversal" })
        {
            string label = scenario;
            bool periodic = scenario == "alternating" || scenario == "reversed";
            var requests = Enumerable.Range(0, Reviews).Select(i =>
                (scenario switch
                {
                    "alternating" => i / Window % 2 == 0,
                    "reversed" => i / Window % 2 != 0,
                    "after-reversal" => i / Window == 1,
                    _ => i < Window
                }) ? pair.Home : pair.Alternative).ToArray();
            var frozen = Replay(pair, requests, label + "/frozen", (f, _) => f.S("group"));
            var old = Replay(pair, requests, label + "/two", TwoReviews);
            var current = Replay(pair, requests, label + "/current", confirm);
            if (periodic && (current.Switches >= old.Switches || current.Operations >= old.Operations))
                throw new InvalidOperationException("Repeated reversals still chase the previous phase.");
            if (!periodic && (current.Switches == 0 || current.Operations >= frozen.Operations))
                throw new InvalidOperationException("Sustained change left the old mapping in place.");
        }
    }
}
