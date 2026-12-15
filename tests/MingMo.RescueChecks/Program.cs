using MingMo.Core;
using static Scenario;
using Rows = System.Collections.Generic.SortedDictionary<string, MingMo.Core.Record>;

const string Offer = "work_offer/" + From, Shift = "work_shift/" + From;
const string Worker = "member/" + From + "/household/1", Judgment = "judgment/" + From + "/carrier";

static void Check(bool ok, string why)
{
    if (!ok) throw new InvalidOperationException(why);
}

static IEnumerable<Record> Items(Rows rows, string prefix) =>
    rows.Where(p => p.Key.StartsWith(prefix, StringComparison.Ordinal)).Select(p => p.Value);
static long Waiting(Rows rows) => Items(rows, "waiting/").Sum(r => r.N("waiting"));
static long Paid(Rows rows) => Items(rows, "due/letter").Where(r => r.N("paid_day") > 0).Sum(r => r.N("silver"));
static Record Route(World w) => w.ReadWorldMap().Rows["edge/" + Edge];
static Record Home(World w) => w.ReadWorldMap().Rows["region/" + From];
static bool Same(Record a, Record b) => a.Numbers.SequenceEqual(b.Numbers) &&
    a.Text.SequenceEqual(b.Text) && a.Refs.SequenceEqual(b.Refs);

static Rows Next(World w)
{
    Check(w.Day < 24, "event did not occur within the observation window");
    w.AdvanceTo(w.Day + 1);
    return w.ReadWorldDay().Rows;
}

static void Balance(World w, Record opening)
{
    var now = w.Conservation();
    Check(now.N("silver") == opening.N("silver") &&
        now.N("grain") + now.N("consumed") - now.N("produced") == opening.N("grain"),
        $"unbalanced cash or grain at {w.ElapsedSeconds}");
}

static Rows Order(World w, string home = From)
{
    while (true)
    {
        var rows = Next(w);
        Check(!rows.ContainsKey(Party) && !rows.ContainsKey("work_shift/" + home), "work before order");
        if (rows.ContainsKey("landing_order/" + home)) return rows;
    }
}

static void Notice(Scenario s)
{
    var w = s.Open();
    var staffed = (s with { Dependents = 0 }).Open();
    long contact = w.ReadWorldDay().Rows["due/letter1"].N("start_second") + Route(w).N("model_movement_seconds");
    foreach (var x in new[] { w, staffed }) x.AdvanceToSecond(contact - 1);
    var home = w.ReadWorldDay().Rows;
    Check(Items(home, "due/letter").Sum(r => r.N("held")) == s.Principal &&
        Same(home["carrier/" + From], staffed.ReadWorldDay().Rows["carrier/" + From]) &&
        Same(Route(w), Route(staffed)) && Same(Home(w), Home(staffed)) &&
        !home.ContainsKey(Offer) && Waiting(home) == 0, "origin anticipated a distant shortage");
    foreach (var x in new[] { w, staffed }) x.AdvanceToSecond(contact);
    const string journey = "journey/due/letter1";
    Check(w.ReadWorldTime().Rows[journey].S("map_stage") == "await_handlers" &&
        staffed.ReadWorldTime().Rows[journey].S("map_stage") == "terminal_handover", "no contrast on arrival");
    var site = Next(w);
    var letter = Items(site, "landing_mail/").Single();
    long heard = letter.N("sent_at") + w.ReadWorldMap().Rows["edge/" + To + ">" + From].N("model_movement_seconds");
    w.AdvanceToSecond(heard - 1);
    var live = w.ReadWorldTime().Rows;
    Check(letter.N("observed_at") == contact && Items(live, "landing_mail/").Single().N("remaining") == 1 &&
        !Items(live, "heard_at_home/").Any() && !live.ContainsKey(Offer) && !live.ContainsKey(Party) &&
        Waiting(live) == s.Count, "relief before physical report");
    var rows = Order(w);
    var offer = rows[Offer];
    var report = rows[offer.S("evidence")];
    Check(report.N("delivered_at") == heard && report.N("read_day") <= w.Day &&
        offer.S("decision") == rows[Judgment].S("intent") && offer.S("undertaking") == "send_relief",
        "order lacked a read report or sponsor decision");
    Console.WriteLine($"PASS staffed comparison, shortage at {contact}, notice arrived {heard}, order D{w.Day}");
}

static void Decisions(Scenario s)
{
    var normal = s.Open();
    var cautious = (s with { FirstRisk = 1000 }).Open();
    var carers = (s with { Care = 1000 }).Open();
    var prudent = (s with { ManagerRisk = 1000 }).Open();
    var opening = normal.Conservation();
    var order = Order(normal);
    var offer = order[Offer];
    foreach (var w in new[] { cautious, carers })
        Check(Same(Order(w)[Offer], offer) && Same(Home(w), Home(normal)), "worker preference changed quote or resources");
    var refused = Order(prudent);
    Check(!refused.ContainsKey(Offer) && refused[Judgment].S("actor") == offer.S("manager") &&
        refused[Judgment].N("score:" + offer.S("evidence")) < 0 &&
        refused["landing_order/" + From].N("free_silver") == order["landing_order/" + From].N("free_silver") &&
        Home(prudent).N("silver") - Home(normal).N("silver") == offer.N("escrow") &&
        Home(prudent).N("grain") - Home(normal).N("grain") == offer.N("pack") &&
        Route(prudent).N("free_at_close") - Route(normal).N("free_at_close") == offer.N("places"),
        "risk-averse sponsor did not retain cash, food and places");
    var joined = Next(normal);
    var partial = Next(cautious);
    var declined = Next(carers);
    Next(prudent);
    string application = "recruit/" + Worker;
    var stay = partial[application];
    Check(joined[application].S("choice") == "join" && stay.S("choice") == "stay" &&
        stay.S("actor") == joined[application].S("actor") && stay.N("offered_wage") == joined[application].N("offered_wage") &&
        stay.N("score:join") < joined[application].N("score:join") &&
        partial[Shift].N("hands") == joined[Shift].N("hands") - 1 &&
        partial[Shift].N("released_cash") == stay.N("offered_wage") &&
        !partial[Shift].Text.Values.Contains(Worker), "individual refusal ignored or paid");
    var choices = Items(declined, "recruit/member/" + From + "/household/").ToArray();
    var job = declined[Shift];
    Check(choices.Length == offer.N("hands") && choices.All(r => r.S("choice") == "stay" &&
        r.N("score:stay") > r.N("score:join")) && !declined.ContainsKey(Party) &&
        job.S("result") == "declined" && job.N("hands") == 0 && job.N("paid") == 0 &&
        job.N("released_cash") == offer.N("escrow") && job.N("released_grain") == offer.N("pack") &&
        Items(declined, "member/" + From + "/household/").All(r => r.N("earned") == 0 && r.N("worked_day") == 0),
        "caring households did not refuse or receive full release");
    // A fresh bid may immediately reserve the refund again.
    var bid = declined.GetValueOrDefault(Offer) ?? new Record();
    Check(Home(carers).N("silver") + bid.N("escrow") == Home(prudent).N("silver") &&
        Home(carers).N("grain") + bid.N("pack") == Home(prudent).N("grain") &&
        carers.Conservation().N("service_wages_held") == bid.N("escrow") &&
        carers.Conservation().N("service_savings") == 0, "refund did not reach employer");
    foreach (var w in new[] { normal, cautious, carers, prudent }) Balance(w, opening);
    while (partial.TryGetValue(Party, out var party) && party.S("phase") != "home") partial = Next(cautious);
    Balance(cautious, opening);
    Check(partial[Worker].N("earned") == 0 && partial[Worker].N("savings") == 0 &&
        partial[Worker].N("journeys") == 0, "refusing worker collected journey pay");
    Console.WriteLine($"PASS same bid for {offer.N("hands")} applicants, individual risk, care, sponsor refusal and refund");
}

static void LocalHire(Scenario s)
{
    var w = s.Open();
    var opening = w.Conservation();
    var order = Order(w, To);
    var offer = order["work_offer/" + To];
    var rows = Next(w);
    var shift = rows["work_shift/" + To];
    var hired = Items(rows, "waiting/").Where(r => r.N("hired") > 0).ToArray();
    Check(offer.S("undertaking") == "hire_here" && shift.S("result") == "worked" &&
        shift.N("work_seconds") > 0 && shift.N("hands") == rows["local/" + To].N("initiative_workers") &&
        shift.N("paid") > 0 && shift.N("paid") + shift.N("released_cash") == offer.N("escrow") &&
        w.Conservation().N("service_savings") == shift.N("paid"), "unfunded or unpaid local work");
    long wallet = 0;
    for (int i = 0; i < shift.N("hands"); i++)
    {
        string key = shift.S("member/" + i);
        var member = rows[key];
        Check(rows["recruit/" + key].S("action") == "unload" && member.N("worked_day") == w.Day &&
            member.N("savings") == shift.N("wage/" + i) && member.N("earned") == member.N("savings"),
            "missing worker pay " + key);
        wallet += member.N("savings");
    }
    Check(wallet == shift.N("paid") && hired.Length > 0 && hired.Sum(r => r.N("hired")) == shift.N("helped") &&
        hired.All(r => r.N("released_at") == w.ElapsedSeconds && rows[r.S("ticket")].N("held") == s.Value),
        "local shift did not release specific held deliveries");
    while (Paid(rows) < s.Principal) rows = Next(w);
    Check(hired.All(r => rows[r.S("ticket")].N("held") == 0), "released letters still held");
    Balance(w, opening);
    Console.WriteLine($"PASS local hire paid {wallet}, released {shift.N("helped")} letters");
}

static void Shortage(Scenario s, string reason)
{
    var w = s.Open();
    var opening = w.Conservation();
    var rows = Order(w);
    var docket = rows["landing_order/" + From];
    long slots = Route(w).N("free_at_close");
    Check(docket.Text.ContainsValue(reason) && docket.N("hands") > 0 && Waiting(rows) > 0 &&
        (s.NoCash ? Home(w).N("silver") == 0 : docket.N("free_silver") > 0) &&
        (s.NoFood ? Home(w).N("grain") == 0 : Home(w).N("grain") > 0) &&
        (reason == "no_charter" ? slots == 0 : slots > 0), "nonbinding shortage " + reason);
    foreach (var frame in new[] { rows, Next(w) })
        Check(!frame.ContainsKey(Offer) && !frame.ContainsKey(Shift) && !frame.ContainsKey(Party) &&
            frame["local/" + From].N("crew_away") == 0 && Paid(frame) == 0 &&
            Items(frame, "due/letter").Sum(r => r.N("held")) == s.Principal,
            "dispatched without resources or spent principal " + reason);
    Balance(w, opening);
    Console.WriteLine("PASS blocked by " + reason);
}

static Record RoundTrip(Scenario s)
{
    var w = s.Open();
    var opening = w.Conservation();
    var offer = Order(w)[Offer];
    long pay = offer.N("escrow");
    Check(pay > 0 && pay <= s.Principal && pay == w.Conservation().N("service_wages_held") &&
        offer.N("pack") > 0 && w.Conservation().N("service_grain_held") == offer.N("pack"),
        $"reserved {pay} silver to rescue {s.Principal}");
    var rows = Next(w);
    var start = rows[Party];
    long n = start.N("hands");
    var people = Enumerable.Range(0, (int)n).Select(i => start.S("member/" + i)).ToArray();
    Check(n > 0 && people.Distinct().Count() == n && start.N("started_at") == w.ElapsedSeconds &&
        start.S("phase") == "outbound" && start.N("packed") == offer.N("pack") &&
        start.N("places") == n + start.N("packed") && rows["local/" + From].N("initiative_workers") == n &&
        rows[Shift].N("paid") == 0 && rows[Shift].N("committed") == pay, "missing preparation or duplicate wage");
    w.AdvanceToSecond(w.ElapsedSeconds + Day / 2);
    var live = w.ReadWorldTime().Rows[Party];
    Check(live.N("elapsed") > 0 && live.N("remaining") > 0 &&
        (s.BlockAt == 0 ? live.S("state") == "moving" && live.N("stopped") == 0 :
            live.S("state") == "stopped" && live.N("stopped") == w.ElapsedSeconds - s.BlockAt),
        "unexpected mid-journey position");
    var replay = s.Open(w.Save());
    Check(w.StateHash() == replay.StateHash() && Same(live, replay.ReadWorldTime().Rows[Party]), "midday restoration");
    Balance(w, opening);

    long released = 0;
    bool onSiteAtDawn = false;
    Record party;
    while (true)
    {
        party = rows[Party];
        var local = rows["local/" + From];
        bool back = party.S("phase") == "home";
        var totals = w.Conservation();
        Balance(w, opening);
        Check(local.N("crew_away") == (back ? 0 : n) && party.N("paid") + party.N("held") == pay &&
            party.N("held") == (back ? 0 : pay) && totals.N("service_wages_held") == party.N("held") &&
            totals.N("service_savings") == party.N("paid"), "premature release of staff or wages");
        Check(party.N("packed") == party.N("stock") + party.N("used") + party.N("returned_grain") &&
            party.N("eaten_parts") == party.N("used") * party.N("scale") + party.N("fraction") + party.N("returned_fraction") &&
            totals.N("service_grain_held") == party.N("stock"), "lost provision or fractional meal");
        if (party.N("day") != w.Day) throw new InvalidOperationException("stale party record");
        if (w.Day > start.N("day"))
        {
            Check(local.N("journey_workers") == n && local.N("initiative_workers") == 0 &&
                local.N("house_work_cap") + n <= local.N("house_full_fit") &&
                rows["carrier/" + From].N("hands") + n <= local.N("house_full_fit") &&
                !rows.ContainsKey(Shift) && party.N("served_parts_today") > 0, "absent hands reused at home or unfed");
        }
        for (int i = 0; i < people.Length; i++)
        {
            var person = rows[people[i]];
            long expected = back ? start.N("wage/" + i) : 0;
            Check(person.N("earned") == expected && person.N("savings") == expected &&
                person.N("journeys") == (back ? 1 : 0), "duplicate or missing pay for " + people[i]);
        }
        if (party.N("helped_today") > 0)
        {
            long served = Items(rows, "waiting/").Where(r => r.N("released_at") == w.ElapsedSeconds).Sum(r => r.N("assisted"));
            Check(onSiteAtDawn && served == party.N("helped_today") && party.N("seconds_per_worker") > 0,
                "release without physical service");
            released += served;
        }
        Check(Waiting(rows) + released == s.Count && Paid(rows) <= released * s.Value,
            "letters released or paid ahead of assistance");
        long deliveries = rows.GetValueOrDefault("road/" + Edge)?.N("load") ?? 0;
        long returns = Items(rows, "homeward/").Where(r => r.S("charter") == Edge).Sum(r => r.N("places"));
        Check(Route(w).N("reserved_at_close") == deliveries + returns + (back ? 0 : party.N("places")),
            "party charter released before return or held after check-in");
        if (back) break;
        onSiteAtDawn = party.S("phase") == "on_site";
        rows = Next(w);
    }
    Check(released == s.Count && party.N("helped") == released && released > n &&
        party.N("home_at") > party.N("left_at") && party.N("left_at") > party.N("arrived_at") &&
        party.N("stock") == 0 && party.N("eaten_parts") > 0 && party.N("extra_parts") > 0,
        "incomplete return or one worker charged per letter");
    var restored = Next(w);
    Check(!restored.ContainsKey(Party) && restored["local/" + From].N("journey_workers") == 0 &&
        Paid(restored) == s.Principal && w.Conservation().N("service_savings") == pay &&
        Route(w).N("reserved_at_close") == 0, "worker, principal or places not settled once");
    replay.AdvanceTo(w.Day);
    Balance(w, opening);
    Check(w.StateHash() == replay.StateHash(), "resumed journey diverged after settlement");
    Console.WriteLine($"PASS crew of {n}, {pay} silver, {released} letters, " +
        $"{party.N("eaten_parts")} meal parts, home at {party.N("home_at")}");
    return party;
}

// A second stream reaches the home counter while the first crew is on the road.
static void CompetingShift(long departure)
{
    var s = new Scenario(Count: 2, Value: 10);
    var route = s.Open().ReadWorldMap().Rows["edge/nanjing>" + From];
    int due = (int)((departure - route.N("model_movement_seconds") - 123) / Day) + 2;
    var w = (s with { InboundDay = due }).Open();
    var opening = w.Conservation();
    var rows = Order(w);
    Check(rows[Offer].S("undertaking") == "send_relief", "expected outward order before local shortage");
    rows = Next(w);
    var party = rows[Party];
    var away = Enumerable.Range(0, (int)party.N("hands")).Select(i => party.S("member/" + i)).ToHashSet();
    do
    {
        rows = Next(w);
        Check(rows[Party].S("phase") != "home", "competing shift came after return");
    } while (!rows.ContainsKey(Shift));
    var shift = rows[Shift];
    Check(shift.S("undertaking") == "hire_here" && shift.N("paid") > 0 && shift.N("helped") > 0 &&
        rows["local/" + From].N("journey_workers") == away.Count &&
        rows["local/" + From].N("initiative_workers") == shift.N("hands") &&
        shift.N("paid") + shift.N("released_cash") == shift.N("escrow"), "missing simultaneous local hire");
    for (int i = 0; i < shift.N("hands"); i++)
        Check(!away.Contains(shift.S("member/" + i)), "traveller hired locally");
    Check(away.All(key => !rows.ContainsKey("recruit/" + key) && rows[key].N("earned") == 0) &&
        rows[Party].N("held") == party.N("held"), "traveller collected local wages");
    Balance(w, opening);
    Console.WriteLine($"PASS local hire paid {shift.N("paid")} while {away.Count} still away");
}

var letters = new Scenario();
var clear = RoundTrip(letters);
CompetingShift(clear.N("started_at"));
var delayed = RoundTrip(letters with { BlockAt = clear.N("started_at") + Day / 4 });
Check(delayed.N("started_at") == clear.N("started_at") && delayed.N("packed") == clear.N("packed") &&
    delayed.N("hands") == clear.N("hands") && delayed.N("paid") == clear.N("paid") &&
    delayed.N("arrived_at") - clear.N("arrived_at") == Delay && delayed.N("home_at") > clear.N("home_at") &&
    delayed.N("eaten_parts") > clear.N("eaten_parts"), "closure anticipated, ignored or fed for free");
Notice(letters);
Decisions(new Scenario(Count: 16, Value: 3));
LocalHire(letters with { Dependents = 9420 });
Shortage(letters with { NoCash = true }, "no_free_cash");
Shortage(letters with { NoFood = true }, "no_pack");
Shortage(letters with { Count = 30 }, "no_charter");
