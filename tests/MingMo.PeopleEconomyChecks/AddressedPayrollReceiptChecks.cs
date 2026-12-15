using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.Decisions;
using MingMo.Core.People.Livelihood;

internal static class AddressedPayrollReceiptChecks
{
    const string Region = "southeast", Holder = "wage:southeast:textile_workers";
    const string Payer = "private:southeast:port_merchants", Address = "group:" + Holder;
    const string OriginalOffer = "controlled/pay/offer1", OriginalBusiness = "controlled/pay/job1";
    const string OriginalNotice = "controlled/pay/received1", ReceiptId = "controlled/pay/wages1";
    const string WorldKey = "controlled-payroll-readback";
    const string Funding = "controlled/pay/old-net-receipt", Payment = "controlled/pay/operating-payment";
    const string Cargo = "controlled/pay/operating-sale", Customer = "songjiang";

    static void Check(bool ok, string failure)
    { if (!ok) throw new InvalidOperationException(failure); }

    // Detached records exercise the exact ABI required of the native writer.
    // They are not an artificial payroll inserted into an ordinary Game.
    static WorldState Recorded()
    {
        var state = new WorldState { Month = 5, Day = 150 };
        state.Accounts.Add(Payer,new Account { Id = Payer, Location = Region, Silver = 5 });
        state.Accounts.Add(Holder,new Account { Id = Holder, Location = Region, Silver = 1 });
        for (int m=1;m<=5;m++) state.Batches.Add(m,new Batch {
            Id = "controlled/pay/cut/" + m, Month = m, CutoffExclusive = m * 30
        });
        state.Accounts.Add(Customer,new Account { Id = Customer, Location = Customer, Silver = 4 });
        var commercial = new Observation { Id = Funding, BatchId = state.Batches[1].Id,
            Topic = "merchant_payment_received", Source = "region:" + Customer, Recipient = "region:" + Region,
            SourceMonth = 1, DueMonth = 2, ReceivedMonth = 2, Status = "received" };
        commercial.Values.Text["origin"] = commercial.Values.Text["merchant"] = Payer;
        commercial.Values.Refs.Add(Payment);
        state.SignalPools.Add(Funding,commercial);
        state.Batches[2].ReachedStatistics.Add(Funding);
        var margin = new Fact { Topic = "commodity_margin_settled", Subject = Payer, Basis = Payment };
        margin.Numbers["actual_silver"] = margin.Numbers["verified_sales"] = 3;
        margin.Numbers["cost_basis"] = 2;
        margin.Numbers["net_earnings"] = 1;
        margin.Refs.AddRange(new[] { Cargo, Funding });
        state.Batches[1].Facts.Add("settlement",new List<Fact> { margin });
        state.Batches[1].SettledFlows.Add(Payment);
        state.FlowPools.Add(Payment,new FlowPool { Id = Payment, Basis = Cargo, Kind = "payment", Origin = Customer,
            Destination = Payer, SettledMonth = 1, Status = "settled", Silver = 3, UnderlyingGrain = 1 });
        state.FlowPools.Add(Cargo,new FlowPool { Id = Cargo, Kind = "trade", Origin = Payer,
            Destination = Customer, Status = "settled", Silver = 3, Grain = 1 });
        var hiring = new Observation { Id = OriginalNotice, BatchId = state.Batches[1].Id, Topic = AddressedWorkOffer.Topic,
            Source = Payer, Recipient = Address, SourceMonth = 1, DueMonth = 2, ReceivedMonth = 2, Status = "received" };
        hiring.Values.Text["offer"] = OriginalOffer;
        hiring.Values.Text["business_key"] = OriginalBusiness;
        hiring.Values.Numbers["hours"] = hiring.Values.Numbers["unit_wage"] = 1;
        state.SignalPools.Add(hiring.Id,hiring);
        state.Batches[2].ReachedStatistics.Add(hiring.Id);
        var posting = new Fact { Topic = AddressedPayroll.SettlementTopic, Subject = Region, Basis = OriginalBusiness };
        posting.Text["payer"] = Payer; posting.Text["recipient"] = Holder; posting.Text["offer"] = OriginalOffer;
        posting.Text["business_key"] = OriginalBusiness; posting.Text["response"] = "paid";
        posting.Numbers["as_of"] = 3;
        posting.Numbers["paid_silver"] = 1; posting.Numbers["worked_hours"] = 1;
        posting.Numbers["payer_silver_before"] = 6; posting.Numbers["payer_silver_after"] = 5;
        posting.Numbers["payee_silver_before"] = 0; posting.Numbers["payee_silver_after"] = 1;
        posting.Numbers["margin_before"] = 1; posting.Numbers["margin_after"] = 0;
        posting.Numbers["fiber_used"] = posting.Numbers["output_units"] = 1;
        posting.Text["cash_receipt"] = Funding;
        posting.Numbers["funding/" + posting.S("cash_receipt")] = 1;
        posting.Refs.AddRange(new[] { OriginalNotice,Funding,Payment });
        state.Batches[3].Facts.Add("settlement",new List<Fact> { posting });
        var receipt = new Observation { Id = ReceiptId, BatchId = state.Batches[3].Id, Topic = WageWorkDecision.OutcomeTopic,
            Source = Payer, Recipient = Address, SourceMonth = 3, DueMonth = 4, ReceivedMonth = 4, Status = "received" };
        receipt.Values.Text["payer"] = Payer; receipt.Values.Text["recipient"] = Holder;
        receipt.Values.Text["offer"] = OriginalOffer; receipt.Values.Text["business_key"] = OriginalBusiness;
        receipt.Values.Text["response"] = "paid"; receipt.Values.Text["original_offer_receipt"] = OriginalNotice;
        receipt.Values.Numbers["as_of"] = 3; receipt.Values.Numbers["paid_silver"] = 1; receipt.Values.Numbers["valid_until"] = 6;
        receipt.Values.Refs.AddRange(new[] { OriginalBusiness, OriginalNotice });
        state.SignalPools.Add(ReceiptId,receipt);
        state.Batches[4].ReachedStatistics.Add(ReceiptId);
        return state;
    }

    static DecisionReadPoint Cut(WorldState state, int month)
    {
        var batch = state.Batches[month];
        return new DecisionReadPoint(WorldKey,batch.Id,month,batch.CutoffExclusive,DecisionReadPhase.DayClosed);
    }

    static PersonActionIntent Choose(WorldState state, bool byDay = false)
    {
        DecisionReadPoint At(int month)
        {
            var stamp = Cut(state,month);
            return byDay ? new DecisionReadPoint(stamp.WorldKey,stamp.CommitId,stamp.Day,stamp.Day,stamp.Phase) : stamp;
        }
        var current = At(5);
        var actor = new PersonDecisionContext { ActorKind = DecisionActorKind.Group, ActorId = Holder,
            Address = Address, Day = current.Day, Resolution = "controlled-original-wage-group",
            Health = new HealthDecisionInput { PerceivedWorkHours = 1 } };
        const string nextOffer = "controlled/pay/offer2", nextBusiness = "controlled/pay/job2", nextNotice = "controlled/pay/received2";
        var old = new CommittedDecisionNotice(At(2),new DecisionNotice {
            Topic = WageWorkDecision.OfferTopic, Id = OriginalNotice, Source = Payer,
            Recipient = Address, SubjectId = OriginalOffer, ReferenceId = OriginalBusiness,
            Status = "received", SentDay = 30, ReceivedDay = 60, ThroughDay = 90
        });
        var newOffer = new CommittedDecisionNotice(current,new DecisionNotice {
            Topic = WageWorkDecision.OfferTopic, Id = nextNotice, Source = Payer,
            Recipient = Address, SubjectId = nextOffer, ReferenceId = nextBusiness, PriorReceiptId = ReceiptId,
            Status = "received", SentDay = 120, ReceivedDay = 150, ThroughDay = 180
        });
        var option = new DecisionOpportunity {
            Action = WageWorkDecision.RequestAction, Approach = WageWorkDecision.RenewalApproach,
            Id = nextOffer, BusinessKey = nextBusiness, TargetId = Payer, PlaceId = Region,
            WorkHours = 1, Utility = 1, FromDay = 150, ThroughDay = 180,
            RequiredNoticeId = nextNotice, NoticeTopic = WageWorkDecision.OfferTopic,
            NoticeSource = Payer, NoticeSubjectId = nextOffer, NoticeReferenceId = nextBusiness
        };
        var known = new List<CommittedDecisionNotice> { old,newOffer };
        var payment = byDay ? AddressedPayrollReceipt.ReadForDay(state,WorldKey,Holder,ReceiptId,current.Day + 1) :
            AddressedPayrollReceipt.Read(state,WorldKey,Holder,ReceiptId,5);
        if (payment != null) known.Add(payment);
        return WageWorkDecision.Select(actor,current,Holder,1,new[] { option },
            new[] { At(2),At(4) },known,Array.Empty<string>()).Intent;
    }

    static void DayCutoffs()
    {
        var state = Recorded();
        state.Batches.Add(6, new Batch { Month = 6, Id = "controlled/pay/cut/6", CutoffExclusive = 180 });
        CommittedDecisionNotice Wage(int actionDay) =>
            AddressedPayrollReceipt.ReadForDay(state, WorldKey, Holder, ReceiptId, actionDay);
        long Funds(int actionDay, long share = 1, string payer = Payer) =>
            AddressedPayroll.ReadOperatingFundsForDay(state, actionDay, Region, payer, Funding, share, 1);

        state.Month = 1; state.Day = 59;
        state.Accounts[Payer].Numbers["commercial_proceeds/" + Funding] = 1;
        state.SignalPools[Funding].Values.Numbers["received_day"] = 59;
        Check(Funds(60) == 0, "A claimed receipt day cannot displace the original committed arrival.");
        state.Month = 2; state.Day = 60;
        Check(Funds(61) == 1 && Funds(60) == 0 && Funds(61,0) == 0 && Funds(61,1,Customer) == 0,
            "The actual M2 closure unlocks funds on D61 only up to the remaining share and to the original payer.");
        state.Day = 72;
        Check(Funds(73) == 1, "Known operating funds do not wait for another month boundary.");
        state.SignalPools[Funding].Status = "withheld";
        Check(Funds(73) == 0, "Unknown operating cash cannot be read as known, even within the month.");
        state.SignalPools[Funding].Status = "received";
        state.Accounts[Payer].Numbers.Remove("commercial_proceeds/" + Funding);
        Check(Funds(73) == 0 && state.Accounts[Payer].Silver > 0, "Spent earnings cannot be restored by other silver.");

        state.Month = 3; state.Day = 119;
        Check(Wage(120) == null, "The group cannot read this wage before its true delivery on D120.");
        state.Month = 4; state.Day = 120;
        var receipt = Wage(121);
        Check(receipt?.Commit.Day == 120 && receipt.Commit.Version == 120 && receipt.Commit.CommitId == state.Batches[4].Id &&
            receipt.Notice.ReceivedDay == 120 && Wage(120) == null, "Use the actual closed receiving day, not the action day or a monthly alias.");
        state.Day = 136;
        Check(Wage(137)?.Notice.ReceivedDay == 120, "The actual same-window receipt remains available at midmonth.");
        state.Month = 5; state.Day = 150;
        Check(Wage(151)?.Notice.ReceivedDay == 120 && Wage(137) == null,
            "The receipt crosses later month boundaries without letting a caller read a future capital state.");
        Check(Choose(state,true)?.BusinessKey == "controlled/pay/job2",
            "The daily reader supplies original commitment ancestry to the actual next selector.");
        state.SignalPools[ReceiptId].Status = "withheld";
        Check(Choose(state,true) == null && state.Accounts[Holder].Silver == 1,
            "A same-cutoff undisclosed payment does not affect the subsequent day's independent choice.");
        state.SignalPools[ReceiptId].Status = "received";
        state.Day = 179;
        Check(Wage(180) != null, "The explicit month-end expires at the end of the specified day.");
        state.Month = 6; state.Day = 180;
        Check(Wage(181) == null, "An expired receipt cannot unlock a new daily decision.");
        Console.WriteLine("PASS P13 day reads: original closed operating money D60 to D61; group pay D120 to D121, midmonth, crossover and expiration.");
    }

    // The settlement is already in the M3 ledger. Delivery on D91 must
    // not require a future M4 close or create a second credit.
    static void DailyReceipt()
    {
        var state = Recorded();
        state.Month = 3;
        state.Day = 91;
        state.Batches.Remove(4);
        state.Batches.Remove(5);
        var receipt = state.SignalPools[ReceiptId];
        var data = receipt.Values;
        data.Numbers["sent_day"] = 90;
        data.Numbers["due_day"] = data.Numbers["received_day"] = 91;
        data.Text["received_commit"] = "controlled/closed/91";
        data.Text["observation_key"] = OriginalBusiness;
        string key = string.Join("/", Uri.EscapeDataString(Address), receipt.Topic, Uri.EscapeDataString(Payer),
            Uri.EscapeDataString(OriginalBusiness));
        state.Known[key] = receipt;
        CommittedDecisionNotice Read() => AddressedPayrollReceipt.ReadForDay(state, WorldKey, Holder, ReceiptId, state.Day + 1);
        Check(Read()?.Commit.Day == 91 && Read().Commit.CommitId == "controlled/closed/91" &&
            Read().Notice.SentDay == 90 && Read().Notice.ReceivedDay == 91,
            "D91 delivery must be usable at D92 without the M4 report.");
        state.Day = 90;
        Check(Read() == null, "D90 cannot read a future D91 receipt.");
        state.Day = 91;
        state.Known.Clear();
        Check(Read() == null, "A day stamp alone cannot authorize a delivered receipt.");
        state.Known[key] = Recorded().SignalPools[ReceiptId];
        state.Known[key].Values.Text["business_key"] = "other";
        Check(Read() == null, "A copy of another business cannot authorize renewal.");
        foreach (var invalid in new[] { ("sent_day", 89L), ("due_day", 92L), ("received_day", 90L) })
        {
            long original = data.N(invalid.Item1);
            data.Numbers[invalid.Item1] = invalid.Item2;
            state.Known[key] = receipt;
            Check(Read() == null, "Invalid day evidence " + invalid.Item1);
            data.Numbers[invalid.Item1] = original;
        }
        state.Known[key] = receipt;
        receipt.Status = "withheld";
        Check(Read() == null && state.Accounts[Holder].Silver == 1, "Withholding a notice must not reverse settled pay.");
        receipt.Status = "received";
        var journal = state.Batches[3].Facts["settlement"][0];
        journal.Numbers["payee_silver_after"] = 0;
        Check(Read() == null, "Direct delivery cannot substitute for a credit.");
        journal.Numbers["payee_silver_after"] = 1;
        Check(Read() != null && state.Accounts[Holder].Silver == 1, "Repeated reads must not credit a second wage.");
        Console.WriteLine("PASS daily paid receipt D90/D91/D92: original journal, current addressee, withheld, wrong case, invalid dates and missing credit.");
    }

    // Exercise the same D136 decision and closing instruction, then post its
    // deltas on the detached ledger. Only that posted row can back a receipt.
    static void DailyShiftToReceipt()
    {
        var state = AddressedPayrollDailyChecks.Ledger();
        var shift = AddressedPayrollDailyChecks.Shift(state);
        var labels = shift.Slices.Single().Labels;
        var cut = new DecisionReadPoint(labels["shift_world"], labels["shift_commit"], state.Day, state.Day,
            DecisionReadPhase.DayClosed);
        var hiring = state.SignalPools[labels["shift_notice"]];
        var intent = ArrivalWorkDecision.Read(state, shift.CensusOrFlow, labels["shift_business"],
            labels["current_qualification"], shift, cut).Intent;
        var opening = new Opening();
        opening.PrivateHolders[Payer] = new PrivateHolder { Id = Payer, Region = Region, Role = "port_merchants" };
        var source = state.SignalPools.Values.Single(n => n.Topic == "merchant_payment_received");
        string lot = "commercial_proceeds/" + source.Id;
        var payer = state.Accounts[Payer];
        var held = AddressedPayroll.PrepareForDay(opening, state, cut, state.Day + 1, shift, intent,
            labels["current_qualification"], source.Id, payer.N(lot), payer.Silver - payer.WorkingCapital, 4, 4, 4, false);
        Check(held?.WorkDay == 136 && held.ReservedSilver == 8, "Reserve the original ticket's selected D136 shift.");
        var worker = state.Accounts[held.Worker];
        var actual = new Fact { Topic = AddressedPayroll.PaidWorkTopic, Subject = held.Region, Basis = "controlled/output",
            Text = { ["payer"] = held.Employer, ["recipient"] = held.Worker, ["business_key"] = held.Business,
                ["intent"] = held.Intent }, Refs = { held.Offer },
            Numbers = { ["as_of"] = held.Month, ["work_day"] = held.WorkDay, ["worked_hours"] = 2,
                ["fiber_used"] = 2, ["output_units"] = 2 } };
        var row = AddressedPayroll.Close(held, actual, payer.N(lot), payer.Silver - payer.WorkingCapital, false);
        Check(row?.N("paid_silver") == 4 && row.N("released_silver") == 4, "Close only the performed hours.");
        long amount = row.N("paid_silver");
        var paid = state.Batches[held.Month] = new Batch { Month = held.Month, Id = "controlled/paid", CutoffExclusive = 150 };
        paid.Facts["settlement"] = new List<Fact> { actual, row };
        state.Month = paid.Month;
        state.Day = 151;
        var receipt = new Observation { Id = ReceiptId, Topic = WageWorkDecision.OutcomeTopic,
            Status = "received", Source = held.Employer, Recipient = hiring.Recipient, BatchId = paid.Id,
            SourceMonth = paid.Month, DueMonth = 6, ReceivedMonth = 6 };
        var data = receipt.Values;
        foreach (string key in new[] { "payer", "recipient", "offer", "business_key", "response" })
            data.Text[key] = row.S(key);
        foreach (string key in new[] { "as_of", "paid_silver", "work_day" }) data.Numbers[key] = row.N(key);
        data.Text["original_offer_receipt"] = held.OfferReceipt;
        data.Text["observation_key"] = held.Business;
        data.Text["received_commit"] = "controlled/day/151";
        data.Numbers["valid_until"] = 6;
        data.Numbers["sent_day"] = 150;
        data.Numbers["due_day"] = data.Numbers["received_day"] = 151;
        data.Refs.AddRange(new[] { held.Business, held.OfferReceipt });
        string address = string.Join("/", new[] { receipt.Recipient, receipt.Topic, receipt.Source, held.Business }
            .Select(Uri.EscapeDataString));
        state.Known[address] = state.SignalPools[ReceiptId] = receipt;
        CommittedDecisionNotice Read() => AddressedPayrollReceipt.ReadForDay(state, cut.WorldKey, worker.Id, ReceiptId, 152);
        Check(Read() == null, "A Close instruction without posted balances cannot be read as wages.");
        row.Numbers["payer_silver_before"] = payer.Silver;
        row.Numbers["payee_silver_before"] = worker.Silver;
        row.Numbers["margin_before"] = payer.N(lot);
        row.Numbers["payer_silver_after"] = payer.Silver -= amount;
        row.Numbers["payee_silver_after"] = worker.Silver += amount;
        row.Numbers["margin_after"] = payer.Numbers[lot] -= amount;
        Check(Read()?.Notice.ReferenceId == held.Business && Read().Commit.Day == 151 && worker.Silver == 4 &&
            payer.Silver == 8 && payer.N(lot) == 4, "A single balanced posting must survive repeated D152 reads.");
        var terms = state.Batches[hiring.SourceMonth].Facts["terms"].Single();
        foreach (var record in new Record[] { terms, hiring.Values, actual, row, data })
        {
            record.Numbers["work_day"] = held.WorkDay + 1;
            Check(Read() == null, "A different work day cannot support this receipt.");
            record.Numbers.Remove("work_day");
            Check(Read() == null, "A missing work day cannot turn a daily contract into a monthly contract.");
            record.Numbers["work_day"] = held.WorkDay;
        }
        receipt.Status = "withheld";
        Check(Read() == null && worker.Silver == 4 && payer.Silver == 8, "Withholding must leave cash committed.");
        receipt.Status = "received";
        Check(Read() != null, "Restored original evidence must enable the same read.");
        Console.WriteLine("PASS controlled D136 work, D150 posted balances, D151 delivery and D152 read. No World payment.");
    }

    static void CheckIdentities()
    {
        var state = Recorded();
        CommittedDecisionNotice Read() => AddressedPayrollReceipt.Read(state, WorldKey, Holder, ReceiptId, 5);
        foreach (string id in new[] { Holder, Payer })
        {
            state.Accounts[id].Id = Region;
            Check(Read() == null, "An account key cannot conceal a different owner.");
            state.Accounts[id].Id = id;
        }
        var hiring = state.SignalPools[OriginalNotice];
        hiring.BatchId = state.Batches[2].Id;
        Check(Read() == null, "The delivery batch cannot replace the original hiring batch.");
        hiring.BatchId = state.Batches[1].Id;
        state.Batches[2].Month = 1;
        Check(Read() == null, "Mismatched batch key and month.");
        state.Batches[2].Month = 2;
        state.Batches[5].Facts["settlement"] = new List<Fact> { state.Batches[3].Facts["settlement"].Single() };
        Check(Read() == null && AddressedPayrollReceipt.Read(state, WorldKey, Holder, ReceiptId, 4) != null,
            "Reject a second posting of this business only once the second batch is committed.");
    }

    internal static void Run()
    {
        var state = Recorded();
        var pay = AddressedPayrollReceipt.Read(state,WorldKey,Holder,ReceiptId,5);
        Check(pay?.Notice.Response == "paid" && pay.Notice.ReferenceId == OriginalBusiness &&
            Choose(state)?.BusinessKey == "controlled/pay/job2",
            "One exact settled and received wage enables a separately funded next choice.");
        Check(AddressedPayrollReceipt.Read(state,WorldKey,Holder,ReceiptId,3) == null &&
            AddressedPayrollReceipt.Read(state,WorldKey,"wage:jianghuai:textile_workers",ReceiptId,5) == null,
            "A later wage notice cannot be consumed early or by another group.");

        var ready = state.SignalPools[ReceiptId];
        ready.Status = "withheld";
        Check(Choose(state) == null && state.Accounts[Holder].Silver == 1,
            "Withholding the wage notice does not reverse cash but prevents the dependent renewal.");
        ready.Status = "received";
        var rows = state.Batches[3].Facts["settlement"];
        var posting = rows[0];
        posting.Numbers.Remove("payee_silver_after");
        Check(Choose(state) == null,"A draft attribution without a real credit is not an outcome.");
        posting.Numbers["payee_silver_after"] = 1;
        posting.Numbers["margin_after"] = 1;
        Check(Choose(state) == null,"The actual net-earnings lot must be charged exactly once.");
        posting.Numbers["margin_after"] = 0;
        posting.Numbers["output_units"] = 0;
        Check(Choose(state) == null,"A monetary row without this shift's real output is not a work receipt.");
        posting.Numbers["output_units"] = 1;
        rows.Add(posting);
        Check(Choose(state) == null,"A duplicate business on one cutoff cannot release a second wage receipt.");
        rows.RemoveAt(1);
        var funding = state.SignalPools[Funding];
        state.Batches[2].ReachedStatistics.Remove(Funding);
        state.Batches[3].ReachedStatistics.Add(Funding);
        funding.ReceivedMonth = 3;
        Check(Choose(state) == null,"Same-day knowledge at the payday cutoff must not fund earlier work.");
        funding.ReceivedMonth = 2;
        state.Batches[2].ReachedStatistics.Add(Funding);
        state.Batches[3].ReachedStatistics.Remove(Funding);
        funding.Status = "withheld";
        Check(Choose(state) == null,"Cash credited and paid do not prove the employer knew the operating receipt.");
        funding.Status = "received";
        state.FlowPools[Payment].Destination = Customer;
        Check(Choose(state) == null,"The order must not consume another merchant's settled funds.");
        state.FlowPools[Payment].Destination = Payer;
        var cargo = state.FlowPools[Cargo];
        cargo.Kind = "loan";
        Check(Choose(state) == null, "A different type of original flow cannot fund wages.");
        cargo.Kind = "trade";
        cargo.Silver++;
        Check(Choose(state) == null, "The original price must match the remittance.");
        cargo.Silver--;
        cargo.Grain++;
        Check(Choose(state) == null, "The remittance cannot cover another cargo quantity.");
        cargo.Grain--;
        cargo.Fiber++;
        Check(Choose(state) == null, "A merchant grain sale cannot include undeclared fiber.");
        cargo.Fiber--;
        state.Batches[1].Facts["settlement"][0].Numbers["cost_basis"] = 3;
        Check(Choose(state) == null,"Gross proceeds cannot replace realized net income.");
        state.Batches[1].Facts["settlement"][0].Numbers["cost_basis"] = 2;
        posting.Refs.Remove(Payment);
        Check(Choose(state) == null,"A generic funding tag cannot replace the specific paid operating flow.");
        posting.Refs.Add(Payment);
        Check(Choose(state) != null,"Restoring the original commercial proof should restore the same choice.");
        ready.Recipient = "region:" + Region;
        Check(Choose(state) == null,"A regional result must not be delivered to the wage group.");
        DayCutoffs();
        DailyReceipt();
        DailyShiftToReceipt();
        CheckIdentities();
        Console.WriteLine("PASS P11 payroll receipt: detached balanced journal and direct delivery permit a new choice; withheld, wrong scope, missing credit, duplicate, late funding and substituted source reject.");
    }
}
