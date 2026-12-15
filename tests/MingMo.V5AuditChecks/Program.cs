// Read-only observer for tools/v5_audit.py. The regular CLI's audit view omits
// part of WorldState. Capture a copy and native save at the same closed day.
using MingMo.Core;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
static string Sha(byte[] value) => Convert.ToHexString(SHA256.HashData(value)).ToLowerInvariant();
static string Digest(params object[] values) => (string)typeof(WorldSave)
    .GetMethod("Digest", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { values });

// MINGMO1 with zero interventions ends in two length-prefixed SHA-256 strings
// enclosing the day and count. Compare the complete remaining prefix verbatim.
static string CheckSave(string save, WorldOptions options, string config, int day, string result)
{
    var parts = save.Split('.');
    if (parts.Length != 3 || parts[0] != "MINGMO1" || parts[2] != Digest(parts[1]) ||
        Digest(WorldSave.ReadOptions(save)) != Digest(options))
        throw new InvalidDataException($"Day {day}: wrong save format, checksum or options.");
    var body = Convert.FromBase64String(parts[1]);
    using var reader = new BinaryReader(new MemoryStream(body));
    int prefix = body.Length - 2 * 65 - 2 * sizeof(int);
    reader.BaseStream.Position = prefix;
    if (reader.ReadString() != config || reader.ReadInt32() != day || reader.ReadInt32() != 0 ||
        reader.ReadString() != result || reader.BaseStream.Position != body.Length)
        throw new InvalidDataException($"Day {day}: inconsistent native save header.");
    return Sha(body[..prefix]);
}

var json = new JsonSerializerOptions { IncludeFields = true };
var output = Directory.CreateDirectory(args[0]);
var baseline = args[1];
var requested = new WorldOptions { Seed = long.Parse(args[2]), StartYear = 1640, Profile = "standard" };
var world = Game.OpenNew(requested, baseline);
var initial = world.Save();
var options = WorldSave.ReadOptions(initial);
if (Game.CurrentBaseline != "daily-livelihood-v1" || Game.ReadBaseline(options) != baseline ||
    (baseline == Game.CurrentBaseline && Game.OpenNew(requested).Save() != initial))
    throw new InvalidDataException("Unexpected default or effective baseline.");
File.WriteAllText(Path.Combine(output.FullName, "opening.save"), initial);
if (args.Length == 5)
{
    // A build with changed sources must continue to reject the old native save.
    try
    {
        Game.Restore(File.ReadAllText(args[4]));
        throw new InvalidOperationException("Accepted a different build's native save.");
    }
    catch (InvalidDataException e) when (e.Message == "Opening, options or domain versions differ") { }
}

var configuration = (string)typeof(World).GetField("configHash", Private).GetValue(world);
var behaviourKey = (string)typeof(World).GetField("behaviourKey", Private)?.GetValue(world) ?? configuration;
var opening = (Opening)typeof(World).GetField("opening", Private).GetValue(world);
var rules = (SortedDictionary<string, DomainRule>)typeof(World).GetField("rules", Private).GetValue(world);
var versions = new SortedDictionary<string, string>(StringComparer.Ordinal);
foreach (var rule in rules.Values)
{
    if (rule.ImplementationId != SourceIdentity.Sha256)
        throw new InvalidDataException("Rule identity detached from the running build.");
    versions.Add(rule.Id, rule.PublishesPopulationReceipts
        ? Digest(rule.Version, SourceIdentity.Sha256, "population-receipts")
        : Digest(rule.Version, SourceIdentity.Sha256));
}
if (configuration != Digest(World.EngineVersion, opening, options, versions))
    throw new InvalidDataException("World configuration is not bound to the running build.");
var openingHash = Sha(JsonSerializer.SerializeToUtf8Bytes(opening, json));
foreach (int day in args[3].Split(',').Select(int.Parse))
{
    while (world.Day < day) world.AdvanceTo(world.Day + 1);
    var state = world.State;
    var save = world.Save();
    var token = world.DayPhaseToken();
    var result = world.StateHash();
    string batch = state.Batches.TryGetValue(state.Month, out var current) ? current.Id : "";
    if (state.Day != day || world.OpenDayPhase != 0 || state.Interventions.Count != 0 ||
        result != Digest(configuration, state) || token != Digest(configuration, day, state.Month, batch, ""))
        throw new InvalidDataException($"Day {day}: inconsistent state, intervention or token.");
    var snapshot = new
    {
        baseline, options, opening_sha256 = openingHash,
        save_prefix_sha256 = CheckSave(save, options, configuration, day, result),
        state, behaviourKey,
        native = new { configuration, token, state_sha256 = result, save_sha256 = Sha(Encoding.UTF8.GetBytes(save)) }
    };
    using var stream = File.Create(Path.Combine(output.FullName, day + ".json"));
    JsonSerializer.Serialize(stream, snapshot, json);
}
Console.WriteLine(SourceIdentity.Sha256);
