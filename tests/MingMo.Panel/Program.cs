// Private evidence collector. No inputs are submitted once the game starts.
// Serialize the current write set synchronously while advancement is stopped.
// Never request World.State, Save(), or the full batch history. Read opening field names solely for coverage.
using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using MingMo.Core;

var scenario = args[0];
var seed = long.Parse(args[1]);
var days = int.Parse(args[2]);
int end = scenario == "recovery" ? 1627 : 1628;
var request = new WorldOptions { StartYear = 1627, Seed = seed, Shock = scenario != "normal" };
if (request.Shock)
{
    if (scenario is not ("pressure" or "buffer" or "recovery"))
        throw new ArgumentException("Unknown pressure case");
    request.Parameters.Add("panel/huai_v1", new Record { Numbers = {
        ["through_year"] = end, ["stored"] = scenario == "buffer" ? 81 : 0
    }});
}
bool whole = bool.Parse(args[5]), fixedReserve = bool.Parse(args[6]);
if (fixedReserve)
    request.Parameters.Add("v5/grain/horizon", new Record { Numbers = { ["enabled"] = 0 } });
if (args.Length>7 && args[7]!="-")
    request.Parameters.Add(World.RationPacing, new Record { Numbers={["max_defer_bp"]=long.Parse(args[7])} });
for (int i=8; i<args.Length; i++)
{
    var edge = args[i].Split(':');
    if (edge.Length != 3 || !int.TryParse(edge[2],out var travel))
        throw new ArgumentException("Expected source:downstream:days");
    request.Parameters.Add("v5/reach/"+edge[0], new Record {
        Text={["downstream"]=edge[1]}, Numbers={["travel_days"]=travel}
    });
}
if (whole)
    request = MingMo.Core.Continuity.WholeWorld.Prepare(request);
var startingGrain = Geography.Create(Game.PrepareNewOptions(request, Game.WorldBaseline))
    .Regions.ToDictionary(x => x.Key, x => x.Value.Grain);
if (args[4] != "-")
    request.Parameters.Add("v5/opening/carry", new Record {
        Numbers = { ["yield_bp"] = int.Parse(args[4]) },
        Text = { ["basis"] = "synthetic_prior_cycle" }
    });
var options = Game.PrepareNewOptions(request, Game.WorldBaseline);
var world = Game.OpenNew(request, Game.WorldBaseline);
const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
// Tests alone may read the internal ledger. Take no reference across an advance.
var stateField = typeof(World).GetField("state", Private);
var opening = (Opening)typeof(World).GetField("opening", Private).GetValue(world);
var config = (string)typeof(World).GetField("configHash", Private).GetValue(world);
var templates = opening.HistoryTemplates.Where(x => x.Key.StartsWith("panel/", StringComparison.Ordinal))
    .ToDictionary(x => x.Key, x => x.Value);
if (templates.Count != (request.Shock ? (end - 1626)*2 : 0))
    throw new InvalidDataException("Missing panel/huai_v1 pressure hooks. Refusing a placebo run.");
var header = new {
    scenario, whole, fixedReserve, source = SourceIdentity.Sha256, config, baseline = Game.WorldBaseline, templates,
    regions = opening.Regions, basins = opening.Basins, routes = opening.Routes,
    irrigationTurns = true,
    householdReviews = !fixedReserve && !request.Parameters.ContainsKey(World.RationPacing),
    reliefLedger = world.Conservation().Numbers.ContainsKey("food_relief_silver"),
    opening.Version, opening.StartMonth, startingGrain, grainBasis = opening.Metadata.S("grain_basis")
};
var json = new JsonSerializerOptions { IncludeFields = true };
using var output = new GZipStream(File.Create(args[3]), CompressionLevel.Fastest);
WorldState Current() => (WorldState)stateField.GetValue(world);
var previousPost = new HashSet<string>();
var settled = new HashSet<string>();
for (int day = 0; day <= days; ++day)
{
    // Compare the actual working accounts with the immutable dawn. Record
    // only changed balances. Bracket orders, meals and contract reservations
    // daily, plus earlier postings on diagnostic and month-close days. Do not copy the advancing history.
    var cuts = new List<object>();
    var basinLedger = new Dictionary<string,object>();
    if (day > 0)
    {
        var dawn = Current().Accounts;
        int[] times = day % 30 == 0 || day is 1 or 2 or 31 or 45 or 181
            ? [25199, 25200, 32399, 32400, 35999, 36000, 43199, 43200, 50399, 50400, 61199, 61200, 86399]
            : [35999, 36000, 43199, 43200, 50399, 50400, 61199, 61200, 86399];
        foreach (int second in times)
        {
            long clock = (day - 1L) * World.SecondsPerDay + second;
            world.AdvanceToSecond(clock);
            var live = Current();
            if (world.ElapsedSeconds != clock || live.Day != day - 1 ||
                world.OpenDayPhase != day || live.Accounts.Count != dawn.Count)
                throw new InvalidDataException($"Wrong working cut {day}/{second}");
            var changes = new Dictionary<string, object>();
            foreach (var (id, a) in live.Accounts)
            {
                var old = dawn[id];
                if (a.People != old.People || a.Grain != old.Grain ||
                    a.Silver != old.Silver || a.Cloth != old.Cloth ||
                    a.SectorStock.GetValueOrDefault("fish") != old.SectorStock.GetValueOrDefault("fish") ||
                    a.SectorStock.GetValueOrDefault("livestock") != old.SectorStock.GetValueOrDefault("livestock") ||
                    a.SectorStock.GetValueOrDefault("timber") != old.SectorStock.GetValueOrDefault("timber") ||
                    a.SectorStock.GetValueOrDefault("salt") != old.SectorStock.GetValueOrDefault("salt") ||
                    a.N("v5/food_relief_silver") != old.N("v5/food_relief_silver") ||
                    a.N("v5/food_relief_grain") != old.N("v5/food_relief_grain"))
                    changes.Add(id, new { a.People, a.Grain, a.Silver, a.Cloth,
                        timber = a.SectorStock.GetValueOrDefault("timber"),
                        fish = a.SectorStock.GetValueOrDefault("fish"),
                        livestock = a.SectorStock.GetValueOrDefault("livestock"),
                        salt = a.SectorStock.GetValueOrDefault("salt"),
                        relief_silver = a.N("v5/food_relief_silver"), relief_grain = a.N("v5/food_relief_grain") });
            }
            cuts.Add(new { second, changes });
        }
    }
    // The final cut follows the field posting. Preserve cumulative monthly
    // dispatches and arrivals before the closing batch retires the window.
    if (day>0)
    {
        var water = Current().Domains["environment"].Rows;
        foreach (var id in opening.Basins.Keys)
        {
            var a = water["daily_basin/"+id];
            basinLedger.Add(id,new { incoming=a.N("incoming"),outflow=a.N("outflow"),
                opening=a.N("opening_water"),closing=a.N("closing_water"),recharge=a.N("recharge"),
                evaporation=a.N("evaporation"),pressure=a.N("pressure_loss"),
                irrigation=a.N("irrigation"),released=a.N("released"),spill=a.N("spill") });
        }
    }
    world.AdvanceTo(day);
    var s = Current();
    if (world.OpenDayPhase != 0 || s.Day != day || s.Month != day / 30 || s.Interventions.Count != 0)
        throw new InvalidDataException($"Not an autonomous closed day {day}");
    bool cutoff = day > 0 && day % 30 == 0;
    var b = cutoff ? s.Batches[s.Month] : null;
    var env = s.Domains["environment"].Rows;
    var bags = s.Domains[World.DayFrame].Rows
        .Where(x => x.Key.StartsWith("post/bag/", StringComparison.Ordinal))
        .SelectMany(x => x.Value.Refs).ToHashSet();
    var arrivedMail = previousPost.Except(bags).ToDictionary(id => id, id => {
        var note = s.SignalPools[id];
        var v = note.Values;
        return new {
            note.Status, note.ReceivedMonth, sent = v.N("post_sent_day"),
            arrived = v.N("post_arrived_day"), received = v.N("post_received_day"),
            readable = v.N("post_readable_day")
        };
    });
    previousPost = bags;
    var snapshot = new {
        cuts, basinLedger, arrivedMail, assets = s.Assets,
        census = opening.Regions.Keys.ToDictionary(id => id, id => {
            var family = env["social/"+id];
            return new { people = family.N("observed_people"), dependents = family.N("dependents") };
        }),
        // Compact age bands stay independent from the monthly register.
        ages = env.Where(x => x.Key.StartsWith("social_age/", StringComparison.Ordinal))
            .GroupBy(x => x.Value.S("region")).ToDictionary(g => g.Key, g => g.Select(x => {
                var n = x.Value;
                return new[] { n.N("count"), n.N("birth_day"), n.N("opening_age_band"), n.N("age_arrival_day"),
                    n.N("maturity_months"), n.N("first_maturity_day"), n.N("mature_day"), n.N("due_month") };
            })),
        // Last included second, before the following midnight.
        date = MingMo.Core.Continuity.HistoricalCalendar.ReadRecord(opening,
            Math.Max(0, world.ElapsedSeconds - 1)).S("gregorian_date"),
        known_pending = s.Known.Values.Where(o => bags.Contains(o.Id)).Select(o => o.Id),
        arrivals = s.FlowPools.Where(x => x.Value.Status == "settled" && settled.Add(x.Key))
            .ToDictionary(x => x.Key, x => x.Value), pool_count = s.FlowPools.Count,
        day, header = day == 0 ? header : null, options = day == 0 ? options : null,
        frame = s.Domains[World.DayFrame].Rows,
        water = env.Where(x => x.Key == "water_totals" || x.Key.StartsWith("basin/", StringComparison.Ordinal) ||
                      x.Key.StartsWith("region/", StringComparison.Ordinal) || x.Key.StartsWith("daily_trip/", StringComparison.Ordinal))
            .ToDictionary(x => x.Key, x => x.Value.Numbers),
        accounts = s.Accounts.ToDictionary(x => x.Key, x => {
            var a = x.Value;
            return new {
                a.Location, a.People, a.Grain, a.Silver, a.IndustryFoodProduced, locked = a.N("employment_locked_silver"),
                relief_silver = a.N("v5/food_relief_silver"), relief_grain = a.N("v5/food_relief_grain"),
                relief_today = a.N("v5/relief_issued_today"), relief_total = a.N("v5/relief_issued_total"),
                a.Fiber, a.BastFiber, a.Yarn, a.Cloth, a.SectorStock,
                a.Births, a.Deaths, a.MigrationIn, a.MigrationOut, a.Produced, a.Consumed, a.ProvisionConsumed,
                a.FiberProduced, a.FiberUsed, a.BastFiberProduced, a.BastFiberUsed,
                a.YarnProduced, a.YarnUsed, a.ClothProduced, a.ClothUsed
            };
        }),
        batch = b == null ? null : new {
            b.Id, b.Month, b.Year, b.MonthOfYear, b.PostedFlows, b.SettledFlows,
            b.Regions, b.Industry, b.Provisions, b.Facts, b.Policies, b.Land
        },
        modifiers = cutoff ? s.Modifiers : null,
        pending = s.FlowPools.Where(x => x.Value.Status == "in_transit")
            .ToDictionary(x => x.Key, x => x.Value),
        settled = cutoff ? b.SettledFlows.ToDictionary(id => id, id => s.FlowPools[id]) : null,
        warehouse = s.Domains["public"].Rows.Keys
            .Where(k => k.StartsWith("repair_delivery/", StringComparison.Ordinal))
    };
    JsonSerializer.Serialize(output, snapshot, json);
    output.WriteByte(10);
}
