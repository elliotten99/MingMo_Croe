using System.Text.Json;
using MingMo.Core;
using MingMo.Core.Continuity;
using MingMo.Core.Spatial;
using static MingMo.WorldFrame.Codec;

namespace MingMo.WorldFrame;

// Detached research views. Nothing in the observer is passed to a decision rule.
public sealed partial class WorldSession
{
    const string Huai = "panel/huai_v1";

    public static WorldSession Experiment(int year, long seed, string factor, int value)
    {
        var o = new WorldOptions { StartYear = year, Seed = seed };
        switch (factor)
        {
            case "pacing" when value is >= 0 and <= 10000:
                o.Parameters[World.RationPacing] = new Record { Numbers = { ["max_defer_bp"] = value } };
                break;
            case "storage" when year == 1627 && value is >= 0 and <= 81:
                o.Shock = true;
                o.Parameters[Huai] = new Record { Numbers = { ["through_year"] = 1628, ["stored"] = value } };
                break;
            default: throw new ArgumentException("不支持这个实验或参数范围。");
        }
        return new WorldSession(o, null, Array.Empty<Step>());
    }

    static WorldOptions PrepareOpening(WorldOptions requested)
    {
        var raw = new WorldOptions { StartYear = requested.StartYear, Seed = requested.Seed };
        if (requested.Parameters.TryGetValue(World.RationPacing, out var pace))
            raw.Parameters.Add(World.RationPacing, pace);
        else if (requested.Parameters.TryGetValue(Huai, out var huai))
        {
            raw.Parameters.Add(Huai, huai);
            raw.Shock = true;
        }
        return WholeWorld.Prepare(raw);
    }

    public (int Year, long Seed, string Factor, int Value) Settings()
    {
        var options = Manifest.GetProperty("identity").GetProperty("options").GetProperty("Parameters");
        if (options.TryGetProperty(World.RationPacing, out var pace))
            return (opening.StartYear,opening.Seed,"pacing",pace.GetProperty("Numbers").GetProperty("max_defer_bp").GetInt32());
        if (options.TryGetProperty(Huai, out var huai))
            return (opening.StartYear,opening.Seed,"storage",huai.GetProperty("Numbers").GetProperty("stored").GetInt32());
        return (opening.StartYear,opening.Seed,"",0);
    }

    public JsonElement Places()
    {
        lock (gate)
        {
            var map = Published.ReadWorldMap().Rows;
            var sites = map.Where(r => r.Key.StartsWith("site/",StringComparison.Ordinal)).Select(r => new {
                id = r.Key[5..], label = r.Value.S("label"), group = r.Value.S("group"), role = r.Value.S("role"),
                lon = r.Value.Numbers["lon_e5"] / 1e5, lat = r.Value.Numbers["lat_e5"] / 1e5,
                basis = r.Value.S("basis")
            });
            var lines = map.Where(r => r.Key.StartsWith("segment/",StringComparison.Ordinal)).Select(r => new {
                id = r.Key, a = r.Value.S("a"), b = r.Value.S("b"), mode = r.Value.S("ab_mode")
            });
            return Pack(new { sites, lines,
                polities = opening.Polities.ToDictionary(p => p.Key,p => p.Value.Label),
                regions = Manifest.GetProperty("regions") });
        }
    }

    public static JsonElement Terrain()
    {
        const int west = 95, south = 15;
        var cells = new List<int>();
        for (int y = 0; y < TerrainGrid.Height; ++y)
        for (int x = 0; x < TerrainGrid.Width; ++x)
        {
            var cell = TerrainGrid.Read(west * 100000 + x * TerrainGrid.StepE5, south * 100000 + y * TerrainGrid.StepE5);
            cells.Add((int)cell.N("land_bp"));
            cells.Add((int)cell.N("mean_m"));
        }
        return Pack(new { west, south, width = TerrainGrid.Width, height = TerrainGrid.Height,
            step = TerrainGrid.StepE5 / 1e5, cells });
    }

    public JsonElement Observe()
    {
        lock (gate)
        {
            var world = Published;
            var timeline = world.ReadWorldTime().Rows;
            var map = world.ReadWorldMap().Rows;
            var closed = world.ReadWorldDay().Rows;
            var regions = opening.Regions.Keys.ToDictionary(id => id, id => {
                var place = map["region/" + id];
                var local = closed["local/" + id];
                // On an open day only publish finished work as yesterday's.
                long? Last(string group, string key)
                {
                    if (world.Day == 0 || !closed.TryGetValue(group + "/" + id, out var r) ||
                        r.N("day",-1) != world.Day || !r.Numbers.TryGetValue(key, out var n)) return null;
                    return n;
                }
                long? Now(string group, string key) => timeline.TryGetValue(group + "/" + id, out var row) &&
                    row.Numbers.TryGetValue(key,out var n) ? n : null;
                return new {
                    people = place.Numbers["people"], grain = place.Numbers["grain"], silver = place.Numbers["silver"],
                    cloth = place.Numbers["cloth"], fiber = place.Numbers["fiber"], yarn = place.Numbers["yarn"],
                    controller = place.S("controller"), collector = place.S("collector"), basin = place.S("basin"),
                    soil = Now("region","soil_water"), basinWater = Now("region","basin_water"),
                    fieldDay = Now("region","field_day"), waterNeed = Now("region","water_need"),
                    waterUsed = Now("region","water_used"), canal = Now("region","canal_capacity"),
                    choice = world.Day > 0 ? local.S("house_choice") : null,
                    need = Last("local","need"), eaten = Last("local","eaten"),
                    care = Last("local","house_care_hold"), capacity = Last("local","house_work_cap"),
                    working = Last("local","prod_farm"), births = Last("vital","births"), deaths = Last("vital","deaths"),
                    arrived = Last("settlement","arrived"), left = Last("settlement","departed"),
                    fieldSeconds = Last("settlement","field_seconds"), shopSeconds = Last("settlement","shop_seconds"),
                    grainReceived = Last("settlement","grain_received"), students = Last("teaching","students"),
                    service = Last("administration","present"), mutual = Last("mutual","today")
                };
            });
            var links = map.Where(r => r.Key.StartsWith("edge/", StringComparison.Ordinal)).Select(r => {
                var row = r.Value;
                var shared = map["corridor/" + row.S("corridor")];
                return new {
                    id = r.Key[5..], from = row.S("origin"), to = row.S("destination"), segments = row.Refs,
                    disrupted = row.Numbers["disrupted"] != 0, days = row.Numbers["service_days"],
                    corridor = row.S("corridor"), used = shared.Numbers["booked_at_close"],
                    capacity = shared.Numbers["base_capacity"], bonus = row.Numbers["capacity_bonus"]
                };
            });
            return Pack(new { day = world.Day, second = world.ElapsedSeconds, revision = current.Checksum,
                calendar = timeline["calendar"].Text, season = timeline["season"].Numbers,
                clock = timeline["clock"].Numbers, totals = world.Conservation().Numbers, regions, links });
        }
    }

    public JsonElement? LastPeriod()
    {
        lock (gate)
        {
            var w = Published;
            if (w.Day < 30) return null;
            var state = w.State;
            var b = state.Batches[state.Month];
            var flows = state.FlowPools.Values.Where(x => x.StartMonth <= b.Month &&
                (x.Status == "in_transit" || x.SettledMonth == b.Month || x.StartMonth == b.Month))
                .Select(x => new {
                    id=x.Id, kind=x.Kind, from=x.Origin, to=x.Destination, stage=x.Status,
                    posted=x.StartMonth, settled=x.SettledMonth, route=x.Route,
                    people=x.People, silver=x.Silver, grain=x.Grain, fiber=x.Fiber, purpose=x.Purpose
                });
            var duties = b.Facts.Values.SelectMany(fs => fs).Where(f => f.Topic == "service_shifts").Select(f => {
                var account = state.ServiceAccounts[f.Basis];
                return new { home=account.Region, target=account.Target, polity=account.Polity,
                    served=f.Numbers["worked_days"], missing=f.Numbers["unfilled_days"] };
            });
            var orders = state.SignalPools.Values.Where(x => x.Topic == "civil_levy_order" &&
                x.SourceMonth == b.Month).Select(x => {
                var source = state.SignalPools[x.Values.Refs.Single()];
                return new { actor=x.Source, recipient=x.Recipient, status=x.Status,
                    reportDay=source.SourceMonth*30, received=source.Values.N("post_received_day"),
                    readable=source.Values.N("post_readable_day"), sent=x.Values.N("post_sent_day") };
            });
            return Pack(new { day=b.CutoffExclusive, flows, duties, orders,
                production=b.Regions.ToDictionary(x => x.Key, x => x.Value.Produced) });
        }
    }
}
