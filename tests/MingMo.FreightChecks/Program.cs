using MingMo.Core;

internal static class FreightChecks
{
    static void Check(bool value,string message)
    {
        if(!value)throw new InvalidOperationException(message);
    }

    // Replace only the market proposal with deterministic commitments.
    // The real national census, transport allocator, accounts and offices execute them.
    static DomainPlan Orders(MonthInput input)
    {
        var result=new DomainPlan { State=input.State };
        if(input.Options.Parameters.ContainsKey("freight_checks/credit"))
        {
            const string id="credit/3/suzhou/songjiang";
            if(input.Month==1)
            {
                result.Signals.Add(new Signal{Sender="region:suzhou",Recipient="region:songjiang",Topic="regional_offer",
                    Values={Text={["region"]="suzhou"},Numbers={["as_of"]=1,["unit_price"]=1,["grain"]=2}}});
                CreditIntents.Petition(result,input.Month,"songjiang","suzhou",3,1);
            }
            if(input.Month==3)
            {
                string request=input.Known.Values.Single(n=>n.Topic=="credit_request" && n.Recipient=="region:suzhou").Id;
                result.State.Rows.Add("credit/offer/"+id,new Record
                    {Text={["borrower"]="songjiang",["lender"]="suzhou",["purpose"]="working_capital"},
                     Numbers={["issue_month"]=3,["term_months"]=1,["limit"]=3},Refs={request}});
                CreditIntents.Approve(result,"songjiang","suzhou",request,id,3);
                result.Flows.Add(new FlowProposal{Kind="loan",Origin="suzhou",Destination="songjiang",
                    Purpose="working_capital",Basis=id,Silver=3,Route={"suzhou>songjiang"}});

                var quote=input.Known.Values.Single(n=>n.Topic=="regional_offer" && n.Source=="region:suzhou" &&
                    n.Recipient=="region:songjiang");
                long price=quote.Values.N("unit_price"),grain=quote.Values.N("grain");
                Check(price==1 && grain==2,"unexpected freight offer");
                result.Facts.Add(new Fact{Topic="aggregate_market_choice",Subject="songjiang",Basis=quote.BatchId,
                    Text={["partner"]="suzhou",["mechanism"]="market",["quote"]=quote.Id},
                    Numbers={["unit_price"]=price,["requested_grain"]=grain,["offer_month"]=quote.SourceMonth}});
                result.Flows.Add(new FlowProposal{Kind="trade",Origin="suzhou",Destination="songjiang",
                    Purpose="market",Basis=quote.BatchId,Authorization=quote.Id,Grain=grain,Silver=price*grain,
                    Route={"suzhou>songjiang"}});
            }
            if(input.Month==5)
                result.Flows.Add(new FlowProposal{Kind="repayment",Origin="songjiang",Destination="suzhou",
                    Purpose="working_capital",Basis=id,Silver=3,Route={"songjiang>suzhou"}});
            return result;
        }
        if(input.Month>1 && input.Options.Parameters.ContainsKey("freight_checks/boundary"))
            result.Flows.Add(new FlowProposal{Kind="migration",Origin="songjiang",Destination="suzhou",
                Purpose="second_move",Basis="next_household",People=1,Route={"songjiang>suzhou"}});
        if(input.Month==1)
        {
            result.Flows.Add(new FlowProposal{Kind="migration",Origin="suzhou",Destination="songjiang",
                Purpose="household_move",Basis="source_household",People=2,Route={"suzhou>songjiang"}});
            if(input.Options.Parameters.ContainsKey("freight_checks/merge"))
                result.Flows.Add(new FlowProposal{Kind="migration",Origin="suzhou",Destination="songjiang",
                    Purpose="long_route",Basis="second_household",People=1,
                    Route={"suzhou>jianghuai","jianghuai>songjiang"}});
        }
        return result;
    }

    static World Fixture(bool stop=false,string save=null,string mode="")
    {
        var options=Game.PrepareNewOptions(new WorldOptions(),Game.WorldBaseline);
        // A closure at the very instant of dispatch prevents booking.
        // To exercise custody in transit, suspend after one active second.
        if(stop)options.Parameters.Add("v5/closure/during",new Record {
            Text={["corridor"]="songjiang:suzhou"},
            Numbers={["from"]=30L*World.SecondsPerDay+1,["until"]=60L*World.SecondsPerDay+1}});
        if(mode!="")options.Parameters.Add("freight_checks/"+mode,new Record());
        // This controlled fixture supplies its own travel times.
        options.Parameters["v5/atlas"].Numbers["enabled"]=0;
        var opening=Geography.Create(options);
        if(mode=="boundary")
        {
            opening.Routes["suzhou>songjiang"].TravelDays=30;
            opening.Routes["suzhou>songjiang"].Capacity=2;
            opening.Routes["songjiang>suzhou"].Capacity=2;
        }
        var rules=new[]{
            new DomainRule("environment","1",EnvironmentRules.Initial,EnvironmentRules.Plan),
            new DomainRule("public","1",PublicWorks.Initial,PublicWorks.Plan),
            new DomainRule("land","1",LandTenure.Initial,LandTenure.Plan),
            new DomainRule("nonfarm","1",Nonfarm.Initial,Nonfarm.Plan),
            new DomainRule("history","1",History.Initial,History.Plan),
            new DomainRule("polities","1",Polities.Initial,Polities.Plan),
            new DomainRule("economy","1",Economy.Initial,Orders)};
        return save==null?new World(opening,options,rules):World.Load(save,opening,options,rules);
    }

    static Record Leg(WorldState state, string id) => state.Domains[World.DayFrame].Rows["freight/"+id];
    static FlowPool Move(WorldState s) => s.FlowPools.Values.Single(f=>f.Purpose=="household_move");

    static void Migration(bool stop)
    {
        var w=Fixture(stop);
        w.AdvanceTo(30);
        var source=w.State;
        var trip=Move(source);
        Check(trip.People==2 && trip.Status=="in_transit" &&
              source.Accounts["suzhou"].MigrationOut==2,"migration dispatch missing");
        var host=source.Accounts["songjiang"];
        var arrival=stop?62:32;
        if(stop)
        {
            w.AdvanceTo(60);
            var halted=w.State;
            Check(Move(halted).Status=="in_transit" && halted.Accounts["songjiang"].MigrationIn==0 &&
                  !halted.Batches[2].SettledFlows.Contains(trip.Id),"closure ignored at original due month");
            var wait=Leg(halted,trip.Id);
            Check(wait.S("state")=="stopped" && wait.N("days_stopped")==30 &&
                  wait.N("remaining_days")==2 && wait.N("elapsed_days")==0,"closure consumed travel time");
            w=Fixture(stop,w.Save());
        }
        w.AdvanceTo(arrival-1);
        var prior=w.State;
        long NetPopulation(Record total)=>total.N("people")+total.N("deaths")-total.N("births");
        long people=NetPopulation(w.Conservation());
        var receipt=w.CommitDayPhase(arrival,"P1",w.DayPhaseToken());
        Check(Move(w.State).Status=="in_transit" && w.State.Accounts[host.Id].MigrationIn==0,"P1 handed over residents");
        var resume=Fixture(stop,w.Save());
        resume.CommitDayPhase(arrival,"P2",receipt.ResultToken);
        var paid=resume.State;
        Check(Move(paid).Status=="settled" && paid.Accounts[host.Id].MigrationIn==2,
              "two-day journey did not hand over actual people after two open days");
        var moved=Leg(paid,trip.Id);
        Check(moved.N("sent_day")==30 && moved.N("arrived_day")==arrival && moved.N("elapsed_days")==2 &&
              Leg(prior,trip.Id).N("remaining_days")==1,"partial travel or handover day incorrect");
        foreach(var group in trip.PeopleGroups)
            Check(paid.Accounts[host.Id].N("skill_in/"+group.Key)==group.Value,"original qualification evidence lost");
        Check(NetPopulation(resume.Conservation())==people && !paid.Known.Values.Any(o=>o.Values.Refs.Contains(trip.Id)),
              "in-flight people duplicated or official notice arrived early");
        string committed=resume.StateHash();
        resume.CommitDayPhase(arrival,"P2",receipt.ResultToken);
        Check(committed==resume.StateHash(),"receipt retry duplicated intake");
        w.AdvanceTo(arrival);
        Check(w.StateHash()==committed,"restored handover changed census");
        resume=Fixture(stop,resume.Save());
        int month=stop?3:2;
        resume.AdvanceTo(month*30);
        var summary=resume.State.Batches[month];
        Check(summary.SettledFlows.Count(id=>id==trip.Id)==1 &&
              summary.Facts["freight"].Single(f=>f.Basis==trip.Id).N("arrived_day")==arrival &&
              resume.State.Accounts[host.Id].MigrationIn==2,"summary rebooked residents or lost their original arrival day");
        resume.AdvanceTo((month+1)*30);
    }

    static void Boundary()
    {
        var world=Fixture(mode:"boundary");
        world.AdvanceTo(59);
        var atSea=world.State;
        var id=Move(atSea).Id;
        Check(atSea.Accounts["songjiang"].MigrationIn==0 && Leg(atSea,id).N("remaining_days")==1,
              "thirty-day journey shortened");
        var receipt=world.CommitDayPhase(60,"P1",world.DayPhaseToken());
        var resumed=Fixture(save:world.Save(),mode:"boundary");
        resumed.CommitDayPhase(60,"P2",receipt.ResultToken);
        resumed.CommitDayPhase(60,"P2",receipt.ResultToken);
        var closed=resumed.State;
        Check(closed.Accounts["songjiang"].MigrationIn==2 && closed.Batches[2].SettledFlows.Count(t=>t==id)==1 &&
              closed.FlowPools.Values.All(f=>f.Purpose!="second_move"),"arrival slot reused at the closing boundary");
        resumed.AdvanceTo(90);
        Check(resumed.State.FlowPools.Values.Single(f=>f.Purpose=="second_move").StartMonth==3,
              "crossing remained occupied after intake");
    }

    static void AggregateIntake()
    {
        var world=Fixture(mode:"merge");
        world.AdvanceTo(32);
        var fast=world.State;
        var first=Move(fast);
        var other=fast.FlowPools.Values.Single(f=>f.Purpose=="long_route");
        Observation Notice(WorldState s)=>s.SignalPools.Values.Single(n=>n.Topic=="migration_arrived" &&
            n.Values.Refs.Contains(first.Id));
        var draft=Notice(fast);
        Check(draft.Values.N("people")==2 && other.Status=="in_transit","late group entered early settlement");
        bool rejected=false;
        try {world.WithholdStatistic(draft.Id,"early");}
        catch(InvalidOperationException){rejected=true;}
        Check(rejected,"an unissued report was available for interception");
        world.AdvanceTo(39);
        var arrived=world.State;
        Check(Notice(arrived).Values.N("people")==3 && Notice(arrived).Values.Refs.Contains(other.Id) &&
              arrived.Accounts["songjiang"].MigrationIn==3,"combined intake lost a ticket");
        world=Fixture(save:world.Save(),mode:"merge");
        world.AdvanceTo(60);
        var closed=world.State;
        var published=Notice(closed);
        Check(published.BatchId==closed.Batches[2].Id && published.Values.N("people")==3 &&
              published.Values.Refs.Count==2 && closed.Accounts["songjiang"].MigrationIn==3,
              "monthly aggregate restated people or lost provenance");
    }

    static void GrainAndCredit()
    {
        var world=Fixture(mode:"credit");
        long silver=world.Conservation().N("silver");
        world.AdvanceTo(91);
        var prior=world.State;
        var credit=prior.Credits.Values.Single();
        var goods=prior.FlowPools.Values.Single(t=>t.Kind=="trade");
        Check(credit.Principal==0 && goods.Grain==2 && goods.Status=="in_transit","advance credit or purchase");
        var queued=world.CommitDayPhase(92,"P1",world.DayPhaseToken());
        var buyer=prior.Accounts["songjiang"];
        world=Fixture(save:world.Save(),mode:"credit");
        world.CommitDayPhase(92,"P2",queued.ResultToken);
        var signed=world.State;
        var debt=signed.Credits[credit.Id];
        var after=signed.Accounts[buyer.Id];
        Check(debt.OpenedMonth==4 && debt.DueMonth==5 && debt.Principal==3 && debt.WorkingBalance==3 &&
              after.WorkingCapital==3 && after.Silver==buyer.Silver+3,"principal not credited or untagged at handover");
        Check(signed.FlowPools[goods.Id].Status=="settled" && after.Grain+after.Consumed==buyer.Grain+buyer.Consumed+2 &&
              signed.FlowPools.Values.Single(p=>p.Basis==goods.Id).Status=="in_transit",
              "shipment did not reach recipient after the day's ration");
        world.AdvanceTo(93);
        var next=world.State.Accounts[buyer.Id];
        Check(next.Grain<after.Grain && next.Consumed>after.Consumed,"delivered grain unavailable next day");
        world.AdvanceTo(94);
        Check(world.State.FlowPools.Values.Single(p=>p.Basis==goods.Id).Status=="settled","return trip did not settle");
        world.AdvanceTo(122);
        var due=world.State.Credits[credit.Id];
        Check(due.WorkingReleased==3 && due.InRepayment==0 &&
              world.ReadWorldDay().Rows["contract/credit/"+credit.Id].N("due_day")==122,
              "actual handover date or due-cut restriction lost");
        world.AdvanceTo(124);
        var repaying=world.State.Credits[credit.Id];
        Check(repaying.InRepayment==3 && repaying.Repaid==0 && repaying.WorkingBalance==0,
            "missed earmark release or premature repayment");
        world.AdvanceTo(125);
        var repaid=world.State.Credits[credit.Id];
        Check(repaid.Repaid==3 && repaid.InRepayment==0 && world.Conservation().N("silver")==silver,
            "repayment or accrued silver incorrect");
        world.AdvanceTo(150);
        Check(world.State.FlowPools.Values.Count(p=>p.Basis==credit.Id && p.Kind=="repayment")==1,
            "a stale monthly payment was reissued");
        world.AdvanceTo(180);
        Check(world.State.Credits[credit.Id].Repaid==3 && world.Conservation().N("silver")==silver,
            "payment repeated at month close");
    }

    static void MultiLeg()
    {
        var options=new WorldOptions();
        // Fixed three- and twelve-day legs are an explicit control.
        options.Parameters["v5/atlas"]=new Record{Numbers={["enabled"]=0}};
        options.Parameters["v5/closure/test"]=new Record {
            Text={["corridor"]="jianghuai:shuntian"},
            Numbers={["from"]=90L*World.SecondsPerDay+1,["until"]=120L*World.SecondsPerDay+1}};
        var world=Game.OpenNew(options,Game.WorldBaseline);
        world.AdvanceTo(90);
        long silver=world.Conservation().N("silver");
        var dispatch=world.State;
        FlowPool Find(string kind,string region)=>dispatch.FlowPools.Values.Single(f=>f.StartMonth==3 &&
            f.Kind==kind && f.Origin==region && (kind!="fiber_trade" || f.Destination=="nanjing"));
        var cotton=Find("fiber_trade","jianghuai");
        var order=dispatch.SignalPools.Values.Single(o=>o.Topic=="civil_levy_order" &&
            o.Recipient=="region:nanjing" && o.SourceMonth==3);
        Check(order.Status=="pending" && !dispatch.FlowPools.Values.Any(f=>f.Kind=="tax"),
            "tax dispatched before the order completed its outward route");
        var service=Find("service_access","jianghuai");
        world.AdvanceTo(92);
        var before=world.State;
        Check(before.FlowPools[cotton.Id].Status=="in_transit" &&
              !before.FlowPools.Values.Any(f=>f.Basis==cotton.Id),"seller paid before goods arrived");
        world.AdvanceTo(93);
        var received=world.State;
        Check(received.FlowPools[cotton.Id].Status=="settled" &&
              received.Accounts["nanjing"].Fiber==before.Accounts["nanjing"].Fiber+cotton.Fiber,
              "buyer cannot use the delivered three-day cargo");
        var payment=received.FlowPools.Values.Single(p=>p.Kind=="payment" && p.Basis==cotton.Id);
        Check(payment.Silver==cotton.Silver && Leg(received,payment.Id).N("sent_day")==93 &&
              payment.Status=="in_transit","reverse leg missing");
        world=Game.Restore(world.Save());
        world.AdvanceTo(95);
        long previous=world.State.Accounts[cotton.Origin].Silver;
        world.AdvanceTo(96);
        var returned=world.State;
        Check(returned.FlowPools[payment.Id].Status=="settled" &&
              returned.Accounts[cotton.Origin].Silver==previous+payment.Silver &&
              world.Conservation().N("silver")==silver,"early, missing or duplicated remittance");
        Check(!returned.Known.Values.Any(n=>n.Values.Refs.Contains(payment.Id)) &&
              !returned.SignalPools.Values.Any(n=>n.Values.Refs.Contains(payment.Id) &&
                  (n.Status=="pending" || n.Status=="received")),"unpublished payment leaked");
        world.AdvanceTo(120);
        var summary=world.State;
        var term=summary.ServiceAccounts[service.Basis];
        Check(term.ArrivedMonth==0 && term.Worked==0 && term.FirstWorkMonth>4,
            "public service started while support was blocked");
        Check(summary.SignalPools[order.Id].Status=="pending" && summary.Accounts["nanjing"].TaxRemitted==0,
            "blocked order unexpectedly caused local collection");
        var batch=summary.Batches[4];
        Check(summary.SignalPools.Values.Any(n=>n.Values.Refs.Contains(payment.Id) &&
                  n.BatchId==batch.Id && n.Status=="pending") &&
              batch.SettledFlows.Count(id=>id==payment.Id)==1 && batch.PostedFlows.Count(id=>id==payment.Id)==1 &&
              batch.Facts["settlement"].Count(f=>f.Topic=="commodity_margin_settled" && f.Basis==payment.Id)==1,
              "missing or duplicate commercial posting");
        world=Game.Restore(world.Save());
        world.AdvanceTo(131);
        Check(world.State.ServiceAccounts[service.Basis].ArrivedMonth==0,"resumed support arrived early");
        world.AdvanceTo(132);
        var arrival=world.State;
        Check(arrival.ServiceAccounts[service.Basis].ArrivedMonth==5,
              "support missing after a twelve-day resumed leg");
        world.AdvanceTo(150);
        Check(world.Conservation().N("silver")==silver && world.State.SignalPools[order.Id].Status=="received" &&
              !world.State.FlowPools.Values.Any(f=>f.Kind=="tax" && f.Basis==order.Id),
              "expired delivery authorized a later levy");

        // Repeat the physical interruption after the office has received
        // and executed its instruction. The tax lot leaves one month later.
        options.Parameters["v5/closure/test"]=new Record {
            Text={["corridor"]="jianghuai:shuntian"},
            Numbers={["from"]=120L*World.SecondsPerDay+1,["until"]=150L*World.SecondsPerDay}};
        world=Game.OpenNew(options,Game.WorldBaseline);
        world.AdvanceTo(120);
        silver=world.Conservation().N("silver");
        var tax=world.State.FlowPools.Values.Single(f=>f.Kind=="tax" && f.StartMonth==4 && f.Origin=="nanjing");
        world.AdvanceTo(123);
        Check(Leg(world.State,tax.Id).N("leg")==1,"tax did not travel the first leg");
        world.AdvanceTo(150);
        summary=world.State;
        Check(Leg(summary,tax.Id).N("days_stopped")==27 && Leg(summary,tax.Id).N("remaining_days")==12,
            "later closure stopped an earlier leg or erased its remaining travel");
        world=Game.Restore(world.Save());
        world.AdvanceTo(161);
        Check(world.State.FlowPools[tax.Id].Status=="in_transit","resumed tax arrived early");
        world.AdvanceTo(162);
        Check(world.State.FlowPools[tax.Id].Status=="settled","tax missing after a twelve-day resumed leg");
        world.AdvanceTo(180);
        Check(world.Conservation().N("silver")==silver &&
              world.State.Batches[6].SettledFlows.Count(id=>id==tax.Id)==1,"missing post-closure settlement");
    }

    static void Main(string[] tests)
    {
        var cases=new Dictionary<string,Action>{
            ["aggregate"]=AggregateIntake,["boundary"]=Boundary,["credit"]=GrainAndCredit,["multileg"]=MultiLeg,["migration"]=()=>Migration(false),["closure"]=()=>Migration(true)};
        foreach(string id in tests.Length>0?tests:cases.Keys.ToArray())
        {
            cases[id]();
            Console.WriteLine("PASS freight "+id);
        }
    }
}
