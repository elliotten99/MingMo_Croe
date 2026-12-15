using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using MingMo.Core;

// Evidence-only access while the world is paused at a closed day. Do not
// retain a ledger reference across advances or create rows when reading it.
internal sealed class Probe(World world)
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    static readonly FieldInfo State = typeof(World).GetField("state", Private);
    static readonly JsonSerializerOptions Format = new() { IncludeFields = true };
    internal WorldState Current => (WorldState)State.GetValue(world);
    internal string Config => (string)typeof(World).GetField("configHash", Private).GetValue(world);
    internal static string Fingerprint(WorldState s) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(s, Format))).ToLowerInvariant();

    internal record Rain(string basin, long rain, long prior, long lost, long net, long rem);
    internal record Quote(string lender, long before, long after);
    internal record Passage(long before, long after, long pressure, long unsheltered);
    internal record Letter(string id, long sent, long arrived, long eligible);
    internal record Evidence(Rain climate, Quote[] credit, Passage migration, Letter[] office);

    // Track effective requests, disbursements, choices and released receipts
    // separately from opportunity limits. No inferred consumption of a message.
    private HashSet<string> delayed = new(StringComparer.Ordinal);
    private const string Site = "jianghuai";

    internal object Events(WorldState s, Evidence evidence)
    {
        var today = evidence.office.Select(x => x.id).ToHashSet(StringComparer.Ordinal);
        var released = delayed.Except(today).Select(id => {
            var o = s.SignalPools[id];
            if (o.Status != "received" || o.Values.S("post_to")!=Site)
                throw new InvalidDataException("Held message left without delivery " + id);
            return new { id, topic=o.Topic, received=o.Values.N("post_received_day"),
                readable=o.Values.N("post_readable_day") };
        }).ToArray();
        delayed = today;
        var b = s.Day>0 && s.Day%30==0 ? s.Batches[s.Month] : null;
        var requests = b==null ? Array.Empty<object>() : s.SignalPools.Values
            .Where(o => o.BatchId==b.Id && o.Topic=="credit_request" && o.Values.S("borrower")==Site)
            .Select(o => new { id=o.Id, lender=o.Values.S("lender"), limit=o.Values.N("limit") }).ToArray();
        var loans = b==null ? Array.Empty<object>() : b.PostedFlows.Select(id => s.FlowPools[id])
            .Where(x => x.Kind=="loan" && x.Destination==Site)
            .Select(x => new { id=x.Id, lender=x.Origin, silver=x.Silver }).ToArray();
        var move = b?.Facts["economy"].SingleOrDefault(f =>
            f.Topic=="resident_group_mobility_choice" && f.Subject==Site);
        var board = b==null ? null : s.Domains["economy"].Rows.GetValueOrDefault("shelter/"+Site);
        var migration = board==null ? null : new {
            demand=move?.N("demand") ?? 0, retained=move?.N("retain_local") ?? 0,
            wait=move?.N("wait_for_pending_food") ?? 0, search=move?.N("search") ?? 0,
            applied=move?.N("proposed") ?? 0, host_offers=move?.N("reachable_host_offers") ?? 0,
            returning=board.N("return_requested"), displaced=board.N("housing_requested"),
            blocked=b.Facts["economy"].Where(f=> f.Topic=="regional_migration_wait" && f.Subject==Site &&
                f.S("reason")=="departure_limit").Sum(f=>f.N("people")) };
        return new { requests, loans, migration, released };
    }

    internal static Evidence Read(WorldState s)
    {
        var frame = s.Domains[World.DayFrame].Rows;
        var rain = frame.GetValueOrDefault("compound/rain");
        var climate = rain == null ? null : new Rain(rain.S("basin"), rain.N("rain"), rain.N("prior"),
            rain.N("lost"), rain.N("rain") - rain.N("lost"), rain.N("rem"));
        IEnumerable<Fact> facts = s.Day > 0 && s.Day % 30 == 0 ? s.Batches[s.Month].Facts["economy"] : [];
        var credit = facts.Where(f => f.Topic == "compound_credit" && f.Subject == "jianghuai")
            .Select(f => new Quote(f.Basis, f.N("before"), f.N("after"))).ToArray();
        var passage = facts.SingleOrDefault(f => f.Topic == "compound_passage" && f.Subject == "jianghuai");
        var migration = passage == null ? null : new Passage(passage.N("before"), passage.N("after"),
            passage.N("pressure"), passage.N("unsheltered"));
        var office = frame.Where(p => p.Key.StartsWith("post/bag/", StringComparison.Ordinal) &&
                p.Value.N("compound_hold") == s.Day && s.Day > 0)
            .SelectMany(p => p.Value.Refs.Select(id =>
            {
                var mail = s.SignalPools[id];
                if (mail.Status != "pending" || mail.Values.S("post_to") != "jianghuai")
                    throw new InvalidDataException("Wrong held mail " + id);
                return new Letter(id, p.Value.N("sent"), p.Value.N("arrived"),
                    Math.Max(p.Value.N("arrived"), p.Value.N("earliest")));
            })).ToArray();
        return new Evidence(climate, credit, migration, office);
    }
}
