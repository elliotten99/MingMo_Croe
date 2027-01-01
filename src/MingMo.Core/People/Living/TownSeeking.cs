using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.People.Agency.Living;

namespace MingMo.Core.People.Living
{
    internal sealed partial class Town
    {
        readonly List<(Inhabitant Person, long Destination)> departuresOnFoot =
            new List<(Inhabitant, long)>();
        readonly Dictionary<long, (long Player, long Destination)> walksByInput =
            new Dictionary<long, (long, long)>();
        long currentWalk;

        // The physical route is checked only after the person's choice.
        // A second possible remedy is not a reason to favour either one.
        bool ConsiderWalking(Inhabitant p, long now, Aim concern, bool canAsk)
        {
            if (!needs.TryGetValue(p.Id, out var need) || concern.Object != p.Id ||
                concern.Property != need.Property || !p.Body.CanWork || Busy(p, now)) return false;
            var options = p.Mind.Destinations(now, p.Place, concern);
            if (options.Count == 0) return false;
            if (!canAsk && options.Count == 1) departuresOnFoot.Add((p, options.Single()));
            return true;
        }

        void DepartOnFoot(long now)
        {
            foreach (var choice in departuresOnFoot) StartWalking(choice.Person, now, choice.Destination);
            departuresOnFoot.Clear();
        }

        void OnArrival(Inhabitant person, long now)
        {
            // Observe familiar objects again. Neither an old impression
            // nor the host's list of all objects is a current observation.
            inspections.Add(() =>
            {
                string sense = needs.TryGetValue(person.Id, out var need) ? need.Property : null;
                foreach (long obj in person.Mind.FamiliarObjects(sense)) LookAt(person, obj, now);
            });
        }

        void LookAt(Inhabitant p, long obj, long now)
        {
            if (p.Away || p.Blind || p.Body?.Alive == false ||
                !sites.TryGetValue(obj, out long place) || p.Place != place) return;
            p.Watched.Add(obj);
            foreach (var pair in contacts)
                if ((pair.Key.A == obj || pair.Key.B == obj) &&
                    p.Watched.Contains(pair.Key.A) && p.Watched.Contains(pair.Key.B))
                    p.Mind.NoticeContact(pair.Key.A, pair.Key.B, pair.Value);
            foreach (var q in Quantities.Where(x => x.Key.Object == obj))
                Notice(p, q.Key, q.Value, inspected: true, at: now);
        }

        internal bool BeginWalk(long now, long input, long player, long destination)
        {
            if (input <= 0 || searches.ContainsKey(input) || actions.ContainsKey(input) || requests.ContainsKey(input)) return false;
            if (walksByInput.TryGetValue(input, out var old))
                return old == (player, destination);
            if (!people.TryGetValue(player, out var p) || !p.Player || pendingAction != null ||
                !StartWalking(p, now, destination)) return false;
            walksByInput.Add(input, (player, destination));
            currentWalk = input;
            History.Walk(now, input, player, destination);
            return true;
        }

        bool WithdrawWalk(long now, long input, long player)
        {
            if (walksByInput[input].Player != player) return false;
            if (withdrawn.Contains(input)) return true;
            if (input != currentWalk || !StopWalking(people[player], now)) return false;
            if (needs.TryGetValue(player, out var need)) need.Sense(now);
            History.Withdraw(now, input, player);
            withdrawn.Add(input);
            return true;
        }
    }
}
