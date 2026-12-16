using MingMo.Core;
using MingMo.Core.People.LocalContact;

internal static class Credit
{
    const string Site = "songjiang", Other = "suzhou", Owner = "private:songjiang:land_title", Heir = "private:songjiang:land_heir";
    const string Person = "registered-owner", Deed = ControlledTitleReview.DeedPrefix + "whole";
    const string Claim = "credit/9/" + Owner + "/" + Site, Contract = "contract/credit/" + Claim;
    const long Day = World.SecondsPerDay;
    const int LossDay = 234;

    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    static Record OldDebt(string from, string to, string id, long amount, int day) => new Record
    {
        Text = { ["from"] = from, ["to"] = to, ["claim"] = id, ["route"] = from + ">" + to },
        Numbers = { ["silver"] = amount, ["due_day"] = day }
    };

    // All seven native planners. Two old cross-region obligations make
    // cash scarce first and plentiful later, if the return actually arrives.
    static World Open(bool named, string save = null)
    {
        // The synthetic census slot excludes the transport census profile.
        var opts = new WorldOptions { Seed = 5668, StartYear = 1644, HistoryEnabled = false };
        opts.Parameters["qualification_transport"] = new Record { Numbers = { ["enabled"] = 0 } };
        var o = Game.PrepareNewOptions(opts, Game.WorldBaseline);
        o.Parameters["v5/debt/old"] = OldDebt(Site, Other, "old", 74, 123);
        o.Parameters["v5/debt/return"] = OldDebt(Other, Site, "return", 75, 360);
        var opening = Geography.Create(o);
        // Controlled stocks, extra winter harvest and loom demand. The
        // institution is the existing Jiangnan scenario, all quantities
        // synthetic. No payment, request, title transfer or death is injected.
        opening.Regions[Other].Fiber += 150;
        var r = opening.Regions[Site];
        r.Grain += 600;
        opening.Regions[Other].Grain += 600;
        r.Numbers["rent_silver_per_harvest"] = 9;
        r.HarvestMonths.Add(12);
        r.Numbers["textile_frames"] = 26;
        // Daily exposure produces one ordinary loss after application. Only the
        // estate event reference differs. Tomorrow's event cannot match today's loss.
        opening.NaturePolicy.Numbers["birth_rate_bp"] = 0;
        opening.NaturePolicy.Numbers["base_death_rate_bp"] = 6;
        opening.NaturePolicy.Numbers["hunger_death_rate_bp"] = 0;
        o.Parameters[World.SyntheticResidentCoveragePrefix + Person] = new Record
        {
            Text ={["source"]="synthetic_opening",["region"]=Site,["household"]="house-a",["presence"]="register-a",
                ["contact"]="local-registration",["obligation"]="registered-title"},
            Numbers = { ["slot"] = 0 }
        };
        o.Parameters[Deed] = new Record
        {
            Text ={["source"]=ControlledTitleReview.Instrument,["principal"]=Person,["presence"]="register-a",
                ["region"]=Site,["holder"]=Owner,["parcel_id"]=Site+"/holding",["right_kind"]="title",
                ["case_id"]="title-review/whole"},
            Numbers ={["right_version"]=1,["share"]=r.N("tenure_holding_units"),["from_month"]=1,
                ["through_month"]=40,["revoked_month"]=0}
        };
        o.Parameters["v5/estate/" + Site] = new Record
        {
            Text ={["source"]="synthetic_named_vital_slot",["deed"]=Deed,["principal"]=Person,["recipient"]=Heir,
                ["scope"]="title_and_collected_silver",["event"]="life_day/"+Site+"/"+(named ? LossDay : LossDay + 1)},
            Numbers = { ["slot"] = 0, ["ordinary_ordinal"] = 1, ["through_day"] = 850 }
        };
        var rules = new[]{
            new DomainRule("environment","1",EnvironmentRules.Initial,EnvironmentRules.Plan),
            new DomainRule("public","1",PublicWorks.Initial,PublicWorks.Plan),
            new DomainRule("land","1",LandTenure.Initial,LandTenure.Plan),
            new DomainRule("nonfarm","1",Nonfarm.Initial,Nonfarm.Plan),
            new DomainRule("history","1",History.Initial,History.Plan),
            new DomainRule("polities","1",Polities.Initial,Polities.Plan),
            new DomainRule("economy","1",Economy.Initial,Economy.Plan)};
        if (save != null) return World.Load(save, opening, o, rules);
        var world = new World(opening, o, rules);
        world.AdvanceTo(1);
        world.ChangeResidentCoverage(Person, "activate-existing-slot", 1, 0, true);
        return world;
    }

    static World Issue(bool named)
    {
        var w = Open(named);
        long silver = w.Conservation().N("silver");
        w.AdvanceTo(30);
        Check(w.ReadWorldTime().Rows["calendar"].S("gregorian_date") == "1644-12-31", "Opening date");
        w.AdvanceTo(31);
        Check(w.ReadWorldTime().Rows["calendar"].S("gregorian_date") == "1645-01-01" &&
            w.Conservation().N("silver") == silver, "New year changed opening cash");
        w.AdvanceTo(210);
        var asked = w.State;
        var request = asked.SignalPools.Values.Single(x => x.Topic == "credit_request" &&
            x.Values.S("lender") == Owner && x.Source == "region:" + Site);
        var refs = request.Values.Refs.Select(id => asked.SignalPools[id]).ToArray();
        var terms = refs.Single(o => o.Topic == "credit_terms");
        var rent = refs.Single(o => o.Topic == "rent_settled");
        var transfer = asked.FlowPools[rent.Values.Refs.Single()];
        Check(transfer.Kind == "rent" && transfer.Status == "settled" && transfer.Destination == Owner &&
            transfer.Origin == Site && transfer.Silver == 9 && asked.RentClaims[transfer.Basis].Paid == 9 &&
            terms.Values.Refs.Contains(rent.Id) && terms.Values.S("institution_basis") == "chen_jiru_seasonal_credit" &&
            terms.Values.S("facility") == "rent_funded_seasonal_working_capital" &&
            refs.Any(o => o.Topic == "working_capital_request" && o.Source == "region:" + Site) &&
            refs.All(o => o.Status == "received" && o.ReceivedMonth < request.SourceMonth) &&
            request.Values.N("limit") == 8 && request.Values.N("term_months") == 4 &&
            !asked.Credits.ContainsKey(Claim) && asked.Accounts[Owner].Silver == 9, "Unfunded or premature request");
        w.AdvanceToSecond(LossDay * Day - 1);
        var beforeLoss = w.State;
        Check(beforeLoss.Accounts[Site].Deaths == 0 && beforeLoss.Accounts[Owner].N("estate_frozen_day") == 0 &&
            beforeLoss.SignalPools[request.Id].Status == "received", "Ownership lost before death or application undelivered");
        w.AdvanceTo(LossDay);
        var cut = w.State;
        Check(w.ReadWorldDay().Rows["vital/" + Site].N("ordinary_deaths") == 1 &&
            cut.Accounts[Owner].N("estate_frozen_day") == (named ? LossDay : 0) &&
            cut.Accounts[Site].Deaths == 1, "Expected exactly one ordinary loss, frozen only if registered");
        w.AdvanceTo(270);
        var issued = w.State;
        var approved = issued.Batches[9].Facts["economy"].Where(f => f.Topic == "private_finance_authorized" &&
            f.S("claim") == Claim).ToArray();
        Check(w.Conservation().N("silver") == silver, "Silver changed during issue");
        if (named)
        {
            Check(approved.Length == 0 && !issued.Credits.ContainsKey(Claim) &&
                !issued.FlowPools.Values.Any(p => p.Kind == "loan" && p.Origin == Owner) &&
                issued.Accounts[Owner].Silver == cut.Accounts[Owner].Silver, "Frozen holder still lent");
            Console.WriteLine($"D{LossDay} named loss froze title holder after application. D270 no authorization or debit.");
            return w;
        }
        var advance = issued.FlowPools.Values.Single(p => p.Basis == Claim && p.Kind == "loan");
        Check(issued.Accounts[Owner].N("estate_frozen_day") == 0 && approved.Single().Basis == request.Id && issued.Credits[Claim].Request == request.Id &&
            advance.Silver == 8 && advance.Origin == Owner && advance.Destination == Site &&
            issued.Accounts[Owner].Silver == cut.Accounts[Owner].Silver - 8 &&
            issued.Accounts[Owner].Silver >= 1 && advance.Status == "in_transit" &&
            issued.Credits[Claim].Principal == 0 && issued.Accounts[Site].WorkingCapital == 0,
            "Commitment did not debit the owner or credited the borrower early");
        Console.WriteLine("1644–1645 rent 9, D210 requested 8, D270 committed 8, principal 0");
        return w;
    }

    static void Repayment(World w, long silver, long amount)
    {
        const int due = 391;
        const long clearing = due * Day + 14 * 3600;
        w.AdvanceToSecond(clearing - 1);
        var before = w.State;
        var c = before.Credits[Claim];
        Check(c.Repaid == 0 && c.InRepayment == 0 && c.WorkingBalance == 0 &&
            c.WorkingSpent + c.WorkingReleased == amount && w.Conservation().N("silver") == silver,
            "Maturity released the wrong amount or paid early");
        w.AdvanceToSecond(clearing);
        var held = w.State;
        Check(held.Credits[Claim].InRepayment == amount && held.Credits[Claim].Repaid == 0 &&
            held.Accounts[Site].Silver == before.Accounts[Site].Silver - amount &&
            w.ReadWorldTime().Rows[Contract].S("state") == "reserved" &&
            w.Conservation().N("contract_custody") >= amount && w.Conservation().N("silver") == silver,
            "No custody at clearing");
        var resumed = Open(false, w.Save());
        resumed.AdvanceTo(due + 1);
        var sent = resumed.State;
        var payment = sent.FlowPools.Values.Single(p => p.Kind == "repayment" && p.Basis == Claim);
        Check(payment.Status == "in_transit" && payment.Origin == Site && payment.Destination == Owner &&
            payment.Silver == amount && sent.Credits[Claim].Repaid == 0 &&
            sent.Accounts[Owner].Silver == before.Accounts[Owner].Silver, "Repayment credited before delivery");
        resumed.AdvanceTo(due + 2);
        w.AdvanceTo(due + 2);
        var paid = resumed.State;
        Check(paid.Credits[Claim].Repaid == amount && paid.Credits[Claim].InRepayment == 0 &&
            paid.Accounts[Owner].Silver == before.Accounts[Owner].Silver + amount &&
            paid.FlowPools[payment.Id].Status == "settled" && resumed.ReadWorldDay().Rows[Contract].N("paid_day") == due + 2 &&
            resumed.Conservation().N("silver") == silver && resumed.StateHash() == w.StateHash(),
            "Repayment lost, duplicated or changed on reload");
        resumed.AdvanceTo(420);
        var archive = resumed.State;
        var loan = archive.FlowPools.Values.Single(p => p.Kind == "loan" && p.Basis == Claim);
        Check(resumed.ReadWorldTime().Rows["calendar"].S("gregorian_date") == "1646-01-25" &&
            archive.FlowPools.Values.Count(p => p.Kind == "repayment" && p.Basis == Claim) == 1 &&
            TransferContact.Read(archive, loan.Id)?.ReceivedByAccount(Site) == true &&
            TransferContact.Read(archive, payment.Id)?.ReceivedByAccount(Owner) == true &&
            archive.Credits[Claim].Repaid == amount && resumed.Conservation().N("silver") == silver,
            "Loan or repayment missing or replayed at the 1646 close");
        Console.WriteLine($"D{due + 1} 14:00 reserved {amount}, D{due + 2} repaid {amount}, silver={silver}, reload equal, D420 both receipts archived");
    }

    public static void Run()
    {
        // A mismatched event leaves the owner's authority intact. Repeat
        // with a matching event after the application, before disbursement.
        var w = Issue(false);
        var silver = w.Conservation().N("silver");
        w.AdvanceToSecond(271 * Day - 1);
        Check(w.State.Credits[Claim].Principal == 0, "Early handover");
        var resumed = Open(false, w.Save());
        resumed.AdvanceTo(271);
        w.AdvanceTo(271);
        var arrived = resumed.State;
        var contract = resumed.ReadWorldDay().Rows[Contract];
        Check(arrived.Credits[Claim].Principal == 8 && arrived.Credits[Claim].WorkingBalance == 8 &&
            arrived.Accounts[Site].WorkingCapital == 8 && contract.N("opened_day") == 271 &&
            contract.N("due_day") == 391 && resumed.Conservation().N("silver") == silver &&
            resumed.StateHash() == w.StateHash(), "Loan handover, term or reload mismatch");
        Console.WriteLine("D271 working capital 8, due D391, reload equal");
        Repayment(resumed, silver, 8);
        Issue(true);
    }
}
