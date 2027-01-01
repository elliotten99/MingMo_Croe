using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.People.Agency.Living;

namespace MingMo.Core.People.Living
{
    public sealed partial class TownOpening
    {
        internal readonly Dictionary<long, string> Motions = new Dictionary<long, string>();

        // A public description of a visible movement. Names no learners,
        // conditions, motives, effects or guaranteed outcomes.
        public void DescribeMotion(long operation, string movement)
        {
            if (operation <= 0 || string.IsNullOrWhiteSpace(movement))
                throw new ArgumentException("Expected a visible movement");
            Motions.Add(operation, movement);
        }
    }

    internal sealed partial class Town
    {
        readonly Dictionary<long, string> motions = new Dictionary<long, string>();
        readonly Dictionary<(long Person, long Handle), Process> imitations =
            new Dictionary<(long, long), Process>();

        void RegisterMotions(TownOpening opening)
        {
            foreach (var pair in opening.Motions)
            {
                if (!patterns.ContainsKey(pair.Key) &&
                    (!rules.TryGetValue(pair.Key, out var process) || process.Recipient.HasValue))
                    throw new ArgumentException("Expected an observable external operation");
                motions.Add(pair.Key, pair.Value);
            }
        }

        bool Watching(Inhabitant observer, Work work, long now) =>
            Meets(observer, people[work.Actor]) && observer.Body?.Alive != false &&
            observer.Work == null && !Busy(observer, now) && !Speaking(observer.Id) &&
            work.Participants.All(observer.Watched.Contains);

        // Only after every claim has settled can we tell who is occupied.
        // A person arriving later may see the outcome but missed the opening.
        void BeginObservation(Work work, long now)
        {
            if (work.Denied.HasValue || work.End - now != work.Rule.Seconds ||
                !motions.ContainsKey(work.Kind)) return;
            var actor = people[work.Actor];
            var probe = work.Proposal.Probe;
            work.ObservedStart = !actor.Blind && work.Participants.All(actor.Watched.Contains) &&
                work.Rule.Changes.All(c => actor.Mind.MatchesSight(c.Object, c.Property,
                    Quantities[(c.Object, c.Property)])) &&
                (probe == null || Quantities.TryGetValue((probe.Object, probe.Property), out long initial) &&
                    initial == probe.Before && actor.Mind.MatchesSight(probe.Object, probe.Property, initial));
            foreach (var observer in people.Values)
            {
                if (!Watching(observer, work, now)) continue;
                (work.Observers ??= new List<Inhabitant>()).Add(observer);
                work.Opening ??= work.Rule.Changes.ToDictionary(c => (c.Object, c.Property),
                    c => Quantities[(c.Object, c.Property)]);
            }
        }

        void ContinueObservations(long now)
        {
            if (motions.Count == 0) return;
            foreach (var actor in people.Values)
            {
                var work = actor.Work;
                work?.Observers?.RemoveAll(p => !Watching(p, work, now));
            }
        }

        void ObserveResult(Work work, long now)
        {
            if (work.Observers == null || work.Replaced) return;
            var visible = work.Rule.Changes.Select(c => (c.Object, c.Property,
                Before: work.Opening[(c.Object, c.Property)], After: Quantities[(c.Object, c.Property)])).ToArray();
            foreach (var observer in work.Observers)
            {
                if (observer.Body?.Alive == false) continue;
                var handle = observer.Mind.ObserveMotion(work.Id, motions[work.Kind], now - work.From, visible);
                if (handle.HasValue) imitations[(observer.Id, handle.Value)] = work.Process;
            }
        }
    }
}
