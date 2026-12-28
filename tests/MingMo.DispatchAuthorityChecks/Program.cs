using System.Reflection;
using MingMo.Core;

// Change a single piece of evidence on an otherwise identical cut. No
// public API lets a caller edit the closed or reserved books.
const BindingFlags Private=BindingFlags.NonPublic|BindingFlags.Instance;
static T Field<T>(World w,string name)=>(T)typeof(World).GetField(name,Private).GetValue(w);
static DomainState Book(World w)=>Field<WorldState>(w,"state").Domains[World.DayFrame];
static void Require(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}

static void Canal()
{
    const string site="middle_yangtze",key="canal/"+site,seat="member/"+site+"/steward/1";
    World Start()
    {
        var world=Game.OpenNew(new WorldOptions {Parameters={
            ["v5/canal/"+site]=new Record{Numbers={["damage"]=30,["deadline_day"]=40}}}},Game.WorldBaseline);
        world.AdvanceTo(2);
        return world;
    }
    var w=Start();
    var opening=w.State.Accounts[site];
    var resident=typeof(World).GetMethod("Participant",Private)
        .CreateDelegate<Func<DomainState,string,string,long,int,string,Record>>(w);
    resident(Book(w),site,"steward",1,2,"").Text["role"]="clerk";
    w.AdvanceTo(3);
    var blocked=w.ReadWorldDay().Rows[key];
    Require(blocked.N("released_day")==0 && blocked.N("held_kits")==0 &&
        w.State.Accounts[site].Silver==opening.Silver &&
        w.State.Accounts[site].SectorStock["iron_tools"]==opening.SectorStock["iron_tools"],
        "a deputy charged an unwilling private account without a steward");
    foreach(string item in new[]{"canal_kit/","canal_wage/"})
    {
        var changed=Start();
        changed.CommitDayPhase(3,"P1",changed.DayPhaseToken());
        var reserved=Field<DomainState>(changed,"reservedDay");
        reserved.Rows[item+site].Text["authority/account"]="another-payer";
        bool rejected=false;
        try { changed.AdvanceToSecond(2L*World.SecondsPerDay+7*3600); }
        catch(InvalidOperationException e) when(e.Message=="Invalid canal release"){ rejected=true; }
        Require(rejected && changed.State.Accounts[site].Silver==opening.Silver &&
            changed.State.Accounts[site].SectorStock["iron_tools"]==opening.SectorStock["iron_tools"],
            "incorrect contribution released at 07h "+item);
    }
    var good=Start();
    good.AdvanceTo(3);
    var frame=good.ReadWorldDay().Rows;
    Require(frame[key].N("released_day")==3 && frame[key].N("wage_held")==1 &&
        frame["canal_wage/"+site].S("authority/actor")==frame[seat].S("id") &&
        frame["canal_kit/"+site].N("authority/amount")==1,"private release lost the local subscriber or kit");
    Book(good).Rows[seat].Text["role"]="clerk";
    good.AdvanceTo(4);
    Require(good.ReadWorldDay().Rows[key].N("paid")==1 && good.State.Accounts[site].Silver==opening.Silver,
        "removing the steward stranded the prior wage");
}

static void Landing()
{
    const string home=Scenario.From,seat="member/"+home+"/steward/1",offer="work_offer/"+home;
    var scenario=new Scenario();
    var good=scenario.Open();
    while(good.Day<20 && !good.ReadWorldDay().Rows.ContainsKey(offer))good.AdvanceTo(good.Day+1);
    var approved=good.ReadWorldDay().Rows;
    Require(approved.ContainsKey(offer),"no actual rescue offer");
    var blocked=scenario.Open();
    blocked.AdvanceTo(good.Day-1);
    var resident=typeof(World).GetMethod("Participant",Private)
        .CreateDelegate<Func<DomainState,string,string,long,int,string,Record>>(blocked);
    resident(Book(blocked),home,"steward",1,blocked.Day,"").Text["role"]="clerk";
    blocked.AdvanceTo(good.Day);
    var denied=blocked.ReadWorldDay().Rows;
    Require(!denied.ContainsKey(offer) && blocked.State.Accounts[home].Silver==
        good.State.Accounts[home].Silver+approved[offer].N("escrow") && blocked.State.Accounts[home].Grain==
        good.State.Accounts[home].Grain+approved[offer].N("pack"),"wrong landing office spent the regional purse");
    Require(approved["landing_order/"+home].S("authority/actor")==approved[seat].S("id") &&
        approved["landing_order/"+home].N("authority/amount")==approved[offer].N("escrow") &&
        approved["landing_pack/"+home].N("authority/amount")==approved[offer].N("pack") &&
        approved["landing_pack/"+home].S("authority/source")==approved[offer].S("decision"),
        "escrow was not tied to its actual subscriber");
}

static void Return()
{
    const string edge="suzhou>songjiang",ticket="granary/order/"+edge,party="outstation/"+edge;
    World Open()=>(World)typeof(ReturnedOrder).GetMethod("Open",BindingFlags.NonPublic|BindingFlags.Static)
        .Invoke(null,new object[]{null,11,0L,0L,false,false});
    var good=Open();
    while(good.Day<30 && !(good.ReadWorldDay().Rows.TryGetValue(party,out var r) && r.N("post_held")>0))
        good.AdvanceTo(good.Day+1);
    var before=good.ReadWorldDay().Rows[ticket];
    Require(before.N("order_sent_day")==good.Day,"no return courier");
    var cut=Open();
    cut.AdvanceTo(good.Day-1);
    Book(cut).Rows[ticket].Text["return_authority"]="an-unrelated-order";
    cut.AdvanceTo(good.Day);
    var after=cut.ReadWorldDay().Rows;
    Require(after[ticket].S("stage")=="await_letter" && after[ticket].N("escrow")==before.N("escrow") &&
        after[party].N("post_held")==0 && after[party].S("phase")=="returning" &&
        cut.State.Accounts["songjiang"].Silver==good.State.Accounts["songjiang"].Silver+1,
        "an unrelated post approval charged a courier fee");
    var accepted=good.ReadWorldDay().Rows["return_mandate/"+edge];
    Require(accepted.N("authority/limit")==1 && accepted.N("authority/amount")==1 &&
        accepted.S("authority/source")==before.S("return_authority") &&
        accepted.S("consent")==before.S("return_intent"),"lost separate courier consent");
    var withdrawn=Open();
    withdrawn.AdvanceTo(good.Day-1);
    var mandate=Book(withdrawn).Rows["return_mandate/"+edge];
    long now=good.Day*(long)World.SecondsPerDay;
    mandate.Numbers["authority/withdrawal"]=mandate.Numbers["authority/notice"]=now;
    withdrawn.AdvanceTo(good.Day);
    Require(withdrawn.ReadWorldDay().Rows[party].N("post_held")==0 &&
        withdrawn.State.Accounts["songjiang"].Silver==cut.State.Accounts["songjiang"].Silver,
        "a withdrawal at departure did not prevent the fee");
    good.AdvanceTo(good.Day+4);
    Require(good.ReadWorldDay().Rows[ticket].N("return_fee_paid")==1,"a prior post fee was not delivered");
}
int errors=0;
foreach(var (name,test) in new Dictionary<string,Action>{
    ["canal contribution"]=Canal,["landing charter"]=Landing,["return post"]=Return})
{
    try { test(); Console.WriteLine("PASS "+name); }
    catch(Exception e){Console.Error.WriteLine(e);errors++;}
}
return errors;
