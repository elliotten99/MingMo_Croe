using MingMo.Core;
using MingMo.Core.People.Livelihood;
using MingMo.Core.Continuity;

static void Check(bool pass,string reason)
{
    if(!pass)throw new InvalidOperationException(reason);
}

static WorldOptions Controlled(long rate=2)
{
    var options=new WorldOptions{StartYear=1640,Seed=0};
    options.Parameters["private_employment"]=new Record{Numbers={["controlled_piece_rate"]=rate}};
    return options;
}

static void Terms()
{
    var input=new MonthInput{Month=4,Day=91,Options=Game.PrepareNewOptions(Controlled(),Game.WorldBaseline)};
    var region=new RegionSpec{Id="r",Numbers={["textile_frames"]=8}};
    var a=new Account{Id="r",Location="r",Fiber=8,People=800,NonfarmWorkers=8,
        Silver=18,WorkingCapital=3,Need=12,Numbers={["due_cash_reserve"]=2,["own_wage_capital"]=4,
        ["earned_wage_receipt/sale"]=5,["cotton_proceeds/sale"]=2,["commercial_proceeds/sale"]=3}};
    input.Opening.Regions.Add("r",region);
    input.Accounts.Add("r",a);
    input.State.Row("r").Numbers["labor_requested"]=8;
    var receipt=new Observation{Id="sale",Topic="fiber_paid",Recipient="region:r",Source="region:b",
        SourceMonth=2,ReceivedMonth=3,Status="received",Values=new Record{
            Numbers={["fiber"]=8,["silver"]=5},Text={["origin"]="r",["destination"]="b"},Refs={"remittance"}}};
    input.Known.Add("sale",receipt);
    input.Known.Add("copy",receipt);
    Fact Forecast()
    {
        var plan=new DomainPlan();
        PrivateEmployment.PlanRecruitment(input,plan);
        return plan.Facts.SingleOrDefault();
    }
    var post=Forecast();
    Check(post.N("unit_wage")==2 && post.N("hours")==4 && post.N("own_capital")==3 &&
        post.Refs.SequenceEqual(new[]{"sale","capital/"+post.Basis}),"Only four whole units fit nine silver");
    var wallet=new Account{Id=WageGroupCustody.HolderId("r"),Location="r"};
    a.Silver-=8;
    var funds=new Dictionary<string,long>{{"sale",5},{"capital/"+post.Basis,3}};
    Check(RegionalShiftOffer.ValidatePlacement(post,a,wallet,funds,3,8,8,120)==1,"Funded gap is a unit, not two silver");
    a.Silver+=8;
    receipt.Status="pending";
    Check(Forecast().N("hours")==2,"Unread receipts cannot be reused as capital");
    a.Numbers.Remove("own_wage_capital");
    Check(Forecast()==null,"No inferred own capital");
    receipt.Status="received";
    Check(Forecast().N("hours")==2 && Forecast().N("own_capital")==0,"Split, duplicated sale counted once");
    a.Silver=10;
    Check(Forecast()==null,"Loan, food and debt are protected");
    a.Silver=18;
    foreach(string profile in new[]{Game.CurrentBaseline,Game.EmploymentBaseline})
    {
        input.Options=Game.PrepareNewOptions(Controlled(),profile);
        a.Numbers["earned_wage_budget"]=5;
        Check(Forecast().N("unit_wage")==1,"Old profiles retain one silver");
    }
    input.Options=Game.PrepareNewOptions(Controlled(),Game.WorldBaseline);
    input.Options.Parameters["v5/autonomy"]=new Record{Numbers={["enabled"]=0}};
    Check(Forecast().N("unit_wage")==1,"Disabled V5 control");
    Console.WriteLine("PASS mixed sources, retained cash, due, duplicate, unread, old profiles");
}

static void Shares()
{
    var locals=new Account{Id="r",People=20,MigrationOut=1};
    var wallet=new Account{Id=WageGroupCustody.HolderId("r"),Location="r",Silver=17,
        Text={["last_wage_basis"]="job"},Numbers={["last_wage_month"]=1,["last_wage_hours"]=3,
            ["last_wage_silver"]=6,["last_wage_unit_wage"]=2,["last_wage_unspent"]=5}};
    var holding=WageGroupCustody.ReadHolding("r",2,locals,wallet,true);
    Check(holding.PresentPaidWorkers==2 && holding.SpendableSilver==3,"Upper cost of untraced exit");
    var earned=new Fact{Numbers={["worked_hours"]=3,["output_units"]=3,["fiber_used"]=3,["unit_wage"]=2},
        Text={["pay_basis"]="piece"}};
    var first=EmploymentSettlement.Calculate(earned,8,3,true);
    var last=EmploymentSettlement.Calculate(earned,8,3,true,first.N("settled_silver"),first.N("released_silver"));
    Check(first.N("locked_silver")==3 && first.N("released_silver")==2 &&
        last.N("paid_silver")==3 && last.N("released_silver")==0 && last.N("settled_silver")==6,
        "An installment neither repays nor refunds twice");
    earned.Numbers["unit_wage"]=long.MaxValue;
    try { EmploymentSettlement.Calculate(earned,8,3,true); throw new Exception("Unchecked overflow"); }
    catch(OverflowException) { }
    Console.WriteLine("PASS wage share after exits, partial lock, completion, overflow");
}

static IEnumerable<DomainRule> StandardRules()=>
    (IEnumerable<DomainRule>)typeof(Game).GetMethod("Rules",System.Reflection.BindingFlags.Static|
        System.Reflection.BindingFlags.NonPublic).Invoke(null,null);

static (World World,Opening Opening,WorldOptions Options) Workshop(bool fixedRate=true)
{
    var o=Game.PrepareNewOptions(Controlled(),Game.WorldBaseline);
    if(!fixedRate)o.Parameters["private_employment"].Numbers.Remove("controlled_piece_rate");
    o.Parameters["private_employment"].Numbers["trial_workers"]=2;
    var opening=Geography.Create(o);
    // Synthetic capacity and cotton stocks, with baseline mortality set
    // to zero so at least one small ticket has a provable remaining share.
    // No volunteer, payment, journey, reply or production is inserted.
    opening.NaturePolicy.Numbers["base_death_rate_bp"]=0;
    foreach(var r in opening.Regions.Values)
    {
        r.Fiber=24;
        r.Cloth=0;
        r.Yarn=r.People>200?0:1;
        r.Numbers["textile_frames"]=r.People>200?1:2;
    }
    return (new World(opening,o,StandardRules()),opening,o);
}

static void ControlledWorld()
{
    var (world,opening,o)=Workshop();
    var before=world.Conservation();
    world.AdvanceTo(209);
    var resumed=World.Load(world.Save(),opening,o,StandardRules());
    // Delivery establishes eligibility. Regular spinning can still use all
    // the cotton and frames. Compare both cutoffs through the first actual
    // award, then reload the beneficiary and settle the following month.
    var constrained=new HashSet<string>();
    int awardDay=0;
    for(int day=210;day<=420 && awardDay==0;day+=30)
    {
        world.AdvanceTo(day);
        resumed.AdvanceToSecond(day*(long)World.SecondsPerDay-1);
        resumed.AdvanceTo(day);
        Check(world.StateHash()==resumed.StateHash(),"Interrupted month-end D"+day);
        var entries=world.State.Batches[day/30].Facts["settlement"];
        foreach(var choice in entries.Where(f=>f.Topic=="production_choice" && f.N("arrival_candidates")>0))
        {
            var site=choice.Subject;
            if(choice.N("additional_capacity")==0)
            {
                Check(choice.N("hire_units")==0 && choice.S("winner")!="arrival" &&
                    !entries.Any(f=>f.Topic=="employment_earned" && f.Subject==site),
                    "A delivered application created work without spare capacity");
                constrained.Add(site);
            }
            if(choice.S("winner")!="arrival")continue;
            var wage=entries.Single(f=>f.Topic=="employment_earned" && f.Subject==site);
            Check(choice.N("hire_units")>0 && choice.N("additional_units")==choice.N("hire_units") &&
                wage.N("worked_hours")==choice.N("hire_units") && wage.N("paid_silver")==2*wage.N("worked_hours"),
                "Arrival award lacked incremental production or actual pay");
            if(!constrained.Contains(site))continue;
            awardDay=day;
            Console.WriteLine($"PASS {site} D{day} arrival award after constrained applications");
        }
    }
    Check(awardDay>0,"No delivered ticket won at a previously constrained site by D420");
    var reloaded=World.Load(resumed.Save(),opening,o,StandardRules());
    world.AdvanceTo(awardDay+30);
    reloaded.AdvanceTo(awardDay+30);
    Check(world.StateHash()==reloaded.StateHash(),"Beneficiary custody on reload");
    Conserved(before,world.Conservation());
    Settlements(world.State);
}

static void Conserved(Record before,Record after)
{
    Check(after.N("people")+after.N("deaths")-after.N("births")==before.N("people") &&
        after.N("grain")+after.N("consumed")-after.N("produced")==before.N("grain") &&
        after.N("fiber")+after.N("fiber_used")-after.N("fiber_produced")==before.N("fiber") &&
        after.N("yarn")+after.N("yarn_used")-after.N("yarn_produced")==before.N("yarn") &&
        after.N("silver")==before.N("silver"),"World holdings including transit must reconcile");
}

static void Settlements(WorldState closed)
{
    static long Funds(Fact row)=>row.Numbers.Where(p=>p.Key.StartsWith("funding/")).Sum(p=>p.Value);
    int refunds=0,partial=0,groups=0,tickets=0,renewal=0;
    foreach(var batch in closed.Batches.Values)
    {
        var ledger=batch.Facts["settlement"];
        foreach(var hold in ledger.Where(f=>f.Topic=="private_wage_reserved"))
        {
            var rid=hold.Subject;
            Fact Entry(string topic)=>ledger.SingleOrDefault(f=>f.Topic==topic && f.Subject==rid);
            var paid=Entry("private_wage_settled")??Entry("employment_earned");
            long booked=hold.N("offered_hours"), worked=paid?.N("worked_hours")??0;
            long refund=Entry("private_wage_released")?.N("released_silver")??0;
            var plan=Entry("production_choice");
            Check(hold.N("unit_wage")==2 && hold.N("reserved_silver")==2*booked && Funds(hold)==2*booked &&
                worked<=booked && refund==2*(booked-worked) && refund==plan.N("released_silver") &&
                hold.N("funded_unworked_hours")==Math.Min(booked,Math.Min(hold.N("available_fiber"),
                hold.N("usable_frames")))-worked,"Reservation or unused balance");
            if(worked==0){refunds++; continue;}
            if(refund>0)partial++;
            Check(Funds(paid)==2*worked && paid.N("paid_silver")==2*worked && paid.N("unit_wage")==2 &&
                paid.N("output_units")==worked && paid.N("fiber_used")==worked &&
                batch.Industry[rid].YarnProduced==plan.N("chosen_output") && plan.N("additional_units")==worked &&
                paid.Numbers.Where(p=>p.Key.StartsWith("funding/")).All(p=>p.Value<=hold.N(p.Key)),
                "Actual production and paid funding");
            var holder=paid.S("recipient");
            var wallet=closed.Accounts[holder];
            Check(hold.S("recipient")==holder && wallet.People==0,"No extra resident or payee");
            if(paid.Topic=="employment_earned")
            {
                tickets++;
                var agreement=batch.Facts["employment_agreement"].Single(f=>f.Basis==paid.Basis);
                var installment=Entry("employment_installment");
                var invitation=closed.SignalPools[agreement.S("notice")];
                var reply=closed.SignalPools.Values.Single(o=>o.Topic=="regional_trial_application" &&
                    o.Values.S("notice")==invitation.Id);
                Check(invitation.Status=="received" && reply.Status=="received" &&
                    invitation.Values.N("unit_wage")==2 && reply.Values.N("unit_wage")==2 &&
                    closed.SignalPools[invitation.Values.S("posting")].Values.N("unit_wage")==2 &&
                    agreement.N("unit_wage")==2 && agreement.N("people")==worked &&
                    agreement.S("recipient")==holder && wallet.N("beneficiary_count")==worked &&
                    installment.S("business_key")==agreement.Basis && installment.N("received_silver")==worked*2 &&
                    installment.N("released_silver")==0 && installment.N("arrears_silver")==0 &&
                    wallet.S("received_in_person")==installment.Basis,"One posted ticket installment");
                continue;
            }
            groups++;
            if(!closed.Batches.TryGetValue(batch.Month+1,out var next))continue;
            var labor=next.Facts["environment"].Single(f=>f.Subject==rid && f.Topic=="private_wage_labor_available");
            var delivery=closed.SignalPools[labor.S("payment_receipt")];
            Check(delivery.Status=="received" && delivery.Recipient=="group:"+holder &&
                delivery.Values.N("unit_wage")==2 && delivery.Values.N("paid_silver")==2*worked &&
                delivery.Values.Refs.Single()==paid.Basis && paid.N("cohort_workers")==worked &&
                labor.N("source_paid_silver")==2*worked && labor.N("source_worked_hours")==worked &&
                next.OpeningBalances[holder].N("last_wage_unspent")==worked*2 &&
                labor.N("renewal_willing_lower_bound")<=worked,"Delivered work and wage evidence");
            if(labor.N("renewal_willing_lower_bound")>0)renewal++;
        }
    }
    Console.WriteLine($"controlled P2 group={groups} renewal={renewal} arrival={tickets} full_refund={refunds} partial={partial}");
    Check(groups>0 && renewal>0 && tickets>0 && refunds>0 && partial>0,"Missing controlled execution branch");
}


static void ClosedFood()
{
    string holder=WageGroupCustody.HolderId("r");
    var vendor=new Account{Id="r",People=8};
    var opening=new Account{Id=holder,Location="r",Silver=2,Text={["last_wage_basis"]="paid"},
        Numbers={["last_wage_month"]=1,["last_wage_hours"]=1,["last_wage_unit_wage"]=2,["last_wage_silver"]=2,
            ["last_wage_unspent"]=2,["last_wage_deaths"]=0,["last_wage_migration_out"]=0}};
    var pay=new Fact{Topic="private_wage_settled",Subject="r",Basis="paid",
        Text={["recipient"]=holder,["employer"]="r",["worker_group"]=PrivateEmployment.Group,["task"]=PrivateEmployment.Task},
        Numbers={["as_of"]=1,["unit_wage"]=2,["paid_silver"]=2,["worked_hours"]=1,["fiber_used"]=1,["output_units"]=1,
            ["resident_deaths_at_pay"]=0,["resident_migration_out_at_pay"]=0,["funding/sale"]=2},Refs={"sale"}};
    var purchased=new Fact{Topic="worker_food_purchased",Subject="r",Basis="purchase",
        Text={["seller"]="r",["buyer"]=holder},Numbers={["as_of"]=2,["grain"]=1,["silver"]=2,["unit_price"]=2},
        Refs={pay.Basis}};
    var closed=new WorldState{Day=60,Month=2};
    var source=closed.Batches[1]=new Batch{Month=1,CutoffExclusive=30,Id="source"};
    source.Facts["settlement"]=new List<Fact>{pay};
    var bought=closed.Batches[2]=new Batch{Month=2,CutoffExclusive=60};
    bought.OpeningBalances[holder]=opening;
    bought.Facts["settlement"]=new List<Fact>{purchased};
    var current=new Account{Id=holder,Location="r",Grain=1,Text={["last_wage_basis"]="later",
        ["worker_owned_food_basis"]=purchased.Basis,["worker_owned_food_pay_basis"]=pay.Basis},
        Numbers={["worker_owned_food_day"]=60,["worker_owned_food_pay_present"]=1,["worker_owned_food_pay_exits"]=0,
            ["worker_owned_food_pay_deaths"]=0}};
    bool Backed()=>WageFoodLot.IsBackedByClosedPay(closed,vendor,current,61);
    Check(Backed() && WagePaymentNotice.Create(source,opening,pay)?.Values.N("unit_wage")==2,"Old stock at its original rate");
    pay.Numbers["unit_wage"]=1;
    Check(!Backed() && WagePaymentNotice.Create(source,opening,pay)==null,"Repriced payroll");
    pay.Numbers["unit_wage"]=2;
    pay.Numbers["funding/sale"]=1;
    Check(WagePaymentNotice.Create(source,opening,pay)==null,"Underfunded payroll");
    Console.WriteLine("PASS two-silver food lot, original basis, repricing, funding evidence");
}

static void DynamicWorld()
{
    var (world,opening,o)=Workshop(false);
    var start=world.Conservation();
    world.AdvanceTo(30);
    var afterQuote=world.Save();
    var posted=world.State.SignalPools.Values.Where(m=>m.Topic=="worker_food_offer" &&
        m.Values.N("unit_price")==2 && m.Status=="pending").ToArray();
    world.AdvanceTo(32);
    var closed=world.State;
    var quote=posted.First(m=>closed.SignalPools.Values.Any(p=>p.Topic=="group_paid_work_offer" &&
        p.Recipient==m.Recipient && p.Status=="received"));
    string rid=quote.Values.S("seller"), holder=quote.Values.S("buyer");
    Check(closed.SignalPools[quote.Id].Values.N("post_readable_day")<=33 &&
        !closed.SignalPools.Values.Any(p=>p.Topic=="group_paid_work_response" && p.Source==quote.Recipient),
        "A group cannot answer on delivery day");
    var noPrice=World.Load(afterQuote,opening,o,StandardRules());
    noPrice.WithholdStatistic(quote.Id,"hold-buyer-price");
    noPrice.AdvanceTo(33);
    world.AdvanceTo(33);
    Observation Reply(WorldState state,int period)=>state.SignalPools.Values.Single(p=>
        p.Topic=="group_paid_work_response" && p.Source==quote.Recipient && p.SourceMonth==period);
    var refusal=Reply(world.State,2);
    Check(refusal.Values.S("action")=="decline_paid_work" && refusal.Values.N("hours")==0 &&
        refusal.Values.Refs.Count==1 && !refusal.Values.Refs.Contains(quote.Id) &&
        !refusal.Values.Numbers.ContainsKey("floor") && Reply(noPrice.State,2).Values.S("action")=="accept_paid_work",
        "Only the delivered local price can change acceptance");
    Check(noPrice.Conservation().N("silver")==world.Conservation().N("silver"),"Mail minted money");

    world.AdvanceTo(123);
    var late=Reply(world.State,5);
    Check(late.Status=="pending" && late.Values.S("action")=="decline_paid_work","Need an actual refusal in transit");
    var noReply=World.Load(world.Save(),opening,o,StandardRules());
    noReply.WithholdStatistic(late.Id,"hold-price-refusal");
    world.AdvanceTo(151);
    noReply.AdvanceTo(151);
    Fact Order(WorldState s,int m)=>s.Batches[m].Facts["settlement"].Single(f=>f.Topic=="production_choice" && f.Subject==rid);
    Observation Offer(WorldState s,int m)=>s.SignalPools.Values.Single(p=>p.Topic=="group_paid_work_offer" &&
        p.Recipient==quote.Recipient && p.SourceMonth==m);
    var known=world.State;
    var missing=noReply.State;
    var review=Order(known,5);
    Check(Order(known,2).N("additional_capacity")==0 && Offer(known,3).Values.N("unit_wage")==1,
        "A refusal alone cannot justify a premium");
    Check(review.N("additional_capacity")>review.N("hire_units") && review.S("group_response")=="below_floor" &&
        review.Refs.Contains(late.Id) && Order(missing,5).S("group_response")=="unheard" &&
        Offer(known,6).Values.N("unit_wage")==2 && Offer(missing,6).Values.N("unit_wage")==1 &&
        known.Accounts[holder].Silver==missing.Accounts[holder].Silver,
        "Only the employer's received refusal can support a higher offer");
    world.AdvanceTo(180);
    noReply.AdvanceTo(180);
    var paid=world.State;
    var control=noReply.State;
    var hire=Order(paid,6);
    var wage=paid.Batches[6].Facts["settlement"].Single(f=>f.Subject==rid && f.Topic=="private_wage_settled");
    Check(hire.S("rate_reason")=="unfilled_after_refusal" && hire.Refs.Contains(review.Basis) &&
        hire.S("group_response")=="accepted" && hire.N("hire_units")==1 && Order(control,6).N("hire_units")==0 &&
        wage.N("unit_wage")==2 && wage.N("paid_silver")==2 && wage.N("output_units")==1 &&
        paid.Accounts[holder].Silver-control.Accounts[holder].Silver==2 && paid.Accounts[rid].Silver-control.Accounts[rid].Silver==-2,
        "The price difference must reach production and both real accounts");
    Conserved(start,world.Conservation());
    Conserved(start,noReply.Conservation());
    var payment=paid.SignalPools.Values.Single(m=>m.Topic=="wage_group_pay_received" &&
        m.Values.Refs.Count==1 && m.Values.Refs[0]==wage.Basis);
    var noReceipt=World.Load(world.Save(),opening,o,StandardRules());
    noReceipt.WithholdStatistic(payment.Id,"hold-earned-notice");
    world.AdvanceTo(183);
    noReceipt.AdvanceTo(183);
    Check(world.State.Accounts[holder].Silver==noReceipt.State.Accounts[holder].Silver &&
        world.State.SignalPools[payment.Id].Status=="received" && noReceipt.State.SignalPools[payment.Id].Status=="withheld",
        "A withheld confirmation changes knowledge, never ownership");
    world.AdvanceTo(210);
    noReceipt.AdvanceTo(210);
    Fact Labor(World w)=>w.State.Batches[7].Facts["environment"].Single(f=>f.Subject==rid &&
        f.Topic=="private_wage_labor_available");
    var informed=Labor(world);
    var uninformed=Labor(noReceipt);
    Check(informed.N("source_worked_hours")==1 && informed.N("source_paid_silver")==2 &&
        informed.S("payment_receipt")==payment.Id && uninformed.N("source_worked_hours")==0 &&
        uninformed.N("source_paid_silver")==0 && !uninformed.Refs.Contains(wage.Basis),
        "Renewal must use only the previous received payment");
    Conserved(start,world.Conservation());
    Conserved(start,noReceipt.Conservation());
    Console.WriteLine("PASS D210 prior paid evidence 1 unit / 2 silver, withheld 0 / 0");
    Console.WriteLine($"PASS automatic {rid} D33 food quote decline vs accept, D151 refusal price 2 vs 1, D180 work 1 vs 0 and pay 2 vs 0");
}

static void PriceReview()
{
    var prior=new Fact {Text={["group_response"]="below_floor"},Numbers={["unit_wage"]=1,
        ["additional_capacity"]=3,["hire_units"]=0,["conditional_workers"]=2,["as_of"]=4},
        Refs={"workshop/4","reply/4"}};
    long Bid(long budget=4)=>Piecework.Quote(prior,budget,3).Rate;
    Check(Bid()==2 && Bid(1)==1 && Bid(0)==0,"Increment requires cash and a vacancy");
    prior.Numbers["conditional_workers"]=0;
    Check(Bid()==1,"Price cannot make an unverified pool available");
    prior.Numbers["conditional_workers"]=2;
    prior.Numbers["additional_capacity"]=0;
    Check(Bid()==1,"Full self-supply is not a shortage");
    prior.Numbers["additional_capacity"]=3;
    prior.Text["group_response"]="unheard";
    Check(Bid()==1,"No answer is not a wage complaint");
    prior.Text["group_response"]="accepted";
    prior.Numbers["hire_units"]=1;
    prior.Numbers["unit_wage"]=2;
    Check(Bid()==2 && Bid(1)==1,"Repeat a successful rate only within available operating funds");
    Check(Piecework.Floor(2,1)==2 && Piecework.Floor(0,1)==1 && Piecework.Floor(0,2)==2,
        "An earlier rate and a fresh quote are independent reasons to reject");
    Console.WriteLine("PASS price review, short money, absent response and no incremental output");
}

static void Profiles()
{
    var off=Controlled();
    off.Parameters["v5/autonomy"]=new Record{Numbers={["enabled"]=0}};
    var frozen=Game.OpenNew(off,Game.WorldBaseline);
    frozen.AdvanceTo(60);
    var messages=frozen.State.SignalPools.Values;
    Check(messages.Any(m=>m.Topic=="group_paid_work_offer") &&
        messages.Where(m=>m.Topic=="group_paid_work_offer").All(m=>m.Values.N("unit_wage")==1) &&
        !messages.Any(m=>m.Values.S("action")=="decline_paid_work"),"Disabling autonomy retains legacy choices");
    foreach(bool whole in new[]{false,true})
    {
        var o=new WorldOptions{StartYear=1640,Seed=0};
        var world=whole?Game.OpenWorld(o):Game.OpenNew(o,Game.WorldBaseline);
        var start=world.Conservation();
        world.AdvanceTo(180);
        Conserved(start,world.Conservation());
        var state=world.State;
        var records=state.Batches.Values.SelectMany(b=>b.Facts["settlement"]).ToList();
        var orders=records.Where(f=>f.Topic=="production_choice").ToArray();
        int declined=state.SignalPools.Values.Count(o=>o.Topic=="group_paid_work_response" &&
            o.Status=="received" && o.Values.S("action")=="decline_paid_work");
        int paid=records.Count(f=>f.Topic=="private_wage_settled");
        Check(orders.Length>0 && orders.All(f=>f.S("rate_reason")!="controlled" &&
            f.N("posted_day")<f.N("as_of")*30) && declined>0,"Missing ordinary price discovery");
        Console.WriteLine($"PASS unmodified D180 whole={whole} orders={orders.Length} declines={declined} group_payments={paid}");
    }
}

if(args.Contains("--profiles")){Profiles();return;}
PriceReview();
DynamicWorld();
if(args.Contains("--dynamic"))return;
Terms();
Shares();
ClosedFood();
ControlledWorld();
