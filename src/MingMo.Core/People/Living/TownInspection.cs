using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core.People.Living
{
    public enum InspectionResult { Seen, NotFound, Interrupted, Withdrawn }

    public sealed partial class TownAudit
    {
        public IReadOnlyList<(long Person, long Object, long From, long Until, InspectionResult Outcome)>
            Inspections => town.Inspections.ToArray();
    }

    internal sealed partial class Town
    {
        const long InspectionSeconds = 3;
        internal readonly List<(long Person, long Object, long From, long Until, InspectionResult Outcome)>
            Inspections = new List<(long, long, long, long, InspectionResult)>();
        readonly Dictionary<long, (long Player, long Object)> searches = new Dictionary<long, (long, long)>();
        readonly HashSet<(long Person, long Place, long Object)> searched = new HashSet<(long, long, long)>();

        internal IReadOnlyList<long> PlayerObjects() => Controller.Mind.InspectableObjects(
            needs.TryGetValue(Controller.Id, out var need) ? need.Property : null);

        internal bool Inspect(long now, long input, long player, long obj)
        {
            if (input <= 0 || walksByInput.ContainsKey(input) || requests.ContainsKey(input) ||
                actions.ContainsKey(input)) return false;
            if (searches.TryGetValue(input, out var old)) return old == (player, obj);
            if (!people.TryGetValue(player, out var p) || !p.Player || pendingAction != null ||
                !CanInspect(p, now) || !PlayerObjects().Contains(obj)) return false;
            p.Looking = (obj, now, input);
            searches.Add(input, (player, obj));
            History.Inspect(now, input, player, obj);
            return true;
        }

        bool CanInspect(Inhabitant p, long now) => !p.Away && !p.Blind && p.Body?.CanWork != false &&
            !Busy(p, now) && p.Work == null && !Speaking(p.Id) && now <= long.MaxValue - InspectionSeconds;

        bool StopInspection(long now, long input, long player)
        {
            if (searches[input].Player != player) return false;
            if (withdrawn.Contains(input)) return true;
            var p = people[player];
            if (p.Looking?.Input != input) return false;
            FinishInspection(p, now, InspectionResult.Withdrawn);
            History.Withdraw(now, input, player);
            withdrawn.Add(input);
            return true;
        }

        void FinishInspection(Inhabitant p, long now, InspectionResult result)
        {
            var look = p.Looking.Value;
            p.Looking = null;
            p.Dirty = true;
            if (result == InspectionResult.Seen)
            {
                // The search may fail. A name learned in a method does not
                // establish the thing's presence, contents or suitability.
                if (!p.Player)
                {
                    searched.Add((p.Id, p.Place, look.Object));
                    attemptedReview.Add((p.Id, p.Place, look.Object));
                    p.Mind.RememberReview(look.Object, now);
                }
                if (!sites.TryGetValue(look.Object, out long place) || p.Place != place)
                {
                    result = InspectionResult.NotFound;
                    p.Seen.Add(FormattableString.Invariant($"not_found/{look.Object}"));
                }
                else LookAt(p, look.Object, now);
            }
            Inspections.Add((p.Id, look.Object, look.From, now, result));
        }

        void InspectAtBoundary(long now)
        {
            foreach (var p in people.Values)
            {
                if (!p.Looking.HasValue) continue;
                if (p.Away || p.Body?.Alive == false)
                    FinishInspection(p, now, InspectionResult.Interrupted);
                else if (now - p.Looking.Value.From == InspectionSeconds)
                    FinishInspection(p, now, InspectionResult.Seen);
                else if (p.Body?.CanWork == false || p.Occupied.Any(s => s.From <= now && now < s.Until))
                    FinishInspection(p, now, InspectionResult.Interrupted);
            }
        }
    }
}
