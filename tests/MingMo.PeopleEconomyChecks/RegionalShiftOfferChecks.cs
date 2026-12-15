using System;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.Decisions;
using MingMo.Core.People.Livelihood;

internal static class RegionalShiftOfferChecks
{
    const string Region = "jianghuai";
    const string Sale = "fixture/cash";
    const string Address = "region:" + Region;

    static MonthInput Inputs()
    {
        var input = new MonthInput { Month = 7, Day = 181 };
        input.Options.Parameters["private_employment"] = new Record { Numbers = { ["enabled"] = 1 } };
        var region = new RegionSpec { Id = Region };
        region.Numbers["textile_frames"] = 3;
        input.Opening.Regions.Add(Region, region);
        var firm = new Account { Id = Region, Fiber = 2, Silver = 6, WorkingCapital = 2, People = 15 };
        firm.Numbers["earned_wage_budget"] = firm.Numbers["earned_wage_receipt/" + Sale] = 2;
        input.Accounts[Region] = firm;
        input.State.Row(Region).Numbers["labor_requested"] = 2;
        var note = new Observation { Id = Sale, Status = "received", Topic = "fiber_paid", SourceMonth = 5,
            ReceivedMonth = 6, Source = "region:nanjing", Recipient = Address };
        note.Values.Text["origin"] = Region;
        note.Values.Text["destination"] = "nanjing";
        note.Values.Numbers["silver"] = note.Values.Numbers["fiber"] = 2;
        note.Values.Refs.Add("fixture/sale");
        input.Known[Sale] = note;
        return input;
    }

    static Fact Plan(MonthInput input, bool recruitment = true)
    {
        var plan = new DomainPlan();
        if (recruitment) PrivateEmployment.PlanRecruitment(input, plan);
        else PrivateEmployment.Plan(input, plan);
        return plan.Facts.SingleOrDefault();
    }

    static Observation Delivery(Fact offer)
    {
        var mail = RegionalShiftOffer.Create(offer, 181);
        var n = new Observation { Id = "fixture/hiring", Status = "received", Topic = mail.Topic,
            Recipient = mail.Recipient, Source = mail.Sender, SourceMonth = 7, DueMonth = 7,
            ReceivedMonth = 7, Values = mail.Values };
        n.Values.Numbers["sent_day"] = 181;
        n.Values.Numbers["due_day"] = n.Values.Numbers["received_day"] = 182;
        n.Values.Text["received_commit"] = "fixture/182";
        return n;
    }

    // Scope is a controlled negative, not a new historical eligibility rule.
    static PersonActionIntent Select(Observation n, string actorId, string authorizedId,
        bool booked = false, int through = 210)
    {
        string key = n.Values.S("business_key");
        var cut = new DecisionReadPoint("fixture", "fixture/182", 182, 182, DecisionReadPhase.DayClosed);
        var notice = new CommittedDecisionNotice(cut, new DecisionNotice { Id = n.Id, Topic = n.Topic,
            Source = n.Source, Recipient = n.Recipient, SubjectId = n.Values.S("offer"), ReferenceId = key,
            Status = n.Status, SentDay = 181, ReceivedDay = 182, ThroughDay = 210 });
        var actor = new PersonDecisionContext { ActorKind = DecisionActorKind.Group, ActorId = actorId,
            Address = "group:" + actorId, Resolution = "controlled", Day = 182,
            Health = new HealthDecisionInput { PerceivedWorkHours = 1 },
            Permissions = new[] { new DecisionPermission { Id = "fixture/right", ActorId = authorizedId,
                TargetId = Address, Scope = "fixture/receive", FromDay = 181, ThroughDay = through } } };
        var job = new DecisionOpportunity { Id = n.Values.S("offer"), BusinessKey = key,
            Action = WageWorkDecision.RequestAction, Approach = "new_paid_work", TargetId = Address,
            PlaceId = Region, WorkHours = 1, FromDay = 182, ThroughDay = 210, Utility = 1,
            RequiredNoticeId = n.Id, NoticeSource = n.Source, NoticeTopic = n.Topic,
            NoticeSubjectId = n.Values.S("offer"), NoticeReferenceId = key, PermissionScope = "fixture/receive" };
        return WageWorkDecision.Select(actor, cut, actorId, 1, new[] { job }, Array.Empty<DecisionReadPoint>(),
            new[] { notice }, booked ? new[] { key } : Array.Empty<string>()).Intent;
    }

    public static void Placement()
    {
        // Controlled inputs exercise Plan and the post-reservation read boundary.
        var input = Inputs();
        input.Day = 210;
        var owner = input.Accounts[Region];
        owner.Location = Region;
        owner.NonfarmWorkers = 2;
        owner.Numbers["cotton_proceeds/" + Sale] = 1;
        owner.Numbers["commercial_proceeds/" + Sale] = 1;
        var offer = Plan(input, false);
        var wallet = new Account { Id = WageGroupCustody.HolderId(Region), Location = Region };
        var funds = new System.Collections.Generic.Dictionary<string, long> { [Sale] = 2 };
        owner.Silver -= offer.N("hours");
        long Gap(long worked, long frames = 2, int day = 210) =>
            RegionalShiftOffer.ValidatePlacement(offer, owner, wallet, funds, worked, owner.Fiber, frames, day);
        void Reject(Func<long> call, string why)
        {
            try { call(); }
            catch (InvalidOperationException) { Console.WriteLine("PASS reject " + why); return; }
            throw new Exception("Accepted " + why);
        }

        if (Gap(0) != 2 || Gap(1) != 1 || Gap(2) != 0 || Gap(0, 1) != 1 || Gap(0, 0) != 0 ||
            wallet.Silver != 0 || owner.Silver != 4 || funds[Sale] != 2)
            throw new Exception("Funded unworked hours must be physically feasible and read only.");
        Console.WriteLine("PASS partial, full, no response, equipment loss and unchanged cash");
        Reject(() => Gap(2, 1), "work above usable frames");
        Reject(() => Gap(1, day: 211), "prior period");
        wallet.Id = "arrival/ticket";
        Reject(() => Gap(1), "arrival substituted for wage holder");
        wallet.Id = WageGroupCustody.HolderId("nanjing");
        Reject(() => Gap(1), "other region wage holder");
        wallet.Id = WageGroupCustody.HolderId(Region);
        owner.Id = "private:jianghuai:mill";
        Reject(() => Gap(1), "merchant substituted for regional employer");
        owner.Id = Region;
        owner.Silver--;
        Reject(() => Gap(1), "resident reserve spent");
        owner.Silver++;
        funds[Sale] = 1;
        Reject(() => Gap(1), "unfunded remainder");
        funds[Sale] = 2;
        owner.Numbers["commercial_proceeds/" + Sale] = 0;
        owner.Numbers["commercial_proceeds/other"] = 1;
        wallet.Silver = 8;
        Reject(() => Gap(1), "unrelated proceeds or past wages covering exhausted source");
    }

    public static void Run()
    {
        int count = 0;
        void Check(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException(label);
            ++count;
            Console.WriteLine("PASS " + label);
        }
        var input = Inputs();
        var offer = Plan(input);
        var firm = input.Accounts[Region];
        Check(offer.N("hours") == 2 && Plan(input, false) == null, "Demand alone cannot supply present workers.");
        var n = Delivery(offer);
        Check(!n.Values.Refs.Contains(Sale) && n.Values.Refs.Single() == offer.Basis, "Do not expose the employer ledger.");
        Check(RegionalShiftOffer.Read(n, offer, 182) == 0 && RegionalShiftOffer.Read(n, offer, 183) == 2,
            "The closed delivery is available next day.");
        var holder = WageGroupCustody.HolderId(Region);
        string other = "arrival/fixture";
        var intent = Select(n, holder, holder);
        Check(intent?.WorkHours == 1 && intent.BasisIds.Contains(n.Id), "A conditional response needs a specific offer.");
        Check(Select(n, other, other) == null, "Second authorized group cannot read first group's mail.");
        Check(Select(n, holder, other) == null, "Correct recipient cannot borrow the other group's scope.");
        Check(Select(n, holder, holder, through: 181) == null, "Expired scope fails independently of delivery.");
        Check(Select(n, holder, holder, booked: true) == null, "Already booked business cannot be accepted twice.");
        n.Status = "withheld";
        Check(RegionalShiftOffer.Read(n, offer, 210) == 0, "No received offer.");
        n = Delivery(offer);
        n.Recipient = "group:" + other;
        Check(RegionalShiftOffer.Read(n, offer, 210) == 0, "No cross-holder handoff.");
        n = Delivery(offer);
        n.Values.Numbers["unit_wage"] = 2;
        Check(RegionalShiftOffer.Read(n, offer, 210) == 0, "Repriced offer cannot reuse assent.");
        n = Delivery(offer);
        Check(RegionalShiftOffer.Read(n, offer, 211) == 0, "Last shift cannot carry into a different period.");
        input.Day = 210;
        firm.NonfarmWorkers = 1;
        Check(RegionalShiftOffer.Read(n, Plan(input, false), 210) == 1, "Only one worker can take the original two slots.");
        firm.Fiber = 0;
        Check(RegionalShiftOffer.Read(n, Plan(input, false), 210) == 0, "Lost material blocks actual work.");
        firm.Fiber = 2;
        input.Known[Sale].Status = "pending";
        Check(Plan(input) == null && Plan(input, false) == null, "Pending proceeds cannot fund either stage.");
        input.Known[Sale].Status = "received";
        firm.Silver = 4;
        Check(Plan(input) == null && Plan(input, false) == null, "Protected money cannot fund either stage.");
        firm.Silver = 6;
        input.Options.Parameters["private_employment"].Numbers["payment_enabled"] = 0;
        Check(Plan(input) == null, "Disabled payroll cannot recruit.");
        input.Options.Parameters["private_employment"].Numbers["payment_enabled"] = 1;
        input.State.Row(Region).Numbers["labor_requested"] = 0;
        Check(Plan(input) == null && firm.Silver == 6 && firm.Fiber == 2, "No vacancy, no side effect.");
        Console.WriteLine(count + " controlled checks passed. No World execution.");
    }
}
