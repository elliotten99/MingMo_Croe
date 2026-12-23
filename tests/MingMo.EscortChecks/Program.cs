using MingMo.Core;
using System.Reflection;

const long Day=World.SecondsPerDay, Start=123;
const string Home="suzhou", Port="songjiang", Edge=Home+">"+Port;
const string Party="outstation/"+Edge, Offer="work_offer/"+Home, First="member/"+Home+"/household/1";
const string Steward="member/"+Home+"/steward/1";

static void Need(bool ok,string message)
{
    if(!ok)throw new InvalidOperationException(message);
}

static World Make(int later=6, long dispatch=Start, long delayed=0, bool refusal=false,
    string save=null, long cash=0, int original=10, int day=7, long? grain=null, bool horizon=true)
{
    var options=Game.PrepareNewOptions(new WorldOptions(), Game.WorldBaseline);
    var opening=Geography.Create(options);
    foreach(var spec in opening.Regions.Values)spec.MarketContacts.Clear();
    opening.Regions[Port].Numbers["dependent_share_bp"]=10000;
    if(cash>0)opening.Regions[Home].Silver=cash;
    if(grain.HasValue)opening.Regions[Home].Grain=grain.Value;
    if(!horizon)options.Parameters["v5/grain/horizon"]=new Record {Numbers={["enabled"]=0}};
    void Send(string tag,int n,int due,long time)
    {
        for(int i=1;i<=n;i++)
        {
            string id=tag+i;
            options.Parameters["v5/debt/"+id]=new Record {
                Text={["claim"]=id,["route"]=Edge,["from"]=Home,["to"]=Port},
                Numbers={["due_day"]=due,["start_second"]=time,["silver"]=1}
            };
        }
    }
    Send("old",original,1,Start);
    Send("second",later,day,dispatch);
    if(delayed>0)
        options.Parameters["v5/closure/hold"]=new Record {
            Text={["corridor"]=opening.Routes[Edge].Corridor},
            Numbers={["from"]=delayed,["until"]=delayed+Day}
        };
    if(refusal)
        options.Parameters["v5/"+First]=new Record {Text={["id"]="carer"}, Numbers={["care"]=1000}};
    var rules=(IEnumerable<DomainRule>)typeof(Game).GetMethod("Rules", BindingFlags.Static|BindingFlags.NonPublic)!
        .Invoke(null,null)!;
    return save==null?new World(opening,options,rules):World.Load(save,opening,options,rules);
}

void Escort(long at, long halt)
{
    var w=Make(dispatch:at,delayed:halt);
    var before=w.Conservation();
    w.AdvanceTo(4);
    Need(!w.ReadWorldDay().Rows.ContainsKey(Offer),"dispatch before reading a returned notice");
    w.AdvanceTo(5);
    var offer=w.ReadWorldDay().Rows[Offer];
    Need(offer.N("waiting")==10 && offer.N("expected_units")==6 && offer.N("hands")==2 &&
        offer.N("departure_at")==6*Day+at && offer.N("expected_silver")==6,"not a costed follow-up manifest");
    w.AdvanceTo(6);
    var booked=w.ReadWorldDay().Rows[Party];
    Need(booked.N("held")==offer.N("escrow") && booked.N("packed")==offer.N("pack") &&
        booked.N("places")==booked.N("hands")+booked.N("packed"),"no funded seats");
    long depart=6*Day+at;
    w.AdvanceToSecond(depart-1);
    var ready=w.ReadWorldTime().Rows;
    Need(ready[Party].S("state")=="mustered" && ready[Party].N("elapsed")==0 &&
        !ready.ContainsKey("journey/due/second1") && ready[Party].N("joined_units")==0,"premature escort");
    var copy=Make(dispatch:at,delayed:halt,save:w.Save());
    w.AdvanceToSecond(depart+1);
    var live=w.ReadWorldTime().Rows;
    var crew=live[Party];
    var shipment=live["journey/due/second1"];
    Need(crew.N("joined_units")==6 && crew.N("elapsed")==1 && shipment.N("elapsed")==1 &&
        crew.S("segment")==shipment.S("segment"),"escort not on the cargo's clock");
    if(halt!=0)
    {
        w.AdvanceToSecond(halt+3600);
        live=w.ReadWorldTime().Rows;
        Need(live[Party].N("stopped")==3600 && live[Party].N("elapsed")==live["journey/due/second1"].N("elapsed"),
            "road stoppage split companion and load");
    }
    int served=0;
    long home=0, wage=0, food=0;
    while(w.Day<20)
    {
        w.AdvanceTo(w.Day+1);
        var rows=w.ReadWorldDay().Rows;
        if(!rows.TryGetValue(Party,out var team))continue;
        if(team.N("helped_today")>0)
        {
            Need(rows[Steward].N("service_units")==0 && team.N("arrived_at")<=Day*(w.Day-1),"result known at home early");
            served+=checked((int)team.N("helped_today"));
        }
        if(team.S("phase")!="home")continue;
        home=team.N("home_at");wage=team.N("paid");food=team.N("eaten_parts");
        Need(served==16 && rows[Steward].N("service_units")==16 && rows[Steward].N("helped")==1 &&
            rows[Steward].N("last_receipt_at")==home && !rows.ContainsKey(Offer),"unverified or repeated claim");
        Need(rows.Where(k=>k.Key.StartsWith("due/",StringComparison.Ordinal)).All(k=>k.Value.N("paid_day")>0),
            "missing principal");
        break;
    }
    copy.AdvanceToSecond(w.ElapsedSeconds);
    var after=w.Conservation();
    Need(home>depart && wage==offer.N("escrow") && food>0 && before.N("silver")==after.N("silver") &&
         before.N("grain")==after.N("grain")+after.N("consumed")-after.N("produced") &&
         copy.StateHash()==w.StateHash(),"escort conservation or restore");
    Console.WriteLine($"PASS departure={depart} interruption={halt} actual={served} wage={wage} food_parts={food} home={home}");
}

void MarginalReserve()
{
    // Four paid letters hold the principal. The same crew quotes three
    // silver. Only the portion competing with meals can displace a purchase.
    void Compare(int cash,long grain,long lost,bool signs,bool horizon=true)
    {
        var w=Make(later:0,original:4,cash:cash,grain:grain,horizon:horizon);
        var before=w.Conservation();
        w.AdvanceToSecond(5*Day-1);
        long silver=w.State.Accounts[Home].Silver;
        Need(!w.ReadWorldTime().Rows.ContainsKey(Offer),"offered before receipt");
        w.AdvanceTo(5);
        var at=w.ReadWorldDay().Rows;
        var book=at["landing_order/"+Home];
        string basis=at.Keys.Single(k=>k.StartsWith("heard_at_home/") && at[k].S("origin")==Home);
        var ballot=at["judgment/"+Home+"/carrier"];
        Need(at.ContainsKey(Offer)==signs && silver-w.State.Accounts[Home].Silver==(signs?3:0),
            $"Wrong use of meal reserve with {cash} silver and {grain} grain");
        Need(book.N("free_silver")==cash-4 && book.N("meal_gap")== (horizon?250-grain:0) &&
            book.N("quoted_wages/"+basis)==3 && book.N("displaced/"+basis,-1)==lost &&
            ballot.N("score:"+basis)==3-lost &&
            ballot.N("score:keep")==0,"opportunity cost or purchase baseline counted twice");
        Need(before.N("silver")==w.Conservation().N("silver") &&
            at.Where(x=>x.Key.StartsWith("due/old")).Sum(x=>x.Value.N("held"))==4,
            "meal risk debited the principal");
    }
    Compare(12,217,3,false);
    Compare(39,217,1,true);
    Compare(40,217,0,true);
    Compare(12,217,0,true,false);
    // With little grain left, preserving the entire uncovered amount
    // used to defeat even a quote funded entirely out of surplus cash.
    var rich=Make(later:0,original:8,cash:260,grain:95);
    rich.AdvanceTo(5);
    var at=rich.ReadWorldDay().Rows;
    Need(at.TryGetValue(Offer,out var bid) && bid.N("escrow")==6 &&
        at["landing_order/"+Home].N("displaced/"+bid.S("evidence"),-1)==0,
        "sufficient surplus was mistaken for an extra cost");
    // At the close of the harvest the next meal belongs to a new
    // 150-day window. Holdings include actual receipts and both stores.
    var forecast=typeof(World).GetMethod("LandingMealGap",BindingFlags.Instance|BindingFlags.NonPublic)
        .CreateDelegate<Func<int,Account,long>>(rich);
    var household=new Account { Id=Home,People=230, Grain=110,
        Numbers={["v5/food_relief_grain"]=8,["garden_stock"]=2} };
    Need(forecast(149,household)==0 && forecast(150,household)==130,
        "harvest-day close missed next season or counted stores twice");
    household.Grain+=130;
    Need(forecast(150,household)==0,"ignored actual receipts");
    Console.WriteLine("PASS marginal meal risk, free balance, harvest boundary and disabled planning");
}

if(args.Length==0 || args.Contains("margin"))MarginalReserve();
if(args.Contains("margin"))return;
ReplyWindow.Check();
if(args.Contains("reply"))return;
LongJourney.Check();
if(args.Contains("long"))return;
ReturnedOrder.Check();
Escort(Start,0);
Escort(18*3600,6*Day+18*3600+137);
var alone=Make(later:0);
alone.AdvanceTo(5);
Need(alone.ReadWorldDay().Rows[Offer].N("hands")==1,"unseen cargo invented");
var scarce=Make(cash:16);
scarce.AdvanceTo(5);
Need(!scarce.ReadWorldDay().Rows.ContainsKey(Offer),"crew took the next principal");
scarce.AdvanceTo(7);
Need(scarce.ReadWorldDay().Rows["due/second6"].N("funded")==1,"scheduled debt no longer funded");
var different=Make(day:8);
different.AdvanceTo(5);
Need(different.ReadWorldDay().Rows[Offer].N("expected_units")==0,"future orders blindly pooled");
var refused=Make(later:0,refusal:true);
refused.AdvanceTo(6);
var closed=refused.ReadWorldDay().Rows;
Need(closed["work_shift/"+Home].S("result")=="declined" && closed[First].N("earned")==0 &&
    closed[Steward].N("declined")==1 && closed[Offer].N("slot/1")==2,"same failed hire repeated");
refused.AdvanceTo(7);
Need(refused.ReadWorldDay().Rows[Party].S("member/0")==First[..^1]+"2","second household never considered");
Console.WriteLine("PASS principal kept, journeys separated, refusal revised");
