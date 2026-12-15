using MingMo.Core;

const long Day = World.SecondsPerDay;
const string Post = "post/bag/1/middle_yangtze/shuntian/30";
const string Cloth = "trade/post/nanjing>middle_yangtze";

static void Check(bool valid, string message)
{
    if (!valid) throw new InvalidOperationException(message);
}

static int Close(long seconds) => checked((int)((seconds + Day - 1) / Day));
static WorldOptions Opening() => new WorldOptions { StartYear = 1627 };

var ordinary = Game.OpenWorld(Opening());
var map = ordinary.ReadWorldMap().Rows;
ordinary.AdvanceTo(31);
var frame = ordinary.ReadWorldDay().Rows;
var bag = frame[Post];
var quote = frame[Cloth];
var legs = Enumerable.Range(0, (int)bag.N("legs")).Select(i => map["edge/" + bag.S("post_edge/" + i)]).ToArray();
var reverse = map["edge/" + quote.S("edge")];
var shared = legs[0].Refs.Intersect(reverse.Refs).Skip(1).First(k =>
    k != reverse.Refs[0] && k != legs[0].Refs[0])["segment/".Length..];
long postSent = bag.N("sent") * Day, tradeSent = quote.N("leg_start_day") * Day;
long postDue = postSent + legs.Sum(r => r.N("scheduled_seconds"));
long tradeDue = tradeSent + reverse.N("scheduled_seconds");
Check(bag.Refs.Count > 0 && legs.Length > 1 && postDue - postSent > 30 * Day &&
      quote.S("stage") == "quote" && reverse.S("origin") == legs[0].S("destination"),
      "Need an actual long-distance mailing and opposing commercial quotation");

long east = postSent + legs[0].Numbers["start/" + shared];
long west = tradeSent + reverse.Numbers["start/" + shared];
long release = Math.Max(east, west) + 731;
var interrupted = Opening();
interrupted.Parameters.Add("v5/linkstop/river", new Record {
    Text = { ["segment"] = shared },
    Numbers = { ["from"] = Math.Min(east, west), ["until"] = release }
});

static void SamePassages(World world)
{
    string before = world.StateHash();
    var map = world.ReadWorldMap().Rows;
    var timeline = world.ReadWorldTime().Rows;
    foreach (var (id,row) in timeline)
    {
        if (!id.StartsWith("route/",StringComparison.Ordinal) && !id.StartsWith("journey/",StringComparison.Ordinal)
            && !id.StartsWith("warning/post/",StringComparison.Ordinal)) continue;
        Check(map.TryGetValue(id,out var at) && row.Text.SequenceEqual(at.Text) &&
              row.Numbers.SequenceEqual(at.Numbers) && row.Refs.SequenceEqual(at.Refs),
              "Passage missing or inconsistent on map " + id);
        if (row.S("segment")!="") Check(map.ContainsKey("segment/"+row.S("segment")), "Unresolved segment");
    }
    Check(before == world.StateHash(), "Map changed the driver");
}

void Run(World world, bool stop)
{
    long mailLoss = stop ? release - east : 0, tradeLoss = stop ? release - west : 0;
    if (stop)
    {
        world.AdvanceToSecond(release - 1);
        SamePassages(world);
        var clock = world.ReadWorldTime().Rows;
        foreach (var (key, loss) in new[] { (Post, mailLoss), (Cloth, tradeLoss) })
        {
            var trip = clock["route/" + key];
            Check(trip.S("state") == "stopped" && trip.S("segment") == shared &&
                  trip.N("stopped") == loss - 1, "Wrong time held on " + key);
        }
        world.AdvanceToSecond(release);
        Check(world.ReadWorldTime().Rows["route/" + Post].S("state") == "moving", "Late reopening");
    }
    int heard = Close(tradeDue + tradeLoss);
    world.AdvanceTo(heard - 1);
    Check(world.ReadWorldDay().Rows[Cloth].N("heard_day") == 0, "Buyer heard the quote early");
    world.AdvanceTo(heard);
    var sale = world.ReadWorldDay().Rows[Cloth];
    Check(sale.N("heard_day") == heard && sale.N("leg_arrived_at") == tradeDue + tradeLoss &&
          sale.N("leg_stopped_seconds") == tradeLoss, "Broker advanced independently of river time");
    world.AdvanceTo(60);
    var pending = world.ReadWorldDay().Rows[Post];
    Check(pending.Refs.SequenceEqual(bag.Refs) && pending.N("stopped_seconds") == mailLoss &&
          pending.N("remaining") == Close(postDue + mailLoss) - 60, "Mail lost at monthly close");
    world.AdvanceToSecond(postDue + mailLoss - 1);
    Check(world.ReadWorldTime().Rows["route/" + Post].N("remaining") == 1, "Wrong final second");
    var before = world.State;
    Check(bag.Refs.All(id => before.SignalPools[id].Status == "pending"), "Premature delivery");
    int received = Close(postDue + mailLoss);
    world.AdvanceTo(received);
    var after = world.State;
    foreach (var id in bag.Refs)
    {
        var note = after.SignalPools[id];
        Check(note.Status == "received" && note.Values.N("post_arrived_at") == postDue + mailLoss &&
              note.Values.N("post_received_day") == received && note.Values.N("post_readable_day") == received + 1 &&
              note.Values.N("post_stopped_seconds") == mailLoss, "Wrong receipt for " + id);
    }
    Console.WriteLine($"PASS {shared} stop={stop} quote={heard} post={received} letters={bag.Refs.Count}");
}

Run(ordinary, false);
Run(Game.OpenWorld(interrupted), true);

// A single lost second misses the daily inbox cut. An answer needs a
// subsequent business day even when the seller has grain ready to quote.
const string Grain = "granary/order/jianghuai>shuntian";
var inquiry = frame[Grain];
var canal = map["edge/" + inquiry.S("back")];
var section = canal.Refs[1]["segment/".Length..];
long sent = inquiry.N("inquiry_day") * Day;
long arrives = sent + canal.N("scheduled_seconds");
long pause = sent + canal.Numbers["start/" + section];
Check(inquiry.N("inquiry_received") == Close(arrives) &&
      inquiry.N("quoted_day") == Close(arrives) + 1, "Missing ordinary grain exchange");
var delay = Opening();
delay.Parameters.Add("v5/linkstop/canal", new Record {
    Text = { ["segment"] = section }, Numbers = { ["from"] = pause, ["until"] = pause + 1 }
});
var grain = Game.OpenWorld(delay);
grain.AdvanceToSecond(arrives);
SamePassages(grain);
var waiting = grain.ReadWorldDay().Rows[Grain];
Check(waiting.S("stage") == "inquiry" && waiting.N("leg_stopped_seconds") == 1 &&
      waiting.N("inquiry_received") == 0, "Grain inquiry ignored a missed cut");
int inbox = Close(arrives + 1);
grain.AdvanceTo(inbox);
var delivered = grain.ReadWorldDay().Rows[Grain];
Check(delivered.S("stage") == "inbox" && delivered.N("leg_arrived_at") == arrives + 1 &&
      delivered.N("inquiry_received") == inbox && delivered.N("quoted_day") == 0,
      "Grain seller answered before reading");
grain.AdvanceTo(inbox + 1);
Check(grain.ReadWorldDay().Rows[Grain].N("quoted_day") == inbox + 1, "Grain seller did not reply");
Console.WriteLine($"PASS {section} one-second hold receipt={inbox} reply={inbox + 1}");
