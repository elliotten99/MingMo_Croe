using System;
using System.Collections.Generic;
using MingMo.Core;
using MingMo.Core.People.Decisions;
using MingMo.Core.People.Livelihood;
using MingMo.Core.People.Nature;

internal static class WagePaymentNoticeChecks
{
    private const string Region = "jianghuai";
    private const string Holder = "wage:jianghuai:textile_workers";
    private const string Work = "private-work/jianghuai/7/cotton_spinning";
    private const string Source = "stat/5/region%3Ananjing/region%3Ajianghuai/fiber_paid/";
    private const string Receipt = "fixture/wage-pay-receipt";

    private static DecisionReadPoint At(int day, string commit, string world = "fixture")
        => new DecisionReadPoint(world, commit, day, day, DecisionReadPhase.DayClosed);

    private sealed class Case
    {
        public readonly Fact Wage = new Fact { Topic = "private_wage_settled", Subject = Region, Basis = Work };
        public readonly Account Wallet = new Account { Id = Holder, Location = Region, Silver = 1 };
        public readonly Account Residents = new Account { Id = Region, People = 15 };
        public readonly Batch Batch = new Batch { Month = 7, CutoffExclusive = 210, Id = "fixture/M7" };
        public readonly WorldState State = new WorldState { Month = 7, Day = 211 };
        public readonly DecisionReadPoint Reached = At(211, "fixture/D211");
        public readonly Observation Delivery;

        public Case(bool tagged = false)
        {
            Wage.Text["employer"] = Region;
            Wage.Text["recipient"] = Holder;
            Wage.Text["worker_group"] = WageLivelihoodRules.Group;
            Wage.Text["task"] = WageLivelihoodRules.Task;
            Wage.Numbers["as_of"] = 7;
            foreach (string n in new[] { "unit_wage", "worked_hours", "paid_silver", "fiber_used", "output_units", "funding/" + Source })
                Wage.Numbers[n] = 1;
            Wage.Refs.Add(Source);
            if (tagged)
            {
                Wage.Text["work_cohort"] = "fixture/paid-cohort/7";
                Wage.Text["labor_basis"] = "wage-choice/jianghuai/7";
                Wage.Numbers["cohort_workers"] = 1;
                Wage.Refs.Add(Wage.S("labor_basis"));
            }
            Wallet.Text["last_wage_basis"] = Work;
            Wallet.Numbers["last_wage_month"] = 7;
            Wallet.Numbers["last_wage_hours"] = 1;
            Batch.Facts["settlement"] = new List<Fact> { Wage };
            State.Accounts.Add(Holder, Wallet);
            State.Batches.Add(7, Batch);
            var sent = WagePaymentNotice.Create(Batch, Wallet, Wage);
            if (sent == null || sent.Values.Refs.Count != 1 || sent.Values.Refs[0] != Work ||
                sent.Values.Numbers.ContainsKey("sent_day"))
                throw new InvalidOperationException("The domain must project the real paid basis without delivering it.");
            Delivery = new Observation { Id = Receipt, Topic = sent.Topic, Source = sent.Sender,
                Recipient = sent.Recipient, BatchId = Batch.Id, SourceMonth = 7, DueMonth = 8,
                ReceivedMonth = 8, Status = "received", Values = sent.Values };
            Delivery.Values.Numbers["sent_day"] = 210;
            Delivery.Values.Numbers["due_day"] = 211;
            Delivery.Values.Numbers["received_day"] = 211;
            Delivery.Values.Text["received_commit"] = Reached.CommitId;
            State.SignalPools.Add(Receipt, Delivery);
        }

        public CommittedDecisionNotice Read(DecisionReadPoint reached = null, DecisionReadPoint cut = null,
            int throughDay = 240)
            => WagePaymentNotice.Read(State, WageGroupCustody.ReadHolding(Region, 8, Residents, Wallet),
                Receipt, reached ?? Reached, cut ?? Reached, throughDay);
    }

    private static void Check(bool condition, string what)
    {
        if (!condition) throw new InvalidOperationException(what);
        Console.WriteLine("PASS " + what);
    }

    public static void Run()
    {
        var c = new Case();
        var known = c.Read();
        Check(known?.Notice.ReferenceId == Work && known.Notice.ReceivedDay == 211 &&
            known.Notice.ThroughDay == 240 && known.Notice.Recipient == "group:" + Holder,
            "Original group can read the exact paid basis at its real receipt cut.");
        c.State.Day = 212;
        Check(c.Read(cut: At(212, "fixture/D212")) != null, "Later day retains the real received wage evidence.");
        c.State.Day = 210;
        Check(c.Read(cut: At(210, "fixture/D210")) == null, "No knowledge before actual delivery.");
        c = new Case();
        c.Delivery.Status = "withheld";
        Check(c.Read() == null && c.Wallet.Silver == 1, "Withholding the receipt leaves the paid wallet unchanged.");
        c.Delivery.Status = "pending";
        Check(c.Read() == null, "Pending envelope cannot authorize knowledge.");
        c = new Case();
        c.Delivery.Recipient = "group:arrival/another-ticket";
        Check(c.Read() == null, "An unrelated migration group cannot use the wage notice.");
        c = new Case();
        c.Delivery.Values.Numbers["paid_silver"] = 2;
        Check(c.Read() == null, "Receipt amount cannot exceed the factual pay.");
        c = new Case();
        c.Wage.Refs.Clear();
        Check(c.Read() == null, "Wage entry without posted funding lineage cannot back the notice.");
        c = new Case();
        c.Batch.Facts["settlement"].Add(c.Wage);
        Check(c.Read() == null, "An ambiguous duplicate posted basis cannot back two receipts.");
        c = new Case();
        c.Batch.Facts["settlement"].Clear();
        Check(c.Read() == null && c.Wallet.Silver == 1, "A wallet balance cannot stand in for missing original pay evidence.");
        c = new Case();
        Check(c.Read(reached: At(211, "fixture/another-branch")) == null,
            "An unrelated same-day commit cannot stand in for actual delivery.");
        Check(c.Read(throughDay: 210) == null, "An expired action window is ineligible.");
        c.Wallet.Silver = 0;
        Check(c.Read() != null && c.Wallet.Silver == 0, "Reading past pay does not replenish current cash.");
        c = new Case(true);
        Check(c.Read() != null && c.Delivery.Values.S("work_cohort") == c.Wage.S("work_cohort"),
            "The same settled subgroup can read its wage.");
        c.Delivery.Values.Text["work_cohort"] = "fixture/paid-cohort/8";
        Check(c.Read() == null && c.Wallet.Silver == 1, "Same regional wallet does not license a different cohort.");
        c = new Case(true);
        c.Delivery.Values.Numbers["cohort_workers"] = 2;
        Check(c.Read() == null, "No expansion from the paid subgroup to the entire willing group.");
        c = new Case(true);
        c.Wage.Text.Remove("labor_basis");
        Check(WagePaymentNotice.Create(c.Batch, c.Wallet, c.Wage) == null, "Partial tags cannot fall back to legacy.");
        c = new Case();
        c.Delivery.Values.Text["work_cohort"] = "fixture/new";
        Check(c.Read() == null, "Mail cannot manufacture cohort evidence for an untagged payment.");
        CheckShift();
        Console.WriteLine("37 controlled checks passed; no World steps or real funds were generated.");
    }

    private static void CheckShift()
    {
        var c = new Case(true);
        var offer = new Fact { Topic = "private_wage_offer", Subject = Region, Basis = "offer/7" };
        offer.Text["group"] = PrivateEmployment.Group;
        offer.Text["employer"] = Region;
        offer.Text["task"] = PrivateEmployment.Task;
        offer.Numbers["as_of"] = 7;
        offer.Numbers["hours"] = offer.Numbers["yarn_needed"] = 2;
        offer.Numbers["unit_wage"] = offer.Numbers["cloth_unmet"] = 1;
        offer.Refs.Add(Source);
        var labor = new Fact { Topic = "private_wage_labor_available", Subject = Region, Basis = c.Wage.S("labor_basis") };
        labor.Text["worker_group"] = PrivateEmployment.Group;
        labor.Text["task"] = PrivateEmployment.Task;
        labor.Numbers["as_of"] = 7;
        labor.Numbers["workers"] = 1;
        labor.Numbers["nonfarm_workers"] = 9;
        c.Wage.Refs.Add(offer.Basis);
        c.Wage.Numbers["term_end"] = 7;
        var reserve = new Fact { Topic = "private_wage_reserved", Subject = Region, Basis = Work };
        foreach (var key in new[] { "worker_group", "task", "employer", "recipient" })
            reserve.Text[key] = c.Wage.S(key);
        reserve.Refs.AddRange(c.Wage.Refs);
        reserve.Numbers["term_end"] = reserve.Numbers["as_of"] = 7;
        reserve.Numbers["unit_wage"] = 1;
        reserve.Numbers["reserved_silver"] = reserve.Numbers["offered_hours"] = reserve.Numbers["funding/" + Source] = 2;
        bool Valid(long fiber = 2, long frames = 2) => WageWorkEvidence.Validate(offer, labor, reserve, c.Wage, fiber, frames);
        Check(Valid() && c.Wallet.Silver == 1, "Two reserved, one willing, one actually paid.");
        Check(!Valid(0), "No fiber.");
        Check(!Valid(frames: 0), "No frames.");
        labor.Numbers["workers"] = 0;
        Check(!Valid(), "Regional workers do not fill a shift without consent.");
        labor.Numbers["workers"] = 1;
        offer.Numbers["cloth_unmet"] = 0;
        Check(!Valid(), "No real vacancy.");
        offer.Numbers["cloth_unmet"] = 1;
        reserve.Numbers["funding/" + Source] = 1;
        Check(!Valid(), "No unbacked reservation.");
        reserve.Numbers["funding/" + Source] = 2;
        c.Wage.Numbers["output_units"] = 0;
        Check(!Valid(), "Payment is not proof of output.");
        c.Wage.Numbers["output_units"] = 1;
        c.Wage.Refs.Add(Source);
        Check(!Valid(), "No duplicate source.");
        c.Wage.Refs.RemoveAt(c.Wage.Refs.Count - 1);
        VerifyExecution(offer, labor, reserve, c.Wage);
    }

    static void VerifyExecution(Fact offer, Fact labor, Fact reserve, Fact paid)
    {
        labor.Numbers["trial_workers"] = 1;
        labor.Numbers["renewal_willing_lower_bound"] = 0;
        var allocation = ShiftLaborAllocation.Read(Region, 7, 9, labor, 1);
        var reply = new Observation { Id = "fixture/reply", Source = "group:" + Holder,
            Recipient = "region:" + Region, SourceMonth = 7, ReceivedMonth = 7,
            Topic = "group_paid_work_response", Status = "received" };
        var terms = reply.Values;
        terms.Text["business_key"] = offer.Basis;
        terms.Text["intent"] = "fixture/intent";
        terms.Text["task"] = PrivateEmployment.Task;
        terms.Text["action"] = WageWorkDecision.RequestAction;
        terms.Text["received_commit"] = "fixture/D184";
        terms.Numbers["received_day"] = 184;
        terms.Numbers["valid_until"] = 210;
        terms.Numbers["hours"] = 1;
        terms.Refs.Add("fixture/advert");
        foreach (var row in new[] { reserve, paid })
        {
            row.Text["work_intent"] = terms.S("intent");
            row.Text["allocation_identity"] = "unidentified";
            row.Numbers["accepted_limit"] = 1;
            row.Refs.Add(reply.Id);
            row.Refs.Add(terms.Refs[0]);
        }
        reserve.Numbers["eligible_hours"] = reserve.Numbers["trial_available"] = 1;
        reserve.Numbers["distinct_trial"] = reserve.Numbers["renewal_available"] = 0;
        reserve.Numbers["unidentified_trial"] = 1;
        paid.Text["qualification"] = "qualification_unknown";
        paid.Numbers["trial_min"] = paid.Numbers["trial_max"] = 1;
        paid.Numbers["renewal_min"] = paid.Numbers["renewal_max"] = 0;
        bool Valid() => WageWorkEvidence.ValidateExecution(offer, labor, reserve, paid, reply, allocation, 2, 2);
        Check(Valid(), "One delivered current trial and one paid worker, prior identity unknown.");
        reply.Source = "group:arrival/fixture";
        Check(!Valid(), "A different group cannot pledge another wallet's shift.");
        reply.Source = "group:" + Holder;
        reply.Status = "withheld";
        Check(!Valid(), "Payment cannot substitute for a withheld response.");
        reply.Status = "received";
        terms.Numbers["received_day"] = 210;
        Check(!Valid(), "Same-phase reply is outside the committed cutoff.");
        terms.Numbers["received_day"] = 184;
        terms.Text["business_key"] = "offer/6";
        Check(!Valid(), "An earlier job is not this offer.");
        terms.Text["business_key"] = offer.Basis;
        paid.Text["work_intent"] = "fixture/other";
        Check(!Valid(), "Paid row and reservation must use the same intent.");
        paid.Text["work_intent"] = terms.S("intent");
        paid.Text["allocation_identity"] = "same_cohort";
        Check(!Valid(), "Same wallet cannot prove the original cohort worked again.");
        paid.Text["allocation_identity"] = "distinct_replacement";
        Check(!Valid(), "A new trial does not establish a distinct replacement.");
        paid.Text["allocation_identity"] = "unidentified";
        paid.Numbers["renewal_max"] = 1;
        Check(!Valid(), "An ineligible renewal cannot be attributed to this payment.");
        paid.Numbers["renewal_max"] = 0;
        paid.Text["qualification"] = "clerical";
        Check(!Valid(), "Spinning does not establish another qualification.");
        paid.Text["qualification"] = "qualification_unknown";
        reserve.Refs.Remove(terms.Refs[0]);
        Check(!Valid(), "A response without its referenced advertisement is insufficient.");
    }
}
