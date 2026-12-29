using System.Collections.ObjectModel;
using System.Text.Json;

namespace MingMo.WorldFrame;

// Host-side contracts only. No port receives a mutable World, participant powers,
// or another port's dictionaries. Feedback from D-1 comes from the native close.
public enum Cadence { Day, Period }
public sealed record Port(string Key, int Version, Cadence At, params string[] Reads);
public sealed record Step(Port Output, Func<Cut, JsonElement> Produce);
public sealed record Frame(int Day, long Second, string Previous, string Digest,
    IReadOnlyDictionary<string, JsonElement> Products);

public sealed class Cut
{
    readonly IReadOnlyDictionary<string, JsonElement> inputs;
    internal Cut(int day, long second, IReadOnlyDictionary<string, JsonElement> inputs)
        => (Day, Second, this.inputs) = (day, second, inputs);
    public int Day { get; }
    public long Second { get; }
    public JsonElement this[string key] => inputs.TryGetValue(key, out var value) ?
        value : throw new InvalidDataException($"D{Day} undeclared read {key}");
}

// Same-cut dependencies are a DAG. No configurable ordering of native World rules.
internal sealed class Composition
{
    readonly Step[] order;
    public readonly string Signature;
    public readonly Port[] Ports;
    public Composition(IEnumerable<Step> extensions)
    {
        var ports = Sources.Ports.ToDictionary(x => x.Key, StringComparer.Ordinal);
        var waiting = new SortedDictionary<string, Step>(StringComparer.Ordinal);
        foreach (var step in Standard.Steps().Concat(extensions))
        {
            var port = step.Output with { Reads = step.Output.Reads.Order(StringComparer.Ordinal).ToArray() };
            Require(!string.IsNullOrWhiteSpace(port.Key) && port.Version > 0 && Enum.IsDefined(port.At)
                && port.Reads.Length > 0 && port.Reads.Distinct().Count() == port.Reads.Length
                && step.Produce is not null && ports.TryAdd(port.Key, port), "invalid or duplicate port " + port.Key);
            waiting.Add(port.Key, step with { Output = port });
        }
        foreach (var p in ports.Values)
            foreach (var key in p.Reads)
                Require(ports.TryGetValue(key, out var parent) && (parent.At == Cadence.Day || p.At == Cadence.Period),
                    $"missing or slower input {key} for {p.Key}");
        var steps = new List<Step>();
        while (waiting.Count > 0)
        {
            var next = waiting.Values.FirstOrDefault(s => !s.Output.Reads.Any(waiting.ContainsKey))
                ?? throw new InvalidDataException("same-cut dependency cycle: " + string.Join(", ", waiting.Keys));
            steps.Add(next);
            waiting.Remove(next.Output.Key);
        }
        order = steps.ToArray();
        Ports = Sources.Ports.Concat(order.Select(s => s.Output)).ToArray();
        Signature = Codec.Hash(Ports);
    }

    public Frame Close(int day, long at, string previous, Dictionary<string, JsonElement> values)
    {
        foreach (var source in Sources.Ports)
            Require(values.ContainsKey(source.Key) == (source.At == Cadence.Day || day % 30 == 0),
                $"D{day} invalid source cadence {source.Key}");
        foreach (var step in order)
        {
            if (step.Output.At == Cadence.Period && day % 30 != 0) continue;
            var reads = step.Output.Reads.ToDictionary(k => k, k => values[k], StringComparer.Ordinal);
            var result = step.Produce(new Cut(day, at, reads));
            Require(result.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null),
                $"D{day} missing product {step.Output.Key}");
            values.Add(step.Output.Key, result.Clone());
        }
        return new Frame(day, at, previous, Codec.Hash(new { previous, day, at, values }),
            new ReadOnlyDictionary<string, JsonElement>(values));
    }

    public static void Require(bool condition, string why)
    {
        if (!condition) throw new InvalidDataException(why);
    }
}

internal static class Codec
{
    internal static readonly JsonSerializerOptions Options = new() { IncludeFields = true };
    public static JsonElement Pack<T>(T value) => JsonSerializer.SerializeToElement(value, Options);
    public static string Hash<T>(T value) => Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value, Options))).ToLowerInvariant();
}
