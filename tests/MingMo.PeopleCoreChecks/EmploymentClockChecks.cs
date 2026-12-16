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
internal static class EmploymentClockChecks
{
    const string Site = "southeast", Buyer = "songjiang", Employer = "private:southeast:port_merchants";
    const string Ticket = "controlled/arrival", Job = "controlled/job", Skill = "controlled/spinning";
    const string Cash = "controlled/net", Payment = "controlled/payment", Sale = "controlled/sale";
    const string Letter = "controlled/hiring", Window = "controlled/shift";
    static readonly string Holder = "arrival/" + Uri.EscapeDataString(Ticket);

    const string ReceiptId = "controlled/wages", OfferId = AddressedWorkOffer.Topic + "/first";
    static int checks;
    static string Stamp(int day) => "correspondence-day/" + new string('a',64) + "/" + day;
    static string Key(Observation n) => string.Join("/", new[] { n.Recipient, n.Topic, n.Source, Job }.Select(Uri.EscapeDataString));

    static void Check(bool ok, string reason)
    {
        checks++;
        if (!ok) throw new InvalidOperationException(reason);
    }

    static WorldState Ledger(int day)
    {
        var s = new WorldState { Month = 10, Day = day - 1 };
        for (int m = 1; m <= 10; m++)
        {
            var b = s.Batches[m] = new Batch { Month = m, Id = "batch/" + m, CutoffExclusive = m * 30 };
            if (m <= 2) continue;
            b.OpeningBalances[Site] = new Account { People = 4 };
            b.Regions[Site] = new RegionSettlement();
            b.Facts["environment"] = new List<Fact> { new Fact { Topic = "region_environment_settled", Subject = Site,
                Numbers = { ["month"] = m, ["day"] = m * 30, ["births"] = 0, ["deaths"] = 0 } } };
        }
        s.Accounts[Site] = new Account { Id = Site, Location = Site, People = 4, Silver = 30, Fiber = 10,
            Numbers = { ["daily_household_day"] = s.Day, ["daily_household_need"] = 1, ["daily_household_consumed"] = 1 } };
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

        var sent = s.Batches[9];
        var inbox = s.Batches[10];
        s.Accounts[Employer] = new Account { Id = Employer, Location = Site, Silver = 12, WorkingCapital = 4,
            Numbers = { ["commercial_proceeds/" + Cash] = 8 } };
        s.Accounts[Holder] = new Account { Id = Holder, Location = Site };
        s.FlowPools[Sale] = new FlowPool { Id = Sale, Kind = "trade", Origin = Employer, Destination = Buyer,
            Status = "settled", Silver = 10, Grain = 5, SettledMonth = 2 };
        s.FlowPools[Payment] = new FlowPool { Id = Payment, Basis = Sale, Kind = "payment", Origin = Buyer,
            Destination = Employer, SettledMonth = 9, Status = "settled", Silver = 10, UnderlyingGrain = 5 };
        sent.SettledFlows.Add(Payment);
        sent.Facts["settlement"] = new List<Fact> { new Fact { Topic = "commodity_margin_settled",
            Subject = Employer, Basis = Payment, Refs = { Sale, Cash },
            Numbers = { ["actual_silver"] = 10, ["verified_sales"] = 10, ["cost_basis"] = 2, ["net_earnings"] = 8 } } };
        var cash = s.SignalPools[Cash] = new Observation { Id = Cash, BatchId = sent.Id, SourceMonth = 9,
            DueMonth = 10, ReceivedMonth = 10, Status = "received", Topic = "merchant_payment_received",
            Source = "region:" + Buyer, Recipient = "region:" + Site };
        cash.Values.Text["origin"] = cash.Values.Text["merchant"] = Employer;
        cash.Values.Refs.Add(Payment);
        inbox.ReachedStatistics.Add(Cash);

        var terms = new Fact { Topic = AddressedWorkOffer.Topic, Subject = Site, Basis = OfferId,
            Text = { ["payer"] = Employer, ["recipient"] = Holder, ["business_key"] = Job, ["task"] = PrivateEmployment.Task,
                ["authority"] = "firm-permission", ["required_qualification"] = Skill }, Refs = { "firm-permission" },
            Numbers = { ["as_of"] = 11, ["valid_until"] = 11, ["sent_day"] = day - 2, ["unit_wage"] = 2, ["hours"] = 4, ["spendable"] = 8,
                ["work_day"] = day, ["hours_per_applicant"] = 2, ["terms_version"] = 1 } };

        terms.Text["ticket"] = Ticket;
        terms.Text["region"] = Site;
        terms.Text["sent_commit"] = Stamp(day - 2);
        var office = s.Domains["public"] = new DomainState();
        office.Rows[OfferId] = new Record { Numbers = terms.Numbers, Text = terms.Text, Refs = terms.Refs };
        var note = s.SignalPools[Letter] = new Observation { Id = Letter, BatchId = Stamp(day - 2), SourceMonth = 11,
            DueMonth = 11, ReceivedMonth = 11, Status = "received", Topic = terms.Topic, Source = Employer, Recipient = "group:" + Holder };
        note.Values.Numbers["due_day"] = note.Values.Numbers["received_day"] = day - 1;
        note.Values.Text["received_commit"] = Stamp(day - 1);
        note.Values.Text["observation_key"] = Job;
        foreach (var p in terms.Numbers) note.Values.Numbers[p.Key] = p.Value;
        foreach (var p in terms.Text) note.Values.Text[p.Key] = p.Value;
        note.Values.Text["offer"] = terms.Basis;
        note.Values.Text["region"] = Site;
        note.Values.Refs.Add(terms.Basis);
        s.Known[Key(note)] = note;
        inbox.Facts["standing"] = new List<Fact> { new Fact { Topic = AddressedWorkOffer.StandingTopic,
            Subject = Site, Basis = "right", Text = { ["business_key"] = Job, ["ticket"] = Ticket, ["recipient"] = Holder,
                ["address"] = note.Recipient, ["task"] = PrivateEmployment.Task, ["authority"] = "worker-permission",
                ["arrival_group"] = group.Basis, ["read_cutoff"] = inbox.Id, ["current_qualification"] = Skill,
                ["qualification_basis"] = "recognition", ["shift_basis"] = Window, ["offer"] = terms.Basis },
            Numbers = { ["as_of"] = 10, ["valid_until"] = 11, ["available_hours"] = 4, ["shift_day"] = day },
            Refs = { "worker-permission", Ticket, group.Basis, inbox.Id, "recognition", Window, terms.Basis } } };
        return s;
    }

    static ResidentProjection Shift(WorldState s, DecisionReadPoint cut)
    {
        var view = ResidentArrivalIntake.OnSettlement(s.Batches[2], s.FlowPools[Ticket]);
        foreach (var (key,value) in new[] { ("current_group","group"), ("current_cutoff",s.Batches[10].Id),
            ("current_qualification",Skill), ("qualification_basis","recognition"), ("shift_day",(s.Day + 1).ToString()),
            ("shift_business",Job), ("shift_basis",Window), ("standing_basis","right"), ("shift_seen",Job),
            ("shift_notice",Letter), ("shift_hours","2"), ("shift_use","Free"), ("shift_world",cut.WorldKey),
            ("shift_commit",cut.CommitId), ("choice","trial"), ("shift_held_hours","0") })
            view = PeopleNatureGroups.Refine(view, view.Revision, view.Slices.Single().Key, "tag/" + key,
                key, value, view.People).Projection;
        return view;
    }


    static void Exercise(int day)
    {
        var state = Ledger(day);
        var cut = new DecisionReadPoint("controlled","closed/" + state.Day,state.Day,state.Day,DecisionReadPhase.DayClosed);
        var shift = Shift(state,cut);
        var hiring = state.SignalPools[Letter];
        var terms = state.Domains["public"].Rows[OfferId];
        var inbox = Key(hiring);
        var decision = ArrivalWorkDecision.Read(state,Ticket,Job,Skill,shift,cut);
        var intent = decision.Intent;
        Check(intent?.CreatedDay == day && intent.WorkHours == 4 && intent.BasisIds.Contains(Letter),
            $"D{day - 2} sent, D{day - 1} received must support D{day} choice, got {decision.Reason}");
        bool Visible() => ArrivalWorkContact.Read(state,Ticket,Job,Skill).Offer != null;
        var account = state.Accounts[Holder];
        state.Accounts.Remove(Holder);
        Check(Visible() && !state.Accounts.ContainsKey(Holder), "Reading the offer must not require or create a payee.");
        state.Accounts[Holder] = account;
        hiring.Values.Text["received_commit"] = Stamp(day);
        Check(!Visible(), "A receipt cannot borrow a future commit.");
        hiring.Values.Text["received_commit"] = Stamp(day - 1);
        state.Day--;
        Check(!Visible(), "A pending letter cannot enter its own delivery day.");
        state.Day++;
        hiring.Values.Text["ticket"] = "another";
        Check(!Visible(), "Wrong ticket.");
        hiring.Values.Text["ticket"] = Ticket;
        state.Known.Remove(inbox);
        Check(!Visible(), "Withheld inbox.");
        state.Known[inbox] = state.Known["copy"] = hiring;
        Check(!Visible(), "Duplicate copies.");
        state.Known.Remove("copy");
        terms.Numbers["valid_until"] = hiring.Values.Numbers["valid_until"] = 10;
        Check(!Visible(), "Expired offer.");
        terms.Numbers["valid_until"] = hiring.Values.Numbers["valid_until"] = 11;
        terms.Refs.Clear();
        Check(!Visible(), "Missing original authority.");
        terms.Refs.Add("firm-permission");
        Check(Visible(), "Original evidence must restore visibility.");
        var opening = new Opening();
        opening.PrivateHolders[Employer] = new PrivateHolder { Id = Employer, Region = Site, Role = "port_merchants" };
        var source = state.SignalPools.Values.Single(n => n.Topic == "merchant_payment_received");
        string lot = "commercial_proceeds/" + source.Id;
        var payer = state.Accounts[Employer];
        var held = AddressedPayroll.PrepareForDay(opening, state, cut, state.Day + 1, shift, intent,
            Skill, source.Id, payer.N(lot), payer.Silver - payer.WorkingCapital, 4, 4, 4, false);
        Check(held?.WorkDay == day && held.ReservedSilver == 8, "Reserve the original ticket's selected shift.");
        var worker = state.Accounts[held.Worker];
        var actual = new Fact { Topic = AddressedPayroll.PaidWorkTopic, Subject = held.Region, Basis = "controlled/output",
            Text = { ["payer"] = held.Employer, ["recipient"] = held.Worker, ["business_key"] = held.Business,
                ["intent"] = held.Intent }, Refs = { held.Offer },
            Numbers = { ["as_of"] = held.Month, ["work_day"] = held.WorkDay, ["worked_hours"] = 2,
                ["fiber_used"] = 2, ["output_units"] = 2 } };
        var row = AddressedPayroll.Close(held, actual, payer.N(lot), payer.Silver - payer.WorkingCapital, false);
        Check(row?.N("paid_silver") == 4 && row.N("released_silver") == 4, "Close only the performed hours.");
        long amount = row.N("paid_silver");
        var paid = state.Batches[held.Month] = new Batch { Month = held.Month, Id = "controlled/paid", CutoffExclusive = 330 };
        paid.Facts["settlement"] = new List<Fact> { actual, row };
        paid.Facts[AddressedWorkOffer.Topic] = new List<Fact> { new Fact { Topic = AddressedWorkOffer.Topic,
            Subject = Site, Basis = OfferId, Text = terms.Text, Numbers = terms.Numbers, Refs = terms.Refs } };
        state.Domains["public"].Rows.Clear();
        state.Month = paid.Month;
        state.Day = 331;
        var receipt = new Observation { Id = ReceiptId, Topic = WageWorkDecision.OutcomeTopic,
            Status = "received", Source = held.Employer, Recipient = hiring.Recipient, BatchId = paid.Id,
            SourceMonth = paid.Month, DueMonth = 12, ReceivedMonth = 12 };
        var data = receipt.Values;
        foreach (string key in new[] { "payer", "recipient", "offer", "business_key", "response" })
            data.Text[key] = row.S(key);
        foreach (string key in new[] { "as_of", "paid_silver", "work_day" }) data.Numbers[key] = row.N(key);
        data.Text["original_offer_receipt"] = held.OfferReceipt;
        data.Text["observation_key"] = held.Business;
        data.Text["received_commit"] = Stamp(331);
        data.Numbers["valid_until"] = 12;
        data.Numbers["sent_day"] = 330;
        data.Numbers["due_day"] = data.Numbers["received_day"] = 331;
        data.Refs.AddRange(new[] { held.Business, held.OfferReceipt });
        string address = string.Join("/", new[] { receipt.Recipient, receipt.Topic, receipt.Source, held.Business }
            .Select(Uri.EscapeDataString));
        state.Known[address] = state.SignalPools[ReceiptId] = receipt;
        CommittedDecisionNotice Read() => AddressedPayrollReceipt.ReadForDay(state, cut.WorldKey, worker.Id, ReceiptId, 332);
        Check(Read() == null, "A Close instruction without posted balances cannot be read as wages.");
        row.Numbers["payer_silver_before"] = payer.Silver;
        row.Numbers["payee_silver_before"] = worker.Silver;
        row.Numbers["margin_before"] = payer.N(lot);
        row.Numbers["payer_silver_after"] = payer.Silver -= amount;
        row.Numbers["payee_silver_after"] = worker.Silver += amount;
        row.Numbers["margin_after"] = payer.Numbers[lot] -= amount;
        Check(Read()?.Notice.ReferenceId == held.Business && Read().Commit.Day == 331 && worker.Silver == 4 &&
            payer.Silver == 8 && payer.N(lot) == 4, "A single balanced posting must survive repeated D332 reads.");

        hiring.Values.Numbers["received_day"] = day;
        Check(Read() == null, "A notice received after the decision cannot support wages.");
        hiring.Values.Numbers["received_day"] = day - 1;
        state.Known.Remove(address);
        Check(Read() == null && worker.Silver == 4, "Withholding news does not reverse payment.");
    }

    static void Supplement()
    {
        // Use a real delivered inquiry and attachment. The ordinary outcome
        // reports no opening. Only the detached copy below gains a check row.
        var world = Game.OpenNew(new WorldOptions { StartYear = 1640, Seed = 0 }, Game.QualificationBaseline);
        world.AdvanceTo(311);
        var closed = world.State;
        var flow = closed.FlowPools.Values.Single(t => t.Kind == "migration" && t.SettledMonth == 9 &&
            t.Origin == "nanjing" && t.Destination == "jianghuai");
        Observation Find(string topic) => closed.SignalPools.Values.Single(n => n.Topic == topic && n.Values.S("ticket") == flow.Id);
        var original = Find(ArrivalVerification.ResultTopic);
        var result = Find("arrival_qualification_result");
        var known = closed.Known.Values.Single(n => n.Id == result.Id);
        ArrivalQualificationSupplement Read() => ArrivalQualificationSupplement.Read(closed,flow.Id,original.Id);
        Check(Read() == null, "An unresolved filing cannot certify qualification.");
        string check = "arrival_qualification_checked/" + Uri.EscapeDataString(flow.Id) + "/" +
            Uri.EscapeDataString(result.Values.S("original_request"));
        var row = closed.Domains["public"].Row(check);
        foreach (var name in new[] { "ticket","region","controller","request","original_request" })
            row.Text[name] = result.Values.S(name);
        row.Numbers["day"] = 310;
        row.Numbers["carried_qualified_lower"] = 1;
        row.Refs.AddRange(result.Values.Refs);
        foreach (var n in new[] { result,known }.Distinct())
        {
            n.Values.Text["response"] = "reconciled";
            n.Values.Text["qualification_check"] = check;
            n.Values.Numbers["carried_qualified_lower"] = 1;
            n.Values.Refs.Add(check);
        }
        Check(Read()?.ReceivedDay == 311 && Read().RegisteredDay == 310 && original.Values.N("received_day") == 304 &&
            original.Values.S("qualification_check") == "", "The supplement must retain all separate dates.");
        DecisionReadPoint At(int day) => new DecisionReadPoint("controlled",Stamp(day),day,day,DecisionReadPhase.DayClosed);
        var verified = new DecisionReadPoint("controlled", original.Values.S("received_commit"),304,304,DecisionReadPhase.DayClosed);
        var actor = new PersonDecisionContext { ActorId = original.Recipient.Substring(6), Address = original.Recipient,
            ActorKind = DecisionActorKind.Group, Day = 312, Resolution = "arrival_group" };
        var notices = new[] {
            new CommittedDecisionNotice(verified, new DecisionNotice { Id = original.Id, Topic = original.Topic,
                Source = original.Source, Recipient = actor.Address, SubjectId = flow.Id, ReferenceId = flow.Id,
                SentDay = 303, ReceivedDay = 304, ThroughDay = 330, Status = "received", Response = "verified" }),
            new CommittedDecisionNotice(At(306), new DecisionNotice { Id = "proposal", Topic = ArrivalStatusReview.OfferTopic,
                Source = original.Source, Recipient = actor.Address, SubjectId = flow.Id, ReferenceId = "change",
                SentDay = 305, ReceivedDay = 306, ThroughDay = 330, Status = "received", PriorReceiptId = original.Id }) };
        string Approach() => ArrivalStatusReview.SelectReceived(actor,At(actor.Day),flow.Id,original.Source,
            flow.Destination,"change",1,original,330,new[] { verified, At(306) },notices,
            continuingController: original.Values.S("controller"), supplement: Read()).Intent?.Approach;
        Check(Approach() == ArrivalStatusReview.ReviewWithQualification, "The same ticket can ask one additional question.");
        actor.Day = 311;
        Check(Approach() == "ask_to_review_changed_arrival_status", "Same-day delivery cannot affect an earlier choice.");
        actor.Day = 312;
        closed.Day = 310;
        Check(Read() == null, "Registration is not delivery.");
        closed.Day = 311;
        row.Text["ticket"] = "another";
        Check(Read() == null, "Another docket cannot support the same inquiry.");
        row.Text["ticket"] = flow.Id;
        closed.Known.Remove(closed.Known.Single(p => p.Value.Id == result.Id).Key);
        Check(Read() == null, "A withheld supplement cannot be inferred from office work.");
    }

    public static void Run()
    {
        checks = 0;
        Exercise(303);
        Exercise(330);
        Supplement();
        Console.WriteLine($"PASS employment-clock checks={checks} D301/302/303 D328/329/330 D331/332 paid=4 released=4 supplement=310/311/312");
    }
}
