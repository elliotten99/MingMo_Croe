using MingMo.Core;

// Controlled choices only. These methods do not produce mail, debit accounts,
// move goods or post a loan. Those operations still have to pass World.
internal static class CreditIntents
{
    internal static void Petition(DomainPlan plan, int month, string borrower, string lender,
        long amount, int term, string purpose="working_capital")
    {
        string source=FormattableString.Invariant($"petition/{month}/{borrower}/{lender}/{purpose}");
        string office=lender.StartsWith("private:",StringComparison.Ordinal) ? borrower : lender;
        plan.Facts.Add(new Fact{Topic="credit_petition_proposed",Subject=borrower,Basis=source,
            Text={["lender"]=lender,["purpose"]=purpose},
            Numbers={["as_of"]=month,["term_months"]=term,["limit"]=amount}});
        plan.Signals.Add(new Signal{Sender="region:"+borrower,Recipient="region:"+office,Topic="credit_request",
            Values={Text={["borrower"]=borrower,["lender"]=lender,["purpose"]=purpose,
                ["petition"]=source,["observation_key"]=source},
                Numbers={["as_of"]=month,["term_months"]=term,["limit"]=amount}}});
    }

    internal static void Approve(DomainPlan plan,string borrower,string lender,string request,
        string claim,long amount,string purpose="working_capital",string rent="")
    {
        var decision=new Fact{Topic="private_finance_authorized",Subject=borrower,Basis=request,
            Text={["lender"]=lender,["claim"]=claim,["purpose"]=purpose},Numbers={["limit"]=amount}};
        if(rent!="")decision.Refs.Add(rent);
        plan.Facts.Add(decision);
    }

    internal static void Appropriate(DomainPlan plan,string polity,string region,string purpose,
        string basis,long amount)
    {
        plan.Facts.Add(new Fact{Topic="public_appropriation_proposed",Subject=region,Basis=basis,
            Text={["polity"]=polity,["purpose"]=purpose},Numbers={["amount"]=amount}});
    }
}
