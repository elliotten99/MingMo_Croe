using System.Text.Json;
using MingMo.Core;

// The only intervention is withholding five reports on one district-to-cabinet channel.
// All purchasing, allocations, prices, capacity and settlements use Game.
internal static class Program
{
    private const string Place = "shuntian";
    private const string Treasury = "treasury:ming";
    private const int FirstReport = 46;
    private const int LastReport = 50;
    private const int LastMonth = 60;
    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true };

    private static void Require(bool test, string message)
    {
        if (!test) throw new InvalidOperationException(message);
    }

    private static void Write(string path, object value)
    {
        using var file = File.Create(path);
        JsonSerializer.Serialize(file, value, Json);
    }

    private static void Run(World world, bool withhold, string directory)
    {
        var inputs = new List<string>();
        for (int m = FirstReport; m <= LastReport; m++)
        {
            world.AdvanceTo(30 * m);
            if (!withhold) continue;
            var statistic = world.State.SignalPools.Values.Single(o => o.Topic == "regional_return" &&
                o.Source == "region:" + Place && o.Recipient == "polity:ming" && o.SourceMonth == m);
            Require(statistic.Status == "pending", "A district return was already delivered");
            world.WithholdStatistic(statistic.Id, "finance/readback/" + m);
            inputs.Add(statistic.Id);
        }
        world.AdvanceTo(30 * LastMonth);
        var s = world.State;
        var months = new List<object>();
        for (int m = FirstReport; m <= LastMonth; m++)
        {
            var b = s.Batches[m];
            var close = s.Batches.TryGetValue(m + 1, out var next) ? next.OpeningBalances : s.Accounts;
            var rank = b.Facts["polities"].SingleOrDefault(f => f.Subject == "ming" &&
                f.Topic == "cabinet_opportunity_rank" && f.S("region") == Place);
            if (rank != null)
            {
                var observed = s.SignalPools[rank.Basis];
                Require(observed.Status == "received" && observed.ReceivedMonth < m &&
                    observed.Source == "region:" + Place && observed.Recipient == "polity:ming",
                    "The cabinet used an unknown district return");
            }
            var ownOffer = s.SignalPools.Values.Single(o => o.Topic == "regional_offer" &&
                o.Source == "region:" + Place && o.Recipient == "region:jianghuai" && o.SourceMonth == m);
            var cabinet = b.Facts["polities"].Single(f => f.Topic == "aggregate_cabinet_plan" && f.Subject == "ming");
            var posted = b.PostedFlows.Select(id => s.FlowPools[id]).Where(InScope).ToArray();
            var arrived = b.SettledFlows.Select(id => s.FlowPools[id]).Where(InScope).ToArray();
            months.Add(new {
                month = m,
                opening_silver = b.OpeningBalances[Place].Silver, closing_silver = close[Place].Silver,
                opening_grain = b.OpeningBalances[Place].Grain, closing_grain = close[Place].Grain,
                closing_people = close[Place].People,
                gross_treasury = b.OpeningBalances[Treasury].Silver, authorized_budget = cabinet.N("budget"),
                need = ownOffer.Values.N("local_need"), buying_budget = ownOffer.Values.N("buying_budget"),
                housing_room = ownOffer.Values.N("housing_room"), offered_places = ownOffer.Values.N("host_places"),
                funding_rank = rank, posted, arrived,
                physical_in = close[Place].MigrationIn - b.OpeningBalances[Place].MigrationIn
            });
        }
        var closing = world.Conservation().Numbers;
        var save = world.Save();
        var reloaded = Game.Restore(save);
        Require(reloaded.Save() == save && reloaded.StateHash() == world.StateHash(), "Funding fork failed reload");
        string name = withhold ? "withheld" : "observed";
        File.WriteAllText(Path.Combine(directory, name + ".mms"), save);
        Write(Path.Combine(directory, name + ".json"), new {
            rules = SourceIdentity.Sha256, last_month = LastMonth, seed = 0, opening = 1627,
            inputs, final_state = world.StateHash(), reloaded = true, conservation = closing, months
        });
    }

    private static bool InScope(FlowPool pool) => pool.Origin == Place || pool.Destination == Place;

    public static void Main(string[] args)
    {
        if (args.Length == 3 && args[0] == "--earned-holder-ledgers")
        {
            EarnedHolderLedgers.Write(args[1], args[2]);
            return;
        }
        if (args.Length == 3 && args[0] == "--wage-opportunities")
        {
            PaidOpportunities.Write(args[1], args[2]);
            return;
        }
        if (args.Length == 6 && args[0] == "--admission-fork")
        {
            AdmissionFork.Write(args[1], args[2], args[3], int.Parse(args[4]), args[5]);
            return;
        }
        if (args.Length == 5 && args[0] == "--compact-window")
        {
            CompactWindow.Write(args[1], args[2], int.Parse(args[3]), args[4]);
            return;
        }
        if (args.Length == 4 && args[0] == "--hold-pending")
        {
            var fork = Game.Restore(File.ReadAllText(args[1]));
            var state = fork.State;
            if (!state.SignalPools.TryGetValue(args[2], out var pending) || pending.Status != "pending")
                throw new ArgumentException("The requested notice must still be pending in the supplied save.");
            fork.WithholdStatistic(pending.Id, "single-fork/" + pending.Id);
            string note = JsonSerializer.Serialize(new { source = SourceIdentity.Sha256, state.Month,
                pending.Id, pending.Topic, sender = pending.Source, recipient = pending.Recipient, pending.SourceMonth });
            string saved = fork.Save();
            using (var output = new StreamWriter(new FileStream(args[3], FileMode.CreateNew, FileAccess.Write)))
                output.Write(saved);
            Console.WriteLine(note);
            return;
        }
        if (args.Length == 4 && args[0] == "--follow")
        {
            FollowUp.Compare(args[1], int.Parse(args[2]), args[3]);
            return;
        }
        if (args.Length != 2 || Directory.Exists(args[1]))
            throw new ArgumentException("Provide a released opening-options save and a new output directory");
        // The supplied save provides opening settings only. We create, save, and
        // verify a new common M46 prefix under the runtime's actual rule identity.
        var options = WorldSave.ReadOptions(File.ReadAllText(args[0]).Trim());
        Require(options.Seed == 0 && options.StartYear == 1627 && !options.Details && !options.Shock &&
            options.Parameters["population_composition"].N("systematic_migration_sampling") == 1,
            "Expected the ordinary 1627 seed 0 cohort configuration");
        Directory.CreateDirectory(args[1]);
        var original = Game.Open(options);
        original.AdvanceTo(30 * FirstReport);
        string prefix = original.Save();
        File.WriteAllText(Path.Combine(args[1], "prefix.mms"), prefix);
        var alt = Game.Restore(prefix);
        Require(original.StateHash() == alt.StateHash(), "Unequal pre-intervention worlds");
        Run(original, false, args[1]);
        Run(alt, true, args[1]);
        Console.WriteLine("Both actual worlds completed, including same-version save replay.");
    }
}
