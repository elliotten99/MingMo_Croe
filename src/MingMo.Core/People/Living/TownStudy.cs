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

        bool Attentive(Inhabitant observer, Work work, long now) =>
            Meets(observer, people[work.Actor]) && observer.Body?.Alive != false &&
            observer.Work == null && !Busy(observer, now) && !Speaking(observer.Id);

        bool Watching(Inhabitant observer, Work work, long now) =>
            Attentive(observer, work, now) && work.Participants.All(observer.Watched.Contains);

        // Only after every claim has settled can we tell who is occupied.
        // A person arriving later may see the outcome but missed the opening.
        void BeginObservation(Work work, long now)
        {
            if (work.Denied.HasValue || work.End - now != work.Rule.Seconds) return;
            // Seeing a change on one watched object does not require seeing
            // the other person's supplies, or permit copying the operation.
            foreach (var observer in people.Values)
            {
                if (observer.Id == work.Actor || observer.Blind || !observer.Mind.TracksEffects ||
                    !Attentive(observer, work, now)) continue;
                foreach (var c in work.Rule.Changes)
                    if (observer.Watched.Contains(c.Object) &&
                        observer.Mind.MatchesSight(c.Object, c.Property, Quantities[(c.Object, c.Property)]))
                        (work.WatchingEffects ??= new Dictionary<(Inhabitant, long, string), long>())
                            .Add((observer, c.Object, c.Property), Quantities[(c.Object, c.Property)]);
            }
            if (!motions.ContainsKey(work.Kind)) return;
            var actor = people[work.Actor];
            var probe = work.Proposal.Probe;
            var parts = work.Participants.ToHashSet();
            var fields = Quantities.Where(q => parts.Contains(q.Key.Object)).ToArray();
            foreach (var observer in people.Values)
            {
                if (observer.Blind || (observer == actor
                    ? !parts.All(actor.Watched.Contains) : !Watching(observer, work, now))) continue;
                // Freeze each person's own readings. A later look may supply
                // a result but can never reconstruct the start of a trial.
                var opening = fields.Where(q => observer.Mind.MatchesSight(q.Key.Object, q.Key.Property, q.Value))
                    .ToDictionary(q => q.Key, q => q.Value);
                if (!work.Rule.Changes.All(c => opening.ContainsKey((c.Object, c.Property)))) continue;
                if (observer == actor && probe != null &&
                    (!opening.TryGetValue((probe.Object, probe.Property), out long initial) ||
                        initial != probe.Before)) continue;
                work.Openings ??= new Dictionary<Inhabitant, Dictionary<(long, string), long>>();
                work.Openings.Add(observer, opening);
            }
        }

        void ContinueObservations(long now)
        {
            foreach (var actor in people.Values)
            {
                var work = actor.Work;
                // Only a change to the observed property can spoil this
                // reading. Unseen changes to the worker's inputs cannot.
                if (work?.WatchingEffects != null)
                    foreach (var w in work.WatchingEffects.Keys.ToArray())
                        if (w.Observer.Blind || !w.Observer.Watched.Contains(w.Object) ||
                            !Attentive(w.Observer, work, now) ||
                            Quantities[(w.Object, w.Property)] != work.WatchingEffects[w])
                            work.WatchingEffects.Remove(w);
                if (work?.Openings == null) continue;
                foreach (var observer in work.Openings.Keys.ToArray())
                    if (observer != actor && !Watching(observer, work, now)) work.Openings.Remove(observer);
            }
        }

        void ObserveResult(Work work, long now)
        {
            if (work.Openings == null || work.Replaced) return;
            foreach (var entry in work.Openings)
            {
                var observer = entry.Key;
                if (observer.Id == work.Actor || observer.Body?.Alive == false || observer.Blind) continue;
                var visible = work.Rule.Changes.Select(c => (c.Object, c.Property,
                    Before: entry.Value[(c.Object, c.Property)], After: Quantities[(c.Object, c.Property)])).ToArray();
                var handle = observer.Mind.ObserveMotion(work.Id, motions[work.Kind], now - work.From,
                    visible, entry.Value);
                if (handle.HasValue) imitations[(observer.Id, handle.Value)] = work.Process;
            }
        }
    }
}
