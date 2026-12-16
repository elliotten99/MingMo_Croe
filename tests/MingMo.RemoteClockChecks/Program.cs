using System.Reflection;
using MingMo.Core;

const string Seller = "songjiang", Buyer = "suzhou", Other = "nanjing";
const string Out = Seller + ">" + Buyer, Back = Buyer + ">" + Seller;
const long Day = World.SecondsPerDay, Market = 30 * Day + 9 * 3600;
const int Dispatch = 22 * 3600;

static void Check(bool ok, string reason)
{
    if (!ok) throw new InvalidOperationException(reason);
}

// Isolate one quotation. The buyer's unrelated debts to a third party
// reserve its own charters. Nothing has travelled from the buyer at 09:00.
static World Open(int dueDay, string save = null)
{
    var options = Game.PrepareNewOptions(new WorldOptions(), Game.WorldBaseline);
    var opening = Geography.Create(options);
    foreach (var r in opening.Regions.Values) r.MarketContacts.Clear();
    opening.Regions[Seller].MarketContacts.Add(Buyer);
    for (int i = 0; i < 30; i++)
    {
        string claim = "other" + i;
        options.Parameters.Add("v5/debt/" + claim, new Record {
            Text = { ["claim"] = claim, ["route"] = Buyer + ">" + Other, ["from"] = Buyer, ["to"] = Other },
            Numbers = { ["silver"] = 1, ["due_day"] = dueDay, ["start_second"] = Dispatch }
        });
    }
    var rules = (IEnumerable<DomainRule>)typeof(Game)
        .GetMethod("Rules", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, null)!;
    return save == null ? new World(opening, options, rules) : World.Load(save, opening, options, rules);
}

static long Cash(World w, string home) => w.ReadWorldTime().Rows["region/" + home].N("silver");
static long Free(World w, string edge) => w.ReadWorldMap().Rows["edge/" + edge].N("free_at_close");

var normal = Open(40);
var busy = Open(31);
foreach (var w in new[] { normal, busy }) w.AdvanceToSecond(Market - 1);
long original = Cash(normal, Seller), buyerCash = Cash(normal, Buyer);
Check(original == Cash(busy, Seller) && buyerCash == Cash(busy, Buyer) &&
    Free(normal, Out) == Free(busy, Out) && Free(busy, Out) > 0 &&
    Free(normal, Back) == Free(busy, Back) && Free(busy, Back) > 0, "Different opening markets");

var resumed = Open(31, busy.Save());
foreach (var w in new[] { normal, busy, resumed })
{
    w.AdvanceToSecond(Market);
    Check(Cash(w, Buyer) == buyerCash && !w.ReadWorldTime().Rows.Keys.Any(k =>
        k.StartsWith("journey/due/other", StringComparison.Ordinal)), "Premature third-party payment");
}
Check(Cash(normal, Seller) < original, "No control bond at the market cut");
Check(Cash(normal, Seller) == Cash(busy, Seller),
    $"Remote charter leaked into 09:00 bond. Control silver {Cash(normal, Seller)}, busy {Cash(busy, Seller)}");

foreach (var w in new[] { normal, busy, resumed })
{
    w.AdvanceTo(31);
    var rows = w.ReadWorldDay().Rows;
    Check(rows["trade/market/" + Seller].S("result") == "Quoted" &&
        rows["trade/post/" + Out].N("sent_day") == 31, "Seller suppressed its offer");
}
Check(Free(busy, Back) == 0 && Free(normal, Back) > 0 &&
    busy.ReadWorldDay().Rows["road/" + Buyer + ">" + Other].N("new_load") > 0,
    "Third-party reservations did not exhaust the buyer's charters");

foreach (var w in new[] { normal, busy, resumed })
{
    w.AdvanceTo(33);
    var quote = w.ReadWorldDay().Rows["trade/post/" + Out];
    Check(quote.N("heard_day") == 33 && quote.N("replied_day") == 0, "Wrong visibility cut");
    w.AdvanceTo(34);
}
Check(normal.ReadWorldDay().Rows["trade/post/" + Out].N("replied_day") == 34,
    "Control buyer did not dispatch a reply");
var blocked = busy.ReadWorldDay().Rows;
Check(blocked["trade/post/" + Out].N("replied_day") == 0 &&
    blocked["trade/buyer/" + Buyer].S("result") == "NoReturnSpace", "Buyer ignored its own occupied fleet");
Check(busy.StateHash() == resumed.StateHash(), "Reload changed the delayed reply");
Console.WriteLine("PASS remote availability affects local reply only, including interrupted market reload");

CheckParty();
CheckMeal();

static DomainPlan Travellers(MonthInput input)
{
    var plan = new DomainPlan { State = input.State };
    bool split = input.Options.Parameters.ContainsKey("test/shared_pot");
    if (input.Month == 1)
        for (int i = 0; i < (split ? 2 : 1); i++)
            plan.Flows.Add(new FlowProposal {
                Kind = "migration", Origin = Buyer, Destination = Seller, People = split ? 1 : 3,
                Purpose = "household_move", Basis = "test/" + i, Route = { Back }
            });
    return plan;
}

static World Migration(bool split, string save = null)
{
    var options = Game.PrepareNewOptions(new WorldOptions(), Game.WorldBaseline);
    if (split) options.Parameters["test/shared_pot"] = new Record();
    else options.Parameters["v5/closure/meal"] = new Record {
        Text = { ["corridor"] = "songjiang:suzhou" },
        Numbers = { ["from"] = 30 * Day + 1, ["until"] = 37 * Day + 1 + Day / 4 }
    };
    var opening = Geography.Create(options);
    foreach (var r in opening.Regions.Values) r.MarketContacts.Clear();
    if (split)
        opening.Regions[Seller].Numbers["dependent_share_bp"] = 9600;
    else
    {
        // Raise per-person demand so one whole packed ration is issued
        // before reopening. Move grain from other opening stocks.
        var home = opening.Regions[Buyer];
        home.People = 48;
        home.NeedPerMonth = 144;
        foreach (var r in opening.Regions.Values.Where(r => r.Id != Buyer))
        {
            long moved = Math.Min(Math.Max(0, r.Grain - r.NeedPerMonth), Math.Max(0, 720 - home.Grain));
            r.Grain -= moved;
            home.Grain += moved;
        }
    }
    var rules = ((IEnumerable<DomainRule>)typeof(Game)
        .GetMethod("Rules", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, null)!)
        .Select(r => r.Id == "economy" ? new DomainRule(r.Id, r.Version, r.Initial, Travellers) : r).ToArray();
    return save == null ? new World(opening, options, rules) : World.Load(save, opening, options, rules);
}

static long Held(World w) => w.ReadWorldMap().Rows["edge/" + Back].N("reserved_at_close");

static void CheckParty()
{
    var w = Migration(true);
    w.AdvanceTo(31);
    var prior = w.State;
    var ids = prior.FlowPools.Values.Where(p => p.Kind == "migration").Select(p => p.Id).ToArray();
    long admitted = prior.Accounts[Seller].MigrationIn;
    Check(ids.Length == 2 && ids.Sum(id => prior.FlowPools[id].Grain) == 1 && Held(w) == 3,
        "Expected two tickets with one common supply");
    w.AdvanceTo(32);
    var rows = w.ReadWorldDay().Rows;
    var tickets = ids.Select(id => rows["freight/" + id]).ToArray();
    Check(tickets.Select(t => t.S("passage_lead")).Distinct().Count() == 1 &&
        tickets.All(t => t.S("state") == "stopped" && t.N("arrived_day") == 0) &&
        w.State.Accounts[Seller].MigrationIn == admitted, "One traveller admitted ahead of the shared pot");
    var stop = rows.Single(p => p.Key.StartsWith("waiting/", StringComparison.Ordinal) &&
        p.Value.S("kind") == "migration").Value;
    Check(stop.N("ordinary") == 2 && stop.N("waiting") == 1 && Held(w) == 3,
        "A partial shift must hold the party and all its charters");
    var restored = Migration(true, w.Save());
    w.AdvanceTo(33);
    var arrived = w.ReadWorldDay().Rows;
    var receipts = ids.Select(id => arrived["freight/" + id]).ToArray();
    Check(receipts.All(t => t.N("arrived_day") == 33 && t.S("state") == "settled") &&
        receipts.Select(t => t.N("arrived_at")).Distinct().Count() == 1 &&
        receipts.Sum(t => t.N("passage_packed")) == 1 && w.State.Accounts[Seller].MigrationIn == admitted + 2,
        "The next shift did not admit both passengers together");
    w.AdvanceTo(34);
    Check(Held(w) == 3, "Charters released before the homeward leg ended");
    w.AdvanceTo(35);
    restored.AdvanceTo(35);
    Check(Held(w) == 0 && w.StateHash() == restored.StateHash(), "Party return or waiting reload diverged");
    Console.WriteLine("PASS shared meal, partial handling, joint admission and physical return");
}

static void CheckMeal()
{
    var w = Migration(false);
    w.AdvanceTo(30);
    var trip = w.State.FlowPools.Values.Single(p => p.Kind == "migration");
    Check(trip.Grain == 1 && trip.Load == 4 && Held(w) == 4, "Expected three passengers with a ration");
    w.AdvanceTo(34);
    var row = w.ReadWorldDay().Rows["freight/" + trip.Id];
    Check(row.S("state") == "stopped" && row.N("passage_used") == 1 && row.N("load") == 3,
        "Missing meal during closure");
    Check(Held(w) == 4, "A meal aboard freed a charter at home");
    w.AdvanceTo(41);
    Check(w.State.FlowPools[trip.Id].Status == "settled" && Held(w) == 4,
        "Return charter lost the seat used by provisions");
    w.AdvanceTo(42);
    Check(Held(w) == 0, "Charters were never returned");
    Console.WriteLine("PASS consumed cargo reduces load but holds the original charter until return");
}
