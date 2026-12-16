using MingMo.Core;
using MingMo.Core.Continuity;

const string Home="nanjing", Parcel="parcel/nanjing/holding", Head="private:nanjing:land_head",
    Next="private:nanjing:land_head_next", Owner="private:nanjing:land_title",
    Harvest="nanjing/holding/harvest/1/", Debt=Harvest+"tier2", Income=Harvest+"tier1";

static void Check(bool ok,string reason)
{
    if(!ok)throw new InvalidOperationException(reason);
}

static Fact Choice(DomainPlan p,string holder) =>
    p.Facts.Single(f=>f.Topic=="operating_term_choice" && f.S("actor")==holder);

static Fact Harvested(int month) => new Fact { Topic="region_environment_settled",Subject=Home,
    Numbers={["harvest"]=1,["month"]=month} };

// Detached monthly projection, using the actual two layers and their original
// harvest register. The synthetic short term leaves an old, unpaid head rent.
static MonthInput Expiry(bool linked=false)
{
    var options=linked?WholeWorld.Prepare(new WorldOptions()):Game.PrepareNewOptions(new WorldOptions(),Game.WorldBaseline);
    var opening=Geography.Create(options);
    opening.Regions[Home].Numbers["operating_term_months"]=3;
    var i=new MonthInput {Opening=opening,Options=options,State=LandTenure.Initial(opening),
        Accounts=Game.Open(options).State.Accounts,Year=1640};
    i.Accounts[Head].Silver=0;
    for(int month=1;month<=4;month++)
    {
        i.Month=i.MonthOfYear=month;
        i.Day=30*month;
        i.PreviousFacts["environment"]=month==2?new(){Harvested(1)}:new();
        if(month<4)i.State=LandTenure.Plan(i).State;
    }
    i.RentClaims[Debt]=new RentAccount{Id=Debt,Region=Home,Payer=Head,Payee=Owner,Assessed=2,DueMonth=2};
    i.RentClaims[Income]=new RentAccount{Id=Income,Region=Home,Payer=Home,Payee=Head,Assessed=4,DueMonth=2};
    return i;
}

foreach(bool linked in new[]{false,true})
{
    var i=Expiry(linked);
    var region=i.Opening.Regions[Home];
    region.Numbers["rent_silver_per_harvest"]=1;
    var declined=LandTenure.Plan(i);
    Check(declined.Land[Home].S("operating_holder")==Head && !declined.Facts.Any(f=>f.Topic=="operating_right_transferred"),
        "The funded candidate accepted a guaranteed loss.");
    Check(Choice(declined,Next).S("reason")=="declined" && Choice(declined,Next).N("available")==4 &&
        declined.State.Rows[Parcel].N("operating_expires")==3,"Refusal was treated as renewal or lack of cash.");

    region.Numbers["rent_silver_per_harvest"]=4;
    i.RentClaims[Debt].InPayment=1;
    i.PreviousFacts["environment"]=new(){Harvested(3)};
    var moved=LandTenure.Plan(i);
    var transfer=moved.Facts.Single(f=>f.Topic=="operating_right_transferred");
    Check(Choice(moved,Head).S("reason")=="declined" && Choice(moved,Head).N("due")==1 &&
        Choice(moved,Next).S("action")=="take_term" && transfer.Refs.Contains(Choice(moved,Next).S("intent")) &&
        moved.Land[Home].S("operating_holder")==Next && moved.State.Rows[Parcel].N("operating_version")==2 &&
        moved.State.Rows[Parcel].N("operating_expires")==6,"Two independent choices did not commit a viable replacement.");
    Check(moved.Land[Home].S("title_owner")==Owner && moved.State.Rows["rent/"+Debt].S("payer")==Head &&
        moved.State.Rows["rent/nanjing/holding/harvest/3/tier2"].S("payer")==Head &&
        i.RentClaims[Debt].InPayment==1 && i.Accounts[Next].Silver==4 && i.State.Rows[Parcel].S("operating_holder")==Head,
        "Expiry rewrote prior harvest rights, custody, money or the input.");
    i.State=moved.State;
    i.Month=i.MonthOfYear=5;i.Day=150;
    i.PreviousFacts["environment"]=new(){Harvested(4)};
    var later=LandTenure.Plan(i);
    Check(later.State.Rows["rent/nanjing/holding/harvest/4/tier2"].S("payer")==Next &&
        later.State.Rows["rent/"+Debt].S("payer")==Head && !later.Facts.Any(f=>f.Topic=="operating_term_choice"),
        "The new term failed to govern the next real assessment or was reopened early.");
}
Console.WriteLine("PASS ordinary and linked projections, adverse and positive terms, original harvest and custody");

var controls=Expiry();
void NoReplacement(string why)
{
    var plan=LandTenure.Plan(controls);
    Check(plan.Land[Home].S("operating_holder")==Head && plan.State.Rows[Parcel].N("operating_version")==1 &&
        !plan.Facts.Any(f=>f.Topic=="operating_right_transferred" ||
            f.Topic=="operating_term_choice" && f.S("actor")==Next && f.S("action")=="take_term"),why);
}
controls.Accounts[Head].Silver=2;
NoReplacement("An incumbent still holding the full rent lost protection on an unpaid line.");
controls.Accounts[Head].Silver=0;
controls.Accounts[Next].WorkingCapital=3;
NoReplacement("The successor used earmarked capital.");
controls.Accounts[Next].WorkingCapital=2;
NoReplacement("A marginal applicant with no buffer ignored collection risk.");
Check(Choice(LandTenure.Plan(controls),Next).S("reason")=="declined","No independent marginal bid.");
controls.Accounts[Next].WorkingCapital=0;
controls.RentClaims[Debt].InPayment=2;
NoReplacement("A fully committed debt was used to oust the incumbent.");
controls.RentClaims[Debt].InPayment=0;
controls.RentClaims[Debt].Paid=2;
NoReplacement("A delayed settlement notice was mistaken for default.");
controls.RentClaims[Debt].Paid=0;
controls.RentClaims[Debt].Payee=Next;
NoReplacement("An unrelated creditor supplied the legal basis for replacement.");
controls.RentClaims[Debt].Payee=Owner;
controls.Accounts[Next].Location="suzhou";
NoReplacement("A nonlocal holder accepted a local operating right.");
controls.Accounts[Next].Location=Home;
controls.State.Rows[Parcel].Numbers["operating_transferable"]=0;
NoReplacement("The registry did not permit assignment.");
controls.State.Rows[Parcel].Numbers["operating_transferable"]=1;
controls.Accounts[Owner].Numbers["estate_frozen_day"]=86;
NoReplacement("A frozen title permitted a new grant.");
controls.Accounts[Owner].Numbers.Clear();
controls.Options.Parameters["v5/autonomy"]=new Record{Numbers={["enabled"]=0}};
controls.Opening.Regions[Home].Numbers["rent_silver_per_harvest"]=1;
var legacy=LandTenure.Plan(controls);
Check(legacy.Land[Home].S("operating_holder")==Next && !legacy.Facts.Any(f=>f.Topic=="operating_term_choice"),
    "Explicit comparison did not preserve the old procedure.");
Console.WriteLine("PASS restrictions, default verification and compatibility");

var mail=Expiry();
mail.State.Rows[Parcel].Numbers["operating_expires"]=4;
mail.State=LandTenure.Plan(mail).State;
mail.Day=150;mail.Month=mail.MonthOfYear=5;
mail.RentClaims[Income].Paid=4;
var note=mail.Known["local"]=new Observation{Id="rent-letter",Topic="rent_settled",Source="region:"+Home,
    Recipient="region:"+Home,SourceMonth=3,ReceivedMonth=4,Status="withheld",
    Values=new Record{Text={["region"]=Home,["obligation_id"]=Income,["payer"]=Home,["payee"]=Head},
        Numbers={["paid"]=4,["amount"]=4,["post_readable_day"]=93},Refs={"settled-flow"}}};
void Unknown(string why)
{
    var p=LandTenure.Plan(mail);
    Check(p.Land[Home].S("operating_holder")==Next && !Choice(p,Head).Refs.Contains(note.Id) &&
        !Choice(p,Next).Refs.Contains(note.Id),why);
}
Unknown("An undisclosed payment influenced the risk estimate.");
note.Status="received";note.Values.Numbers["post_readable_day"]=121;
Unknown("The decision read later mail.");
note.Values.Numbers["post_readable_day"]=93;
note.Values.Text["payee"]=Next;
Unknown("The wrong payee learned a receipt.");
note.Values.Text["payee"]=Head;
var renewed=LandTenure.Plan(mail);
Check(renewed.Land[Home].S("operating_holder")==Head && renewed.State.Rows[Parcel].N("operating_expires")==7 &&
    Choice(renewed,Head).S("action")=="renew_term" && Choice(renewed,Head).Refs.Contains(note.Id) &&
    renewed.Facts.Count(f=>f.Topic=="operating_term_choice")==1 && mail.RentClaims[Debt].Paid==0,
    "The holder could not renew on its own known collection history without clearing an unrelated obligation.");
Console.WriteLine("PASS local delivery, independent knowledge and voluntary renewal");

// A previous closed month and a mid-review reload have to lead to the same
// native decision. Neither run edits world accounts or the original lease.
static void Native(bool linked,bool disable)
{
    var options=new WorldOptions();
    if(disable)options.Parameters["v5/autonomy"]=new Record{Numbers={["enabled"]=0}};
    var w=linked?Game.OpenWorld(options):Game.OpenNew(options,Game.WorldBaseline);
    var silver=w.Conservation().N("silver");
    w.AdvanceToSecond(389*World.SecondsPerDay+12345);
    var restored=Game.Restore(w.Save());
    restored.AdvanceTo(390);
    w.AdvanceTo(390);
    var s=w.State;
    var decisions=s.Batches[13].Facts["land"].Where(f=>f.Topic=="operating_term_choice").ToList();
    Check(w.StateHash()==restored.StateHash() && w.Conservation().N("silver")==silver,
        "A mid-day restore changed the decision or the silver balance.");
    if(disable)Check(decisions.Count==0,"World did not pass through the comparison switch.");
    else
    {
        var renewal=decisions.Single(f=>f.S("actor")==Head);
        Check(renewal.S("action")=="renew_term" && renewal.N("day")==390 &&
            renewal.Refs.Any(id=>s.SignalPools.TryGetValue(id,out var n) && n.Topic=="rent_settled" &&
                n.Values.S("payee")==Head && n.Values.N("post_readable_day")<=360),
            "The actual operator did not renew using its own readable receipts.");
    }
    Console.WriteLine($"PASS D390 linked={linked} disabled={disable} decisions={decisions.Count} {w.StateHash()}");
}
if(args.Contains("--projection"))return;
if(args.Contains("--comparison"))Native(false,true);
else
{
    Native(false,false);
    Native(true,false);
}
