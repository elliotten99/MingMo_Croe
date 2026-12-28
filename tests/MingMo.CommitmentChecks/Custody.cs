using MingMo.Core;

internal static class Custody
{
    private const string Borrower="songjiang", Lender="suzhou";

    // A controlled public rule makes two attempts under the same instrument.
    // In the intervening month it drops its local copy of the decision.
    private static DomainPlan Plan(MonthInput input)
    {
        int month=input.Month;
        var plan=new DomainPlan { State=input.State };
        if(month==2)
        {
            foreach(string id in plan.State.Rows.Keys.Where(k=>k.StartsWith("credit/petition/",
                StringComparison.Ordinal)).ToArray())plan.State.Rows.Remove(id);
        }
        if(month is 1 or 3)
        {
            CreditIntents.Petition(plan,month,Borrower,Lender,1,4);
            var values=plan.Signals.Single().Values;
            values.Text["petition"]=values.Text["observation_key"]=plan.Facts.Single().Basis="one-order";
        }
        if(month is not (3 or 5))return plan;
        var letter=input.Known.Values.SingleOrDefault(x=>x.Topic=="credit_request" && x.SourceMonth==month-2);
        if(letter==null)return plan;
        string credit=FormattableString.Invariant($"credit/{month}/{Lender}/{Borrower}");
        CreditIntents.Approve(plan,Borrower,Lender,letter.Id,credit,1);
        plan.State.Rows.Add("credit/offer/"+credit,new Record {
            Text={ ["borrower"]=Borrower,["lender"]=Lender,["purpose"]="working_capital" },
            Numbers={ ["issue_month"]=month,["term_months"]=4,["limit"]=1 },Refs={letter.Id}
        });
        plan.Flows.Add(new FlowProposal{ Kind="loan",Origin=Lender,Destination=Borrower,
            Purpose="working_capital",Basis=credit,Silver=1,Route={"suzhou>songjiang"} });
        return plan;
    }

    internal static void AcrossMonths()
    {
        static DomainState Initial(Opening opening)
        {
            var state=Economy.Initial(opening);
            state.Row("credit/solicitation/"+Borrower).Text["request"]="never-signed";
            return state;
        }
        var rules=new[]{
            new DomainRule("environment","1",EnvironmentRules.Initial,EnvironmentRules.Plan),
            new DomainRule("public","1",PublicWorks.Initial,PublicWorks.Plan),
            new DomainRule("land","1",LandTenure.Initial,LandTenure.Plan),
            new DomainRule("nonfarm","1",Nonfarm.Initial,Nonfarm.Plan),
            new DomainRule("history","1",History.Initial,History.Plan),
            new DomainRule("polities","1",Polities.Initial,Polities.Plan),
            new DomainRule("economy","1",Initial,Plan){ ImplementationId="custody-1" }
        };
        var options=Game.PrepareNewOptions(new WorldOptions{ HistoryEnabled=false },Game.WorldBaseline);
        var opening=Geography.Create(options);
        foreach(string id in new[]{Borrower,Lender})opening.Regions[id].Grain=500;
        var world=new World(opening,options,rules);
        if(world.State.Domains["economy"].Rows.ContainsKey("credit/solicitation/"+Borrower))
            throw new InvalidOperationException("Initial plan invented a signed order");
        world.AdvanceTo(60);
        var resumed=World.Load(world.Save(),opening,options,rules);
        world.AdvanceTo(150);
        resumed.AdvanceTo(150);
        var state=world.State;
        long debits=state.FlowPools.Values.Where(f=>f.Kind=="loan").Sum(f=>f.Silver);
        if(debits!=1 || state.SignalPools.Values.Count(o=>o.Topic=="credit_request")!=1 ||
           !state.Batches[3].Facts["economy"].Any(f=>f.Topic=="credit_request_refused" &&
               f.S("reason")=="outstanding_request") || world.StateHash()!=resumed.StateHash())
            throw new InvalidOperationException($"One signed order across planner omission and reload debited {debits}");
    }

    internal static void NoApplication()
    {
        var cut=Cut.Monthly();
        var previous=cut.State.Domains["economy"];
        const string petition="credit/petition/issued", quote="credit/solicitation/"+Borrower;
        previous.Row(petition).Text["request"]="sent";
        previous.Row(quote).Text["withdrawal"]="sent-once";
        var plan=new DomainPlan();
        plan.State.Row(quote).Text["withdrawal"]="replacement";
        plan.State.Row("credit/solicitation/other").Numbers["month"]=99;
        plan.State.Row("credit/petition/new").Numbers["limit"]=100;
        plan.State.Row("credit/offer/current").Numbers["limit"]=5;
        cut.Call("ReviewCreditApplications",plan,3);
        var rows=plan.State.Rows;
        if(!rows.TryGetValue(petition,out var returned) || returned.S("request")!="sent" ||
           rows[quote].S("withdrawal")!="sent-once" || rows.ContainsKey("credit/solicitation/other") ||
           rows.ContainsKey("credit/petition/new") || rows["credit/offer/current"].N("limit")!=5)
            throw new InvalidOperationException("Planner changed application history without any letter");
        returned.Text.Clear();
        if(previous.Rows[petition].S("request")!="sent")
            throw new InvalidOperationException("Planner has a writable link to the closed record");
    }
}
