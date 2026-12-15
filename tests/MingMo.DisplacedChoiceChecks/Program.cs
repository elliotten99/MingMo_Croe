using MingMo.Core;
using MingMo.Core.People.Nature;

const string Source = "songjiang", Near = "suzhou", Far = "jianghuai", Via = "nanjing";
var options = Game.PrepareNewOptions(new WorldOptions { StartYear = 1640, HistoryEnabled = false }, Game.WorldBaseline);
options.Parameters["building_assets"] = new Record { Numbers = { ["enabled"] = 1 } };
options.Parameters[ResidentMobilityRules.Policy] = new Record { Numbers = { ["enabled"] = 1 } };
var opening = Geography.Create(options);
var state = Game.Open(options).State;
var origin = state.Accounts[Source];
origin.People = 100;
origin.AbleWorkers = 0;
origin.Need = 10;
origin.Grain = 100;
origin.MigrationPressure = 0;
state.Assets[Source + "/housing"] = new AssetStock { Region = Source, Family = "housing",
    Opening = 100, Sound = 96, Destroyed = 4, CapacityPerUnit = 1 };
opening.Routes.Clear();
void Connect(string a, string b, int days)
{
    string id = a + ">" + b;
    opening.Routes[id] = new RouteSpec { Id = id, Origin = a, Destination = b, Capacity = 12, TravelDays = days };
}
Connect(Source, Near, 1);
Connect(Source, Via, 5);
Connect(Via, Far, 7);
opening.Regions[Source].MarketContacts.Clear();
foreach (string host in new[] { Near, Far })
{
    Connect(host, Source, 1);
    opening.Regions[Source].MarketContacts.Add(host);
    opening.Regions[host].MarketContacts.Add(Source);
    var residents = state.Accounts[host];
    residents.People = 144;
    residents.Need = 10;
    residents.Grain = 500;
    residents.MigrationPressure = 0;
    opening.Regions[host].NeedPerMonth = opening.Regions[host].People;
    state.Assets[host + "/housing"] = new AssetStock { Region = host, Family = "housing",
        Opening = 160, Sound = 160, CapacityPerUnit = 1 };
}

long hosted = 0, lastLeg = 12, firstLeg = 12;
DomainPlan Plan(int month, params Observation[] delivered)
{
    var previous = Economy.Initial(opening);
    previous.Row("assessment_period").Numbers["month"] = month - 1;
    var board = previous.Row("shelter/" + Source);
    board.Numbers["as_of"] = month - 1;
    board.Numbers["from/" + Near] = hosted;
    var input = new MonthInput { Day = month * 30, Month = month, MonthOfYear = month, Year = 1640, Opening = opening,
        Options = options, State = previous, Accounts = state.Accounts, Jurisdictions = state.Jurisdictions, Assets = state.Assets };
    foreach (var edge in opening.Routes.Values) input.RouteRoom[edge.Id] = edge.Capacity;
    input.RouteRoom[Source + ">" + Via] = firstLeg;
    input.RouteRoom[Via + ">" + Far] = lastLeg;
    foreach (var note in delivered) input.Known.Add(note.Id, note);
    return Economy.Plan(input);
}

// Exercise the real offer and rejection producers. Only the inbox dates and
// physical endowments are controlled in this detached monthly experiment.
Observation Receive(DomainPlan plan, string host, string topic, int month, int day)
{
    var letter = plan.Signals.Single(s => s.Topic == topic && s.Sender == "region:" + host && s.Recipient == "region:" + Source);
    var note = new Observation { Id = $"fixture/{month}/{host}/{topic}", Source = letter.Sender, Recipient = letter.Recipient,
        Status = "received", Topic = topic, SourceMonth = month, ReceivedMonth = (day + 29) / 30, Values = letter.Values };
    note.Values.Numbers["post_received_day"] = day;
    note.Values.Numbers["post_readable_day"] = day + 1;
    return note;
}
void Check(bool ok, string message)
{
    if (!ok) throw new Exception(message);
}
long Count(DomainPlan plan, string host, string purpose = "housing_displacement") =>
    plan.Flows.Where(f => f.Kind == "migration" && f.Origin == Source && f.Destination == host && f.Purpose == purpose).Sum(f => f.People);
Record Board(DomainPlan plan) => plan.State.Rows["shelter/" + Source];
Fact Choice(DomainPlan plan, string scope = "unsheltered") => plan.Facts.Single(f =>
    f.Topic == "displaced_group_choice" && f.Subject == Source && f.S("scope") == scope);

var first = Receive(Plan(1), Near, "regional_offer", 1, 39);
var quotes = Plan(2);
var near = Receive(quotes, Near, "regional_offer", 2, 67);
var far = Receive(quotes, Far, "regional_offer", 2, 69);
state.Assets[Near + "/housing"].Sound = 146;
var small = Receive(Plan(2), Near, "regional_offer", 2, 67);
state.Assets[Near + "/housing"].Sound = 160;
state.Accounts[Near].Grain = 0;
var denied = Plan(3, first);
Check(Board(denied).N("housing_requested") == 4 && Count(denied, Near) == 0, "The applicant cannot see the host's empty store.");
var reply = Receive(denied, Near, "migration_host_response", 3, 120);
state.Accounts[Near].Grain = 500;
var late = Plan(5, near, far, reply);
Check(Count(late, Near) == 4 && Count(late, Far) == 0, "An unreadable rejection must not divert the group away from the nearest host.");
reply.Values.Numbers["post_received_day"] = 119;
reply.Values.Numbers["post_readable_day"] = 120;
var early = Plan(5, near, far, reply);
Check(Count(early, Near) == 0 && Count(early, Far) == 4, "The prior readable refusal should redirect the same group.");
Check(!Choice(late).Refs.Contains(reply.Id) && Choice(early).Refs.Contains(reply.Id) &&
    Choice(early).Refs.Contains(far.Id) && Choice(early).S("actor") != "", "Choice evidence must name the affected group and only readable mail.");
var wait = Plan(5, near, reply);
Check(Choice(wait).S("choice") == "wait" && Board(wait).N("housing_requested") == 0 &&
    Board(wait).N("housing_waiting") == 4 && Board(wait).N("unsheltered") == 4 && origin.People == 100,
    "Waiting cannot provide lodging or change the census.");
var smallWait = Plan(5, small, reply);
Check(Choice(smallWait).Refs.Contains(reply.Id) && Board(smallWait).N("housing_requested") == 0,
    "A refusal that invalidates a small invitation must remain visible as a reason to wait.");
var accepted = Plan(3, first);
Check(Choice(accepted).S("intent") == Choice(denied).S("intent") && Count(accepted, Near) == 4,
    "The host's stores affect admission alone.");
lastLeg = 0;
var beyond = Plan(5, near, far, reply);
Check(Count(beyond, Far) == 4 && Choice(early).S("intent") == Choice(beyond).S("intent"),
    "Remote route disruptions cannot inform the group.");
firstLeg = 1;
var limited = Plan(5, near, far, reply);
Check(Count(limited, Far) == 1 && Board(limited).N("housing_without_application") == 3,
    "The dispatcher's own booking book must limit the application.");
firstLeg = lastLeg = 12;
hosted = 2;
var remains = Plan(5, near, reply);
Check(Count(remains, Near, "housing_return") == 0 && Choice(remains, "from/" + Near).S("choice") == "wait",
    "Previously hosted people must be able to decline a risky return.");
var returns = Plan(5, near, far);
Check(Count(returns, Near, "housing_return") == 2 && Choice(returns, "from/" + Near).S("choice") == "return_home",
    "No more than the hosted lower bound can apply to go home.");
hosted = 0;
Check(late.State.Rows["movement/" + Source].N("previous_stalled") == 0 &&
    early.State.Rows["movement/" + Source].N("previous_stalled") == 4,
    "Unread mail cannot be republished as local knowledge.");
Check(wait.Facts.Single(f => f.Topic == "regional_migration_wait" && f.Subject == Source).S("reason") == "wait_for_safer_offer",
    "A voluntary wait is different from a lack of available places.");
opening.Routes[Via + ">" + Far].TravelDays = 15;
origin.MigrationPressure = 10;
var mixed = Plan(5, far);
Check(Count(mixed, Far, "hosted_migration") == 6 && mixed.Facts.Any(f => f.Subject == Source &&
    f.S("reason") == "wait_for_safer_offer" && f.N("people") == 4), "Ordinary applicants cannot turn a voluntary wait into a departure.");
origin.MigrationPressure = 0;
var supplied = Plan(5, far);
origin.Grain = 0;
var hungry = Plan(5, far);
Check(Count(supplied, Far) == 0 && Count(hungry, Far) == 4,
    "With the same long route only the group without local food risks the trip.");
opening.Routes[Via + ">" + Far].TravelDays = 7;
origin.Grain = 100;
options.Parameters["v5/autonomy"] = new Record { Numbers = { ["enabled"] = 0 } };
var control = Plan(5, near, far);
Check(Count(control, Near) == 2 && Count(control, Far) == 2 && control.Facts.All(f => f.Topic != "displaced_group_choice"),
    "Disabling autonomy should restore the pre-existing proportional petitions.");
Console.WriteLine("D120 read cut, same rejection readable D121/D120, near/far = 4/0 vs 0/4. Without a fallback all four wait. Control = 2/2.");
PostedMoves.Check();
