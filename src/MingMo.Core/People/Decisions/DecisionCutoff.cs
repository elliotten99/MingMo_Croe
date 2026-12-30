using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.People.Nature;

namespace MingMo.Core.People.Decisions
{
    public enum DecisionReadPhase { P1Committed, P2Committed, DayClosed }

    // The authoritative caller supplies stamps and the relevant committed
    // ancestry. Equal numeric versions on divergent branches are insufficient.
    public sealed class DecisionReadPoint
    {
        public DecisionReadPoint(string worldKey, string commitId, long version, int day, DecisionReadPhase phase)
        {
            if (string.IsNullOrWhiteSpace(worldKey) || string.IsNullOrWhiteSpace(commitId) || version < 1 || day < 1 ||
                !Enum.IsDefined(typeof(DecisionReadPhase), phase)) throw new ArgumentException("Invalid decision read point.");
            WorldKey = worldKey; CommitId = commitId; Version = version; Day = day; Phase = phase;
        }

        public string WorldKey { get; }
        public string CommitId { get; }
        public long Version { get; }
        public int Day { get; }
        public DecisionReadPhase Phase { get; }

        internal bool Same(DecisionReadPoint other) => other != null && WorldKey == other.WorldKey &&
            CommitId == other.CommitId && Version == other.Version && Day == other.Day && Phase == other.Phase;
    }

    public sealed class CommittedDecisionNotice
    {
        public CommittedDecisionNotice(DecisionReadPoint commit, DecisionNotice notice)
        { Commit = commit ?? throw new ArgumentNullException(nameof(commit)); Notice = notice ?? throw new ArgumentNullException(nameof(notice)); }
        public DecisionReadPoint Commit { get; }
        public DecisionNotice Notice { get; }
    }

    public sealed class CommittedDecisionContext
    {
        private readonly PersonDecisionContext actor;
        private readonly IReadOnlyDictionary<long,DecisionReadPoint> ancestry;

        internal CommittedDecisionContext(PersonDecisionContext actor, IReadOnlyDictionary<long,DecisionReadPoint> ancestry)
        { this.actor = actor; this.ancestry = ancestry; }

        public DecisionReadPoint ReadAt => actor.ReadAt;
        public string ActorId => actor.ActorId;
        public string Address => actor.Address;
        public DecisionActorKind ActorKind => actor.ActorKind;
        public int DecisionDay => actor.Day;

        internal bool HasCommit(DecisionReadPoint stamp) => stamp != null &&
            ancestry.TryGetValue(stamp.Version, out var committed) && committed.Same(stamp);

        internal bool Knows(CommittedDecisionNotice n) => n != null && HasCommit(n.Commit) &&
            actor.ReceiptCommittedAt(n.Notice.Id, n.Commit) && actor.Notices.Any(o => DecisionCutoff.SameNotice(o,n.Notice));

        public DecisionResult Select(DecisionReadPoint opportunitiesAt, IEnumerable<DecisionOpportunity> opportunities,
            PlayerDecisionCommand command = null)
        {
            if (!ReadAt.Same(opportunitiesAt)) throw new ArgumentException("Opportunities must use the same committed cut.");
            return PersonDecision.Select(actor, opportunities, command);
        }

        public AgendaDecision Think(AgendaState state, IEnumerable<PersonalConcern> concerns,
            IEnumerable<KnownMethod> methods, int thoughtBudget = 32) =>
            PersonalAgenda.Deliberate(actor, state, concerns, methods, thoughtBudget, this);

        public AgendaState ObserveAgenda(AgendaState state, PersonActionIntent intent, PersonOutcomeEvidence outcome)
        {
            if (!HasCommit(intent?.ReadAt)) return state.Copy(actor.ActorId);
            return PersonalAgenda.ReadOutcome(actor, state, intent, outcome,
                id => ancestry.Values.FirstOrDefault(stamp => actor.ReceiptCommittedAt(id, stamp)));
        }

        public PersonContinuityResult AfterOutcome(PersonActionIntent intent, PersonOutcomeEvidence outcome,
            ExperienceInterpretation interpretation, int confidence)
        {
            var originatingCut = intent?.ReadAt;
            if (originatingCut == null || !ancestry.TryGetValue(originatingCut.Version, out var prior) ||
                !prior.Same(originatingCut))
                return new PersonContinuityResult(DecisionCutoff.CopyCommitment(actor.Commitment), null);
            return PersonContinuity.AfterOutcome(actor, intent, outcome, interpretation, confidence,
                id => ancestry.Values.FirstOrDefault(stamp => actor.ReceiptCommittedAt(id, stamp)));
        }

        public PersonalityRevision Reflect(IEnumerable<PersonMemory> memories, ReflectionPolicy policy, int lastRevisionDay) =>
            PersonContinuity.Reflect(actor, memories, policy, lastRevisionDay, HasCommit);
    }

    public static class DecisionCutoff
    {
        public static CommittedDecisionContext Bind(PersonDecisionContext actor, DecisionReadPoint readAt,
            DecisionReadPoint actorStateAt, IEnumerable<DecisionReadPoint> committedAncestors,
            IEnumerable<CommittedDecisionNotice> received) =>
            Bind(actor, readAt, actorStateAt, committedAncestors, received, null);

        internal static CommittedDecisionContext Bind(PersonDecisionContext actor, DecisionReadPoint readAt,
            DecisionReadPoint actorStateAt, IEnumerable<DecisionReadPoint> committedAncestors,
            IEnumerable<CommittedDecisionNotice> received, DecisionCommitment activeDomainObligation,
            int? workHourCeiling = null, string dailyWorkBasis = "")
        {
            if (actor == null || readAt == null || committedAncestors == null || received == null)
                throw new ArgumentNullException();
            if (!PersonDecision.HasDecisionAddress(actor) || !readAt.Same(actorStateAt) ||
                actor.Day < readAt.Day || (long)actor.Day - readAt.Day > 1)
                throw new ArgumentException("The actor must be projected at the same committed cut.");
            var chain = new Dictionary<long,DecisionReadPoint> { [readAt.Version] = readAt };
            foreach (var prior in committedAncestors)
            {
                if (prior == null || prior.WorldKey != readAt.WorldKey || prior.Version >= readAt.Version ||
                    prior.Day > readAt.Day || (prior.Day == readAt.Day && prior.Phase >= readAt.Phase) ||
                    chain.ContainsKey(prior.Version))
                    throw new ArgumentException("Invalid or ambiguous committed ancestry.");
                chain.Add(prior.Version, prior);
            }
            var delivered = received.Where(row => row != null && chain.TryGetValue(row.Commit.Version, out var commit) &&
                commit.Same(row.Commit) && row.Notice.ReceivedDay == commit.Day && PersonDecision.Delivered(actor, row.Notice))
                .GroupBy(row => row.Notice.Id, StringComparer.Ordinal)
                .Where(group => group.All(item => item.Commit.Same(group.First().Commit) &&
                    SameNotice(item.Notice, group.First().Notice)))
                .Select(group => group.First())
                .Select(row => new CommittedDecisionNotice(row.Commit, Copy(row.Notice))).ToArray();
            var visible = delivered.Select(row => row.Notice).OrderBy(row => row.Id, StringComparer.Ordinal).ToArray();
            var home = actor.Household;
            var health = actor.Health;
            var snapshot = new PersonDecisionContext {
                ActorId = actor.ActorId, ActorKind = actor.ActorKind, Address = actor.Address, Day = actor.Day,
                Resolution = actor.Resolution, AllowedCadences = actor.AllowedCadences, PlayerControlled = actor.PlayerControlled,
                Household = new HouseholdDecisionInput { HomeId = home.HomeId, ObligationId = home.ObligationId,
                    DutyThroughDay = home.DutyThroughDay, MustRemainHome = home.MustRemainHome, CarePriority = home.CarePriority },
                Health = new HealthDecisionInput { PerceivedWorkHours = workHourCeiling.HasValue
                    ? Math.Min(health.PerceivedWorkHours, workHourCeiling.Value) : health.PerceivedWorkHours,
                    PerceivedStamina = health.PerceivedStamina },
                Relationships = actor.Relationships.Select(r => ReadRelationship(r, actor, chain))
                    .Where(r => r != null).ToArray(),
                Permissions = actor.Permissions.Select(p => new DecisionPermission { Id = p.Id, ActorId = p.ActorId,
                    Scope = p.Scope, TargetId = p.TargetId, FromDay = p.FromDay, ThroughDay = p.ThroughDay }).ToArray(),
                Skills = actor.Skills.ToDictionary(k => k.Key, k => k.Value, StringComparer.Ordinal),
                DailyWorkBasis = dailyWorkBasis,
                Commitment = CopyCommitment(actor.Commitment ?? activeDomainObligation),
                RiskAversion = actor.RiskAversion, Notices = Array.AsReadOnly(visible), ReadAt = readAt,
                ReceiptCommittedAt = (id, stamp) => delivered.Any(row => row.Notice.Id == id && row.Commit.Same(stamp))
            };
            return new CommittedDecisionContext(snapshot, chain);
        }

        // The World supplies the same person's authorized work window and its
        // already charged ledger. This only narrows what the person can choose.
        public static DecisionResult SelectResidentWork(PersonDecisionContext actor, DecisionReadPoint readAt,
            DecisionReadPoint workAt, ResidentPlacement resident, string custodyBasis, string region, string workBasis,
            int fromDay, int throughWorkDay, long heldWorkHours, long nonCareOccupiedHours, GroupLifeEvent birth,
            Fact assignment, IReadOnlyList<Fact> committedCareForWindow, string careAuthority,
            IEnumerable<DecisionOpportunity> opportunities, IEnumerable<DecisionReadPoint> committedAncestors,
            IEnumerable<CommittedDecisionNotice> received)
        {
            DecisionResult Unavailable() => new DecisionResult(null, "resident_work_window_unproven",
                Array.Empty<CandidateEvaluation>());
            if (actor == null || readAt == null) throw new ArgumentNullException();
            if (resident == null || actor.ActorKind != DecisionActorKind.Person || actor.ActorId != resident.Person ||
                actor.Address != "person:" + resident.Person || !readAt.Same(workAt) ||
                readAt.Phase != DecisionReadPhase.DayClosed || (long)actor.Day - readAt.Day != 1)
                return Unavailable();

            var hours = ResidentCareWork.ReadWindow(resident, custodyBasis, region, actor.Day, readAt.Day, workBasis,
                fromDay, throughWorkDay, heldWorkHours, nonCareOccupiedHours, birth, assignment, committedCareForWindow);
            if (hours == null || !hours.AtWorkSite) return Unavailable();

            var notices = received.ToArray();
            var context = Bind(actor, readAt, workAt, committedAncestors, notices, null,
                (int)Math.Min(int.MaxValue, hours.AvailableHours));
            if (hours.CareReceipt.Length > 0 && (string.IsNullOrWhiteSpace(careAuthority) ||
                !notices.Any(row => context.Knows(row) && row.Notice.Source == careAuthority &&
                    row.Notice.Topic == ResidentCareWork.PerformedTopic && row.Notice.SubjectId == resident.Person &&
                    row.Notice.ReferenceId == hours.CareReceipt &&
                    row.Notice.SentDay >= committedCareForWindow[0].N("day"))))
                return Unavailable();

            return context.Select(readAt, opportunities.Where(o => o.PlaceId == region &&
                o.WorkHours > 0 && !string.IsNullOrWhiteSpace(o.PermissionScope)));
        }

        private static KnownRelationship ReadRelationship(KnownRelationship relation, PersonDecisionContext reader,
            IReadOnlyDictionary<long, DecisionReadPoint> chain)
        {
            var contact = relation.DeliveredContact;
            if (contact == null) return new KnownRelationship { ActorId = relation.ActorId,
                TargetId = relation.TargetId, Trust = relation.Trust, BasisId = relation.BasisId };

            bool HasCommit(DecisionReadPoint stamp) => chain.TryGetValue(stamp.Version, out var at) && at.Same(stamp);
            return contact.From.ActorId == reader.ActorId && contact.From.Address == reader.Address &&
                contact.From.Kind == reader.ActorKind && HasCommit(contact.LastCommit) && HasCommit(contact.KnownAt)
                ? contact.ProjectKnownRelationship() : null;
        }

        // Legacy month precision is explicit. Only an actual group-addressed
        // wage-food receipt is projected; a regional copy is not a delivery.
        public static CommittedDecisionNotice ProjectWageFoodOffer(Observation row, string holdingId,
            string region, string opportunityId, DecisionReadPoint receivedAt)
        {
            if (row == null || row.Values == null || receivedAt == null || row.Status != "received" ||
                string.IsNullOrWhiteSpace(holdingId) || string.IsNullOrWhiteSpace(region) ||
                holdingId != "wage:" + region + ":" + WageLivelihoodRules.Group ||
                row.Topic != "worker_food_offer" || row.Recipient != "group:" + holdingId ||
                row.Source != "region:" + region || row.Values.S("seller") != region || row.Values.S("buyer") != holdingId ||
                row.Values.N("as_of") != row.SourceMonth || row.Values.N("grain") < 1 || row.Values.N("unit_price") < 1 ||
                row.SourceMonth < 1 || row.ReceivedMonth < row.SourceMonth || row.ReceivedMonth * 30L != receivedAt.Day ||
                receivedAt.Phase != DecisionReadPhase.DayClosed)
                return null;
            long valid = row.Values.N("valid_until");
            if (valid < row.ReceivedMonth || valid > int.MaxValue / 30 || string.IsNullOrWhiteSpace(opportunityId))
                return null;
            return new CommittedDecisionNotice(receivedAt, new DecisionNotice {
                Id = row.Id, Source = row.Source, Recipient = row.Recipient, Topic = row.Topic, SubjectId = opportunityId,
                SentDay = row.SourceMonth * 30, ReceivedDay = receivedAt.Day, ThroughDay = (int)valid * 30, Status = "received"
            });
        }

        internal static DecisionNotice Copy(DecisionNotice notice) => new DecisionNotice {
            Id = notice.Id, Source = notice.Source, Recipient = notice.Recipient, Topic = notice.Topic, SubjectId = notice.SubjectId,
            SentDay = notice.SentDay, ReceivedDay = notice.ReceivedDay, ThroughDay = notice.ThroughDay,
            Status = notice.Status, Response = notice.Response, ReferenceId = notice.ReferenceId,
            PriorReceiptId = notice.PriorReceiptId
        };

        internal static bool SameNotice(DecisionNotice a, DecisionNotice b) =>
            a.Id == b.Id && a.Source == b.Source && a.Recipient == b.Recipient && a.Topic == b.Topic &&
            a.SubjectId == b.SubjectId && a.ReferenceId == b.ReferenceId && a.PriorReceiptId == b.PriorReceiptId && a.Status == b.Status &&
            a.SentDay == b.SentDay && a.ReceivedDay == b.ReceivedDay && a.ThroughDay == b.ThroughDay && a.Response == b.Response;

        internal static DecisionCommitment CopyCommitment(DecisionCommitment current) => current == null ? null :
            new DecisionCommitment { Id = current.Id, GoalId = current.GoalId, OpportunityId = current.OpportunityId,
                ThroughDay = current.ThroughDay, ContinuationPriority = current.ContinuationPriority,
                FailedMethods = current.FailedMethods.ToArray(), IncompatibleActionIds = current.IncompatibleActionIds.ToArray() };
    }
}
