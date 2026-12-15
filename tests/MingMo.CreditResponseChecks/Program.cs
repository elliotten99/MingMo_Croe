using MingMo.Core;
using MingMo.Core.Continuity;

// Isolate a borrower's response to its local order book. Use an actual
// counterparty's offer and terms, delivered one assessment before use.
const string Buyer = "north_china", Seller = "shuntian", Pending = "v5/committed_grain";
var options = Game.PrepareNewOptions(new WorldOptions(), Game.WorldBaseline);
var state = Game.Open(options).State;
var input = new MonthInput
{
    Opening = Geography.Create(options), Options = options, Accounts = state.Accounts,
    Jurisdictions = state.Jurisdictions, State = state.Domains["economy"]
};
input.Accounts[Seller].Grain += 500;
input.Accounts[Seller].Need = 60;

void NextPeriod()
{
    input.Month++;
    var window = SeasonalWindow.At(input.Opening, input.Month);
    input.Year = window.Year;
    input.MonthOfYear = window.Season;
    input.Day = 30 * input.Month;
}

NextPeriod();
var opening = Economy.Plan(input);
input.State = opening.State;
NextPeriod();
input.State = Economy.Plan(input).State;
NextPeriod();
foreach (var topic in new[] { "regional_offer", "credit_terms" })
{
    var report = opening.Signals.Single(s => s.Sender == "region:" + Seller &&
        s.Recipient == "region:" + Buyer && s.Topic == topic && s.Values.S("lender", Seller) == Seller);
    input.Known[topic] = new Observation
    {
        Id = topic, Topic = topic, Source = report.Sender, Recipient = report.Recipient,
        SourceMonth = 1, ReceivedMonth = 2, Status = "received", Values = report.Values
    };
}
var a = input.Accounts[Buyer];
a.Grain = 0;
a.Need = 38;
a.Silver = 20;

void Expect(long? covered, long amount)
{
    if (covered.HasValue) a.Numbers[Pending] = covered.Value;
    else a.Numbers.Remove(Pending);
    var plan = Economy.Plan(input);
    var request = plan.Signals.SingleOrDefault(s => s.Topic == "credit_request" && s.Sender == "region:" + Buyer);
    if (request == null && amount == 0) return;
    if (request == null || amount == 0 || request.Values.N("limit") != amount ||
        request.Values.S("purpose") != "food_purchase" || request.Values.S("lender") != Seller ||
        !request.Values.Refs.SequenceEqual(new[] { "regional_offer", "credit_terms" }))
        throw new InvalidOperationException($"Committed {covered}, expected {amount}, requested {request?.Values.N("limit")}");
}

// Household reserve is 12. With 8 silver available, 33 covered units suffice.
// At 27 covered units there are 11 left to buy at one silver each.
Expect(33, 0);
Expect(38, 0);
Expect(27, 3);

// The same committed shipment can also be visible in the freight ledger.
// Its physical progress must neither reduce the gap twice nor replace the local order.
input.Pools.Add(new FlowPool { Kind = "trade", Origin = Seller, Destination = Buyer,
    Status = "in_transit", DueMonth = 4, Grain = 27 });
Expect(27, 3);
Expect(null, 3); // No daily projection. Use the legacy due-month rule.
input.Pools.Single().DueMonth = 5;
Expect(27, 3);
Expect(null, 8);
input.Known.Remove("credit_terms");
Expect(27, 0);
Console.WriteLine("PASS local grain commitments, partial gap, single counting, late freight and missing terms");
