using System.Text.Json;
using MingMo.Core;

// Read actual opening and closing balances of the same holders in a restored World.
// Cash earmarks and inventory costs are annotations on existing assets.
internal static class EarnedHolderLedgers
{
    internal static void Write(string saved, string output)
    {
        string input = File.ReadAllText(saved).Trim();
        var world = Game.Restore(input);
        if (world.Save() != input)
            throw new InvalidDataException("Restored source save differs");
        var state = world.State;
        var entries = new List<object>();
        foreach (var batch in state.Batches.Values)
        {
            var close = state.Batches.TryGetValue(batch.Month + 1, out var following)
                ? following.OpeningBalances : state.Accounts;
            var entriesThisMonth = batch.Facts.TryGetValue("settlement", out var settlement)
                ? settlement : new List<Fact>();
            foreach (var account in close.Values)
            {
                var prior = batch.OpeningBalances[account.Id];
                bool worker = account.Id.StartsWith("wage:", StringComparison.Ordinal);
                bool merchant = account.Id.EndsWith(":port_merchants", StringComparison.Ordinal);
                bool ordinary = batch.Regions.ContainsKey(account.Id);
                if (!worker && !merchant && !ordinary) continue;
                if (worker)
                {
                    long wages = entriesThisMonth.Where(f => f.Topic == "private_wage_settled" && f.S("recipient") == account.Id)
                        .Sum(f => f.N("paid_silver"));
                    var purchases = entriesThisMonth.Where(f => f.Topic == "worker_food_purchased" && f.S("buyer") == account.Id).ToList();
                    long consumed = entriesThisMonth.Where(f => f.Topic == "worker_food_consumed" && f.Subject == account.Location)
                        .Sum(f => f.N("grain"));
                    if (account.People != 0 || prior.Silver + wages - purchases.Sum(f => f.N("silver")) != account.Silver ||
                        prior.Grain + purchases.Sum(f => f.N("grain")) - consumed != account.Grain)
                        throw new InvalidDataException("Group cash, grain or population fails native reconciliation");
                }
                var balances = account.Numbers.Where(p => p.Key.StartsWith("commercial_proceeds/", StringComparison.Ordinal) ||
                    p.Key.StartsWith("cotton_proceeds/", StringComparison.Ordinal) || p.Key.StartsWith("merchandise/", StringComparison.Ordinal) ||
                    p.Key == "unrecovered_commercial_loss").ToDictionary(p => p.Key, p => p.Value);
                if (!worker && !merchant && balances.Count == 0) continue;
                entries.Add(new { month = batch.Month, id = account.Id, group = worker, account.Location,
                    opening_silver = prior.Silver, closing_silver = account.Silver,
                    opening_grain = prior.Grain, closing_grain = account.Grain, account.WorkingCapital, balances });
            }
        }
        using var file = new FileStream(output, FileMode.CreateNew);
        JsonSerializer.Serialize(file, new { rules = SourceIdentity.Sha256, state = world.StateHash(), restore_exact = true, entries });
    }
}
