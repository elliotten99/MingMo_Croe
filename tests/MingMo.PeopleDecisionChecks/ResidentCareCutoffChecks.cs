using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.Decisions;
using MingMo.Core.People.Nature;

internal static class ResidentCareCutoffChecks
{
    internal static void Run(Action<bool, string> require)
    {
        const string region = "middle_yangtze", custody = "controlled/custody", work = "controlled/work";
        const string person = "controlled/caregiver", home = "controlled/household";
        const string address = "person:" + person, witness = "office:care", employer = "controlled/employer";
        const int day = 241;
        var birthBatch = new Batch { Id = "controlled/240", Month = 8, CutoffExclusive = 240 };
        birthBatch.Regions.Add(region, new RegionSettlement { Births = 1 });
        birthBatch.Facts.Add("environment", new List<Fact> { new Fact {
            Topic = "region_environment_settled", Subject = region,
            Numbers = { ["month"] = 8, ["day"] = 240, ["births"] = 1, ["deaths"] = 0 }
        } });
        var birth = CommittedGroupLife.Read(birthBatch, region, new Dictionary<string, FlowPool>()).Single();
        var resident = new ResidentPlacement(person, home, region, "", true, 239);
        var duty = new Fact { Topic = "resident_birth_care_committed", Subject = "controlled/child", Basis = "controlled/duty",
            Text = { ["region"] = region, ["household"] = home, ["caregiver"] = person, ["birth"] = birth.Id },
            Numbers = { ["day"] = 240, ["people"] = 1 }, Refs = { birth.Id, custody }
        };
        var care = new Fact { Topic = ResidentCareWork.PerformedTopic, Subject = person, Basis = "controlled/care",
            Text = { ["region"] = region, ["household"] = home, ["dependent"] = duty.Subject,
                ["assignment"] = duty.Basis, ["work_basis"] = work },
            Numbers = { ["day"] = day, ["work_hours"] = 2 }, Refs = { duty.Basis, work, custody }
        };
        var termsAt = new DecisionReadPoint("controlled", "day/240", 1, day - 1, DecisionReadPhase.DayClosed);
        var closed = new DecisionReadPoint("controlled", "day/241", 2, day, DecisionReadPhase.DayClosed);
        var alternate = new DecisionReadPoint("controlled", "other/241", 2, day, DecisionReadPhase.DayClosed);
        var p1 = new DecisionReadPoint("controlled", "open/242", 3, day + 1, DecisionReadPhase.P1Committed);
        var offer = new CommittedDecisionNotice(termsAt, new DecisionNotice {
            Id = "job", Topic = "work_offer", SubjectId = "same-job", Source = employer, Recipient = address,
            Status = "received", SentDay = 239, ReceivedDay = day - 1, ThroughDay = day + 1
        });
        CommittedDecisionNotice Receipt(DecisionReadPoint cut, string recipient = address, string source = witness) =>
            new CommittedDecisionNotice(cut, new DecisionNotice { Id = "witnessed-care", Source = source,
                Recipient = recipient, Topic = ResidentCareWork.PerformedTopic, SubjectId = person,
                ReferenceId = care.Basis, Status = "received", SentDay = day, ReceivedDay = cut.Day,
                ThroughDay = day + 1 });
        var knownCare = Receipt(closed);
        var commission = new DecisionPermission { Id = "commission", ActorId = person, Scope = "work",
            TargetId = employer, FromDay = day + 1, ThroughDay = day + 1 };
        DecisionOpportunity Work(string id, int hours, int score, string scope = "work") =>
            new DecisionOpportunity { Id = id, Action = "work", PlaceId = region, TargetId = employer,
                Approach = "onsite", FromDay = day + 1, ThroughDay = day + 1, WorkHours = hours, Utility = score,
                PermissionScope = scope, RequiredNoticeId = offer.Notice.Id, NoticeTopic = "work_offer",
                NoticeSource = employer, NoticeSubjectId = "same-job" };
        var jobs = new[] {Work("full", 4, 10), Work("short", 2, 5), Work("unscoped", 1, 99, "")};
        DecisionResult Choose(Fact assignment, Fact[] ledger, CommittedDecisionNotice[] careMail,
            DecisionPermission[] rights = null, DecisionReadPoint workAt = null, string actingAddress = address,
            int windowStart = day, long occupied = 1, int perceived = 4,
            DecisionReadPoint selectedAt = null) => DecisionCutoff.SelectResidentWork(
                new PersonDecisionContext { ActorId = person, Address = actingAddress, Day = day + 1, Resolution = "resident",
                    Health = new HealthDecisionInput { PerceivedWorkHours = perceived },
                    Permissions = rights ?? new[] {commission} },
                selectedAt ?? closed, workAt ?? closed, resident, custody, region, work, windowStart, day + 1, 5, occupied,
                birth, assignment, ledger, witness, jobs, new[] {termsAt}, new[] {offer}.Concat(careMail));

        var assessed = Choose(duty, new[] {care}, new[] {knownCare});
        require(Choose(null, Array.Empty<Fact>(), Array.Empty<CommittedDecisionNotice>()).Intent?.OpportunityId == "full" &&
            assessed.Intent?.OpportunityId == "short" && assessed.Intent.WorkHours == 2 &&
            assessed.Intent.BasisIds.Contains(commission.Id) &&
            assessed.Evaluations.Single(e => e.OpportunityId == "full").Reason == "perceived_work_limit",
            "completed and known care in the same window changes the next authorized job from four hours to two");

        require(new[] {Receipt(closed, "region:" + region), Receipt(alternate), Receipt(p1),
                Receipt(closed, source: "office:other")}
            .All(notKnown => Choose(duty, new[] {care}, new[] {notKnown}).Intent == null) &&
            Choose(duty, new[] {care}, Array.Empty<CommittedDecisionNotice>()).Intent == null &&
            Choose(duty, null, new[] {knownCare}).Intent == null,
            "wrong recipient, sender, phase, lineage or missing ledger cannot supply personal care knowledge");

        require(Choose(duty, new[] {care}, new[] {knownCare, knownCare}).Intent?.Id == assessed.Intent.Id &&
            Choose(duty, new[] {care, care}, new[] {knownCare}).Intent == null &&
            Choose(duty, new[] {care}, new[] {knownCare}, windowStart: day + 1).Intent == null &&
            Choose(duty, new[] {care}, new[] {knownCare}, workAt: alternate).Intent == null &&
            Choose(duty, new[] {care}, new[] {knownCare}, workAt: p1, selectedAt: p1).Intent == null,
            "duplicate receipts cannot spend twice or import an earlier window or unclosed decision");

        require(Choose(duty, new[] {care}, new[] {knownCare}, rights: Array.Empty<DecisionPermission>()).Intent == null &&
            Choose(duty, new[] {care}, new[] {knownCare}, actingAddress: "person:other").Intent == null &&
            Choose(duty, new[] {care}, new[] {knownCare}, occupied: 3).Intent == null &&
            Choose(duty, new[] {care}, new[] {knownCare}, perceived: 1).Intent == null,
            "availability cannot create authorization, change the resident, or extend either labour limit");
    }
}
