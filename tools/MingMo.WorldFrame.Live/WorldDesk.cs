using System.Text.Json;
using MingMo.Core;
using MingMo.WorldFrame;

namespace MingMo.Live;

internal sealed record OpeningRequest(int Year, long Seed, string Factor = "", int Value = 0);
internal sealed record StepRequest(string Revision, long Target);
internal sealed record Archive(string Format, Checkpoint A, Checkpoint? B);
internal sealed record DayRow(int Day, long People, long Grain, long Consumed, long Produced,
    long Shortfall, long FieldSeconds, long Arrived, long Deaths, long Births,
    IReadOnlyDictionary<string, Area> Areas);
internal sealed record Area(long People, long Grain, long Eaten, long Shortfall, long Water,
    long FieldSeconds, long Arrived, long Left, long Births, long Deaths, long? Harvest);

internal sealed class Track
{
    public WorldSession World { get; private set; }
    public JsonElement Now { get; private set; }
    public JsonElement? Period { get; private set; }
    public DayRow[] Days { get; private set; } = [];
    public Track(WorldSession world)
    {
        World = world;
        Now = world.Observe();
        Period = world.LastPeriod();
    }

    public object Read() => new { now=Now, period=Period, days=Days };
    public void Rollback(Checkpoint previous) => World = WorldSession.Resume(previous);

    // A bounded display history. The save contains the original native world.
    public Action Prepare(long target)
    {
        var pub = World.Advance(World.Current.Checksum, target);
        var now = World.Observe();
        var next = pub.Frames.Any(f => f.Day%30==0) ? World.LastPeriod() : Period;
        var days = Days.Concat(pub.Frames.Select(Summarize)).TakeLast(90).ToArray();
        return () => { Now=now; Period=next; Days=days; };
    }

    static DayRow Summarize(Frame f)
    {
        var p = f.Products;
        var n = p["clock"].GetProperty("Numbers");
        var areas = new Dictionary<string,Area>();
        foreach (var entry in p["households"].EnumerateObject())
        {
            string id=entry.Name;
            var h = entry.Value;
            var c = p["continuity"].GetProperty(id);
            var harvest = p["work"].GetProperty(id).GetProperty("grainPosted");
            areas.Add(id, new Area(h.N("people"),h.N("grain"),c.N("meals"),c.N("shortage"),
                p["land"].GetProperty(id).N("used"),c.N("fieldSeconds"),h.N("inwards"),h.N("outwards"),
                h.N("births"),h.N("deaths"),harvest.ValueKind==JsonValueKind.Null ? null : harvest.GetInt64()));
        }
        return new(f.Day,n.N("people"),n.N("grain"),n.N("consumed"),n.N("produced"),
            p["balances"].N("regionalMealGap"),p["balances"].N("fieldSeconds"),
            areas.Values.Sum(x=>x.Arrived),areas.Values.Sum(x=>x.Deaths),areas.Values.Sum(x=>x.Births),areas);
    }
}

internal static class Fields
{
    internal static long N(this JsonElement e,string key) => e.GetProperty(key).GetInt64();
}

// The browser can choose an opening and a future instant. Only World
// decides what happens between them. Edits to an existing save are not an API.
internal sealed class WorldDesk
{
    const string Format = "mingmo.observer/1";
    readonly object gate = new();
    Track a;
    Track? b;
    JsonElement atlas;
    string revision = Guid.NewGuid().ToString("N");
    int? firstDifference;

    public WorldDesk()
    {
        a = new Track(WorldSession.Start(1627,0));
        atlas = a.World.Places();
    }

    object Snapshot(bool includeMap)
    {
        var config = (b ?? a).World.Settings();
        return new { revision, core=SourceIdentity.Sha256,
            config = new { config.Year, config.Seed, config.Factor, config.Value },
            atlas = includeMap ? atlas : (JsonElement?)null,
            a=a.Read(), b=b?.Read(), firstDifference };
    }

    public object Read() { lock (gate) return Snapshot(true); }
    public Archive Save(string expected)
    {
        lock (gate) { Check(expected); return new(Format, a.World.Current, b?.World.Current); }
    }

    public object Open(string expected, OpeningRequest start)
    {
        lock (gate)
        {
            Check(expected);
            if (start.Year < 1627 || start.Year > 1644 || start.Seed < 0 || start.Seed > 2147483647)
                throw new ArgumentException("开局年份限 1627 至 1644，种子限非负整数。");
            if (string.IsNullOrEmpty(start.Factor)) return Publish(WorldSession.Start(start.Year, start.Seed), null);
            var main = WorldSession.Experiment(start.Year,start.Seed,start.Factor,0);
            var other = WorldSession.Experiment(start.Year,start.Seed,start.Factor,start.Value);
            return Publish(main,other);
        }
    }

    public object Load(string expected, JsonElement file)
    {
        lock (gate)
        {
            Check(expected);
            if (file.TryGetProperty("Cursor", out _))
                return Publish(WorldSession.Resume(file.Deserialize<Checkpoint>()!), null);
            var save = file.Deserialize<Archive>(new JsonSerializerOptions(JsonSerializerDefaults.Web))
                ?? throw new InvalidDataException();
            if (save.Format != Format) throw new InvalidDataException();
            return Publish(WorldSession.Resume(save.A), save.B == null ? null : WorldSession.Resume(save.B));
        }
    }

    object Publish(WorldSession first, WorldSession? second)
    {
        if (second != null)
        {
            var x=first.Settings(); var y=second.Settings();
            if (x.Factor=="" || x.Value!=0 || (x.Year,x.Seed,x.Factor)!=(y.Year,y.Seed,y.Factor) ||
                first.Current.Cursor.Second != second.Current.Cursor.Second)
                throw new InvalidDataException("两个独立世界须同年、同种子、同一时间。");
        }
        var map = first.Places();
        var main = new Track(first);
        var other = second == null ? null : new Track(second);
        (a,b,atlas)=(main,other,map);
        firstDifference=null;
        revision=Guid.NewGuid().ToString("N");
        return Snapshot(true);
    }

    void Check(string expected)
    {
        if (expected != revision) throw new InvalidOperationException("另一窗口已推进，请重新读取当前进度。");
    }

    public object Advance(StepRequest request)
    {
        lock (gate)
        {
            Check(request.Revision);
            var left = a.World.Current;
            var right = b?.World.Current;
            if (request.Target <= left.Cursor.Second || request.Target-left.Cursor.Second > 30L*World.SecondsPerDay)
                throw new ArgumentException("每次请向前推进 1 秒到 30 天。");
            // Publish both views together. A failed branch cannot leave the
            // other ahead, even when the failure occurs during projection.
            try
            {
                var publish = a.Prepare(request.Target);
                var compare = b?.Prepare(request.Target);
                publish();
                compare?.Invoke();
            }
            catch
            {
                if (left != a.World.Current) a.Rollback(left);
                if (right != null && right != b!.World.Current) b.Rollback(right);
                throw;
            }
            if (b != null && firstDifference == null)
                foreach (var (x,y) in a.Days.Zip(b.Days))
                    if (x.Areas.Any(pair => pair.Value != y.Areas[pair.Key]))
                    {
                        firstDifference=x.Day;
                        break;
                    }
            revision=Guid.NewGuid().ToString("N");
            return Snapshot(false);
        }
    }
}
