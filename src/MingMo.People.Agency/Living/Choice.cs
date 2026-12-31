using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    // One actual act, including preparations shared by several ends.
    public sealed class Offer
    {
        public long Key { get; }
        public long Seconds { get; }
        public long Until { get; }
        public IReadOnlyList<long> After { get; }

        public bool Started { get; }

        public Offer(long key, long seconds, long until, params long[] after)
            : this(key, seconds, until, false, after) { }

        public Offer(long key, long seconds, long until, bool started, params long[] after)
        {
            if (seconds <= 0) throw new ArgumentOutOfRangeException(nameof(seconds));
            Started = started;
            Key = key;
            Seconds = seconds;
            Until = until;
            After = Array.AsReadOnly(after.Distinct().ToArray());
        }
    }

    // A personal receipt, as visible at the decision cut. References in
    // the argument graph carry no authority on their own.
    public sealed class ChoiceEvidence
    {
        public long Id { get; }
        public long Actor { get; }
        public long First { get; }
        public long Other { get; }
        public long From { get; }
        public long Until { get; }
        public bool Concede { get; }
        public bool Recognized { get; }
        public bool Revoked { get; }
        public (long Object, string Property, long Min, long Max)? Condition { get; private set; }

        public ChoiceEvidence When(long obj, string property, long min, long max = long.MaxValue)
        {
            Operation.Key(obj, property);
            if (min < 0 || min > max || Condition.HasValue) throw new ArgumentException();
            return new ChoiceEvidence(Id, Actor, First, Other, From, Until, Concede, Recognized, Revoked)
                { Condition = (obj, property, min, max) };
        }

        public ChoiceEvidence(long id, long actor, long first, long other, long from, long until,
            bool concede = false, bool recognized = true, bool revoked = false)
        {
            Id = id;
            Actor = actor;
            First = first;
            Other = other;
            From = from;
            Until = until;
            Concede = concede;
            Recognized = recognized;
            Revoked = revoked;
        }

        internal bool Applies(long now, Ground claim, IReadOnlyDictionary<(long, string), long> seen)
        {
            if (Id <= 0 || !Recognized || Revoked || From > now || now > Until ||
                First != claim.First || Other != claim.Other || Concede != claim.Concede) return false;
            if (!Condition.HasValue) return true;
            var c = Condition.Value;
            return seen != null && seen.TryGetValue((c.Object, c.Property), out long value) &&
                c.Min <= value && value <= c.Max;
        }
    }

    public sealed class Ground
    {
        public long Id { get; }
        public long Actor { get; }
        public long First { get; }
        public long Other { get; }
        public long Evidence { get; }
        public bool Concede { get; }
        public IReadOnlyList<long> Attacks { get; }

        public IReadOnlyList<long> Requires { get; private set; } = Array.Empty<long>();
        public bool IsFatal { get; private set; }

        public Ground DependingOn(params long[] ids) =>
            new Ground(Id, Actor, First, Other, Evidence, Concede, Attacks.ToArray())
            { Requires = Array.AsReadOnly(ids.Distinct().ToArray()), IsFatal = IsFatal };

        public Ground Fatal() =>
            new Ground(Id, Actor, First, Other, Evidence, Concede, Attacks.ToArray())
            { Requires = Requires, IsFatal = true };

        public Ground(long id, long actor, long first, long other, long evidence,
            bool concede = false, params long[] attacks)
        {
            Id = id;
            Actor = actor;
            First = first;
            Other = other;
            Evidence = evidence;
            Concede = concede;
            Attacks = Array.AsReadOnly(attacks.Distinct().ToArray());
        }
    }

    public enum Standing { Unresolved, Defeated, Supported }

    public sealed class Verdict
    {
        public long? First { get; }
        public string Reason { get; }
        public IReadOnlyList<long> AtRisk { get; }
        public IReadOnlyDictionary<long, Standing> Grounds { get; }

        internal Verdict(long? first, string reason, IEnumerable<long> risk, Dictionary<long, Standing> grounds)
        {
            First = first;
            Reason = reason;
            AtRisk = Array.AsReadOnly(risk.ToArray());
            Grounds = new System.Collections.ObjectModel.ReadOnlyDictionary<long, Standing>(grounds);
        }
    }

    public static class Choice
    {
        // An unopposed personal ground can defeat a challenge. A cycle without
        // an independent defence stays unresolved, even if it has more voices.
        static Dictionary<long, Standing> Resolve(Ground[] reasons, long now,
            IEnumerable<ChoiceEvidence> evidence, IReadOnlyDictionary<(long, string), long> seen)
        {
            var receipts = evidence.GroupBy(e => e.Id).Where(g => g.Count() == 1)
                .ToDictionary(g => g.Key, g => g.Single());
            var nodes = reasons.ToDictionary(r => r.Id);
            var state = reasons.ToDictionary(r => r.Id, r => Standing.Unresolved);
            var dependents = reasons.SelectMany(r => r.Requires.Select(id => (source: id, target: r.Id)))
                .ToLookup(edge => edge.source, edge => edge.target);
            var pending = reasons.ToDictionary(r => r.Id, r => r.Requires.Count);
            foreach (var r in reasons)
                foreach (long target in r.Attacks)
                    if (nodes.ContainsKey(target)) pending[target]++;

            var ready = new Queue<long>();
            void Set(long id, Standing value)
            {
                state[id] = value;
                ready.Enqueue(id);
            }

            foreach (var r in reasons)
            {
                // A derived reason may lack its own receipt. An explicit
                // willingness to lose a particular opportunity may not.
                bool rooted = r.Evidence == 0
                    ? r.Requires.Count > 0 && !r.Concede
                    : receipts.TryGetValue(r.Evidence, out var receipt) && receipt.Applies(now, r, seen);
                if (!rooted || r.Requires.Any(id => !nodes.ContainsKey(id)))
                    Set(r.Id, Standing.Defeated);
                else if (pending[r.Id] == 0)
                    Set(r.Id, Standing.Supported);
            }

            // Each settled node emits once. Edges remaining in a cycle carry
            // no proof; rebuilding for each cut removes obsolete defences.
            void Notify(long target, bool defeats)
            {
                if (!state.TryGetValue(target, out var old) || old != Standing.Unresolved) return;
                if (defeats) Set(target, Standing.Defeated);
                else if (--pending[target] == 0) Set(target, Standing.Supported);
            }

            while (ready.Count > 0)
            {
                long id = ready.Dequeue();
                bool supported = state[id] == Standing.Supported;
                foreach (var target in dependents[id]) Notify(target, !supported);
                foreach (var target in nodes[id].Attacks) Notify(target, supported);
            }
            return state;
        }

        // A single uninterrupted resource. At the back of the remaining
        // interval any sink that meets its deadline can be placed last:
        // moving it there only makes the other acts earlier. This witnesses
        // feasibility, never a preference between first acts.
        static bool Fits(long now, Offer first, IEnumerable<Offer> group)
        {
            var tail = group.ToDictionary(x => x.Key);
            if (first.After.Count != 0 || first.Until < now || first.Seconds > first.Until - now)
                return false;
            long end = now;
            foreach (var act in tail.Values)
            {
                if (act.Seconds > long.MaxValue - end || act.After.Any(id => !tail.ContainsKey(id)))
                    return false;
                end += act.Seconds;
            }
            tail.Remove(first.Key);
            var children = tail.Values.SelectMany(x => x.After).ToLookup(id => id);
            var counts = tail.Keys.ToDictionary(id => id, id => children[id].Count());
            var ready = new HashSet<long>(counts.Keys.Where(id => counts[id] == 0));
            while (tail.Count > 0)
            {
                var last = ready.Select(id => tail[id]).FirstOrDefault(x => x.Until >= end);
                if (last == null) return false;
                end -= last.Seconds;
                tail.Remove(last.Key);
                ready.Remove(last.Key);
                foreach (long id in last.After)
                    if (id != first.Key && --counts[id] == 0) ready.Add(id);
            }
            return true;
        }

        public static Verdict Decide(long now, IEnumerable<Offer> offers,
            IEnumerable<Ground> reasons = null, long actor = 0, IEnumerable<ChoiceEvidence> evidence = null,
            bool alternatives = false, IReadOnlyDictionary<(long, string), long> seen = null) =>
            DecideCore(now, offers, reasons, actor, evidence, alternatives, seen, null);

        internal static Verdict DecideCore(long now, IEnumerable<Offer> offers,
            IEnumerable<Ground> reasons, long actor, IEnumerable<ChoiceEvidence> evidence,
            bool alternatives, IReadOnlyDictionary<(long, string), long> seen,
            Func<Offer, HashSet<long>, bool> fitsRoutes)
        {
            if (now < 0) throw new ArgumentOutOfRangeException(nameof(now));
            var all = offers.ToDictionary(x => x.Key);
            var mine = (reasons ?? Array.Empty<Ground>()).Where(r => r.Actor == actor).ToArray();
            var state = Resolve(mine, now, (evidence ?? Array.Empty<ChoiceEvidence>()).Where(e => e.Actor == actor), seen);
            Verdict Hold(string why) => new Verdict(null, why, Array.Empty<long>(), state);
            if (all.Count == 0) return Hold("no_offer");
            if (all.Values.Any(x => x.After.Any(id => !all.ContainsKey(id))))
                return Hold("unknown_preparation");
            var possible = all.Values.Where(x => x.After.Count == 0 && x.Until >= now &&
                x.Seconds <= x.Until - now).ToArray();
            if (possible.Length == 0) return Hold("no_available_start");

            // Several openings toward the same end are substitutes. Taking
            // one of them need not leave time for all the other methods.
            if (alternatives && all.Values.Any(x => x.After.Count != 0))
                throw new ArgumentException("Supply whole routes as alternatives");
            var starts = alternatives ? possible : possible.Where(x =>
                fitsRoutes?.Invoke(x, null) ?? Fits(now, x, all.Values)).ToArray();
            var risk = new Dictionary<long, long[]>();
            if (starts.Length == 0)
            {
                foreach (var head in possible)
                {
                    // A waiver names the exact pair. Never silently drop an
                    // unwaived end or a preparation still needed elsewhere.
                    var waived = new HashSet<long>(mine.Where(r => r.First == head.Key && r.Concede
                        && r.Other != head.Key && state[r.Id] == Standing.Supported).Select(r => r.Other));
                    var keep = new HashSet<long>(all.Keys.Where(k => !waived.Contains(k)));
                    var pending = new Stack<long>(keep);
                    while (pending.Count > 0)
                        foreach (var id in all[pending.Pop()].After)
                            if (keep.Add(id)) pending.Push(id);
                    if (fitsRoutes?.Invoke(head, keep) ?? Fits(now, head, keep.Select(k => all[k])))
                        risk.Add(head.Key, all.Keys.Where(k => !keep.Contains(k)).ToArray());
                }
                starts = possible.Where(x => risk.ContainsKey(x.Key)).ToArray();
                if (starts.Length == 0) return Hold("no_joint_window");
            }

            var candidates = starts.Where(x => !mine.Any(r => r.Other == x.Key && r.First != x.Key
                && all.ContainsKey(r.First) && (state[r.Id] == Standing.Supported ||
                    (r.IsFatal && state[r.Id] == Standing.Unresolved)))).ToArray();
            if (candidates.Length == 0) return Hold("objection");
            if (candidates.Length > 1)
            {
                var ongoing = candidates.Where(x => x.Started).ToArray();
                if (ongoing.Length != 1) return Hold("undetermined");
                candidates = ongoing;
            }
            var chosen = candidates.Single();
            return risk.TryGetValue(chosen.Key, out var exposed)
                ? new Verdict(chosen.Key, "accepted_risk", exposed, state)
                : new Verdict(chosen.Key, "preserved", Array.Empty<long>(), state);
        }
    }
}
