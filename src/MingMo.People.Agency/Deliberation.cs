using System;
using System.Collections.Generic;

namespace MingMo.Core.People.Agency
{
    // Duration is the current estimate for all remaining steps. Due is inclusive.
    public sealed class TimedConcern
    {
        public TimedConcern(string goal, int duration, int due, bool feasible = true, string objection = null)
        {
            if (string.IsNullOrWhiteSpace(goal)) throw new ArgumentException(nameof(goal));
            if (duration < 0 || (feasible && duration == 0)) throw new ArgumentOutOfRangeException(nameof(duration));
            if (objection != null && (string.IsNullOrWhiteSpace(objection) || objection == Deliberation.Missed))
                throw new ArgumentException(nameof(objection));
            Goal = goal;
            Duration = duration;
            Due = due;
            Feasible = feasible;
            Objection = objection;
        }

        public string Goal { get; }
        public int Duration { get; }
        public int Due { get; }
        public bool Feasible { get; }
        // A reason this person objects to postponing this matter even if it would still fit.
        public string Objection { get; }

        internal bool Fits(long start) => Feasible && start + Duration <= Due;
    }

    public sealed class OrderReview
    {
        internal OrderReview(string first, string deferred, bool fits, bool acceptsDelay, bool acceptsLoss)
        {
            First = first;
            Deferred = deferred;
            BothFit = fits;
            AcceptsDelay = acceptsDelay;
            AcceptsLoss = acceptsLoss;
        }

        public string First { get; }
        public string Deferred { get; }
        public bool BothFit { get; }
        public bool AcceptsDelay { get; }
        public bool AcceptsLoss { get; }
        public bool Allowed => AcceptsDelay && (BothFit || AcceptsLoss);
    }

    public sealed class Decision
    {
        internal Decision(string first, string second, string reason, OrderReview forward = null, OrderReview reverse = null)
        {
            First = first;
            Second = second;
            Reason = reason;
            Forward = forward;
            Reverse = reverse;
        }

        public string First { get; }
        public string Second { get; }
        public int Delay => First == null ? 1 : 0;
        public string Reason { get; }
        public OrderReview Forward { get; }
        public OrderReview Reverse { get; }
    }

    // Owned by one person. A concession removes a particular veto, never dictates a choice.
    public sealed class Deliberation
    {
        public const string Missed = "missed_window";
        private readonly HashSet<(string yielding, string first, string objection, string condition)> concessions =
            new HashSet<(string, string, string, string)>();

        public void Endorse(string yieldingGoal, string firstGoal, string objection, string condition)
        {
            if (string.IsNullOrWhiteSpace(yieldingGoal) || string.IsNullOrWhiteSpace(firstGoal) ||
                yieldingGoal == firstGoal || string.IsNullOrWhiteSpace(objection) || string.IsNullOrWhiteSpace(condition))
                throw new ArgumentException("A concession requires two distinct goals, a reason and a condition.");
            concessions.Add((yieldingGoal, firstGoal, objection, condition));
        }

        public Decision Decide(int now, TimedConcern a, TimedConcern b, params string[] witnessedConditions)
        {
            if (a != null && a.Goal == b?.Goal) throw new ArgumentException("Expected distinct matters.");
            bool canA = a?.Fits(now) == true;
            bool canB = b?.Fits(now) == true;
            if (!canA && !canB) return new Decision(null, null, "no_open_window");
            if (canA != canB) return new Decision((canA ? a : b).Goal, null, "only_feasible");

            OrderReview Review(TimedConcern first, TimedConcern later)
            {
                bool Consented(string reason) => Array.Exists(witnessedConditions ?? Array.Empty<string>(),
                    condition => concessions.Contains((later.Goal, first.Goal, reason, condition)));
                bool fits = later.Fits((long)now + first.Duration);
                return new OrderReview(first.Goal, later.Goal, fits,
                    later.Objection == null || Consented(later.Objection), !fits && Consented(Missed));
            }

            var ab = Review(a, b);
            var ba = Review(b, a);
            if (ab.Allowed == ba.Allowed)
                return new Decision(null, null, ab.Allowed ? "undetermined_order" : "unresolved_objections", ab, ba);

            var chosen = ab.Allowed ? ab : ba;
            return new Decision(chosen.First, chosen.BothFit ? chosen.Deferred : null,
                chosen.BothFit ? "only_admissible_order" : "accepted_loss", ab, ba);
        }
    }
}
