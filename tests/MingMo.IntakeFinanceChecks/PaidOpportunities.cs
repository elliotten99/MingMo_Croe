using System.Text.Json;
using MingMo.Core;

// Inspect physical and ownership constraints from the frozen regional opening of
// each batch. No intervention, price, worker, message or wage offer is created.
internal static class PaidOpportunities
{
    public static void Write(string savePath, string output)
    {
        string save = File.ReadAllText(savePath);
        World world = Game.Restore(save);
        var options = WorldSave.ReadOptions(save);
        if (options.Parameters["private_employment"].N("enabled") != 1 || world.Save() != save)
            throw new InvalidDataException("Expected a matching native paid-work checkpoint");
        var state = world.State;
        var map = Geography.Create(options);
        var rows = new List<object>();
        const string prefix = "cotton_proceeds/";
        foreach (var batch in state.Batches.Values)
        {
            foreach (var rid in map.Regions.Keys)
            {
                var a = batch.OpeningBalances[rid];
                var stock = a.Numbers.Where(x => x.Key.StartsWith(prefix, StringComparison.Ordinal)).ToArray();
                long earned = 0;
                foreach (var entry in stock)
                {
                    var receipt = state.SignalPools[entry.Key.Substring(prefix.Length)];
                    if (receipt.Recipient != "region:" + rid || receipt.Topic != "fiber_paid" || entry.Value <= 0)
                        throw new InvalidDataException("A stock of earned cotton income has an invalid source");
                    if (receipt.Status == "received" && receipt.ReceivedMonth < batch.Month)
                        earned = checked(earned + entry.Value);
                }
                var regional = batch.Regions[rid];
                var choice = batch.Facts["environment"].Single(f => f.Topic == "private_wage_labor_available" && f.Subject == rid);
                long people = checked(a.People + regional.Births - regional.Deaths);
                long need = people == 0 ? 0 : 1 + (people - 1) / 160;
                var pay = batch.Facts.TryGetValue("settlement", out var settled)
                    ? settled.SingleOrDefault(f => f.Topic == "private_wage_settled" && f.Subject == rid) : null;
                rows.Add(new {
                    month = batch.Month, region = rid, population = people, willing = choice.N("workers"), frames = map.Regions[rid].N("textile_frames"),
                    old_cotton = a.Fiber, physical_spinning_inputs = a.Fiber > 0 && regional.NonfarmWorkers > 0,
                    cloth_deficit = Math.Max(0, need - a.Cloth), yarn_deficit = Math.Max(0, need + Math.Max(0, need - a.Cloth) - a.Yarn),
                    cash = a.Silver, input_loan = a.WorkingCapital, known_earned_cash = earned, unspent_cotton_cash = stock.Sum(x => x.Value),
                    positive_receipt_buckets = stock.Length, paid = pay?.N("paid_silver") ?? 0,
                    sheltered = choice.N("housing_secure"), food_secure = choice.N("food_secure")
                });
            }
        }
        using var stream = new FileStream(output, FileMode.CreateNew);
        JsonSerializer.Serialize(stream, new {rules=SourceIdentity.Sha256, final_state=world.StateHash(), restored_save_bytes_equal=true, rows});
    }
}
