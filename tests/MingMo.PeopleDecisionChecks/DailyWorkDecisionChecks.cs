using System;
using System.Linq;
using MingMo.Core.People.Decisions;

internal static class DailyWorkDecisionChecks
{
    internal static void Run(Action<bool,string> check)
    {
        var worker = new ContactParty("worker","person:worker",DecisionActorKind.Person);
        var other = new ContactParty("relative","person:relative",DecisionActorKind.Person);
        var first = new DecisionReadPoint("local","d29",29,29,DecisionReadPhase.DayClosed);
        var next = new DecisionReadPoint("local","d30",30,30,DecisionReadPhase.DayClosed);
        var actor = new PersonDecisionContext {
            ActorKind = worker.Kind, ActorId = worker.ActorId, Address = worker.Address, Day = 30,
            Resolution = "resident", Health = new HealthDecisionInput {PerceivedWorkHours = 5},
            Household = new HouseholdDecisionInput {
                HomeId = "home", ObligationId = "care", CarePriority = 20, DutyThroughDay = 30
            }
        };
        DecisionOpportunity Option(string key, string action, string topic, int hours, int utility) =>
            new DecisionOpportunity {
                Id = key + "-terms", Action = action, BusinessKey = key, TargetId = key + "-target",
                PlaceId = key == "care" ? "home" : "host", Approach = "local", FromDay = 30,
                ThroughDay = 38, WorkHours = hours, Utility = utility, RequiredPermissionId = key + "-permit",
                PermissionScope = action, RequiredNoticeId = key + "-letter", NoticeTopic = topic,
                NoticeSource = key + "-issuer", NoticeSubjectId = key + "-terms", NoticeReferenceId = key
            };
        var care = Option("care", DailyWorkDecision.Care, DailyWorkDecision.CareOffer, 2, 1);
        care.FulfilledHouseholdObligation = "care";
        var office = Option("office", DailyWorkDecision.Office, DailyWorkDecision.OfficeOffer, 2, 5);
        var job = Option("job", WageWorkDecision.RequestAction, WageWorkDecision.OfferTopic, 4, 9);
        job.NoticeSource = job.TargetId;
        var offers = new[] {care, office, job};
        DecisionPermission Right(DecisionOpportunity o) => new DecisionPermission {
            ActorId = actor.ActorId, Id = o.RequiredPermissionId, Scope = o.PermissionScope,
            TargetId = o.TargetId, FromDay = 28, ThroughDay = 35
        };
        var replacement = Right(job);
        replacement.Id = "unrelated-permit";
        actor.Permissions = offers.Select(Right).Append(replacement).ToArray();
        var receipts = offers.Select(o => new CommittedDecisionNotice(first,new DecisionNotice {
            Id = o.RequiredNoticeId, Topic = o.NoticeTopic, SubjectId = o.Id, ReferenceId = o.BusinessKey,
            Source = o.NoticeSource, Recipient = actor.Address, SentDay = 28, ReceivedDay = 29,
            ThroughDay = 36, Status = "received"
        })).ToArray();
        var terms = offers.Select(o => new CommittedMatterRevision(o.NoticeSource,o.BusinessKey,o.Id,1)).ToArray();
        DecisionResult Choose(long? free, bool reverse = false, ContactParty owner = null, int? day = null,
            DecisionReadPoint window = null, CommittedDecisionNotice extra = null) {
            var cut = actor.Day == 30 ? first : next;
            return DailyWorkDecision.Select(actor,cut,owner ?? worker,window ?? cut,day ?? actor.Day,
                "window-" + actor.Day,free,reverse ? offers.Reverse() : offers,
                actor.Day == 30 ? Array.Empty<DecisionReadPoint>() : new[] {first},
                extra == null ? receipts : receipts.Append(extra),terms);
        }

        var onDuty = Choose(4).Intent;
        check(onDuty?.Action == DailyWorkDecision.Care && onDuty.ThroughDay == 30 && onDuty.WorkHours == 2 &&
            onDuty.BasisIds.SequenceEqual(new[] {"care","care-letter","care-permit","window-30"}) &&
            Choose(4,true).Intent.Id == onDuty.Id, "one D30 choice among care, office and work with bounded authority");
        check(Choose(4,owner:other).Intent == null && Choose(null).Intent == null &&
            Choose(4,day:31).Intent == null, "same household, missing balance or future window never supplies work");
        actor.Day = 31;
        check(Choose(0).Reason == "daily_work_window_occupied" && Choose(4,window:first).Intent == null,
            "care expiry cannot release yesterday's or still-occupied hours");
        check(Choose(2).Intent?.Action == DailyWorkDecision.Office &&
            Choose(4).Intent?.Action == WageWorkDecision.RequestAction && Choose(4).Intent.ThroughDay == 31,
            "D31 new remaining hours after care expiry change office versus paid choice");
        actor.Commitment = new DecisionCommitment {Id="earlier", OpportunityId=office.Id,
            IncompatibleActionIds = new[] {job.Id}, ThroughDay=31};
        check(Choose(4).Intent?.Action == DailyWorkDecision.Office, "unexpired commitment still blocks incompatible work");
        actor.Commitment.ThroughDay = 30;
        check(Choose(4).Intent?.Action == WageWorkDecision.RequestAction, "expired commitment removes only its constraint");
        actor.Relationships = new[] {new KnownRelationship { ActorId = worker.ActorId, TargetId = job.TargetId,
            Trust = 100, BasisId = "friend" }};
        actor.Permissions[2].ThroughDay = 30;
        check(Choose(4).Intent?.Action == DailyWorkDecision.Office,
            "trust and another permit of identical scope do not renew expired specific authority");
        actor.Permissions[2].ThroughDay = 35;
        receipts[2].Notice.Recipient = other.Address;
        check(Choose(4).Intent?.Action == DailyWorkDecision.Office, "relative's receipt never grants personal knowledge");
        receipts[2].Notice.Recipient = actor.Address;
        receipts[2].Notice.ThroughDay = 30;
        check(Choose(4).Intent?.Action == DailyWorkDecision.Office, "expired offer cannot be revived by current rights");
        receipts[2].Notice.ThroughDay = 36;
        receipts[2].Notice.Topic = job.NoticeTopic = WageWorkDecision.OutcomeTopic;
        check(Choose(4).Intent?.Action == DailyWorkDecision.Office, "old payroll notice cannot replace a current job");
        receipts[2].Notice.Topic = job.NoticeTopic = WageWorkDecision.OfferTopic;
        var jobPermit = actor.Permissions[2];
        replacement.Id = jobPermit.Id;
        check(Choose(4).Intent?.Action == DailyWorkDecision.Office, "ambiguous authority identity cannot grant a shift");
        replacement.Id = "other";
        jobPermit.ActorId = other.ActorId;
        check(Choose(4).Intent?.Action == DailyWorkDecision.Office, "same scope held by a relative cannot confer authority");
        jobPermit.ActorId = actor.ActorId;
        jobPermit.TargetId = job.TargetId = "other-payer";
        check(Choose(4).Intent?.Action == DailyWorkDecision.Office, "a different authorized employer still needs its own offer");
        jobPermit.TargetId = job.TargetId = job.NoticeSource;
        var cancellation = new CommittedDecisionNotice(next,new DecisionNotice {
            Id="cancel", Topic=job.NoticeTopic, SubjectId="job-v2", ReferenceId=job.BusinessKey,
            Source=job.NoticeSource, Recipient=actor.Address, SentDay=29, ReceivedDay=30,
            ThroughDay=30, Status="received", Response="revoked"
        });
        terms=terms.Append(new CommittedMatterRevision(job.NoticeSource,job.BusinessKey,"job-v2",2,job.Id)).ToArray();
        check(Choose(4,extra:cancellation).Intent?.Action == DailyWorkDecision.Office &&
            Choose(4).Intent?.Action == WageWorkDecision.RequestAction,
            "delivered cancellation blocks prior terms, unseen revision is not a message");
        check(actor.Health.PerceivedWorkHours == 5 && Choose(1).Intent == null,
            "a decision neither changes the worker ledger nor invents capacity");
    }
}
