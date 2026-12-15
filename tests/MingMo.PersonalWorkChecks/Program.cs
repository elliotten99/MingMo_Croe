using MingMo.Core;
using static Scenario;
using Rows = System.Collections.Generic.SortedDictionary<string, MingMo.Core.Record>;

const string Traveller = Worker + "1", Neighbour = Worker + "2";

static Rows Next(World w)
{
    if (w.Day >= 32) throw new InvalidOperationException("event missing within observation window");
    w.AdvanceTo(w.Day + 1);
    return w.ReadWorldDay().Rows;
}

static Rows Depart(World w)
{
    Rows rows;
    do rows = Next(w); while (!rows.ContainsKey(Party));
    var party = rows[Party];
    if (party.S("phase") != "outbound" || party.N("hands") != 1 || party.S("member/0") != Traveller ||
        rows[Shift].S("result") != "prepared" || rows[Shift].N("work_seconds") <= 0)
        throw new InvalidOperationException("expected one prepared traveller from household 1");
    return rows;
}

int failures = 0;
void Check(bool ok, string detail)
{
    Console.WriteLine((ok ? "PASS " : "FAIL ") + detail);
    if (!ok) failures++;
}

var clear = Open();
var start = Depart(clear);
long departure = clear.ElapsedSeconds;
var prepared = start[Traveller];
Check(start[Party].N("helped") == 0 && prepared.N("helped") == 0 &&
    prepared.N("completed_seconds") == 0 && prepared.N("certified_shifts") == 0,
    $"preparation helped={prepared.N("helped")} seconds={prepared.N("completed_seconds")} certified={prepared.N("certified_shifts")}");
var rows = start;
while (rows[Party].S("phase") != "on_site") rows = Next(clear);
var before = rows[Traveller];
rows = Next(clear);
var after = rows[Traveller];
var crew = rows[Party];
long assisted = rows.Where(p => p.Key.StartsWith("waiting/", StringComparison.Ordinal))
    .Sum(p => p.Value.N("assisted"));
Check(assisted > 0 && crew.N("helped_today") == assisted && after.N("helped") == before.N("helped") + 1 &&
    after.N("completed_seconds") - before.N("completed_seconds") == crew.N("seconds_per_worker") &&
    after.N("certified_shifts") > before.N("certified_shifts"), $"site service assisted={assisted}");

// Time the incoming letters from actual departure and journey length.
long travel = clear.ReadWorldMap().Rows["edge/" + Inbound].N("model_movement_seconds");
var local = Open(due: (int)((departure - travel - Start) / Day) + 2);
rows = Depart(local);
while (!rows.ContainsKey(Offer)) rows = Next(local);
var offer = rows[Offer];
Check(rows[Party].S("phase") != "home" && rows["carrier/" + Home].N("hands") >= 2 &&
    offer.S("undertaking") == "hire_here" && offer.N("hands") == 1 && offer.N("escrow") >= LocalFloor,
    $"single local quote escrow={offer.N("escrow")} neighbour floor={LocalFloor}");
rows = Next(local);
var shift = rows[Shift];
Check(rows[Party].S("phase") != "home" && !rows.ContainsKey("recruit/" + Traveller) &&
    rows[Traveller].N("earned") == 0 && shift.N("hands") == 1 && shift.S("member/0") == Neighbour &&
    rows["recruit/" + Neighbour].S("choice") == "join" && shift.S("result") == "worked" &&
    shift.N("helped") > 0 && shift.N("paid") == offer.N("escrow") && rows[Neighbour].N("earned") == shift.N("paid"),
    $"local relief worker={shift.S("member/0")} result={shift.S("result")} paid={shift.N("paid")}");

var delayed = Open(block: departure + Day / 4);
rows = Depart(delayed);
Check(delayed.ElapsedSeconds == departure && rows[Party].N("packed") == start[Party].N("packed"),
    "same departure and pack before closure");
while (rows[Party].S("phase") != "on_site") rows = Next(delayed);
Check(rows[Party].N("stock") == 0 && rows[Party].N("missed_parts") > 0, "arrived hungry with empty pack");
long dawn = delayed.ElapsedSeconds;
delayed.AdvanceToSecond(dawn + 11 * 3600);
long morning = delayed.ReadWorldTime().Rows[Party].N("onsite_seconds");
delayed.AdvanceToSecond(dawn + 12 * 3600);
long noon = delayed.ReadWorldTime().Rows[Party].N("onsite_seconds");
var closed = Next(delayed)[Party];
Check(morning == 0 && noon == 0 && closed.N("seconds_per_worker") == 0 && closed.N("helped_today") == 0,
    $"unfed onsite seconds morning={morning} noon={noon} close={closed.N("seconds_per_worker")}");
return failures == 0 ? 0 : 1;
