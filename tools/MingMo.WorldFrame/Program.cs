using System.Text.Json;
using MingMo.Core;
using MingMo.WorldFrame;

void Write(object value) => Console.WriteLine(JsonSerializer.Serialize(value, Codec.Options));

if (args is ["catalog"])
{
    Write(WorldSession.Start(1627, 0).Manifest);
    return;
}
if (args is ["verify"])
{
    Write(Smoke.Run());
    return;
}
WorldSession world;
long end;
string? output;
if (args is ["run", var year, var seed, var until, ..] && args.Length <= 5)
{
    world = WorldSession.Start(int.Parse(year), long.Parse(seed));
    end = long.Parse(until);
    output = args.ElementAtOrDefault(4);
}
else if (args is ["resume", var file, var target, ..] && args.Length <= 4)
{
    world = WorldSession.Resume(Read(file));
    end = long.Parse(target);
    output = args.ElementAtOrDefault(3);
}
else if (args is ["inbox", var saved, var actor])
{
    Write(WorldSession.Resume(Read(saved)).Inbox(actor));
    return;
}
else throw new ArgumentException("catalog | run YEAR SEED ABSOLUTE_SECOND [NEW_CHECKPOINT] | resume CHECKPOINT ABSOLUTE_SECOND [NEW_CHECKPOINT] | inbox CHECKPOINT ADDRESS | verify");

if (output != null && File.Exists(output)) throw new IOException("Use a new checkpoint path");
Write(new { kind = "manifest", value = world.Manifest });
do
{
    var c = world.Current;
    long stop = Math.Min(end, c.Cursor.Second + World.SecondsPerDay * 30L);
    var publication = world.Advance(c.Checksum, stop);
    foreach (var frame in publication.Frames) Write(new { kind = "closed", value = frame });
    Write(new { kind = "window", publication.From, publication.Through, publication.Clock });
}
while (world.Current.Cursor.Second < end);
if (output != null)
{
    using var stream = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None);
    JsonSerializer.Serialize(stream, world.Current, Codec.Options);
}
Write(new { kind = "complete", world.Current.Cursor, world.Current.Checksum });

Checkpoint Read(string path)
{
    using var stream = File.OpenRead(path);
    return JsonSerializer.Deserialize<Checkpoint>(stream, Codec.Options) ?? throw new InvalidDataException("empty checkpoint");
}
