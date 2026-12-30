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
                var meal = world.ReadDailyHouseholdRation(id);
                var work = timeline["labour/" + id];
                var desk = closed.GetValueOrDefault("administration/" + id);
                var basin = timeline["basin/" + place.S("basin")];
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
                    soil = Now("region","soil_water"), basinWater = basin.Numbers["stored"],
                    basinCapacity = basin.Numbers["capacity"], nextWater = basin.Numbers["next_observation"],
                    waterArrived = Now("region","water_arrived"), waterGap = Now("region","water_shortfall"),
                    fieldDay = Now("region","field_day"), waterNeed = Now("region","water_need"),
                    waterUsed = Now("region","water_used"), canal = Now("region","canal_capacity"),
                    phase = work.S("state"), fieldState = work.S("farm_state"),
                    jobFarm = Now("labour","farm_seconds"), jobPrep = Now("labour","field_prep_seconds"),
                    jobShop = Now("labour","industry_seconds"), jobCarrier = Now("labour","carrier_seconds"),
                    stopped = Now("labour","weather_idle_seconds"),
                    planting = Now("sowing","area"), sownGrain = Now("sowing","cycle_seed"),
                    crop = world.Day == 0 ? null : local.S("prod_stage"),
                    meal = meal?.Numbers, foodFund = Now("relief","silver"), aidStore = Now("relief","grain"),
                    serviceStatus = desk?.S("status"), orderReceived = Last("administration","received_day"),
                    filed = Last("administration","verified"), remitted = Last("administration","debited"),
                    choice = world.Day > 0 ? local.S("house_choice") : null,
                    choiceDay = Last("local","house_choice_day"), careGap = Last("local","house_care_gap"),
                    riskDay = Last("vital","ration_day"), priorSoil = Last("resource","moisture"),
                    need = Last("local","need"), eaten = Last("local","eaten"),
                    care = Last("local","house_care_hold"), capacity = Last("local","house_work_cap"),
                    working = Last("local","prod_farm"), births = Last("vital","births"), deaths = Last("vital","deaths"),
                    arrived = Last("settlement","arrived"), left = Last("settlement","departed"),
                    fieldSeconds = Last("settlement","field_seconds"), shopSeconds = Last("settlement","shop_seconds"),
                    grainReceived = Last("settlement","grain_received"), students = Last("teaching","students"),
                    shippedLots = Last("settlement","cargo"), proceeds = Last("settlement","receipts"),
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
                clock = timeline["clock"].Numbers, totals = world.Conservation().Numbers, regions, links,
                transit = Traffic(timeline,closed), waters = WaterRoutes(timeline),
                arrivals = LocalBusiness(closed,world.Day),
                works = opening.Regions.Keys.Where(id => timeline.ContainsKey("works/canal/"+id))
                    .ToDictionary(id => id,id => timeline["works/canal/"+id].Numbers) });
        }
    }

    // Only journeys and handovers that have actually been published by the
    // native clock. Do not interpret a timetable or a reservation as a position.
    static long? Amount(Record r, string name) => r.Numbers.TryGetValue(name, out long n) ? n : null;

    static IEnumerable<object> Traffic(IDictionary<string,Record> time, IDictionary<string,Record> closed)
    {
        foreach (var (name,row) in time)
        {
            if (!name.StartsWith("route/",StringComparison.Ordinal)) continue;
            bool freight = name.StartsWith("route/freight/",StringComparison.Ordinal);
            bool granary = name.StartsWith("route/granary/",StringComparison.Ordinal);
            bool letter = row.Numbers.ContainsKey("messages");
            if (!freight && !granary && !letter) continue;
            if (granary && row.Refs.Count != 0) continue; // same freight as the native ticket
            if (freight && !closed.ContainsKey(name["route/".Length..])) continue;
            yield return new {
                category = freight ? "freight" : granary ? "order" : "post",
                kind = row.S("kind"), phase = row.S("stage"), state = row.S("state"),
                from = row.S("origin"), to = row.S("destination"),
                buyer = row.S("buyer"), seller = row.S("seller"), messages = Amount(row,"messages"),
                load = Amount(row,"load"), held = Amount(row,"escrow"), route = row.S("route"),
                start = row.S("segment_from"), end = row.S("segment_to"), waiting = row.S("waiting_site"),
                segmentTime = Amount(row,"segment_elapsed"), duration = Amount(row,"segment_duration"),
                started = Amount(row,"started"), lost = Amount(row,"stopped"), left = Amount(row,"remaining")
            };
        }
    }

    static IEnumerable<object> WaterRoutes(IDictionary<string,Record> time) =>
        time.Where(x=>x.Key.StartsWith("water/",StringComparison.Ordinal)).Select(x=>new {
            from=x.Value.S("source"), to=x.Value.S("destination"),
            volume=Amount(x.Value,"in_transit"), left=Amount(x.Value,"remaining")
        });

    static IEnumerable<object> LocalBusiness(IDictionary<string,Record> closed, int day) =>
        closed.Where(x=>x.Key.StartsWith("freight/",StringComparison.Ordinal) &&
            x.Value.N("arrived_day")==day && day>0).Select(x=>new {
                from=x.Value.S("origin"), to=x.Value.S("destination"), kind=x.Value.S("kind"),
                day, sent=Amount(x.Value,"sent_day"), load=Amount(x.Value,"load")
            });

    public JsonElement? LastPeriod()
    {
        lock (gate)
        {
            var w = Published;
            if (w.Day < 30) return null;
            var state = w.State;
            var b = state.Batches[state.Month];
            // A later arrival must not rewrite a past cut when resuming a save.
            var flows = state.FlowPools.Values.Where(x => x.StartMonth <= b.Month &&
                (x.SettledMonth == 0 || x.SettledMonth >= b.Month || x.StartMonth == b.Month))
                .Select(x => new {
                    id=x.Id, kind=x.Kind, from=x.Origin, to=x.Destination,
                    stage=x.SettledMonth>b.Month ? "in_transit" : x.Status,
                    posted=x.StartMonth, settled=x.SettledMonth>b.Month ? null : (int?)x.SettledMonth, route=x.Route,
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
                return new { actor=x.Source, recipient=x.Recipient,
                    reportDay=state.Batches.TryGetValue(source.SourceMonth,out var previous)
                        ? (long?)previous.CutoffExclusive : null,
                    received=Amount(source.Values,"post_received_day"),
                    readable=Amount(source.Values,"post_readable_day"), sent=Amount(x.Values,"post_sent_day") };
            });
            return Pack(new { day=b.CutoffExclusive, flows, duties, orders,
                production=b.Regions.ToDictionary(x => x.Key, x => x.Value.Produced) });
        }
    }
}
