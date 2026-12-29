using System.Text.Json;
using MingMo.Core;
using static MingMo.WorldFrame.Codec;
using static MingMo.WorldFrame.Composition;

namespace MingMo.WorldFrame;

// Only this adapter sees mutable native snapshots. Required fields are indexed,
// sparse fields and optional ledgers stay nullable. No defaults for missing facts.
internal static class Sources
{
    internal static readonly Port[] Ports = {
        new("clock", 1, Cadence.Day), new("land", 2, Cadence.Day),
        new("households", 1, Cadence.Day), new("work", 1, Cadence.Day),
        new("community", 1, Cadence.Day), new("batch", 1, Cadence.Period),
        new("exchange", 1, Cadence.Period), new("authority", 1, Cadence.Period)
    };

    public static Dictionary<string, JsonElement> Read(World w, Opening opening, DomainState prior,
        DomainState current, Record receipt)
    {
        int day = w.Day;
        var rows = current.Rows;
        var ids = opening.Regions.Keys;
        Require(w.OpenDayPhase == 0 && receipt.Numbers["day"] == day &&
            receipt.Numbers["at"] == w.ElapsedSeconds && receipt.Numbers["period"] == day / 30 &&
            receipt.Text["day_chain"] == rows["clock"].Text["chain"] &&
            rows.Keys.Count(k => k.StartsWith("local/", StringComparison.Ordinal)) == ids.Count,
            $"D{day} clock or geography drift");
        Record At(string group, string id)
        {
            var r = rows[group + "/" + id];
            Require(r.Numbers["day"] == day, $"D{day} stale {group}/{id}");
            return r;
        }
        static long? Optional(Record r, string key) => r.Numbers.TryGetValue(key, out var value) ? value : null;
        JsonElement PerRegion(Func<string, object> view) => Pack(ids.ToDictionary(id => id, view, StringComparer.Ordinal));
        var data = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        data.Add("clock", Pack(receipt));
        data.Add("land", PerRegion(id => {
            var n = At("local", id).Numbers;
            var spec = opening.Regions[id];
            var resource = spec.N("sector_enabled") != 0 ? At("resource", id) : null;
            return new {
                spec.Basin, priorSoil = Optional(prior.Rows["local/" + id], "soil_water"),
                soil = n["soil_water"], need = n["water_need"], used = n["water_used"],
                sent = n["water_sent"], arrived = n["water_arrived"], shortage = n["water_shortfall"],
                advanceWarning = n["advance_warning"], weatherLoss = Optional(rows["local/" + id], "weather_farm_lost"),
                moisture = resource?.Numbers["moisture"],
                stocks = resource?.Numbers.Where(p => p.Key.StartsWith("standing/", StringComparison.Ordinal))
                    .ToDictionary(p => p.Key, p => p.Value),
                // ResourceClock.Settle uses sparse cumulative "taken/" counters.
                // Only their delta at a business close belongs to this delivery.
                extracted = day % 30 != 0 || resource == null ? null : resource.Numbers.Keys
                    .Where(k => k.StartsWith("standing/", StringComparison.Ordinal)).Select(k => k["standing/".Length..])
                    .ToDictionary(k => k, k => resource.N("taken/" + k) - prior.Rows["resource/" + id].N("taken/" + k)),
                soilStock = At("soil", id).Numbers["stock"]
            };
        }));
        data.Add("households", PerRegion(id => {
            var previous = prior.Rows["local/" + id].Numbers;
            var n = At("local", id).Numbers;
            var life = At("vital", id).Numbers;
            var place = At("settlement", id).Numbers;
            var ration = w.ReadDailyHouseholdRation(id);
            Require(ration != null && ration.Numbers["day"] == day && ration.Subject == id &&
                    ration.Numbers["consumed"] == n["eaten"] && ration.Numbers["need"] == n["need"],
                    $"D{day} {id} missing or unmatched ration");
            return new {
                priorPeople = previous["closed_people"], priorGrain = previous["closing_grain"],
                opened = n["opened_people"], people = n["closed_people"], resident = place["people"],
                openingGrain = n["opening_grain"], grain = n["closing_grain"],
                births = life["births"], deaths = life["deaths"], inwards = place["arrived"], outwards = place["departed"],
                riskBp = life["risk_bp"], riskInputDay = life["ration_day"], ration,
                care = n["house_care_hold"], capacity = n["house_work_cap"], fullLimit = n["house_full_limit"]
            };
        }));
        data.Add("work", PerRegion(id => {
            var n = At("local", id).Numbers;
            var a = At("settlement", id).Numbers;
            return new {
                preparation = n["prod_prep"], farm = n["prod_farm"],
                fieldSeconds = a["field_seconds"], shopSeconds = a["shop_seconds"],
                grainPosted = day % 30 == 0 ? (long?)n["prod_grain_posted"] : null,
                cargo = a["cargo"], grainReceived = a["grain_received"], receipts = a["receipts"]
            };
        }));
        data.Add("community", PerRegion(id => {
            var kin = At("kin", id).Numbers;
            var school = At("teaching", id).Numbers;
            var desk = At("administration", id);
            return new {
                kinCare = kin["care"], formation = kin["formation"], teachers = school["teachers"],
                students = school["students"], mutual = At("mutual", id).Numbers["today"],
                assigned = desk.Numbers["assigned"], present = desk.Numbers["present"], free = desk.Numbers["free"],
                served = Optional(desk, "service_today"), debited = Optional(desk, "debited")
            };
        }));
        if (day % 30 == 0)
        {
            var state = w.State;
            var b = state.Batches[state.Month];
            Require(b.Month == day / 30 && b.CutoffExclusive == day &&
                b.PreviousBatch == (b.Month == 1 ? "opening" : state.Batches[b.Month - 1].Id) &&
                ids.SequenceEqual(b.Regions.Keys) && ids.SequenceEqual(state.Jurisdictions.Keys) &&
                receipt.Text.ContainsKey("batch"), $"D{day} incomplete national cut");
            var time = w.ReadWorldTime().Rows;
            data.Add("batch", Pack(new {
                b.Id, b.InputHash, b.PreviousBatch, b.Month, b.CutoffExclusive, b.Year, b.MonthOfYear,
                calendar = time["calendar"], nextSeason = time["season"],
                b.Regions, b.Industry, b.Land, b.Facts, b.Policies, b.Provisions,
                b.PostedFlows, b.SettledFlows, b.ReachedStatistics
            }));
            data.Add("exchange", Pack(new {
                state.FlowPools, state.SignalPools, state.Credits, state.RentClaims
            }));
            data.Add("authority", Pack(new {
                state.Jurisdictions, state.ServiceAccounts,
                treasuries = state.Accounts.Where(p => p.Key.StartsWith("treasury:", StringComparison.Ordinal))
                    .ToDictionary(p => p.Key, p => p.Value.Silver),
                compacts = rows.Where(p => p.Key.StartsWith("compact/", StringComparison.Ordinal))
                    .ToDictionary(p => p.Key, p => p.Value)
            }));
        }
        return data;
    }
}
