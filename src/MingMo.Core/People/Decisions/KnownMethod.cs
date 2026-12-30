using System;
using System.Collections.Generic;

namespace MingMo.Core.People.Decisions
{
    // Personal dispositions are dormant until the person can identify
    // their cue. Keys include the concrete subject, not just a category.
    public sealed class PersonalConcern
    {
        public string Id { get; set; } = "";
        public string Cue { get; set; } = "";
        public string Goal { get; set; } = "";
        public int Importance { get; set; }
        public int Resolve { get; set; }
        public int Hesitation { get; set; }
        public int ContinuationResistance { get; set; }
        public int DueDay { get; set; }
    }

    // A learned operation on one target. Effect is a hypothesis, never
    // evidence that the target changed or agreed to cooperate.
    public sealed class KnownMethod
    {
        public string Id { get; set; } = "";
        public string SourceId { get; set; } = "";
        public string Action { get; set; } = "";
        public string TargetId { get; set; } = "";
        public string PlaceId { get; set; } = "";
        public string[] Requires { get; set; } = Array.Empty<string>();
        public string Effect { get; set; } = "";
        public int Hours { get; set; }
        public int Risk { get; set; }
        public string Capability { get; set; } = "";
        public int MinimumSkill { get; set; }
        public int MinimumStamina { get; set; }
        public string PermissionScope { get; set; } = "";
        public string RequiredPermissionId { get; set; } = "";
        public string ConsentAddress { get; set; } = "";
        public string ConsentSubjectId { get; set; } = "";

        internal CommittedDecisionNotice Introduction { get; set; }
        internal string IntroducedEffect { get; set; } = "";

        internal DecisionOpportunity Propose(PersonalConcern motive, int day) => new DecisionOpportunity {
            Id = Id, Action = Action, TargetId = TargetId, PlaceId = PlaceId, GoalId = motive.Goal,
            Approach = "learned", BusinessKey = SourceId, FromDay = day, ThroughDay = day,
            WorkHours = Hours, MinimumStamina = MinimumStamina, Risk = Risk,
            Capability = Capability, MinimumSkill = MinimumSkill, PermissionScope = PermissionScope,
            RequiredPermissionId = RequiredPermissionId, ConsentAddress = ConsentAddress,
            ConsentSubjectId = ConsentSubjectId, Utility = (int)Math.Min(int.MaxValue,
                (long)motive.Importance + motive.Resolve)
        };
    }

    // Person-owned, serializable continuity. The caller projects only
    // firsthand observations and knowledge actually received by this owner.
    public sealed class AgendaState
    {
        public string Owner { get; set; } = "";
        public Dictionary<string,string> Knowledge { get; set; } = new Dictionary<string,string>(StringComparer.Ordinal);
        public Dictionary<string,string> PendingEffects { get; set; } = new Dictionary<string,string>(StringComparer.Ordinal);
        public Dictionary<string,string> Setbacks { get; set; } = new Dictionary<string,string>(StringComparer.Ordinal);
        public Dictionary<string,string> Progress { get; set; } = new Dictionary<string,string>(StringComparer.Ordinal);
        public Dictionary<string,int> WaitingSince { get; set; } = new Dictionary<string,int>(StringComparer.Ordinal);

        internal AgendaState Copy(string actor)
        {
            if (Owner.Length > 0 && Owner != actor) throw new ArgumentException("Agenda belongs to another resident");
            return new AgendaState {
                Owner = actor, Knowledge = new Dictionary<string,string>(Knowledge, StringComparer.Ordinal),
                PendingEffects = new Dictionary<string,string>(PendingEffects, StringComparer.Ordinal),
                Setbacks = new Dictionary<string,string>(Setbacks, StringComparer.Ordinal),
                Progress = new Dictionary<string,string>(Progress, StringComparer.Ordinal),
                WaitingSince = new Dictionary<string,int>(WaitingSince, StringComparer.Ordinal)
            };
        }
    }

    public sealed class AgendaDecision
    {
        internal AgendaDecision(AgendaState next) { Next = next; }
        public AgendaState Next { get; }
        public PersonActionIntent Intent { get; internal set; }
        public IReadOnlyList<string> Plan { get; internal set; } = Array.Empty<string>();
        public Dictionary<string,string> Reasons { get; } = new Dictionary<string,string>(StringComparer.Ordinal);
        public IReadOnlyList<string> Basis { get; internal set; } = Array.Empty<string>();
        public int Considered { get; internal set; }
    }
}
