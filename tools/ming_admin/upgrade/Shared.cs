using MingMo.Core;
using System.Text.Json;
using System.Security.Cryptography;

internal static class Check
{
    internal const string Source = "ab51d5778072f12eee48df57335d8201c82f50b41b2a2df73abb2d6af5b87a9c";
    internal static readonly JsonSerializerOptions Fields = new() { IncludeFields=true };
    internal static string Hash<T>(T value) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value,Fields)));
    internal static void Require(bool pass, string label)
    {
        if (!pass) throw new InvalidDataException(label);
    }
    internal static string Snapshot(World w, WorldOptions options) =>
        Hash(new {options, w.State, w.Day, w.ElapsedSeconds, w.OpenDayPhase,
             time=w.ReadWorldTime(), conservation=w.Conservation()});
}
