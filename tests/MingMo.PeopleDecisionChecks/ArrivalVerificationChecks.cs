using System;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.Decisions;

internal static class ArrivalVerificationChecks
{
    internal static void Run(Action<bool, string> require)
    {
        Inquiry(require);
        const string ticket = "migration/settled/7";
        const string office = "group:arrival-desk:host";
        const string address = "group:resident-arrival:7";
        var arrival = new DecisionReadPoint("world", "arrival", 1, 10, DecisionReadPhase.DayClosed);
        var completed = new DecisionReadPoint("world", "completed", 2, 12, DecisionReadPhase.DayClosed);
        var now = new DecisionReadPoint("world", "now", 3, 13, DecisionReadPhase.DayClosed);
        var later = new DecisionReadPoint("world", "later", 4, 14, DecisionReadPhase.DayClosed);
        var actor = new PersonDecisionContext {
            ActorId = address, Address = address, ActorKind = DecisionActorKind.Group, Day = 13,
            Resolution = "resident_arrival_group"
        };
        CommittedDecisionNotice Notice(DecisionReadPoint at, string topic, string response = "",
            string recipient = address, string status = "received", int sent = 10, int through = 16,
            string business = ticket) => new CommittedDecisionNotice(at, new DecisionNotice {
                Id = topic, Topic = topic, Source = office, Recipient = recipient, SubjectId = business,
                ReferenceId = business, Response = response, Status = status,
                SentDay = sent, ReceivedDay = at.Day, ThroughDay = through
            });
        var encounter = Notice(arrival, ArrivalVerification.OwnArrivalTopic);
        var verified = Notice(completed, ArrivalVerification.ResultTopic, "verified");
        DecisionResult Select(long lower = 1, int through = 16, bool pending = false,
            CommittedDecisionNotice proof = null, CommittedDecisionNotice result = null) =>
            ArrivalVerification.Select(actor, now, ticket, office, "host", lower, through,
                new[] { arrival, completed }, new[] { proof ?? encounter, result }, pending);

        var intent = Select().Intent;
        require(intent?.Action == ArrivalVerification.RequestAction && intent.TargetId == office &&
            intent.BusinessKey == ticket && intent.PlaceId == "host" &&
            intent.BasisIds.SequenceEqual(new[] { encounter.Notice.Id }),
            "arrival group proposes only its own ticket verification");
        require(Select(result: verified).Reason == "arrival_verified" && Select(result: verified).Intent == null &&
            Select(result: Notice(completed, ArrivalVerification.ResultTopic, "insufficient_evidence"))
                .Reason == "awaiting_arrival_evidence",
            "received verification stops requests; received insufficient evidence holds");
        require(Select(pending: true).Reason == "arrival_verification_pending" &&
            Select(lower: 0).Intent == null && Select(through: 12).Intent == null,
            "pending, absent or expired group does not submit");
        require(Select(proof: Notice(arrival, ArrivalVerification.OwnArrivalTopic, recipient: "region:host"))
                .Intent == null && Select(proof: Notice(arrival, ArrivalVerification.OwnArrivalTopic,
                status: "pending")).Intent == null,
            "region notice or unreceived encounter cannot enable an arrival request");
        require(new[] {
                Notice(later, ArrivalVerification.ResultTopic, "verified"),
                Notice(arrival, ArrivalVerification.ResultTopic, "verified"),
                Notice(completed, ArrivalVerification.ResultTopic, "verified", sent: 9),
                Notice(completed, ArrivalVerification.ResultTopic, "verified", recipient: "group:other"),
                Notice(completed, ArrivalVerification.ResultTopic, "verified", through: 12),
                Notice(completed, ArrivalVerification.ResultTopic, "verified", status: "pending"),
                Notice(completed, ArrivalVerification.ResultTopic, "verified", business: "different-ticket")
            }.All(unavailable => Select(result: unavailable).Intent?.Id == intent.Id),
            "future, premature, wrong, expired or unreceived outcomes cannot suppress the same request");
    }

    private static void Inquiry(Action<bool,string> require)
    {
        const string ticket = "migration/settled/7";
        string holder = "arrival/" + Uri.EscapeDataString(ticket);
        string business = "arrival-qualification-case/" + Uri.EscapeDataString(ticket) + "/3";
        var actor = new PersonDecisionContext {
            ActorId = holder, ActorKind = DecisionActorKind.Group, Address = "group:" + holder,
            Day = 92, Resolution = "arrival_group"
        };
        var prior = new DecisionReadPoint("world", "arrival-60", 60, 60, DecisionReadPhase.DayClosed);
        var cut = new DecisionReadPoint("world", "received-91", 91, 91, DecisionReadPhase.DayClosed);
        Observation Letter(string id, string topic, string key) => new Observation {
            Id = id, Topic = topic, Status = "received", Recipient = actor.Address, Source = "region:host",
            Values = new Record { Text = { ["region"]="host", ["group"]="group/7", ["ticket"]=ticket,
                ["observation_key"]=ticket, ["business_key"]=key }, Refs = {ticket, "group/7"} }
        };
        var arrived = Letter("arrival", ArrivalVerification.OwnArrivalTopic, ticket);
        arrived.SourceMonth = 1;
        arrived.DueMonth = arrived.ReceivedMonth = 2;
        arrived.Values.Numbers["through_month"] = 4;
        var invitation = Letter("invite", ArrivalVerification.InquiryTopic, business);
        invitation.SourceMonth = 3;
        invitation.DueMonth = invitation.ReceivedMonth = 4;
        var v = invitation.Values;
        v.Text["controller"] = "local";
        v.Text["received_commit"] = cut.CommitId;
        v.Numbers["sent_day"] = 90;
        v.Numbers["due_day"] = v.Numbers["received_day"] = 91;
        v.Numbers["through_day"] = 121;
        DecisionResult Read() => ArrivalVerification.SelectInquiry(actor, cut, ticket, "host", invitation, arrived, prior);
        var intent = Read().Intent;
        require(intent?.Action == ArrivalVerification.InquiryAction && intent.WorkHours == 0 &&
            intent.TargetId == "region:host" && intent.BusinessKey == business && intent.ThroughDay == 120 &&
            intent.BasisIds.SequenceEqual(new[]{"arrival","invite"}) && Read().Intent?.Id == intent.Id,
            "D60 receipt and D91 invitation permit one D92 qualification inquiry bounded by the original ticket");
        foreach (var (key,value) in new[]{("controller",""),("received_commit","other"),("group","other"),
            ("ticket","other"),("business_key",business+"0")})
        {
            string old = v.Text[key];
            v.Text[key] = value;
            require(Read().Intent == null, "inquiry rejects unrelated or unknown " + key);
            v.Text[key] = old;
        }
        foreach (var (key,value) in new[]{("through_day",91),("due_day",92),("received_day",92)})
        {
            long old = v.Numbers[key];
            v.Numbers[key] = value;
            require(Read().Intent == null, "inquiry rejects incompatible " + key);
            v.Numbers[key] = old;
        }
        v.Numbers["sent_day"] = 60;
        invitation.SourceMonth = 2;
        v.Text["business_key"] = "arrival-qualification-case/" + Uri.EscapeDataString(ticket) + "/2";
        require(Read().Intent == null, "an invitation predating the committed encounter cannot support the case");
        invitation.SourceMonth = 3;
        v.Numbers["sent_day"] = 90;
        v.Text["business_key"] = business;
        arrived.Status = "pending";
        require(Read().Intent == null, "no qualification inquiry without own received arrival evidence");
        arrived.Status = "received";
        invitation.Recipient = "region:host";
        require(Read().Intent == null, "an office's knowledge cannot substitute for the group's");
        invitation.Recipient = actor.Address;
        actor.Household = new HouseholdDecisionInput {
            HomeId = "elsewhere", ObligationId = "family-care", DutyThroughDay = 92, MustRemainHome = true
        };
        require(Read().Evaluations.Single().Reason == "household_duty_at_home",
            "an incompatible live household obligation can block even a qualification inquiry");
    }
}
