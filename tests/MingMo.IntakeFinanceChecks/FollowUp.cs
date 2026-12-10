using System.Text.Json;
using MingMo.Core;

internal static class FollowUp
{
    internal static void Compare(string directory, int throughMonth, string output)
    {
        if (throughMonth < 60 || File.Exists(output))
            throw new ArgumentException("Choose month 60 or later and a new output file");
        WorldState Run(string name)
        {
            var world = Game.Restore(File.ReadAllText(Path.Combine(directory, name + ".mms")));
            world.AdvanceTo(30 * throughMonth);
            return world.State;
        }

        var actual = Run("observed");
        var held = Run("withheld");
        var trajectory = new List<object>();
        for (int m = 46; m <= throughMonth; m++)
        {
            var left = actual.Batches[m];
            var right = held.Batches[m];
            var leftClose = actual.Batches.TryGetValue(m + 1, out var ln) ? ln.OpeningBalances : actual.Accounts;
            var rightClose = held.Batches.TryGetValue(m + 1, out var rn) ? rn.OpeningBalances : held.Accounts;
            var differences = new SortedDictionary<string, object>(StringComparer.Ordinal);
            foreach (string region in left.Regions.Keys)
            {
                long[] Values(Account a) => new[] {a.People, a.Grain, a.Silver, a.Produced, a.Consumed,
                    a.TaxRemitted, a.MigrationIn, a.MigrationOut, a.PublicWorks, a.AbleWorkers};
                var a = Values(leftClose[region]); var b = Values(rightClose[region]);
                if (!a.SequenceEqual(b)) differences.Add(region, new { observed = a, withheld = b });
            }
            string[] Policies(Batch batch) => batch.Policies.Select(x =>
                string.Join("/", x.Polity, x.Region, x.Kind, x.Purpose, x.Limit)).OrderBy(x => x,StringComparer.Ordinal).ToArray();
            string[] Payments(WorldState state, Batch batch) => batch.SettledFlows.Select(id => state.FlowPools[id])
                .Select(x => string.Join("/", x.StartMonth, x.Origin, x.Destination, x.Purpose, x.Kind,
                    x.Silver, x.Grain, x.People, x.Fiber, string.Join(",",x.Route)))
                .OrderBy(x => x, StringComparer.Ordinal).ToArray();
            var actionsA = Policies(left); var actionsB = Policies(right);
            var receiptsA = Payments(actual, left); var receiptsB = Payments(held, right);
            trajectory.Add(new {
                month = m, regions = differences,
                policies_changed = !actionsA.SequenceEqual(actionsB),
                observed_policy_only = actionsA.Except(actionsB), withheld_policy_only = actionsB.Except(actionsA),
                receipts_changed = !receiptsA.SequenceEqual(receiptsB),
                observed_receipt_only = receiptsA.Except(receiptsB), withheld_receipt_only = receiptsB.Except(receiptsA)
            });
        }
        using var file = File.Create(output);
        JsonSerializer.Serialize(file,new {
            rules = SourceIdentity.Sha256, through_month=throughMonth,
            region_fields = new[]{"people","grain","silver","total_produced","total_consumed","total_tax_remitted",
                "total_migration_in","total_migration_out","public_works","able_workers"},
            trajectory
        });
    }
}
