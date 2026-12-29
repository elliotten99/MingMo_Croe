using System.Text.Json;
using static MingMo.WorldFrame.Composition;
using static MingMo.WorldFrame.Codec;

namespace MingMo.WorldFrame;

// Same-cut joins certify specific relations. A joint observation is not a claim
// that one variable caused another. Only exact native references become links.
internal static partial class Standard
{
    public static IEnumerable<Step> Steps()
    {
        yield return new(new("continuity", 1, Cadence.Day, "land", "households", "work", "community"), Continuity);
        yield return new(new("balances", 1, Cadence.Day, "clock", "continuity"), Balances);
        yield return new(new("lineage", 1, Cadence.Period, "batch", "exchange", "authority"), Trace);
        yield return new(new("handoffs", 2, Cadence.Period, "batch", "exchange", "authority"), Handoffs);
        yield return new(new("periodClose", 2, Cadence.Period, "balances", "lineage", "batch", "work", "handoffs", "land"), Close);
    }

    static long N(this JsonElement a, string key) => a.GetProperty(key).GetInt64();
    static string S(this JsonElement a, string key) => a.GetProperty(key).GetString()!;
    static JsonElement Continuity(Cut cut)
    {
        var joins = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var (id, h) in cut["households"].EnumerateObject().Select(p => (p.Name, p.Value)))
        {
            var land = cut["land"].GetProperty(id);
            var w = cut["work"].GetProperty(id);
            var c = cut["community"].GetProperty(id);
            var ration = h.GetProperty("ration");
            var amount = ration.GetProperty("Numbers");
            string at = $"D{cut.Day}/{id}";
            Require(h.N("riskInputDay") == cut.Day - 1 && h.N("priorPeople") == h.N("opened") &&
                h.N("priorGrain") == h.N("openingGrain"), at + " previous close not carried");
            Require(h.N("people") == h.N("resident") && h.N("people") ==
                h.N("opened") + h.N("births") - h.N("deaths") + h.N("inwards") - h.N("outwards"),
                at + " population boundary");
            if (cut.Day > 1 && land.GetProperty("moisture").ValueKind != JsonValueKind.Null)
                Require(land.N("priorSoil") == land.N("moisture"), at + " resource moisture did not use prior soil");
            Require(amount.N("consumed") >= 0 && amount.N("shortfall") >= 0 &&
                amount.N("consumed") + amount.N("shortfall") == amount.N("need"), at + " meal boundary");
            Require(w.N("preparation") + w.N("farm") <= h.N("capacity") && h.N("capacity") <= h.N("fullLimit") &&
                c.N("free") <= c.N("present") && c.N("present") <= c.N("assigned"), at + " capacity");
            joins.Add(id, new {
                residents = h.N("people"), shortage = amount.N("shortfall"), meals = amount.N("consumed"),
                availableFullShifts = h.N("capacity"), fieldSeconds = w.N("fieldSeconds"),
                shopSeconds = w.N("shopSeconds"), officePresent = c.N("present"),
                waterShortage = land.N("shortage"), riskReadsDay = h.N("riskInputDay"),
                rationId = ration.S("Basis")
            });
        }
        return Pack(joins);
    }

    static JsonElement Balances(Cut cut)
    {
        var all = cut["continuity"].EnumerateObject().Select(p => p.Value).ToArray();
        var n = cut["clock"].GetProperty("Numbers");
        long residents = all.Sum(r => r.N("residents"));
        Require(residents <= n.N("people"), $"D{cut.Day} double counting population");
        return Pack(new {
            regions = all.Length, residents, outsideRegionAccounts = n.N("people") - residents,
            peopleBasis = n.N("people") - n.N("births") + n.N("deaths"),
            grainBasis = n.N("grain") - n.N("produced") + n.N("consumed"),
            silverBasis = n.N("silver"), regionalMealGap = all.Sum(r => r.N("shortage")),
            fieldSeconds = all.Sum(r => r.N("fieldSeconds")), officePresent = all.Sum(r => r.N("officePresent"))
        });
    }

    static JsonElement Trace(Cut cut)
    {
        var b = cut["batch"];
        var flows = cut["exchange"].GetProperty("FlowPools");
        var mail = cut["exchange"].GetProperty("SignalPools");
        var services = cut["authority"].GetProperty("ServiceAccounts");
        var edges = new List<object>();
        var unresolved = 0;
        // Never parse a region or a date out of an opaque ID. Unresolved labels
        // remain in raw facts and are not guessed, even on the same day.
        void Link(string consumer, string relation, string raw)
        {
            if (raw.Length == 0) return;
            string? kind = mail.TryGetProperty(raw, out _) ? "signal" :
                flows.TryGetProperty(raw, out _) ? "flow" : services.TryGetProperty(raw, out _) ? "service" : null;
            if (kind == null) { unresolved++; return; }
            edges.Add(new { consumer, relation, kind, upstream = raw });
        }
        void References(string id, JsonElement r)
        {
            foreach (var key in r.GetProperty("Refs").EnumerateArray()) Link(id, "ref", key.GetString()!);
        }
        foreach (var label in new[] { "PostedFlows", "SettledFlows", "ReachedStatistics" })
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in b.GetProperty(label).EnumerateArray())
            {
                string key = item.GetString()!;
                var record = (label == "ReachedStatistics" ? mail : flows).GetProperty(key);
                Require(record.S("Id") == key && keys.Add(key), $"D{cut.Day} duplicate/missing {label} {key}");
                if (label == "SettledFlows") Require(record.S("Status") == "settled", "unsettled batch posting");
                if (label == "ReachedStatistics") Require(record.S("Status") == "received" &&
                    record.N("ReceivedMonth") <= b.N("Month"), "premature receipt");
                Link(b.S("Id"), label, key);
            }
        }
        foreach (var p in mail.EnumerateObject())
        {
            var v = p.Value;
            Require(v.S("Id") == p.Name && v.N("SourceMonth") <= b.N("Month"), "signal identity or chronology");
            if (v.N("SourceMonth") == b.N("Month")) References(p.Name, v.GetProperty("Values"));
        }
        foreach (var p in flows.EnumerateObject())
            if (p.Value.N("StartMonth") == b.N("Month")) Link(p.Name, "basis", p.Value.S("Basis"));
        foreach (var p in b.GetProperty("Provisions").EnumerateArray())
        {
            var service = services.GetProperty(p.S("Id"));
            Link(p.S("Id"), "provisionBasis", p.S("Basis"));
            Link(p.S("Id"), "transit", service.S("TransitPool"));
        }
        foreach (var domain in b.GetProperty("Facts").EnumerateObject())
        {
            int i = 0;
            foreach (var f in domain.Value.EnumerateArray())
            {
                string key = $"{b.S("Id")}/Facts/{domain.Name}/{i++}";
                Link(key, "basis", f.S("Basis"));
                References(key, f);
            }
        }
        return Pack(new { edges, unlinkedLabels = unresolved });
    }

    static JsonElement Close(Cut cut)
    {
        var b = cut["batch"];
        var rows = b.GetProperty("Regions").EnumerateObject().ToArray();
        Require(rows.Length == cut["balances"].N("regions"), "region coverage");
        int checkedStocks = 0;
        foreach (var p in rows)
        {
            Require(p.Value.N("Produced") == cut["work"].GetProperty(p.Name).N("grainPosted"),
                $"D{cut.Day} {p.Name} production close");
            var delta = cut["land"].GetProperty(p.Name).GetProperty("extracted");
            if (delta.ValueKind == JsonValueKind.Null) continue;
            var output = b.GetProperty("Industry").GetProperty(p.Name).GetProperty("SectorProduced");
            foreach (var item in delta.EnumerateObject())
            {
                // Industry omits zero postings, as in ResourceClock.Settle.
                long posted = output.TryGetProperty(item.Name, out var units) ? units.GetInt64() : 0;
                Require(item.Value.GetInt64() == posted && posted >= 0,
                    $"D{cut.Day} {p.Name} {item.Name} stock/industry mismatch");
                checkedStocks++;
            }
        }
        return Pack(new {
            checkedStocks, batch = b.S("Id"), prior = b.S("PreviousBatch"), produced = rows.Sum(p => p.Value.N("Produced")),
            decisions = cut["handoffs"].GetProperty("decisions").GetArrayLength(),
            links = cut["lineage"].GetProperty("edges").GetArrayLength(),
            posted = b.GetProperty("PostedFlows").GetArrayLength(), settled = b.GetProperty("SettledFlows").GetArrayLength(),
            delivered = b.GetProperty("ReachedStatistics").GetArrayLength(), policies = b.GetProperty("Policies").GetArrayLength(),
            provisions = b.GetProperty("Provisions").GetArrayLength()
        });
    }
}
