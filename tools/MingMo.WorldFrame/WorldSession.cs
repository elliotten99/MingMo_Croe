using System.Text.Json;
using MingMo.Core;
using MingMo.Core.Continuity;
using static MingMo.WorldFrame.Codec;
using static MingMo.WorldFrame.Composition;

namespace MingMo.WorldFrame;

// The native save remains authoritative. These anchors bind the host schema,
// edition and frame chain to it. The digest detects accidental mix-ups only.
public sealed record Cursor(string Run, string Core, string Contracts, long Second, string State,
    string Chain, long PeopleBasis, long GrainBasis, long SilverBasis);
public sealed record Checkpoint(Cursor Cursor, string Native, string Checksum);
public sealed record Publication(Cursor From, Cursor Through, IReadOnlyList<Frame> Frames, JsonElement Clock);

public sealed partial class WorldSession
{
    public const string Schema = "mingmo.world-frame/1";
    readonly Composition graph;
    readonly Opening opening;
    readonly object gate = new();
    bool advancing;
    Checkpoint current;
    // Only this session sees the running world. The last committed snapshot
    // remains available even if an observation or a whole window fails.
    World? materialized;
    World Published => materialized ??= Restore();
    public Checkpoint Current { get { lock (gate) return current; } }
    public JsonElement Manifest { get; }

    public static WorldSession Start(int year, long seed, params Step[] steps) =>
        new(new WorldOptions { StartYear = year, Seed = seed }, null, steps);

    public static WorldSession Resume(Checkpoint saved, params Step[] steps)
    {
        VerifyEnvelope(saved);
        return new WorldSession(WorldSave.ReadOptions(saved.Native), saved, steps);
    }

    static void VerifyEnvelope(Checkpoint saved)
    {
        Require(saved.Cursor.Core == SourceIdentity.Sha256 && saved.Checksum == Hash(saved.Cursor),
            "checkpoint release or cursor mismatch");
    }

    // Recreate only the supported inputs and verify the full configuration.
    WorldSession(WorldOptions requested, Checkpoint? saved, Step[] steps)
    {
        graph = new Composition(steps);
        var products = graph.Ports.Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
        Require(AtlasContract.Domains.All(d => d.Products.All(products.Contains)), "domain points to unknown port");
        var options = PrepareOpening(requested);
        opening = Geography.Create(options);
        var original = Game.OpenWorld(options);
        var map = original.ReadWorldMap().Rows;
        var initial = original.Conservation().Numbers;
        var identity = new {
            schema = Schema, engine = World.EngineVersion, format = World.FormatVersion, core = SourceIdentity.Sha256,
            contracts = graph.Signature, baseline = Game.ReadBaseline(options), options, opening.Version,
            first = original.StateHash(), evidence = opening.Metadata.Text["opening_evidence_digest"],
            evidenceVersion = opening.Metadata.Text["opening_evidence_version"],
            atlas = map["map"].Text["source_sha256"]
        };
        string run = Hash(identity);
        Manifest = Pack(new {
            run, identity, ports = graph.Ports, domains = AtlasContract.Domains,
            coverage = "linked aggregate opening; reference sites, not boundaries; model units",
            regions = opening.Regions.Values.Select(r => new {
                r.Id, r.Basin, r.Label, site = map["region/" + r.Id].Text["access_site"]
            }),
            basins = opening.Basins.Values.Select(b => new { b.Id, b.Downstream }),
            routes = opening.Routes.Values.Select(e => new { e.Id, e.Origin, e.Destination, e.Corridor }),
            sources = opening.Evidence.Where(p => p.Value.S("kind") == "source").Select(p => new {
                id = p.Key, classification = p.Value.S("classification"), place = p.Value.S("material_place"),
                time = p.Value.S("material_time"), supports = p.Value.S("supports"), limits = p.Value.S("limits"),
                numeric = p.Value.S("numeric_historical_status")
            })
        });
        var start = new Cursor(run, SourceIdentity.Sha256, graph.Signature, 0, identity.first, run,
            initial["people"], initial["grain"], initial["silver"]);
        if (saved == null)
        {
            current = new(start, original.Save(), Hash(start));
            materialized = original;
        }
        else
        {
            Require(saved.Cursor.Run == run && saved.Cursor.Contracts == graph.Signature &&
                Hash(requested) == Hash(options), "opening or contract version mismatch");
            current = saved;
            materialized = Restore();
        }
    }

    World Restore()
    {
        var world = Game.Restore(current.Native);
        Require(world.ElapsedSeconds == current.Cursor.Second && world.StateHash() == current.Cursor.State,
            "native checkpoint does not match the published cursor");
        return world;
    }

    // No audit feed to participants. A model must still respect the native
    // readiness and authority checks before acting on a visible observation.
    public JsonElement Inbox(string address)
    {
        lock (gate) return Pack(Published.View(address));
    }

    // A caller holds one revision and may advance one bounded window. World
    // alone decides what happens inside. Throwing discards the entire candidate.
    public Publication Advance(string expectedRevision, long target)
    {
        lock (gate)
        {
            Require(!advancing && expectedRevision == current.Checksum, "stale or recursive advance");
            var begin = current.Cursor;
            Require(target >= begin.Second && target - begin.Second <= 30L * World.SecondsPerDay,
                "advance must be forward and at most 30 days per publication");
            advancing = true;
            try
            {
                // On a fault, discard this materialization. The next read
                // restores the checkpoint without publishing a partial day.
                var candidate = Published;
                materialized = null;
                var previous = candidate.ReadWorldDay();
                string chain = begin.Chain;
                var frames = new List<Frame>();
                while ((candidate.Day + 1L) * World.SecondsPerDay <= target)
                {
                    long at = (candidate.Day + 1L) * World.SecondsPerDay;
                    var receipt = candidate.AdvanceWithReceipts(at).Single();
                    var today = candidate.ReadWorldDay();
                    var inputs = Sources.Read(candidate, opening, previous, today, receipt);
                    var frame = graph.Close(candidate.Day, at, chain, inputs);
                    var balance = frame.Products["balances"];
                    Require(balance.GetProperty("peopleBasis").GetInt64() == begin.PeopleBasis &&
                        balance.GetProperty("grainBasis").GetInt64() == begin.GrainBasis &&
                        balance.GetProperty("silverBasis").GetInt64() == begin.SilverBasis,
                        $"D{candidate.Day} conservation failed");
                    chain = frame.Digest;
                    frames.Add(frame);
                    previous = today;
                }
                if (target > candidate.ElapsedSeconds)
                    Require(candidate.AdvanceWithReceipts(target).Count == 0, "unexpected additional day");
                var time = candidate.ReadWorldTime().Rows;
                var clock = Pack(new { clock = time["clock"], calendar = time["calendar"], season = time["season"] });
                var end = begin with { State = candidate.StateHash(), Second = candidate.ElapsedSeconds, Chain = chain };
                Require(end.Second == target, "world stopped early");
                var result = new Publication(begin, end, frames.AsReadOnly(), clock);
                if (end != begin) current = new(end, candidate.Save(), Hash(end));
                materialized = candidate;
                return result;
            }
            finally { advancing = false; }
        }
    }
}
