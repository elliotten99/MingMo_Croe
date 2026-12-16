using System;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.Livelihood;
using MingMo.Core.People.Nature;
using MingMo.Core.People.Decisions;

internal static class AddressedPaidWorkChecks
{
    const string Site = "jianghuai", Task = "cotton_spinning";
    const string Holder = "wage:jianghuai:textile_workers", Payer = "private:jianghuai:controlled_employer";
    const string Address = "group:" + Holder;

    sealed class Controlled
    {
        public Account Cash = new Account { Id = Payer, Location = Site, Silver = 8, WorkingCapital = 2 };
        public Account Worker = new Account { Id = Holder, Location = Site };
        public readonly Fact Offer = new Fact { Topic = AddressedWorkOffer.Topic, Subject = Site, Basis = "controlled/job/1" };
        public readonly Fact Standing = new Fact { Topic = AddressedWorkOffer.StandingTopic, Subject = Site, Basis = "controlled/worker/standing" };
        public Observation Notice;

        public Controlled()
        {
            Offer.Text["business_key"] = "controlled/contract/1";
            Offer.Text["payer"] = Payer;
            Offer.Text["recipient"] = Holder;
            Offer.Text["task"] = Task;
            Offer.Text["authority"] = "controlled/employer/title";
            Offer.Numbers["as_of"] = 3;
            Offer.Numbers["valid_until"] = 5;
            Offer.Numbers["unit_wage"] = 2;
            Offer.Numbers["hours"] = 5;
            Offer.Numbers["spendable"] = 5;
            Offer.Refs.Add(Offer.S("authority"));
            Standing.Text["authority"] = "controlled/worker/payee-right";
            Standing.Text["recipient"] = Holder;
            Standing.Text["address"] = Address;
            Standing.Text["task"] = Task;
            Standing.Numbers["as_of"] = 4;
            Standing.Numbers["valid_until"] = 5;
            Standing.Numbers["available_hours"] = 3;
            Standing.Refs.Add(Standing.S("authority"));
            Notice = new Observation
            {
                Id = "controlled/job/1/notice", Topic = Offer.Topic, Source = Payer, Recipient = Address,
                SourceMonth = 3, ReceivedMonth = 4, Status = "received"
            };
            foreach (string k in new[] { "business_key", "recipient", "payer", "task" })
                Notice.Values.Text[k] = Offer.S(k);
            Notice.Values.Text["region"] = Site;
            Notice.Values.Text["offer"] = Offer.Basis;
            foreach (string k in new[] { "as_of", "valid_until", "hours", "unit_wage" })
                Notice.Values.Numbers[k] = Offer.N(k);
            Notice.Values.Refs.Add(Offer.Basis);
        }

        public AddressedWorkOffer Read(int month = 5) =>
            AddressedWorkOffer.Read(Notice, Offer, Standing, Cash, Worker, month);
    }

    static void Check(bool valid, string name)
    {
        if (!valid) throw new InvalidOperationException(name);
    }

    static void Reject(Action<Controlled> change, string name)
    {
        var fixture = new Controlled();
        change(fixture);
        Check(fixture.Read() == null, name);
    }

    internal static void Run()
    {
        var fixture = new Controlled();
        var offer = fixture.Read();
        Check(offer != null && offer.Holder == Holder && offer.Payer == Payer && offer.Region == Site &&
            offer.OfferId == fixture.Offer.Basis && offer.BusinessKey == fixture.Offer.S("business_key") &&
            offer.AvailableHours == 2 && offer.UnitWage == 2 && offer.PriorReceiptId.Length == 0,
            "A first job with genuine scoped inputs needs no old wage, but obeys standing and spendable cash.");
        Check(fixture.Cash.Silver == 8 && fixture.Worker.Silver == 0 && fixture.Standing.N("available_hours") == 3,
            "Reading a lawful job cannot allocate work or pay anyone.");
        var copy = offer.Notice;
        copy.Recipient = "another/group";
        Check(offer.Notice.Recipient == Address, "A candidate cannot mutate the received notice.");
        Check(fixture.Read(4) == null && fixture.Read(6) == null, "No current-cut or expired receipt.");

        Reject(c => c.Notice.Recipient = "region:" + Site, "Regional inbox cannot grant group knowledge.");
        Reject(c => c.Notice.Status = "pending", "Pending offer cannot be seen.");
        Reject(c => c.Notice.Values.Text["business_key"] = "controlled/contract/2", "No wrong business.");
        Reject(c => c.Notice.Values.Numbers["unit_wage"] = 1, "No amended wage through the envelope.");
        Reject(c => c.Standing.Topic = "resident_arrival_intake_evidence", "Arrival evidence does not grant wage claimant standing.");
        Reject(c => c.Standing.Text["task"] = "other_work", "Standing must grant this activity.");
        Reject(c => c.Standing.Refs.Clear(), "Worker's original rights must be supported.");
        Reject(c => c.Offer.Refs.Clear(), "Actual employer authorization is required.");
        Reject(c => c.Worker.Id = "person:unverified", "No assignment of a group's pay to a natural person.");
        Reject(c => {
            c.Cash.Id = "treasury:ming";
            c.Offer.Text["payer"] = c.Cash.Id;
            c.Notice.Source = c.Cash.Id;
            c.Notice.Values.Text["payer"] = c.Cash.Id;
        }, "Even complete matching terms cannot release public cash to this private work.");
        Reject(c => c.Cash.Silver = 3, "Encumbered cash cannot buy a shift.");
        Reject(c => c.Offer.Numbers["spendable"] = 1, "Unallocated spendable title cannot use the entire cash balance.");
        Reject(c => c.Standing.Numbers["available_hours"] = 0, "An absent or already booked worker cannot be offered again.");

        fixture.Offer.Text["prior_receipt"] = "controlled/prior-paid-notice";
        fixture.Notice.Values.Text["prior_receipt"] = fixture.Offer.S("prior_receipt");
        Check(fixture.Read() == null, "Renewal may not claim absent evidence in the received terms.");
        fixture.Notice.Values.Refs.Add(fixture.Offer.S("prior_receipt"));
        Check(fixture.Read()?.PriorReceiptId == fixture.Offer.S("prior_receipt"),
            "A stated renewal reference can be passed to INT to validate real delivery and decide.");
        Console.WriteLine("PASS P09 addressed paid work: controlled first job, exact group/payer/authority/cash/hours, renewal reference; no world settlement.");
        CombinedDecision();

    }
    static void CombinedDecision()
    {
        var world = Game.OpenNew(new WorldOptions { StartYear = 1640, Seed = 0 });
        world.AdvanceTo(270);
        var state = world.State;
        var ticket = state.Batches[8].SettledFlows.Select(id => state.FlowPools[id]).Single(flow =>
            flow.Kind == "migration" && flow.Origin == "nanjing" && flow.Destination == "suzhou" && flow.People == 9);
        var presence = ResidentArrivalPresence.Read(state, ticket.Id, 9);
        Check(presence?.Lower == 8 && presence.Upper == 9, "Use the actual M9 bounded group, not its historical count.");

        // Explicit controlled payroll permissions and terms on the real ticket.
        // No new route, wage account or offer is written back to ordinary World.
        string holder = "arrival/" + Uri.EscapeDataString(ticket.Id);
        string employer = "private:suzhou:controlled_employer", address = "group:" + holder;
        var fixture = new Controlled();
        fixture.Cash.Id = employer; fixture.Cash.Location = presence.Region; fixture.Cash.Silver = 20;
        fixture.Worker.Id = holder; fixture.Worker.Location = presence.Region;
        fixture.Offer.Subject = presence.Region;
        fixture.Offer.Text["payer"] = employer; fixture.Offer.Text["recipient"] = holder;
        fixture.Offer.Numbers["spendable"] = 18; fixture.Offer.Numbers["hours"] = 9;
        fixture.Offer.Numbers["as_of"] = 8; fixture.Offer.Numbers["valid_until"] = 10;
        fixture.Standing.Subject = presence.Region;
        fixture.Standing.Text["recipient"] = holder; fixture.Standing.Text["address"] = address;
        fixture.Standing.Text["ticket"] = ticket.Id; fixture.Standing.Text["arrival_group"] = presence.Group;
        fixture.Standing.Text["read_cutoff"] = presence.Cutoff;
        fixture.Standing.Numbers["available_hours"] = 9; fixture.Standing.Numbers["as_of"] = 9;
        fixture.Standing.Numbers["valid_until"] = 10;
        fixture.Standing.Refs.AddRange(new[] { ticket.Id, presence.Group, presence.Cutoff });
        fixture.Notice.Source = employer; fixture.Notice.Recipient = address;
        fixture.Notice.SourceMonth = 8; fixture.Notice.ReceivedMonth = 9;
        fixture.Notice.Values.Text["payer"] = employer; fixture.Notice.Values.Text["recipient"] = holder;
        fixture.Notice.Values.Text["region"] = presence.Region;
        foreach (string field in new[] { "as_of", "valid_until", "hours" })
            fixture.Notice.Values.Numbers[field] = fixture.Offer.N(field);

        var cut = new DecisionReadPoint("controlled-paid-work", presence.Cutoff, 9, 270, DecisionReadPhase.DayClosed);
        var actor = new PersonDecisionContext
        {
            ActorKind = DecisionActorKind.Group, ActorId = holder, Address = address, Day = cut.Day,
            Resolution = "controlled-arrival-wage-group", Health = new HealthDecisionInput { PerceivedWorkHours = 9 }
        };
        AddressedWorkOffer Read(string id, Fact standing) =>
            AddressedWorkOffer.ReadArrival(fixture.Notice, fixture.Offer, standing, fixture.Cash, fixture.Worker, state, id, 10);

        DecisionResult ReadAndChoose(AddressedWorkOffer offer, string[] closed)
        {
            var jobs = Array.Empty<DecisionOpportunity>();
            var receipts = Array.Empty<CommittedDecisionNotice>();
            if (offer != null)
            {
                var notice = offer.Notice;
                var through = checked((int)offer.ValidThroughMonth * 30);
                var approach = offer.PriorReceiptId.Length == 0 ? "new_paid_work" : WageWorkDecision.RenewalApproach;
                jobs = new[] { new DecisionOpportunity {
                    Id = offer.OfferId, BusinessKey = offer.BusinessKey, Action = WageWorkDecision.RequestAction,
                    PlaceId = offer.Region, TargetId = offer.Payer, WorkHours = checked((int)offer.AvailableHours),
                    Approach = approach, FromDay = cut.Day, ThroughDay = through, Utility = 1,
                    RequiredNoticeId = notice.Id, NoticeSource = notice.Source, NoticeTopic = notice.Topic,
                    NoticeSubjectId = offer.OfferId, NoticeReferenceId = offer.BusinessKey
                } };
                receipts = new[] { new CommittedDecisionNotice(cut, new DecisionNotice {
                    Id = notice.Id, Topic = notice.Topic, Source = notice.Source, Recipient = notice.Recipient,
                    SubjectId = offer.OfferId, ReferenceId = offer.BusinessKey, PriorReceiptId = offer.PriorReceiptId,
                    Status = notice.Status, SentDay = notice.SourceMonth * 30, ReceivedDay = notice.ReceivedMonth * 30,
                    ThroughDay = through
                }) };
            }
            return WageWorkDecision.Select(actor, cut, holder, 9, jobs, Array.Empty<DecisionReadPoint>(), receipts, closed);
        }

        var verified = Read(ticket.Id, fixture.Standing);
        var chosen = ReadAndChoose(verified, Array.Empty<string>()).Intent;
        Check(verified?.AvailableHours == 8 && chosen?.WorkHours == 8 &&
            chosen.BusinessKey == fixture.Offer.S("business_key") && chosen.Action == WageWorkDecision.RequestAction &&
            chosen.BasisIds.Contains(fixture.Notice.Id) && fixture.Worker.Silver == 0 &&
            !state.Accounts.ContainsKey(holder), "Real attendance bound caps a controlled application, without any wallet or wage posted.");
        Check(ReadAndChoose(Read(ticket.Id, null), Array.Empty<string>()).Intent == null,
            "A genuine arrived group alone does not grant economic standing.");
        fixture.Standing.Text["ticket"] = "mismatched/ticket";
        Check(ReadAndChoose(Read(ticket.Id, fixture.Standing), Array.Empty<string>()).Intent == null,
            "An actual group's standing must belong to the same ticket.");
        fixture.Standing.Text["ticket"] = ticket.Id;
        fixture.Notice.Recipient = "region:" + presence.Region;
        Check(ReadAndChoose(Read(ticket.Id, fixture.Standing), Array.Empty<string>()).Intent == null,
            "A sole regional-address change in the original offer must block both readers.");
        fixture.Notice.Recipient = address;
        Check(ReadAndChoose(verified, new[] { fixture.Offer.S("business_key") }).Intent == null,
            "The original business cannot request a second allocation after it is claimed.");
        fixture.Offer.Text["prior_receipt"] = "controlled/not-received-pay";
        fixture.Notice.Values.Text["prior_receipt"] = fixture.Offer.S("prior_receipt");
        fixture.Notice.Values.Refs.Add(fixture.Offer.S("prior_receipt"));
        var renewal = Read(ticket.Id, fixture.Standing);
        Check(renewal != null && ReadAndChoose(renewal, Array.Empty<string>()).Intent == null,
            "A received renewal term does not prove its preceding pay arrived.");
        Console.WriteLine($"PASS P09 combined: actual {ticket.Id} arrived 9, verified present 8/9, controlled request 8; no natural invitation, rights or payment.");
    }
}
