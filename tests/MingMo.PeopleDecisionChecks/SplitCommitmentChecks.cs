using System;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.Nature;
using MingMo.Core.People.Decisions;

internal static class SplitCommitmentChecks
{
    internal static void Run(Action<bool,string> check)
    {
        var prior = PeopleNatureGroups.FromResidents("host", "census-1", 9, new RegionSettlement());
        var split = PeopleNatureGroups.Refine(prior, 0, prior.Slices.Single().Key, "change", "work", "eligible", 3);
        var before = new DecisionReadPoint("world", "before", 1, 29, DecisionReadPhase.DayClosed);
        var assigned = new DecisionReadPoint("world", "split", 2, 30, DecisionReadPhase.DayClosed);
        var cut = new DecisionReadPoint("world", "now", 3, 31, DecisionReadPhase.DayClosed);
        ContactParty Party(string id) => new ContactParty(id, "group:" + id, DecisionActorKind.Group);
        var old = Party("original");
        var next = Party("part");
        var other = Party("buyer");
        PersonDecisionContext Actor(ContactParty who, int day) => new PersonDecisionContext {
            ActorId = who.ActorId, Address = who.Address, ActorKind = who.Kind, Day = day,
            Resolution = "group", Health = new HealthDecisionInput { PerceivedWorkHours = 8 }
        };
        DecisionOpportunity Work(int hours) => new DecisionOpportunity {
            Id = "job", Action = "work", BusinessKey = "work-001", PlaceId = "host", Approach = "local",
            FromDay = 29, ThroughDay = 37, WorkHours = hours, TargetId = other.ActorId, Utility = 10
        };
        var proposal = DecisionCutoff.Bind(Actor(old, 29), before, before, Array.Empty<DecisionReadPoint>(),
            Array.Empty<CommittedDecisionNotice>()).Select(before, new[] {Work(6)}).Intent;
        var request = new BilateralRequest(proposal, old, other);
        var duty = new SplitWorkDuty {
            AsOf = cut, AssignedAt = assigned, AssignmentFact = "assigned-1", Issuer = "holder-register",
            RequestIntentId = proposal.Id, BusinessKey = proposal.BusinessKey, Coverage = prior.CensusOrFlow,
            Region = prior.Region, Affected = split.Affected, SourceRevision = prior.Revision, SourceSlice = split.SourceSlice, SplitFact = split.Fact,
            Holder = next, PermissionScope = "work", AgreedHours = 5, PerformedHours = 2, ReservedHours = 1
        };
        var assignment = new CommittedDecisionNotice(cut, new DecisionNotice {
            Id = "notice", Source = duty.Issuer, Topic = SplitCommitment.AssignmentTopic, SubjectId = duty.AssignmentFact,
            ReferenceId = duty.BusinessKey, Recipient = next.Address, Status = "received", Response = "assigned",
            SentDay = 30, ReceivedDay = 31, ThroughDay = 34
        });
        var consent = new CommittedDecisionNotice(cut, new DecisionNotice {
            Id = "response", Source = other.Address, Topic = "consent_reply", SubjectId = duty.AssignmentFact,
            Recipient = next.Address, Status = "received", Response = "accepted",
            SentDay = 30, ReceivedDay = 31, ThroughDay = 35
        });
        var work = Work(2);
        work.PermissionScope = duty.PermissionScope;
        work.RequiredNoticeId = assignment.Notice.Id;
        work.NoticeTopic = assignment.Notice.Topic;
        work.NoticeSource = assignment.Notice.Source;
        work.NoticeSubjectId = assignment.Notice.SubjectId;
        work.NoticeReferenceId = duty.BusinessKey;
        work.ConsentAddress = other.Address;
        work.ConsentSubjectId = duty.AssignmentFact;
        DecisionResult Choose(ContactParty who, bool rights = true, bool conflict = false, bool includeOld = false,
            int skill = 0, int stamina = 0, int permitUntil = 33, bool care = false)
        {
            var actor = Actor(who, 32);
            actor.Health.PerceivedStamina = stamina;
            if (skill > 0) actor.Skills = new System.Collections.Generic.Dictionary<string,int> {["craft"] = skill};
            if (care) actor.Household = new HouseholdDecisionInput {
                HomeId = "home", ObligationId = "care", DutyThroughDay = 32, MustRemainHome = true
            };
            if (rights) actor.Permissions = new[] {new DecisionPermission {
                Id = "permit", ActorId = who.ActorId, TargetId = other.ActorId,
                Scope = duty.PermissionScope, FromDay = 30, ThroughDay = permitUntil
            }};
            if (includeOld) actor.Relationships = new[] {new KnownRelationship {
                ActorId = old.ActorId, TargetId = other.ActorId, Trust = 90, BasisId = "private"
            }};
            var context = DecisionCutoff.Bind(actor, cut, cut, new[] {before, assigned}, new[] {consent, assignment, assignment});
            return SplitCommitment.Select(context, split, request,
                conflict ? new[] {duty, new SplitWorkDuty {BusinessKey=duty.BusinessKey, Holder=old}} : new[] {duty},
                assignment, consent, work);
        }
        var chosen = Choose(next);
        check(chosen.Intent?.ActorId == next.ActorId && chosen.Intent.WorkHours == 2 &&
            chosen.Intent.BusinessKey == request.BusinessKey && chosen.Intent.ThroughDay == 33 &&
            chosen.Intent.BasisIds.SequenceEqual(new[] {"notice","permit","response"}),
            "split duty proposes only unreserved balance under current authority across month");
        check(Choose(next, includeOld:true).Intent.Id == chosen.Intent.Id && chosen.Evaluations.Single().Score == 10,
            "source trust and retransmission do not change successor intent");
        check(Choose(old).Reason == "duty_holder_unresolved" && Choose(next, conflict:true).Intent == null,
            "the old party and conflicting holder claims cannot double-propose");
        check(Choose(next, false).Intent == null, "assignment is not a current work permit");
        consent.Notice.SubjectId = duty.BusinessKey;
        check(Choose(next).Intent == null, "old counterparty consent cannot be copied");
        consent.Notice.SubjectId = duty.AssignmentFact;
        consent.Notice.SentDay = 29;
        check(Choose(next).Reason == "assignment_consent_unknown", "a reply predating assignment grants no consent");
        consent.Notice.SentDay = 30;
        duty.Affected = 9;
        check(Choose(next).Intent == null, "the whole source cannot take a subset assignment");
        duty.Affected = 3;
        var sourceActor = Actor(old, 29);
        sourceActor.Health.PerceivedStamina = 2;
        sourceActor.Skills = new System.Collections.Generic.Dictionary<string,int> {["craft"] = 3};
        var sourceView = DecisionCutoff.Bind(sourceActor, before, before, Array.Empty<DecisionReadPoint>(),
            Array.Empty<CommittedDecisionNotice>());
        var job = Work(6);
        job.MinimumStamina = 2;
        job.Capability = "craft";
        job.MinimumSkill = 3;
        var qualified = sourceView.Select(before, new[] {job}).Intent;
        check(qualified.Id != proposal.Id, "changing a duty's capability terms changes its proposal identity");
        request = new BilateralRequest(qualified, old, other);
        duty.RequestIntentId = qualified.Id;
        check(Choose(next, skill:3, stamina:2).Intent == null, "split cannot erase the original duty conditions");
        work.MinimumStamina = 2;
        work.Capability = "craft";
        work.MinimumSkill = 3;
        check(Choose(next, skill:3, stamina:2).Intent?.WorkHours == 2 &&
            Choose(next, skill:2, stamina:2).Intent == null && Choose(next, skill:3, stamina:1).Intent == null,
            "successor must meet the retained skill and stamina with its own current inputs");
        check(Choose(next, skill:3, stamina:2, permitUntil:31).Intent == null &&
            Choose(next, skill:3, stamina:2, care:true).Intent == null,
            "new skills cannot supersede an expired permit or an incompatible live care obligation");
        work.MinimumSkill = 2;
        check(Choose(next, skill:2, stamina:2).Intent == null, "a lower skill threshold needs new terms");
        work.MinimumSkill = 3;
        work.MinimumStamina = 1;
        check(Choose(next, skill:3, stamina:1).Intent == null, "a lower stamina threshold needs new terms");
        work.MinimumStamina = work.MinimumSkill = 0;
        work.Capability = "";
        request = new BilateralRequest(proposal, old, other);
        duty.RequestIntentId = proposal.Id;
        assignment.Notice.Recipient = old.Address;
        check(Choose(next).Reason == "assignment_not_known", "a prior holder's notice is private");
        assignment.Notice.Recipient = next.Address;
        duty.AsOf = assigned;
        check(Choose(next).Intent == null, "prior balance cannot authorize another day");
        duty.AsOf = cut;
        duty.SourceSlice = "elsewhere";
        check(Choose(next).Intent == null, "same head count does not prove the source");
        duty.SourceSlice = split.SourceSlice;
        work.WorkHours = 3;
        check(Choose(next).Reason == "outside_assigned_work", "agreed work can be smaller than proposed");
        duty.ReservedHours = 3;
        check(Choose(next).Reason == "duty_already_reserved", "unsettled reservation remains unavailable");
        duty.PerformedHours = 5;
        duty.ReservedHours = 0;
        check(Choose(next).Reason == "duty_completed", "settled work is not recreated by relabelling");
        duty.PerformedHours = null;
        check(Choose(next).Reason == "performance_unknown", "missing performance is not zero");
        duty.Holder = null;
        check(Choose(next).Reason == "duty_holder_unresolved" && split.Projection.People == 9,
            "a three-person split alone grants nobody the remaining duty");
    }
}
