using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core.People.Agency
{
    public sealed class LifeDecision
    {
        internal LifeDecision(string reason, string first = null, int delay = 0,
            bool deferred = false, bool idle = false, IEnumerable<string> forgone = null)
        {
            First = first;
            Reason = reason;
            Delay = delay;
            ActiveDeferral = deferred;
            MechanicalIdle = idle;
            Forgone = Array.AsReadOnly((forgone ?? Array.Empty<string>()).OrderBy(x => x, StringComparer.Ordinal).ToArray());
        }

        public string First { get; }
        public string Reason { get; }
        public int Delay { get; }
        public bool ActiveDeferral { get; }
        public bool MechanicalIdle { get; }
        // Only the windows that this first step itself would close.
        public IReadOnlyList<string> Forgone { get; }
    }

    // One person's current matters. Only the first act is proposed: after the
    // world responds the caller supplies the real time and remaining work again.
    public sealed class LifeChoice
    {
        private readonly Dictionary<string, (int until, string reason)> holds =
            new Dictionary<string, (int, string)>();
        private readonly HashSet<(string yielding, string first, string objection, string condition)> exceptions =
            new HashSet<(string, string, string, string)>();
        private readonly HashSet<(string goal, string condition, string experience)> memories =
            new HashSet<(string, string, string)>();

        private static void Require(params string[] facts)
        {
            if (facts.Any(string.IsNullOrWhiteSpace)) throw new ArgumentException("Missing personal basis.");
        }

        public void Endorse(string yielding, string first, string objection, string condition)
        {
            Require(yielding, first, objection, condition);
            if (yielding == first) throw new ArgumentException("A matter cannot yield to itself.");
            exceptions.Add((yielding, first, objection, condition));
        }

        public void Defer(string goal, int until, string reason)
        {
            Require(goal, reason);
            holds[goal] = (until, reason);
        }

        public void Remember(string goal, string condition, string experience)
        {
            Require(goal, condition, experience);
            memories.Add((goal, condition, experience));
        }

        public LifeDecision Decide(int now, IEnumerable<TimedConcern> options, params string[] witnessed)
        {
            var all = options.ToArray();
            if (all.Select(x => x.Goal).Distinct().Count() != all.Length)
                throw new ArgumentException("Expected distinct goals.");
            var open = all.Where(x => x.Fits(now)).ToArray();
            if (open.Length == 0) return new LifeDecision("no_open_window", delay: 1);
            var seen = new HashSet<string>(witnessed ?? Array.Empty<string>());
            int Release(TimedConcern x) => holds.TryGetValue(x.Goal, out var hold) ? hold.until : now;
            bool Accepted(TimedConcern later, TimedConcern first, string reason) =>
                seen.Any(c => exceptions.Contains((later.Goal, first.Goal, reason, c)));

            // Check the whole continuation, not just pairs. The search stops at
            // any witness of feasibility; its traversal never chooses the actor's first act.
            bool CanStart(int time, TimedConcern[] remaining, TimedConcern first, bool allowLoss)
            {
                if (Release(first) > time || !first.Fits(time)) return false;
                int finish = time + first.Duration;
                var tail = new List<TimedConcern>();
                foreach (var other in remaining)
                {
                    if (other == first) continue;
                    if (other.Objection != null && !Accepted(other, first, other.Objection)) return false;
                    if (other.Fits(finish)) tail.Add(other);
                    else if (!allowLoss || !Accepted(other, first, Deliberation.Missed)) return false;
                }
                return CanFinish(finish, tail.ToArray(), allowLoss);
            }

            var known = new Dictionary<(int, bool, string), bool>();
            bool CanFinish(int time, TimedConcern[] remaining, bool allowLoss)
            {
                if (remaining.Length == 0) return true;
                var key = (time, allowLoss, string.Join(",", remaining.Select(x => Array.IndexOf(open, x))));
                if (known.TryGetValue(key, out bool answer)) return answer;
                int next = remaining.Select(Release).Where(t => t > time).DefaultIfEmpty(time).Min();
                return known[key] = remaining.Any(x => CanStart(time, remaining, x, allowLoss))
                    || (next > time && remaining.All(x => x.Fits(next)) && CanFinish(next, remaining, allowLoss));
            }

            bool preserve = CanFinish(now, open, false);
            var starts = open.Where(x => CanStart(now, open, x, !preserve)).ToArray();
            if (starts.Length == 0)
            {
                var waiting = open.Where(x => Release(x) > now).ToArray();
                if (waiting.Length > 0 && (waiting.Length == open.Length || CanFinish(now, open, true)))
                {
                    int until = waiting.Min(Release);
                    var reasons = waiting.Where(x => Release(x) == until).Select(x => holds[x.Goal].reason);
                    return new LifeDecision("deferred:" + string.Join("/", reasons.Distinct().OrderBy(x => x, StringComparer.Ordinal)),
                        delay: until - now, deferred: true);
                }
                return new LifeDecision("unresolved_objections", delay: 1);
            }

            string reason = preserve ? "preserve_windows" : "accepted_loss";
            if (starts.Length > 1)
            {
                var grounded = starts.Where(x => memories.Any(m => m.goal == x.Goal && seen.Contains(m.condition))).ToArray();
                if (grounded.Length != 1) return new LifeDecision("undetermined_order", delay: 1, idle: true);
                starts = grounded;
                reason = "personal_experience";
            }
            var action = starts.Single();
            return new LifeDecision(reason, action.Goal,
                forgone: open.Where(x => x != action && !x.Fits(now + action.Duration)).Select(x => x.Goal));
        }
    }
}
