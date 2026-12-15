using MingMo.Core;

const long Day = World.SecondsPerDay;
static WorldOptions Opening() => new() { StartYear = 1627 };
static void Check(bool ok, string reason)
{
    if (!ok) throw new InvalidOperationException(reason);
}

var ordinary = Game.OpenWorld(Opening());
var start = ordinary.Conservation();
var map = ordinary.ReadWorldMap().Rows;

void Balance(World w)
{
    var end = w.Conservation();
    Check(end.N("grain") + end.N("consumed") - end.N("produced") == start.N("grain") &&
          end.N("people") + end.N("deaths") - end.N("births") == start.N("people") &&
          end.N("silver") == start.N("silver"), $"Custody diverged at {w.ElapsedSeconds}");
}

// Look for actual funded shipments at month close. No injected flows or stocks.
foreach (string kind in new[] { "migration", "trade" })
{
    FlowPool Find()
    {
        for (int day = (int)(ordinary.ElapsedSeconds / Day / 30 + 1) * 30; day <= 300; day += 30)
        {
            ordinary.AdvanceTo(day);
            // Older consignments may still await handlers after the nominal
            // crossing. This case follows a new, actually dispatched load.
            var issued = ordinary.ReadWorldDay().Rows;
            var trip = ordinary.State.FlowPools.Values.FirstOrDefault(p => p.Kind == kind &&
                p.Status == "in_transit" && p.Grain > 0 && p.Route.Count == 1 &&
                issued["freight/" + p.Id].N("sent_day") == day &&
                map["edge/" + p.Route.Single()].Refs.Count >= 3);
            if (trip != null) return trip;
        }
        throw new InvalidOperationException("Missing laden " + kind);
    }

    var lot = Find();
    string key = "freight/" + lot.Id;
    Record Ledger(World w) => w.ReadWorldDay().Rows[key];
    Record Clock(World w) => w.ReadWorldTime().Rows["route/" + key];
    var ticket = Ledger(ordinary);
    var edge = map["edge/" + lot.Route.Single()];
    string segment = edge.Refs[edge.Refs.Count / 2]["segment/".Length..];
    long sent = ticket.N("sent_day") * Day;
    long due = sent + edge.N("scheduled_seconds");
    long from = sent + edge.Numbers["start/" + segment] + 13;
    bool people = kind == "migration";
    // Synthetic hold through the first whole ration. The commercial hold
    // instead tests a missed daily cut with a sub-minute delay.
    long rate = ticket.N("passage_rate") * ticket.N("passage_group");
    long meal = people ? sent + (ticket.N("passage_scale") - 1) / rate * Day + Day / 2 : 0;
    long until = people ? meal + 731 : from + 37;
    Check(sent < from && from < due && until > from && (!people || due < meal), "Invalid test interval");

    void Receive(World w, long lost)
    {
        long arrival = due + lost;
        int close = checked((int)((arrival + Day - 1) / Day));
        w.AdvanceToSecond(arrival - 1);
        var before = w.State;
        var held = before.FlowPools[lot.Id];
        Check(Clock(w).N("remaining") == 1 && held.Status == "in_transit" &&
              !before.FlowPools.Values.Any(p => p.Kind == "payment" && p.Basis == lot.Id),
              "Premature handover " + lot.Id);
        if (arrival % Day != 0)
        {
            w.AdvanceToSecond(arrival);
            Check(Clock(w).N("delivered_at") == arrival && w.State.FlowPools[lot.Id].Status == "in_transit",
                  "Physical arrival and daily intake conflated");
            w.AdvanceToSecond(close * Day - 1);
            before = w.State;
            Check(before.FlowPools[lot.Id].Status == "in_transit", "Handover before daily close");
        }
        w.AdvanceTo(close);
        var after = w.State;
        var receipt = Ledger(w);
        Check(after.FlowPools[lot.Id].Status == "settled" && receipt.N("arrived_day") == close &&
              receipt.N("arrived_at") == arrival && receipt.N("stopped_seconds") == lost,
              $"Bad freight receipt {lot.Id} at {close}");
        if (people)
        {
            long eaten = lost == 0 ? 0 : 1;
            Check(after.Accounts[lot.Destination].MigrationIn - before.Accounts[lot.Destination].MigrationIn == lot.People &&
                  receipt.N("passage_eaten_total") == eaten && held.Grain == lot.Grain - eaten &&
                  held.Load == lot.Load - eaten, "Migrants or rations lost");
        }
        else
        {
            var payment = after.FlowPools.Values.Single(p => p.Kind == "payment" && p.Basis == lot.Id);
            Check(payment.Silver == lot.Silver && payment.Silver > 0 && payment.UnderlyingGrain == lot.Grain &&
                  payment.Origin == lot.Destination && payment.Destination == lot.Origin &&
                  after.Accounts[lot.Destination].Grain - before.Accounts[lot.Destination].Grain == lot.Grain,
                  "Missing grain intake or remittance");
        }
        Balance(w);
        Console.WriteLine($"{kind} {lot.Route.Single()} {segment} sent={sent} stop={lost} arrived={arrival} intake={close} grain={held.Grain} people={held.People} eaten={receipt.N("passage_eaten_total")}");
    }

    Receive(ordinary, 0);
    var options = Opening();
    options.Parameters.Add("v5/linkstop/hold", new Record {
        Text = { ["segment"] = segment }, Numbers = { ["from"] = from, ["until"] = until }
    });
    var delayed = Game.OpenWorld(options);
    delayed.AdvanceToSecond(from - 1);
    Check(Clock(delayed).S("state") == "moving" && Clock(delayed).S("segment") == segment &&
          delayed.State.FlowPools[lot.Id].Grain == lot.Grain, "Dispatch changed before stop");
    delayed.AdvanceToSecond(from);
    Check(Clock(delayed).S("state") == "stopped" && Clock(delayed).N("stopped") == 0, "Wrong stop start");
    delayed.AdvanceToSecond(people ? meal - 1 : until - 1);
    var restored = Game.Restore(delayed.Save());
    if (people)
    {
        var before = delayed.State.FlowPools[lot.Id];
        delayed.AdvanceToSecond(meal);
        var after = delayed.State.FlowPools[lot.Id];
        Check(before.Grain == lot.Grain && after.Grain == before.Grain - 1 &&
              after.Load == before.Load - 1 && Ledger(delayed).N("passage_stock") == before.Grain,
              "Noon ration missed or prior ledger edited");
        Balance(delayed);
    }
    delayed.AdvanceToSecond(until - 1);
    var stopped = Clock(delayed);
    Check(stopped.S("state") == "stopped" && stopped.S("segment") == segment &&
          stopped.N("stopped") == until - from - 1 && stopped.N("remaining") == due - from, "Stop drift");
    delayed.AdvanceToSecond(until);
    Check(Clock(delayed).S("state") == "moving", "Late reopening");
    Receive(delayed, until - from);
    restored.AdvanceToSecond(delayed.ElapsedSeconds);
    Check(restored.StateHash() == delayed.StateHash(), "Reload diverged for " + kind);
    Console.WriteLine($"PASS {kind} custody and reload");
}
