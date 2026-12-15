using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using MingMo.Core;
using MingMo.Core.People.Nature;

internal static class BuildingMobilityChecks
{
    private const int Decision = 7;
    private const string Source = "southwest", PreferredHost = "sichuan";

    internal static int Run()
    {
        var options = new WorldOptions { StartYear = 1644, Seed = 0, HistoryEnabled = false, Shock = false };
        options.Parameters["building_assets"] = new Record { Numbers = { ["enabled"] = 1 } };
        var opening = Geography.Create(options);
        var rules = ((IEnumerable<DomainRule>)typeof(Game).GetMethod("Rules", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, null)!).ToArray();
        var original = rules.Single(r => r.Id == "economy");
        int armsWithPressure = 0;
        DomainPlan EconomyAtCutoff(MonthInput input)
        {
            // Both branches activate the same explicitly selected strategy.
            // Past World behavior and issued offers remain on the original rules.
            if (input.Month >= Decision)
            {
                input.Options.Parameters[ResidentMobilityRules.Policy] = new Record { Numbers = { ["enabled"] = 1 } };
                if (input.Month == Decision && input.Assets.Count > 0 && input.Accounts[Source].MigrationPressure > 0)
                    armsWithPressure++;
            }
            return original.Plan(input);
        }
        rules[Array.IndexOf(rules, original)] = new DomainRule(original.Id, original.Version, original.Initial, EconomyAtCutoff) {
            ImplementationId = original.ImplementationId + "/building-mobility-ordinary-observation"
        };
        var shared = new World(opening, options, rules);
        shared.AdvanceTo((Decision - 2) * 30);
        string save = shared.Save();
        var source = "region:" + Source;
        var offers = shared.State.SignalPools.Values.Where(o =>
            o.Topic == "regional_offer" && o.Recipient == source && o.SourceMonth == Decision - 2 &&
            o.Status == "pending" && o.Values.N("host_places") > 0 &&
            o.Values.N("housing_room", o.Values.N("host_places")) > 0).ToArray();
        var offer = offers.OrderByDescending(o => o.Source == "region:" + PreferredHost)
            .ThenBy(o => o.Source, StringComparer.Ordinal).ThenBy(o => o.Id, StringComparer.Ordinal).FirstOrDefault();
        if (offer == null)
        {
            Console.WriteLine("D150 no positive pending offer to southwest in this building-network witness.");
            return 4;
        }

        var control = World.Load(save, opening, options, rules);
        var cut = World.Load(save, opening, options, rules);
        cut.WithholdStatistic(offer.Id, "build/single-existing-offer");
        control.AdvanceTo(Decision * 30);
        cut.AdvanceTo(Decision * 30);
        var complete = new[] { (Label: "control", State: control.State), (Label: "withheld", State: cut.State) };
        bool both = true;
        foreach (var row in complete)
        {
            var batch = row.State.Batches[Decision];
            var economy = batch.Facts["economy"];
            var choice = economy.SingleOrDefault(f => f.Topic == "resident_group_mobility_choice" && f.Subject == Source);
            var petitions = economy.Where(f => f.Topic == "regional_migration_admission" && f.S("origin") == Source).ToArray();
            var moves = batch.PostedFlows.Select(id => row.State.FlowPools[id]).Where(f =>
                f.Kind == "migration" && f.Origin == Source && f.Purpose == "hosted_migration").ToArray();
            var waits = economy.Where(f => f.Topic == "regional_migration_wait" && f.Subject == Source).ToArray();
            Console.WriteLine($"{row.Label} status={row.State.SignalPools[offer.Id].Status}, mobility={choice?.S("choice") ?? "missing"}, " +
                $"local/wait/seek={choice?.N("retain_local")}/{choice?.N("wait_for_pending_food")}/{choice?.N("search")}, " +
                $"admission all purposes {petitions.Sum(f => f.N("requested"))}/{petitions.Sum(f => f.N("offered"))}, " +
                $"hosted dispatch {moves.Sum(f => f.People)}, waiting {waits.Sum(f => f.N("people"))}");
            both &= choice != null;
            if (choice != null && (choice.N("demand") <= 0 ||
                checked(choice.N("retain_local") + choice.N("wait_for_pending_food") + choice.N("search")) != choice.N("demand") ||
                moves.Sum(f => f.People) > choice.N("search") ||
                row.Label == "withheld" && choice.Refs.Contains(offer.Id)))
                throw new InvalidOperationException("Ordinary feasible actions double-counted need or spent the withheld report.");
            if (choice != null)
            {
                bool delivered = row.Label == "control";
                if (choice.S("choice") != (delivered ? "seek_host" : "wait_for_credible_host") ||
                    row.State.SignalPools[offer.Id].Status != (delivered ? "received" : "withheld") ||
                    (delivered && !choice.Refs.Contains(offer.Id)) || choice.N("demand") != 15 ||
                    petitions.Sum(f => f.N("offered")) != (delivered ? 1 : 0) ||
                    moves.Sum(f => f.People) != (delivered ? 1 : 0))
                    throw new InvalidOperationException("The single delivered offer did not reach the expected bounded decision and departure.");
            }
        }
        Console.WriteLine($"old actual quote {offer.Id}, available host places {offer.Values.N("host_places")}; " +
            $"common D{shared.Day} SHA {Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(save))).ToLowerInvariant()}; " +
            $"building inputs with ordinary migration pressure {armsWithPressure}/2");
        if (armsWithPressure != 2) return 4;
        if (!both) return 3;

        control.AdvanceTo((Decision + 1) * 30);
        cut.AdvanceTo((Decision + 1) * 30);
        foreach (var (arm, expected) in new[] { (control, 1), (cut, 0) })
        {
            var s = arm.State;
            var arrived = s.Batches[Decision + 1].SettledFlows.Select(id => s.FlowPools[id]).Where(f =>
                f.Kind == "migration" && f.StartMonth == Decision && f.Origin == Source).Sum(f => f.People);
            if (arrived != expected)
                throw new InvalidOperationException("The actual next arrival diverged from the observed dispatch.");
            Console.WriteLine($"M{Decision + 1} actual next arrival from {Source}: {arrived}.");
        }
        return 0;
    }
}
