using MingMo.Core;

const string Lender="jianghuai", Borrower="songjiang", Treasury="treasury:ming";
int failures=0;
void Case(string name,Action run)
{
    try { run(); Console.WriteLine("PASS "+name); }
    catch(Exception e) { failures++; Console.Error.WriteLine($"FAIL {name}: {e.Message}"); }
}

void Market(bool port,string change)
{
    var cut=Cut.Monthly();
    string buyer=port?"joseon":Borrower, seller=port?"private:southeast:port_merchants":Lender;
    string channel=port?"port_resale":"community_exchange";
    long units=port?4:1, price=port?3:1;
    var account=cut.State.Accounts[buyer];
    account.Grain=0;
    account.Need=42;
    account.Silver=port?48:18;
    cut.State.Accounts[seller].Grain=port?units:500;
    cut.Prepare(buyer,change=="absent",change=="rent");
    string source=cut.State.Accounts[seller].Location;
    var terms=new Record {
        Text={ ["region"]=source, ["destination"]=buyer },
        Numbers={ ["grain"]=units, ["unit_price"]=price }
    };
    if(port)terms.Text["merchant"]=seller;
    else
    {
        terms.Numbers["community_grain"]=units;
        terms.Text["arrival_source"]="arrival";
    }
    var quote=cut.Receive(port?"port_market_offer":"regional_offer",source,buyer,terms);
    var input=cut.Input();
    input.Accounts[buyer].Numbers["v5/committed_grain"]=0;
    var plan=Economy.Plan(input);
    var order=plan.Flows.Single(f=>f.Kind=="trade" && f.Purpose==channel && f.Destination==buyer);
    var choice=plan.Facts.Single(f=>f.Topic=="aggregate_market_choice" && f.Subject==buyer);
    if(order.Authorization!=quote.Id || order.Silver!=price*units || choice.S("partner")!=seller)
        throw new InvalidOperationException("Unexpected terms of planned purchase");
    switch(change)
    {
        case "quote alone": plan.Facts.Remove(choice); break;
        case "wrong seller": choice.Text["partner"]="suzhou"; break;
        case "wrong batch": order.Basis="other"; break;
        case "rebound quote":
            // A second received copy has the same party, batch and terms.
            // Only the flow changes its source after the buyer chose.
            var other=input.Known.Values.Single();
            other.Id+="/copy";
            cut.State.SignalPools.Add(other.Id,other);
            order.Authorization=other.Id;
            break;
        case "expired": terms.Numbers["post_expires_day"]=89; break;
        case "unread": quote.Status="in_transit"; break;
    }
    cut.Clear(plan,order,change=="valid"?units*price:0,change=="valid"?units:0);
}

void Loan(string change)
{
    var cut=Cut.Monthly();
    var account=cut.State.Accounts[Lender];
    account.Grain=400;
    account.Need=42;
    account.Silver=90;
    cut.Prepare(Lender,change=="absent",change=="rent");
    // The borrower already sent a request. Its later absence cannot revoke
    // that request or substitute for the lender's own current decision.
    cut.Prepare(Borrower,true,false);
    var request=cut.Receive("credit_request",Borrower,Lender,new Record {
        Text={ ["lender"]=Lender, ["borrower"]=Borrower, ["purpose"]="working_capital" },
        Numbers={ ["limit"]=6, ["term_months"]=2 }, Refs={ "prior-terms" }
    });
    var plan=Economy.Plan(cut.Input());
    var order=plan.Flows.Single(f=>f.Kind=="loan" && f.Origin==Lender && f.Destination==Borrower);
    var approval=plan.Facts.Single(f=>f.Topic=="private_finance_authorized" && f.Basis==request.Id);
    if(order.Silver!=6 || approval.N("limit")!=6)throw new InvalidOperationException("Unexpected credit line");
    switch(change)
    {
        case "no approval": plan.Facts.Remove(approval); break;
        case "wrong request": approval.Basis="other"; break;
        case "withdrawn limit": approval.Numbers["limit"]=0; break;
        case "wrong term": request.Values.Numbers["term_months"]=4; break;
    }
    cut.Clear(plan,order,change=="valid"?6:0);
}

void TreasuryOrder(bool relief,string change)
{
    var cut=Cut.Monthly();
    cut.State.Accounts[Treasury].Silver=cut.Opening.Polities["ming"].N("reserve")+15;
    if(relief)cut.State.Policies.Add(new Policy {
        Kind="relief", Polity="ming", Region="shuntian", Purpose="food_relief",
        Basis="regional-return", StartMonth=3, EndMonth=3, Limit=3
    });
    var input=cut.Input();
    if(!relief)input.State=PublicWorks.Initial(cut.Opening);
    var plan=relief?Economy.Plan(input):PublicWorks.Plan(input);
    var order=plan.Flows.Single(f=>f.Origin==Treasury && f.Kind==(relief?"relief":"investment"));
    long limit=relief?3:2;
    if(order.Silver!=limit)throw new InvalidOperationException("Unexpected planned amount");
    switch(change)
    {
        case "missing":
            if(relief)cut.State.Policies.Clear();
            else plan.Facts.Remove(plan.Facts.Single(f=>f.Topic=="public_appropriation_proposed" && f.S("polity")=="ming"));
            break;
        case "wrong basis": order.Basis="other"; break;
        case "oversize": order.Silver=7; break;
    }
    cut.Clear(plan,order,change is "valid" or "oversize"?limit:0);
}

// Same ordinary quote and travel calendar as MarketDayChecks. Replay the
// buyer cut from the actual D35 receipt, before the D36 posting window.
void Cloth(string change)
{
    const string buyer="southeast", post="trade/post/songjiang>southeast";
    var options=Game.PrepareNewOptions(new WorldOptions { StartYear=1627 },Game.WorldBaseline);
    options.Parameters["v5/atlas"].Numbers["enabled"]=0;
    var world=Game.Open(options);
    world.AdvanceToSecond(35L*World.SecondsPerDay+1);
    var cut=new Cut(world);
    var original=cut.State.Domains[World.DayFrame].Rows[post];
    if(original.N("heard_day")!=35 || original.N("total")!=6 || original.N("escrow")!=0)
        throw new InvalidOperationException("Missing uncommitted quote");
    cut.Prepare(buyer,change=="absent",change=="rent");
    var plan=new DomainState();
    foreach(string id in cut.Opening.Regions.Keys)
        plan.Rows.Add("local/"+id,cut.Day.Rows["local/"+id]);
    var account=cut.State.Accounts[buyer];
    long before=account.Silver;
    cut.Call("PlanTradeDay",36,cut.State,plan,cut.Routes);
    cut.Call("ApplyTradeDay",36,cut.State,plan);
    var ticket=plan.Rows[post];
    long expected=change=="valid"?6:0;
    if(before-account.Silver!=expected || ticket.N("escrow")!=expected)
        throw new InvalidOperationException($"expected {expected}, held {before-account.Silver}");
    if(expected==0)return;

    // Leave the reply with the broker beyond the delivery deadline.
    // No signer remains to authorise new orders.
    cut.Prepare(buyer,true,false);
    int after=(int)ticket.N("deliver_by")+1;
    ticket.Text["stage"]="broker";
    ticket.Numbers["remaining"]=0;
    var offer=plan.Rows["trade/offer/songjiang"];
    for(int day=after;day<=after+1;day++)
    {
        cut.Call("AdvanceTradePost",day,plan,cut.Routes,offer,ticket);
        cut.Call("DeliverTradeDay",day,plan);
        var diary=plan.Rows["trade/buyer/"+buyer];
        if(account.Silver!=before || ticket.N("escrow")!=0 || diary.N("total_refunded")!=6 ||
            diary.S("refund_version")!=original.S("version"))
            throw new InvalidOperationException("Original escrow did not return exactly once");
    }
}

void CreditRequest(string change)
{
    const string key="credit/solicitation/"+Borrower;
    var cut=Cut.Monthly();
    var account=cut.State.Accounts[Borrower];
    account.Silver=0;
    account.WorkingCapital=0;
    cut.Prepare(Borrower,change=="absent",false);
    var prior=cut.State.Domains["economy"].Row(key);
    prior.Numbers["month"]=-2;
    prior.Text["lender"]="former";
    var need=cut.Receive("working_capital_request",Borrower,Borrower,new Record {
        Numbers={ ["limit"]=7, ["required_cash"]=7 }
    });
    var line=cut.Receive("credit_terms",Lender,Borrower,new Record {
        Text={ ["borrower"]=Borrower, ["lender"]=Lender },
        Numbers={ ["limit"]=6 }
    });
    var input=cut.Input();
    var plan=Economy.Plan(input);
    var letter=plan.Signals.Single(s=>s.Topic=="credit_request" && s.Sender=="region:"+Borrower);
    var order=letter.Values;
    if(order.N("limit")!=6 || !order.Refs.SequenceEqual(new[]{need.Id,line.Id}))
        throw new InvalidOperationException("Missing real request");
    switch(change)
    {
        case "duplicate": plan.Signals.Add(letter); break;
        case "wrong lender": line.Values.Text["lender"]="other"; break;
        case "no terms": order.Refs.Clear(); break;
        case "no need": order.Refs.Remove(need.Id); break;
        case "closed shop": need.Status="withheld"; break;
        case "expired": line.Values.Numbers["post_expires_day"]=89; break;
        case "unread": line.Values.Numbers["post_readable_day"]=91; break;
        case "future": line.ReceivedMonth=4; break;
        case "wrong address": letter.Recipient=letter.Sender; break;
        case "oversize": order.Numbers["limit"]=7; break;
        case "unknown term": order.Numbers["term_months"]=1; break;
        case "empty": order.Numbers["limit"]=0; break;
    }
    cut.Call("ReviewCreditApplications",plan,3);
    bool send=change=="valid";
    var proof=plan.Facts.Single(f=>f.Topic==(send?"credit_request_signed":"credit_request_refused") &&
        f.Subject==Borrower);
    var mark=plan.State.Rows[key];
    if(plan.Signals.Contains(letter)!=send || account.Silver!=0 || (send?
        proof.S("authority/source")!=line.Id || proof.N("authority/amount")!=6 ||
        proof.S("authority/actor")=="" || mark.N("month")!=3 || mark.S("request")=="" :
        mark.N("month")!=-2 || mark.S("lender")!="former" || proof.S("reason")==""))
        throw new InvalidOperationException("Request, credit or cooldown changed without matching authority");
}

foreach(string change in new[]{"valid","absent","wrong lender","no terms","no need","closed shop",
    "expired","unread","future","wrong address","oversize","unknown term","empty","duplicate"})
    Case("apply "+change,()=>CreditRequest(change));

void DirectRequest(string change)
{
    var cut=Cut.Monthly();
    cut.Prepare(Borrower,change=="no signer",false);
    var plan=new DomainPlan();
    CreditIntents.Petition(plan,3,Borrower,Lender,4,1);
    var form=plan.Signals.Single();
    var intent=plan.Facts.Single();
    string id=intent.Basis;
    switch(change)
    {
        case "unsigned": plan.Facts.Clear(); break;
        case "duplicate": plan.Signals.Add(form); break;
        case "wrong owner": intent.Subject="suzhou"; break;
        case "wrong creditor": form.Values.Text["lender"]="suzhou"; break;
        case "wrong place": form.Recipient="region:suzhou"; break;
        case "wrong purpose": form.Values.Text["purpose"]="food_purchase"; break;
        case "requote": form.Values.Refs.Add("unknown"); break;
        case "higher": form.Values.Numbers["limit"]=5; break;
        case "term": form.Values.Numbers["term_months"]=2; break;
        case "earlier": intent.Numbers["as_of"]=2; break;
        case "two principals": CreditIntents.Petition(plan,3,Borrower,"suzhou",2,3); break;
    }
    int expected=change=="two principals"?2:change=="valid"?1:0;
    cut.Call("ReviewCreditApplications",plan,3);
    var signed=plan.Facts.Where(f=>f.Topic=="credit_request_signed").ToList();
    if(signed.Count!=expected || plan.Signals.Count!=expected ||
       signed.Select(f=>f.S("authority/source")).Distinct().Count()!=expected ||
       expected>0 && !signed.Any(f=>f.S("authority/source")==id && f.S("authority/other")==Lender) ||
       plan.State.Rows.ContainsKey("credit/solicitation/"+Borrower))
        throw new InvalidOperationException("Petition was confused with a quote or another business");
    if(expected!=1)return;
    cut.State.Domains["economy"]=plan.State;
    var retry=new DomainPlan();
    retry.Signals.Add(form);
    retry.Facts.Add(intent);
    cut.Call("ReviewCreditApplications",retry,3);
    if(retry.Signals.Count!=0)throw new InvalidOperationException("Same petition dispatched twice");
}

foreach(string change in new[]{"valid","two principals","unsigned","duplicate","wrong owner",
    "wrong creditor","wrong place","wrong purpose","requote","higher","term","earlier","no signer"})
    Case("petition "+change,()=>DirectRequest(change));

void CreditExit(string change)
{
    const string key="credit/solicitation/"+Borrower;
    var cut=Cut.Monthly();
    cut.Prepare(Borrower,change=="unavailable",false);
    var desk=cut.State.Domains["economy"].Row(key);
    desk.Text["request"]="outgoing/1";
    desk.Text["lender"]=Lender;
    desk.Text["purpose"]="food_purchase";
    desk.Numbers["month"]=1;
    desk.Numbers["limit"]=6;
    if(change=="already sent")desk.Text["withdrawal"]="outgoing/2";
    var input=cut.Input();
    input.State.Rows[key]=desk;
    var a=input.Accounts[Borrower];
    a.Need=42;
    a.Grain=change=="cargo only"?0:42;
    a.Numbers["v5/committed_grain"]=100;
    var plan=Economy.Plan(input);
    var letter=plan.Signals.SingleOrDefault(s=>s.Topic=="credit_withdrawal" && s.Sender=="region:"+Borrower);
    if(change=="cargo only" || change=="already sent")
    {
        if(letter!=null)throw new InvalidOperationException("Rescinded without new local evidence or twice");
        return;
    }
    if(letter==null || !letter.Values.Refs.SequenceEqual(new[]{"outgoing/1"}))
        throw new InvalidOperationException("Improved physical stocks failed to change the decision");
    if(change=="wrong order")letter.Values.Refs[0]="different";
    cut.Call("ReviewCreditApplications",plan,3);
    var held=plan.State.Rows[key];
    bool send=change=="valid";
    if(plan.Signals.Contains(letter)!=send || held.S("request")!="outgoing/1" ||
       (held.S("withdrawal")!="")!=send || desk.S("withdrawal")!="" ||
       !plan.Facts.Any(f=>f.Topic==(send?"credit_withdrawal_signed":"credit_withdrawal_refused") &&
                         f.Subject==Borrower))
        throw new InvalidOperationException("Local refusal or withdrawal changed the wrong request");
}

// A changed need at home has no effect at the lender until delivery. Prepare
// the lender's plan first, then move the notice across the final booking cut.
void Withdrawal(string change)
{
    var cut=Cut.Monthly();
    var bank=cut.State.Accounts[Lender];
    bank.Grain=400;
    bank.Need=42;
    bank.Silver=90;
    cut.Prepare(Lender,false,false);
    var request=cut.Receive("credit_request",Borrower,Lender,new Record {
        Text={ ["lender"]=Lender, ["borrower"]=Borrower, ["purpose"]="working_capital" },
        Numbers={ ["limit"]=6, ["term_months"]=2 }, Refs={ "prior-terms" }
    });
    var plan=Economy.Plan(cut.Input());
    var order=plan.Flows.Single(f=>f.Kind=="loan" && f.Origin==Lender && f.Destination==Borrower);
    var letter=new Observation {
        SourceMonth=2,ReceivedMonth=3,Source=request.Source,Recipient=request.Recipient,
        Topic="credit_withdrawal",Status=change=="in transit"?"pending":"received",
        Values=new Record {
            Text={ ["borrower"]=Borrower, ["lender"]=Lender, ["purpose"]="working_capital",
                   ["observation_key"]=request.Id },
            Numbers={ ["post_sent_day"]=60, ["post_received_day"]=89, ["post_readable_day"]=90 },
            Refs={ request.Id }
        }
    };
    string[] parts={"stat","2",letter.Source,letter.Recipient,letter.Topic,request.Id};
    letter.Id=(string)cut.Call("Key",(object)parts);
    switch(change)
    {
        case "not read": letter.Values.Numbers["post_readable_day"]=91;break;
        case "other creditor": letter.Values.Text["lender"]="other";break;
        case "other order": letter.Values.Refs[0]="other";break;
        case "other purpose": letter.Values.Text["purpose"]="other";break;
        case "wrong office": letter.Source="region:other";break;
    }
    cut.State.SignalPools[letter.Id]=letter;
    bool retire=change=="read";
    cut.Clear(plan,order,retire?0:6);
    cut.Call("RememberPost",cut.State,letter);
    var next=Economy.Plan(cut.Input());
    if(next.Flows.Any(f=>f.Kind=="loan" && f.Origin==Lender && f.Destination==Borrower)==retire)
        throw new InvalidOperationException("New plan disagrees with the actual delivery cut");
}

foreach(string change in new[]{"valid","unavailable","wrong order","cargo only","already sent"})
    Case("reconsider "+change,()=>CreditExit(change));
foreach(string change in new[]{"read","in transit","not read","other creditor","other order","other purpose","wrong office"})
    Case("withdraw "+change,()=>Withdrawal(change));

foreach(string change in new[]{"valid","absent","rent"})
    Case("cloth "+change,()=>Cloth(change));
foreach(string change in new[]{"valid","absent","rent","quote alone","wrong seller","wrong batch","rebound quote","expired","unread"})
{
    Case("community "+change,()=>Market(false,change));
    Case("port resale "+change,()=>Market(true,change));
}
foreach(string change in new[]{"valid","absent","rent","no approval","wrong request","withdrawn limit","wrong term"})
    Case("loan "+change,()=>Loan(change));
foreach(string change in new[]{"valid","oversize","wrong basis","missing"})
{
    Case("appropriation "+change,()=>TreasuryOrder(false,change));
    Case("relief "+change,()=>TreasuryOrder(true,change));
}
Case("application history belongs to World",Custody.NoApplication);
Case("one petition across omission and reload",Custody.AcrossMonths);
Console.WriteLine($"Commitment checks failed: {failures}");
return failures==0?0:1;
