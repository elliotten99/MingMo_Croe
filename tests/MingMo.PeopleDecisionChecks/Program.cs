using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.People.Decisions;

static void Require(bool condition, string name)
{
    if (!condition) throw new InvalidOperationException(name);
    Console.WriteLine("PASS " + name);
}

static DecisionPermission Licence() => new DecisionPermission {
    Id = "permit-loom", ActorId = "person/a", TargetId = "person/b", Scope = "contract_work",
    FromDay = 8, ThroughDay = 17
};
static DecisionNotice Quote() => new DecisionNotice {
    Id = "offer-loom", Source = "person:b", Recipient = "person:a", SubjectId = "loom", Topic = "work_offer",
    SentDay = 8, ReceivedDay = 9, ThroughDay = 18, Status = "received"
};
static PersonDecisionContext Actor() => new PersonDecisionContext {
    ActorId = "person/a", Address = "person:a", Day = 10, Resolution = "local-person",
    Household = new HouseholdDecisionInput { HomeId = "home", ObligationId = "care-a", DutyThroughDay = 14, CarePriority = 2 },
    Health = new HealthDecisionInput { PerceivedWorkHours = 8, PerceivedStamina = 5 },
    Skills = new Dictionary<string,int> { ["loom"] = 3 },
    Relationships = new[] { new KnownRelationship { ActorId = "person/a", TargetId = "person/b", Trust = 4, BasisId = "prior-work" } },
    Permissions = new[] { Licence() }, Notices = new[] { Quote() }, RiskAversion = 1
};
static DecisionOpportunity Loom() => new DecisionOpportunity {
    Id = "loom", Action = "propose_work", TargetId = "person/b", PlaceId = "workshop", Approach = "ask_employer",
    FromDay = 9, ThroughDay = 20, Utility = 12, Risk = 1, WorkHours = 6, MinimumStamina = 4,
    Capability = "loom", MinimumSkill = 3, PermissionScope = "contract_work",
    RequiredNoticeId = "offer-loom", NoticeTopic = "work_offer", NoticeSource = "person:b"
};
static DecisionOpportunity Home() => new DecisionOpportunity {
    Id = "home", Action = "provide_care", TargetId = "person/c", PlaceId = "home", Approach = "care_at_home",
    FromDay = 9, ThroughDay = 20, Utility = 10, WorkHours = 2, FulfilledHouseholdObligation = "care-a"
};
static DecisionResult Select(PersonDecisionContext c, PlayerDecisionCommand command = null) =>
    PersonDecision.Select(c, new[] { Loom(), Home() }, command);

var actor = Actor();
var chosen = Select(actor).Intent;
Require(chosen.OpportunityId == "loom" && chosen.ActorId == "person/a" && chosen.TargetId == "person/b" &&
        chosen.ThroughDay == 17 && chosen.CreatedDay == 10 &&
        chosen.BasisIds.SequenceEqual(new[] { "offer-loom", "permit-loom", "prior-work" }),
    "unobserved NPC emits one bounded intent");

void Ablate(string name, Action<PersonDecisionContext> edit, string reason)
{
    var c = Actor();
    edit(c);
    var result = Select(c);
    Require(result.Intent?.Action == "provide_care" && result.Intent.TargetId == "person/c" &&
        result.Evaluations.Single(e => e.OpportunityId == "loom").Reason == reason, name);
}

Ablate("household obligation changes actual target", c => c.Household.MustRemainHome = true, "household_duty_at_home");
Ablate("perceived health and hours remove work", c => c.Health.PerceivedWorkHours = 2, "perceived_work_limit");
Ablate("directed relationship changes ranking", c => c.Relationships = Array.Empty<KnownRelationship>(), "feasible");
Ablate("expired work authority removes work despite trust", c => c.Permissions[0].ThroughDay = 9, "permission_unavailable");
Ablate("insufficient skill removes work despite authority", c => c.Skills = new Dictionary<string,int>(), "capability_unavailable");
Ablate("unknown offer changes available action", c => c.Notices = Array.Empty<DecisionNotice>(), "required_notice_unknown");
Ablate("wrong recipient cannot learn an offer", c => c.Notices[0].Recipient = "region:a", "required_notice_unknown");
Ablate("unknown pending offer cannot act as received", c => c.Notices[0].Status = "pending", "required_notice_unknown");
Ablate("future delivered date is unavailable", c => c.Notices[0].ReceivedDay = 11, "required_notice_unknown");
Ablate("expired notice cannot authorize action", c => c.Notices[0].ThroughDay = 9, "required_notice_unknown");
Ablate("active incompatible engagement survives a better option", c => c.Commitment = new DecisionCommitment {
    Id = "care-project", ThroughDay = 11, OpportunityId = "home", IncompatibleActionIds = new[] {"loom"}
}, "existing_commitment");

actor.Commitment = new DecisionCommitment { Id = "care-project", ThroughDay = 10, OpportunityId = "home", ContinuationPriority = 4 };
Require(Select(actor).Intent.BasisIds.Contains("care-project"), "active commitment promotes continuity with trace");
actor.Day = 11;
Require(Select(actor).Intent.OpportunityId == "loom", "past commitment window does not lock future choices");

actor = Actor();
var equalLoom = Loom();
equalLoom.Utility = 9;
var reverse = new[] { Home(), equalLoom };
Require(PersonDecision.Select(actor, reverse).Intent.OpportunityId == "home" &&
        PersonDecision.Select(actor, reverse).Intent.Id == PersonDecision.Select(actor, reverse.Reverse()).Intent.Id,
    "equal score and reversed insertion order yield identical stable intent");

actor = Actor();
actor.PlayerControlled = true;
Require(Select(actor).Intent == null, "player without command receives no autonomous action");
var player = new PlayerDecisionCommand { ActorId = "person/a", ControllerId = "seat", OpportunityId = "home", PermissionId = "control-home" };
Require(Select(actor, player).Intent == null, "player command without authority does not select an alternative");
actor.Permissions = new[] { Licence(), new DecisionPermission {
    Id = "control-home", ActorId = "person/a", Scope = "control:seat", TargetId = "home", FromDay = 10, ThroughDay = 10
} };
var explicitIntent = Select(actor, player).Intent;
Require(explicitIntent?.Action == "provide_care" && explicitIntent.ThroughDay == 10 &&
        explicitIntent.BasisIds.Contains("control-home"), "authorized player picks explicit action with scoped horizon");

static DecisionNotice Reply(string id, int sent, int received, string response, int until = 17) =>
    new DecisionNotice { Id = id, SentDay = sent, ReceivedDay = received, ThroughDay = until,
        Source = "person:b", Recipient = "person:a", Topic = "consent_reply",
        SubjectId = "terms-1", Status = "received", Response = response };

var employment = Loom();
employment.ConsentAddress = "person:b";
employment.ConsentSubjectId = "terms-1";
actor = Actor();
actor.Notices = new[] { Quote(), Reply("consent", 8, 9, "accepted"), Reply("decline", 9, 10, "refused") };
Require(PersonDecision.Select(actor, new[] { employment, Home() }).Intent.OpportunityId == "home",
    "counterparty refusal wins against earlier consent and positive trust");
actor.Notices = new[] { Quote(), Reply("consent", 8, 9, "accepted"), Reply("decline", 9, 11, "refused") };
Require(PersonDecision.Select(actor, new[] { employment, Home() }).Intent.BasisIds.Contains("consent"),
    "undelivered refusal does not retroactively change the actor's knowledge");
actor.Notices = new[] { Quote(), Reply("consent", 8, 9, "accepted", until: 9), Reply("decline", 9, 11, "refused") };
Require(PersonDecision.Select(actor, new[] { employment, Home() }).Intent.OpportunityId == "home",
    "expired consent is not authority");
actor.Notices = new[] { Quote(), Reply("consent", 8, 9, "accepted"), Reply("decline", 9, 9, "refused", until: 9) };
Require(PersonDecision.Select(actor, new[] { employment, Home() }).Intent.OpportunityId == "home",
    "a later expired answer does not restore superseded consent");

var employer = new PersonDecisionContext { ActorId = "person/b", Address = "person:b", Day = 10, Resolution = "local-person",
    RiskAversion = 2 };
var accept = new DecisionOpportunity { Id = "accept", Action = "accept_terms", TargetId = "person/a",
    PlaceId = "workshop", Approach = "own_reply", FromDay = 10, ThroughDay = 10, Utility = 3, Risk = 2 };
var decline = new DecisionOpportunity { Id = "decline", Action = "refuse_terms", TargetId = "person/a",
    PlaceId = "workshop", Approach = "own_reply", FromDay = 10, ThroughDay = 10 };
Require(PersonDecision.Select(employer, new[] { accept, decline }).Intent.Action == "refuse_terms",
    "counterparty acts independently on their own input projection");

Require(Select(Actor()).Intent.Id == chosen.Id, "solver leaves its source data unchanged");

actor = Actor();
actor.Address = "region:a";
bool rejectsRegionalInbox = false;
try { Select(actor); }
catch (ArgumentException) { rejectsRegionalInbox = true; }
Require(rejectsRegionalInbox, "region inbox cannot masquerade as personal knowledge");

ContinuityChecks.Run(Require);
CutoffChecks.Run(Require);
WageContinuationChecks.Run(Require, args);
BilateralContactChecks.Run(Require);
ArrivalVerificationChecks.Run(Require);
ArrivalStatusReviewChecks.Run(Require);
WageWorkDecisionChecks.Run(Require);
WageWorkRevisionChecks.Run(Require);
CommittedMatterChecks.Run(Require);
ArrivalStatusFollowupChecks.Run(Require);
ArrivalStatusRedeliveryChecks.Run(Require);
ResidentCareCutoffChecks.Run(Require);
IndependentReceiptChecks.Run(Require);
SplitCommitmentChecks.Run(Require);
ConditionalTrialChecks.Run(Require);
DailyWorkDecisionChecks.Run(Require);
ArrivalWorkDecisionChecks.Run(Require);
