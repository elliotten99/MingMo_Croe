using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.Decisions;
using MingMo.Core.People.Livelihood;
using MingMo.Core.People.LocalContact;
using MingMo.Core.People.Nature;

// Detached exercise of the worker's daily decision and a private firm's
// payroll instruction. Nothing is added to a running World or its opening.
internal static class AddressedPayrollDailyChecks
{
    const string Site = "southeast", Buyer = "songjiang", Employer = "private:southeast:port_merchants";
    const string Ticket = "controlled/arrival", Job = "controlled/job", Skill = "controlled/spinning";
    const string Cash = "controlled/net", Payment = "controlled/payment", Sale = "controlled/sale";
    const string Letter = "controlled/hiring", Window = "controlled/shift";
    static readonly string Holder = "arrival/" + Uri.EscapeDataString(Ticket);
    static readonly DecisionReadPoint Cut = new DecisionReadPoint("controlled", "closed/135", 135, 135, DecisionReadPhase.DayClosed);

    static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    internal static WorldState Ledger()
    {
        var s = new WorldState { Month = 4, Day = Cut.Day };
        for (int m = 1; m <= 4; m++)
        {
            var b = s.Batches[m] = new Batch { Month = m, Id = "batch/" + m, CutoffExclusive = m * 30 };
            if (m <= 2) continue;
            b.OpeningBalances[Site] = new Account { People = 4 };
            b.Regions[Site] = new RegionSettlement();
            b.Facts["environment"] = new List<Fact> { new Fact { Topic = "region_environment_settled", Subject = Site,
                Numbers = { ["month"] = m, ["day"] = m * 30, ["births"] = 0, ["deaths"] = 0 } } };
        }
        s.Accounts[Site] = new Account { Id = Site, Location = Site, People = 4, Silver = 30, Fiber = 10,
            Numbers = { ["daily_household_day"] = Cut.Day, ["daily_household_need"] = 1, ["daily_household_consumed"] = 1 } };
        s.Accounts[Buyer] = new Account { Id = Buyer, Location = Buyer };
        s.FlowPools[Ticket] = new FlowPool { Id = Ticket, Kind = "migration", Origin = Buyer, Destination = Site,
            StartMonth = 1, DueMonth = 2, SettledMonth = 2, Status = "settled", Route = { "route" },
            People = 4, BatchId = s.Batches[1].Id };
        s.Batches[1].PostedFlows.Add(Ticket);
        s.Batches[2].SettledFlows.Add(Ticket);
        var group = new Fact { Topic = ResidentArrivalPresence.ArrivalGroupTopic, Subject = Site, Basis = "group",
            Text = { ["ticket"] = Ticket, ["origin"] = Buyer }, Refs = { Ticket },
            Numbers = { ["arrival_month"] = 2, ["day"] = 60, ["people"] = 4 } };
        s.Batches[2].Facts[group.Topic] = new List<Fact> { group };

        var sent = s.Batches[3];
        var inbox = s.Batches[4];
        s.Accounts[Employer] = new Account { Id = Employer, Location = Site, Silver = 12, WorkingCapital = 4,
            Numbers = { ["commercial_proceeds/" + Cash] = 8 } };
        s.Accounts[Holder] = new Account { Id = Holder, Location = Site };
        s.FlowPools[Sale] = new FlowPool { Id = Sale, Kind = "trade", Origin = Employer, Destination = Buyer,
            Status = "settled", Silver = 10, Grain = 5, SettledMonth = 2 };
        s.FlowPools[Payment] = new FlowPool { Id = Payment, Basis = Sale, Kind = "payment", Origin = Buyer,
            Destination = Employer, SettledMonth = 3, Status = "settled", Silver = 10, UnderlyingGrain = 5 };
        sent.SettledFlows.Add(Payment);
        sent.Facts["settlement"] = new List<Fact> { new Fact { Topic = "commodity_margin_settled",
            Subject = Employer, Basis = Payment, Refs = { Sale, Cash },
            Numbers = { ["actual_silver"] = 10, ["verified_sales"] = 10, ["cost_basis"] = 2, ["net_earnings"] = 8 } } };
        var cash = s.SignalPools[Cash] = new Observation { Id = Cash, BatchId = sent.Id, SourceMonth = 3,
            DueMonth = 4, ReceivedMonth = 4, Status = "received", Topic = "merchant_payment_received",
            Source = "region:" + Buyer, Recipient = "region:" + Site };
        cash.Values.Text["origin"] = cash.Values.Text["merchant"] = Employer;
        cash.Values.Refs.Add(Payment);
        inbox.ReachedStatistics.Add(Cash);

        var terms = new Fact { Topic = AddressedWorkOffer.Topic, Subject = Site, Basis = "offer",
            Text = { ["payer"] = Employer, ["recipient"] = Holder, ["business_key"] = Job, ["task"] = PrivateEmployment.Task,
                ["authority"] = "firm-permission", ["required_qualification"] = Skill }, Refs = { "firm-permission" },
            Numbers = { ["as_of"] = 3, ["valid_until"] = 5, ["unit_wage"] = 2, ["hours"] = 4, ["spendable"] = 8,
                ["work_day"] = 136, ["hours_per_applicant"] = 2, ["terms_version"] = 1 } };
        sent.Facts["terms"] = new List<Fact> { terms };
        var note = s.SignalPools[Letter] = new Observation { Id = Letter, BatchId = sent.Id, SourceMonth = 3,
            DueMonth = 4, ReceivedMonth = 4, Status = "received", Topic = terms.Topic, Source = Employer, Recipient = "group:" + Holder };
        foreach (var p in terms.Numbers) note.Values.Numbers[p.Key] = p.Value;
        foreach (var p in terms.Text) note.Values.Text[p.Key] = p.Value;
        note.Values.Text["offer"] = terms.Basis;
        note.Values.Text["region"] = Site;
        note.Values.Refs.Add(terms.Basis);
        s.Known[Letter] = note;
        inbox.ReachedStatistics.Add(Letter);
        inbox.Facts["standing"] = new List<Fact> { new Fact { Topic = AddressedWorkOffer.StandingTopic,
            Subject = Site, Basis = "right", Text = { ["business_key"] = Job, ["ticket"] = Ticket, ["recipient"] = Holder,
                ["address"] = note.Recipient, ["task"] = PrivateEmployment.Task, ["authority"] = "worker-permission",
                ["arrival_group"] = group.Basis, ["read_cutoff"] = inbox.Id, ["current_qualification"] = Skill,
                ["qualification_basis"] = "recognition", ["shift_basis"] = Window, ["offer"] = terms.Basis },
            Numbers = { ["as_of"] = 4, ["valid_until"] = 5, ["available_hours"] = 4, ["shift_day"] = 136 },
            Refs = { "worker-permission", Ticket, group.Basis, inbox.Id, "recognition", Window, terms.Basis } } };
        return s;
    }

    internal static ResidentProjection Shift(WorldState s, string use = "Free")
    {
        var view = ResidentArrivalIntake.OnSettlement(s.Batches[2], s.FlowPools[Ticket]);
        foreach (var (key,value) in new[] { ("current_group","group"), ("current_cutoff",s.Batches[4].Id),
            ("current_qualification",Skill), ("qualification_basis","recognition"), ("shift_day","136"),
            ("shift_business",Job), ("shift_basis",Window), ("standing_basis","right"), ("shift_seen",Job),
            ("shift_notice",Letter), ("shift_hours","2"), ("shift_use",use), ("shift_world",Cut.WorldKey),
            ("shift_commit",Cut.CommitId), ("choice","trial"), ("shift_held_hours","0") })
            view = PeopleNatureGroups.Refine(view, view.Revision, view.Slices.Single().Key, "tag/" + key,
                key, value, view.People).Projection;
        return view;
    }

    internal static void Run()
    {
        var s = Ledger();
        var opening = new Opening();
        opening.PrivateHolders[Employer] = new PrivateHolder { Id = Employer, Region = Site, Role = "port_merchants" };
        var shift = Shift(s);
        var intent = ArrivalWorkDecision.Read(s, Ticket, Job, Skill, shift, Cut).Intent;
        var offer = ArrivalWorkContact.Read(s, Ticket, Job, Skill).Offer;
        Check(intent?.WorkHours == 4 && offer != null && intent.CreatedDay == 136 && intent.ThroughDay == 136,
            "The controlled worker must actually select the D136 offer after D135.");
        Check(AddressedPayroll.Prepare(opening, s, 5, offer, intent, Cash, 8, 8, 4, 4, 4, false) == null,
            "A one-day application cannot authorize a monthly shift.");
        AddressedPayrollReservation Reserve(int day = 136, DecisionReadPoint point = null, ResidentProjection current = null,
            long net = 8, long free = 8, long work = 4, long fiber = 4, long frames = 4, bool taken = false) =>
            AddressedPayroll.PrepareForDay(opening, s, point ?? Cut, day, current ?? shift, intent, Skill, Cash,
                net, free, work, fiber, frames, taken);
        var held = Reserve();
        Check(held?.ReservedSilver == 8 && held.WorkDay == 136 && held.Month == 5 && held.Worker == Holder &&
            held.Employer == Employer && held.Payment == Payment, "A midmonth shift must bind both holders and the original flow.");
        Check(Reserve(135) == null && Reserve(137) == null &&
            Reserve(point:new DecisionReadPoint("controlled","fork",135,135,DecisionReadPhase.DayClosed)) == null &&
            Reserve(current:Shift(s, "CareDuty")) == null && Reserve(current:Shift(s, "PublicDuty")) == null &&
            Reserve(taken:true) == null, "Wrong day, branch, occupied time or duplicate assignment.");
        Check(Reserve(net:7)?.Hours == 2 && Reserve(free:3) == null && Reserve(work:1) == null &&
            Reserve(fiber:0) == null && Reserve(frames:3)?.Hours == 2, "Reserve whole applicant shifts within all five limits.");
        var payer = s.Accounts[Employer];
        payer.Numbers.Remove("commercial_proceeds/" + Cash);
        Check(Reserve() == null, "A spent lot cannot be recreated from silver or a previous receipt.");
        payer.Numbers["commercial_proceeds/" + Cash] = 8;
        s.Batches[3].Facts["settlement"].Single().Numbers["loss_recovered"] = 1;
        Check(Reserve() == null, "Previous losses must be recovered before recognizing net proceeds.");
        s.Batches[3].Facts["settlement"].Single().Numbers["loss_recovered"] = 0;
        s.FlowPools[Payment].Destination = Site;
        Check(Reserve() == null, "Regional proceeds cannot back a private employer.");
        s.FlowPools[Payment].Destination = Employer;
        s.Batches[4].ReachedStatistics.Add(Cash);
        Check(Reserve() == null, "Duplicated delivery evidence is ambiguous.");
        s.Batches[4].ReachedStatistics.Remove(Cash);
        s.SignalPools[Cash].Status = "withheld";
        Check(Reserve() == null, "Unknown funds cannot support a reservation.");
        s.SignalPools[Cash].Status = "received";
        s.SignalPools[Letter].Status = "withheld";
        Check(Reserve() == null, "An old application cannot restore a withdrawn receipt.");
        s.SignalPools[Letter].Status = "received";
        s.Accounts[Holder].Id = Site;
        Check(Reserve() == null, "A regional wallet cannot substitute for the ticket holder.");
        s.Accounts[Holder].Id = Holder;
        Check(Reserve()?.Intent == held.Intent, "Restoring the same evidence must recover the same reservation.");
        var work = new Fact { Topic = AddressedPayroll.PaidWorkTopic, Subject = Site, Basis = "actual",
            Text = { ["payer"] = Employer, ["recipient"] = Holder, ["business_key"] = Job, ["intent"] = intent.Id },
            Numbers = { ["as_of"] = 5, ["work_day"] = 136 }, Refs = { offer.OfferId } };
        Fact Close(long done, long net = 8, long free = 8, bool paid = false)
        {
            work.Numbers["worked_hours"] = work.Numbers["fiber_used"] = work.Numbers["output_units"] = done;
            return AddressedPayroll.Close(held, work, net, free, paid);
        }
        var partial = Close(2);
        Check(partial?.N("paid_silver") == 4 && partial.N("released_silver") == 4 && partial.N("work_day") == 136 &&
            partial.N("funding/" + Cash) == 4 && Close(0)?.N("released_silver") == 8 && Close(4)?.N("paid_silver") == 8 &&
            Close(5) == null && Close(2,net:3) == null && Close(2,free:3) == null && Close(2,paid:true) == null,
            "Actual work consumes only its original share. Remaining funds release exactly once.");
        work.Numbers["work_day"] = 137;
        Check(Close(2) == null && payer.Silver == 12 && payer.N("commercial_proceeds/" + Cash) == 8 &&
            s.Accounts[Site].Silver == 30 && s.Accounts[Holder].Silver == 0, "No other day's output or implicit ledger mutation.");
        Console.WriteLine("PASS controlled D135 to D136 private payroll instruction, 8 reserved, 4 earned, 4 released. No World posting.");
    }
}
