using System.IO.Compression;
using System.Text.Json;
using MingMo.Core;
using MingMo.Core.Continuity;

if (args.Length != 4 || !int.TryParse(args[0], out int mask) || !long.TryParse(args[1], out long seed) ||
    !int.TryParse(args[2], out int days) || days < 0 || days > int.MaxValue / 30)
    throw new ArgumentException("Expected MASK SEED DAYS OUT.jsonl.gz");
var request = WholeWorld.Prepare(new WorldOptions { StartYear = 1627, Seed = seed, Shock = true });
request.Parameters.Add("panel/compound_v1", new Record { Numbers = { ["mask"] = mask } });
var opening = Geography.Create(request);
var world = Game.Open(request);
var probe = new Probe(world);
string config = probe.Config;
using var output = new GZipStream(File.Open(args[3], FileMode.CreateNew), CompressionLevel.Fastest);
for (int day = 0; day <= days; day++)
{
    world.AdvanceTo(day);
    var s = probe.Current;
    if (world.OpenDayPhase != 0 || s.Day != day || s.Month != day / 30 || s.Interventions.Count != 0 ||
        world.ElapsedSeconds != day * (long)World.SecondsPerDay)
        throw new InvalidDataException($"Not an autonomous closed day {day}");
    // Full pre-exposure business state, including names, orders and batches.
    // Configuration and checkpoint tokens are outside WorldState.
    string fingerprint = day <= 30 ? Probe.Fingerprint(s) : "";
    string date = HistoricalCalendar.ReadRecord(opening, Math.Max(0, world.ElapsedSeconds - 1)).S("gregorian_date");
    var frame = s.Domains[World.DayFrame].Rows;
    var regions = opening.Regions.ToDictionary(entry => entry.Key, entry =>
    {
        var a = s.Accounts[entry.Key];
        var food = world.ReadDailyHouseholdRation(entry.Key);
        var local = frame["local/" + entry.Key];
        if (day > 0 && (food.N("day") != day || food.N("need") != local.N("need") ||
            food.N("consumed") != local.N("eaten")))
            throw new InvalidDataException($"Missing meal receipt {day}/{entry.Key}");
        return new {
            opening = entry.Value.People, monthly = entry.Value.NeedPerMonth,
            opened = local.N("opened_people", a.People), people = a.People,
            births = a.Births, deaths = a.Deaths, incoming = a.MigrationIn, outgoing = a.MigrationOut,
            grain = a.Grain, silver = a.Silver, need = food?.N("need") ?? 0,
            consumed = food?.N("consumed") ?? 0, shortfall = food?.N("shortfall") ?? 0,
            substitute = food == null ? 0 : food.N("garden_grain") + food.N("fresh_fish") +
                food.N("salted_fish") + food.N("meat")
        };
    });
    // One party meal per lead, even on the arrival day. A new dispatch
    // consumed its last local meal today and starts passage food tomorrow.
    var passage = frame.Where(p => p.Key.StartsWith("freight/", StringComparison.Ordinal) &&
        p.Value.S("kind") == "migration" && p.Key == "freight/" + p.Value.S("passage_lead") &&
        (p.Value.N("arrived_day") == 0 || p.Value.N("arrived_day") == day)).Select(p =>
    {
        var r = p.Value;
        var f = s.FlowPools[r.S("passage_lead")];
        return new { id = f.Id, origin = f.Origin, destination = f.Destination,
            sent = r.N("sent_day"), arrived = r.N("arrived_day"), people = r.N("passage_group"),
            carry = r.N("passage_carry"), scale = r.N("passage_scale"),
            need = r.N("passage_need"), consumed = r.N("passage_eaten"),
            passage_shortfall = r.N("passage_uncovered") };
    }).ToArray();
    foreach (var p in passage)
    {
        var region = opening.Regions[p.origin];
        long accrued = checked((day - p.sent) * p.people * region.NeedPerMonth);
        if (p.scale != 30 * region.People || accrued % p.scale != p.carry ||
            p.need != p.consumed + p.passage_shortfall)
            throw new InvalidDataException($"Invalid passage meal {day}/{p.id}");
    }
    long transit = s.FlowPools.Values.Where(f => f.Kind == "migration" && f.Status == "in_transit").Sum(f => f.People);
    if (transit != passage.Where(p => p.arrived == 0).Sum(p => p.people))
        throw new InvalidDataException($"Unaccounted passenger on day {day}");
    var evidence = Probe.Read(s);
    var hits = new {
        climate = evidence.climate?.lost ?? 0,
        credit = evidence.credit.Sum(c => c.before - c.after),
        migration = evidence.migration == null ? 0 : evidence.migration.before - evidence.migration.after,
        office = evidence.office.Length
    };
    JsonSerializer.Serialize(output, new { day, date, mask, seed, source = SourceIdentity.Sha256,
        config, fingerprint, regions, transit, passage, evidence, hits, events=probe.Events(s,evidence) });
    output.WriteByte(10);
}
