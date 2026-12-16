using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using MingMo.Core;
using MingMo.Core.People.Livelihood;

internal static partial class Program
{
    private static void PrivateRentChoice()
    {
        const string payer = "private:nanjing:land_head";
        var options = new WorldOptions { StartYear = 1644, Seed = 0, HistoryEnabled = false };
        var policy = new Record();
        policy.Numbers["private_rent_choice_enabled"] = 1;
        options.Parameters["land"] = policy;

        var world = Game.Open(options);
        FlowPool settled = null;
        for (int day = 30; day <= 360 && settled == null; day += 30)
        {
            world.AdvanceTo(day);
            settled = world.State.FlowPools.Values.FirstOrDefault(flow => flow.Kind == "rent"
                && flow.Origin == payer && flow.Status == "settled");
        }
        Check(settled != null, "Native private operator must actually pay an existing rent in the short run.");
        var state = world.State;
        var choice = state.Batches[settled.StartMonth].Facts["land"]
            .Single(fact => fact.Topic == "private_rent_choice" && fact.Subject == settled.Basis);
        Check(choice.S("payer") == settled.Origin && choice.S("payee") == settled.Destination
            && choice.N("offered") == settled.Silver && state.RentClaims[settled.Basis].Paid == settled.Silver,
            "The private holder's original rent choice clears through the existing World with the original beneficiary.");
        string saved = world.Save();
        Check(Game.Restore(saved).Save() == saved, "The choice, actual flow and claim survive a native round trip.");
        Console.WriteLine($"Native rent D{world.Day} {settled.Id} {settled.Silver} silver");

        // Isolated planner counterfactual. Reuse the real preceding cutoff and
        // rent terms. These variants never change a World balance or save.
        var beforePayment = Game.Open(options);
        beforePayment.AdvanceTo((settled.StartMonth - 1) * 30);
        var preceding = beforePayment.State;
        var snapshot = new MonthInput { Opening = Geography.Create(options), Month = settled.StartMonth,
            MonthOfYear = settled.StartMonth, Year = 1644, Options = options, State = preceding.Domains["land"],
            Accounts = preceding.Accounts, RentClaims = preceding.RentClaims,
            PreviousFacts = preceding.Batches[preceding.Month].Facts };
        var wallet = snapshot.Accounts[payer];
        Check(LandTenure.Plan(snapshot).Flows.Any(flow => flow.Basis == settled.Basis && flow.Silver == 2),
            "The unencumbered original payer can offer the actual original rent.");
        wallet.WorkingCapital = wallet.Silver;
        var restricted = LandTenure.Plan(snapshot);
        Check(!restricted.Flows.Any(flow => flow.Basis == settled.Basis)
            && restricted.Facts.Single(fact => fact.Topic == "private_rent_choice" && fact.Subject == settled.Basis)
                .S("choice") == "await_unrestricted_silver",
            "Existing restricted capital cannot pay the claim, while the owed amount remains in the rent row.");
        wallet.WorkingCapital = 0;
        var original = state.RentClaims[settled.Basis];
        snapshot.RentClaims.Add(original.Id, new RentAccount { Id = original.Id, Region = original.Region,
            Payer = original.Payer, Payee = original.Payee, Assessed = original.Assessed, DueMonth = original.DueMonth,
            InPayment = original.Assessed });
        Check(!LandTenure.Plan(snapshot).Flows.Any(flow => flow.Basis == original.Id),
            "A verified amount already committed cannot be offered a second time.");
    }

    private static void OperatingTermFunds()
    {
        // Scoped fixture for the existing two-tier operating-right procedure.
        const string region = "nanjing";
        const string old = "private:nanjing:land_head";
        const string successor = "private:nanjing:land_head_next";
        const string title = "private:nanjing:land_title";
        const string claimId = "nanjing/holding/harvest/1/tier2";
        const string parcel = "parcel/nanjing/holding";
        var options = new WorldOptions { StartYear = 1644, Seed = 0, HistoryEnabled = false };
        var opening = Geography.Create(options);
        opening.Regions[region].Numbers["operating_term_months"] = 2;
        var accounts = Game.Open(options).State.Accounts;
        var incumbent = accounts[old];
        var candidate = accounts[successor];
        incumbent.Silver = 0;
        var first = LandTenure.Plan(new MonthInput { Opening = opening, Month = 1, MonthOfYear = 1,
            Year = 1644, Options = options, Accounts = accounts, State = LandTenure.Initial(opening) });
        var harvest = new Fact { Topic = "region_environment_settled", Subject = region };
        harvest.Numbers["harvest"] = harvest.Numbers["month"] = 1;
        var secondInput = new MonthInput { Opening = opening, Month = 2, MonthOfYear = 2,
            Year = 1644, Options = options, Accounts = accounts, State = first.State };
        secondInput.PreviousFacts["environment"] = new() { harvest };
        var second = LandTenure.Plan(secondInput);
        var third = new MonthInput { Opening = opening, Month = 3, MonthOfYear = 3,
            Year = 1644, Options = options, Accounts = accounts, State = second.State };
        third.RentClaims[claimId] = new RentAccount { Id = claimId, Region = region,
            Payer = old, Payee = title, Assessed = 2, DueMonth = 2 };

        var unrestricted = LandTenure.Plan(third);
        Check(unrestricted.State.Rows[parcel].S("operating_holder") == successor
            && unrestricted.State.Rows[parcel].S("title_owner") == title
            && unrestricted.State.Rows["rent/" + claimId].S("payer") == old,
            "Only the original lawful successor can take the operating term, leaving title and old debt intact.");
        long originalSilver = candidate.Silver;
        candidate.WorkingCapital = candidate.Silver;
        var restricted = LandTenure.Plan(third);
        Check(restricted.State.Rows[parcel].S("operating_holder") == old
            && !restricted.Facts.Any(fact => fact.Topic == "operating_right_transferred" && fact.Subject == parcel.Substring(7))
            && candidate.Silver == originalSilver,
            "Restricted working capital cannot stand in for actually eligible funds to accept an operating lease.");
        candidate.WorkingCapital = 0;
        third.RentClaims[claimId].InPayment = 2;
        Check(LandTenure.Plan(third).State.Rows[parcel].S("operating_holder") == old,
            "A fully committed original rent cannot be read as default to replace the operating holder.");
    }

    private static void InheritanceNeedsIdentifiedTitleHolder()
    {
        const string region = "nanjing";
        const string owner = "private:nanjing:land_title";
        const string parcel = "parcel/nanjing/holding";
        var options = new WorldOptions { StartYear = 1644, Seed = 0, HistoryEnabled = false };
        var ordinary = Game.Open(options);
        ordinary.AdvanceTo(450);
        var state = ordinary.State;
        var opening = Geography.Create(options);
        var land = state.Domains["land"].Rows[parcel];
        long actualDeaths = state.Accounts[region].Deaths;
        long formerThreshold = opening.Regions[region].N("succession_death_threshold");
        Check(actualDeaths >= formerThreshold && opening.PrivateHolders[owner].Role == "land_title",
            "The ordinary negative must pass the former trigger with an existing legal account.");
        Check(!state.SignalPools.Values.Any(notice => notice.Topic == "inheritance_petition"
                && notice.Values.S("parcel_id") == land.S("parcel_id"))
            && !state.Domains["land"].Rows.ContainsKey("case/inheritance/nanjing/holding/generation1")
            && land.S("title_owner") == owner && land.N("right_version") == 1,
            "Unrelated regional deaths cannot open this holder's real inheritance or change its rights.");
        string saved = ordinary.Save();
        Check(Game.Restore(saved).Save() == saved,
            "The ordinary waiting state remains the same through native save and restore.");
        Console.WriteLine($"Ordinary 1644/0 D{state.Day} deaths={actualDeaths} old threshold={formerThreshold} "
            + $"original holder={owner} v{land.N("right_version")} no petition");
    }

    private static void InheritanceWarrantProvenance()
    {
        const string location = "nanjing";
        const string address = "region:nanjing";
        const string key = "parcel/nanjing/holding";
        var options = new WorldOptions { StartYear = 1644, Seed = 0, HistoryEnabled = false };
        var fixture = new Record();
        fixture.Numbers[LandTenure.SyntheticRegionalDeathInheritance] = 1;
        options.Parameters["land"] = fixture;
        var opening = Geography.Create(options);
        var initial = Game.Open(options).State;
        initial.Accounts[location].Deaths = opening.Regions[location].N("succession_death_threshold");
        MonthInput At(int month, DomainState land) => new MonthInput
        {
            Opening = opening, Accounts = initial.Accounts, Jurisdictions = initial.Jurisdictions,
            State = land, Month = month, Year = 1644, MonthOfYear = month, Options = options
        };
        var opened = LandTenure.Plan(At(1, LandTenure.Initial(opening)));
        var stillPending = LandTenure.Plan(At(2, opened.State)).State;
        var petitionSource = opened.Signals.Single(signal => signal.Topic == "inheritance_petition"
            && signal.Sender == address).Values;
        string original = petitionSource.S("from"), heir = petitionSource.S("to"), caseId = petitionSource.S("case_id");
        Observation Notice(string id, string topic, int sent, int reached)
        {
            return new Observation { Id = id, Topic = topic, Status = "received", Source = address,
                Recipient = address, SourceMonth = sent, DueMonth = reached, ReceivedMonth = reached };
        }
        DomainPlan Run(Action<Observation, Observation> alter, DomainState prior = null, int month = 3,
            string orderId = "fixture/court-warrant")
        {
            var petition = Notice("fixture/received-petition", "inheritance_petition", 1, 2);
            foreach (var field in petitionSource.Text) petition.Values.Text.Add(field.Key, field.Value);
            foreach (var field in petitionSource.Numbers) petition.Values.Numbers.Add(field.Key, field.Value);
            petition.Values.Refs.AddRange(petitionSource.Refs);
            var warrant = Notice(orderId, "inheritance_warrant", month - 1, month);
            foreach (string name in new[] { "case_id", "parcel_id", "region", "from", "to", "right_kind", "observation_key" })
                warrant.Values.Text[name] = petitionSource.S(name);
            warrant.Values.Text["jurisdiction"] = initial.Jurisdictions[location].Controller;
            foreach (string name in new[] { "expected_version", "area" })
                warrant.Values.Numbers[name] = petitionSource.N(name);
            warrant.Values.Numbers["limit"] = petitionSource.N("area");
            warrant.Values.Numbers["decided_month"] = 2;
            warrant.Values.Refs.Add(petition.Id);
            alter(petition, warrant);
            var input = At(month, prior ?? stillPending);
            input.Known.Add(petition.Id, petition);
            input.Known.Add(warrant.Id, warrant);
            return LandTenure.Plan(input);
        }
        void NoExecution(DomainPlan plan, string scenario)
        {
            Check(plan.State.Rows[key].S("title_owner") == original
                && plan.State.Rows[key].N("right_version") == petitionSource.N("expected_version")
                && plan.State.Rows["case/" + caseId].S("status") == "pending"
                && !plan.Signals.Any(signal => signal.Topic == "inheritance_execution_receipt"),
                scenario);
        }
        var wrongParcel = Run((petition, _) => petition.Values.Text["parcel_id"] = "nanjing/other-holding");
        NoExecution(wrongParcel, "A received petition with the same case ID but a different parcel cannot execute or close this claim.");
        NoExecution(Run((petition, _) => petition.Values.Text["to"] = "private:nanjing:land_head"),
            "A received petition for another beneficiary cannot execute this claim.");
        NoExecution(Run((_, warrant) => warrant.Values.Numbers["limit"]--),
            "A limited warrant cannot transfer the whole holding.");
        NoExecution(Run((_, warrant) => warrant.Values.Numbers.Remove("decided_month")),
            "Missing decision time is not an authorization.");
        var lawful = Run((_, _) => { }, wrongParcel.State, 4, "fixture/later-effective-warrant");
        Check(lawful.State.Rows[key].S("title_owner") == heir
            && lawful.State.Rows[key].N("right_version") == petitionSource.N("expected_version") + 1,
            "An independently valid later warrant can still execute the existing pending claim.");
    }

    private static void ActualTenureRent()
    {
        const string region = "nanjing";
        const string parcel = region + "/holding";
        const string original = "private:nanjing:land_title";
        const string heir = "private:nanjing:land_heir";
        const string tenant = "private:nanjing:land_head";
        var options = new WorldOptions { StartYear = 1644, Seed = 0, HistoryEnabled = false };
        var fixture = new Record();
        fixture.Numbers[LandTenure.SyntheticRegionalDeathInheritance] = 1;
        options.Parameters["land"] = fixture;
        var normal = Game.Open(options);
        Observation warrant = null;
        for (int day = 30; day <= 540 && warrant == null; day += 30)
        {
            normal.AdvanceTo(day);
            warrant = normal.State.SignalPools.Values.SingleOrDefault(o => o.Topic == "inheritance_warrant"
                && o.Status == "pending" && o.Recipient == "region:" + region
                && o.Values.S("parcel_id") == parcel && o.Values.S("from") == original && o.Values.S("to") == heir);
        }
        Check(warrant != null, "The explicit legacy fixture must still reach a real World succession ruling.");
        var petition = normal.State.SignalPools.Values.Single(notice => notice.Topic == "inheritance_petition"
            && warrant.Values.Refs.Contains(notice.Id));
        Check(petition.Values.S("cause_basis") == "synthetic_regional_death_threshold",
            "The old policy's real court execution preserves its synthetic reason for opening the case.");
        int commonDay = normal.Day;
        string common = normal.Save();
        var withheld = Game.Restore(common);
        Check(withheld.Save() == common && withheld.StateHash() == normal.StateHash(),
            "Both succession arms start at the same native prefix.");
        withheld.WithholdStatistic(warrant.Id, "test/tenure-withhold-nanjing-warrant");
        Check(withheld.State.Accounts[heir].Silver == normal.State.Accounts[heir].Silver
            && withheld.State.Domains["land"].Rows["parcel/" + parcel].S("title_owner") == original,
            "Delaying lawful knowledge moves no balance or title.");

        normal.AdvanceTo(660);
        withheld.AdvanceTo(660);
        var actual = normal.State;
        var cut = withheld.State;
        var title = actual.Domains["land"].Rows["parcel/" + parcel];
        var oldTitle = cut.Domains["land"].Rows["parcel/" + parcel];
        Check(title.S("title_owner") == heir && oldTitle.S("title_owner") == original
            && title.S("operating_holder") == tenant && oldTitle.S("operating_holder") == tenant,
            "Executing the received warrant changes only the registered title, not the operator.");
        var applied = actual.Batches.Values.SelectMany(b => b.Facts["land"])
            .Single(f => f.Topic == "inheritance_executed" && f.Basis == warrant.Id && f.S("result") == "applied");
        var money = actual.FlowPools.Values
            .Where(p => p.Kind == "rent" && p.Status == "settled" && p.Origin == tenant
                && p.Destination == heir && p.StartMonth > applied.N("executed_month"))
            .OrderBy(p => p.StartMonth).First();
        var noTransferMoney = cut.FlowPools.Values
            .Single(p => p.Kind == "rent" && p.Status == "settled" && p.Origin == tenant
                && p.Destination == original && p.Basis == money.Basis);
        Check(money.Silver == 2 && noTransferMoney.Silver == money.Silver
            && actual.RentClaims[money.Basis].Payee == heir && cut.RentClaims[money.Basis].Payee == original,
            "The later harvest's actual two-silver obligation follows the executed title; the old branch still pays only the old owner.");
        var previous = actual.RentClaims.Values.First(r => r.Region == region && r.Payee == original
            && r.Payer == tenant && r.DueMonth < applied.N("executed_month") && r.Paid > 0);
        Check(cut.RentClaims[previous.Id].Payee == original && actual.RentClaims[previous.Id].Payee == original,
            "An earlier harvest's right remains with its original recipient on both arms.");

        var receipt = actual.SignalPools.Values.Single(o => o.Topic == "rent_settled" && o.Status == "received"
            && o.Values.Refs.Contains(money.Id) && o.Values.S("payee") == heir);
        var opening = Geography.Create(options);
        var holder = opening.PrivateHolders[heir];
        var claim = actual.RentClaims[money.Basis];
        var ownerProof = TenureRent.ReadOwnReceipt(holder, actual.Accounts[heir], claim, money, receipt, actual.Month + 1);
        Check(ownerProof?.SilverAlreadyCredited == 2 && ownerProof.KnownOutstanding == 0
            && ownerProof.Payer == tenant && ownerProof.Receipt == receipt.Id,
            "The existing non-wage holder can reconcile only the rent already credited to its own account.");
        Check(TenureRent.ReadOwnReceipt(opening.PrivateHolders[original], actual.Accounts[original],
            claim, money, receipt, actual.Month + 1) == null
            && TenureRent.ReadOwnReceipt(holder, actual.Accounts[heir], claim, money, receipt, receipt.ReceivedMonth) == null,
            "The wrong holder and the not-yet-delivered result cannot see this income.");
        var rentRow = actual.Domains["land"].Rows["rent/" + money.Basis];
        Check(rentRow.N("paid") == 2 && rentRow.Refs.Contains(receipt.Id),
            "The untouched land planner later reads the very same receipt and clears the actual rent obligation.");
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(common))).ToLowerInvariant();
        Console.WriteLine($"Tenure control D{commonDay} sha256={hash} warrant={warrant.Id}");
        Console.WriteLine($"Title execution M{applied.N("executed_month")} paid {money.Basis} M{money.SettledMonth} silver={money.Silver} {money.Destination}/{noTransferMoney.Destination}");
        Console.WriteLine($"Rent receipt {receipt.Id} known M{receipt.ReceivedMonth} checked by M{actual.Month}");
    }
}
