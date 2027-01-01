using System;
using System.Collections.Generic;

namespace MingMo.Core.People.Living
{
    internal sealed partial class Town
    {
        // Each temporary change expires on its own clock. References are
        // scoped to this incarnation of the property: an absolute replacement
        // cannot inherit a pending expiry even if it later looks identical.
        readonly Dictionary<(long, string), LinkedList<long>> temporary =
            new Dictionary<(long, string), LinkedList<long>>();
        readonly Dictionary<long, List<((long Object, string Property) Key, LinkedListNode<long> Change)>> lapses =
            new Dictionary<long, List<((long, string), LinkedListNode<long>)>>();
        readonly Dictionary<(long Object, string Property), long> expired =
            new Dictionary<(long, string), long>();

        void ApplyDuration(long now, long? seconds, (long, string) key, long delta)
        {
            // The inverse of an actual change undoes the outstanding part
            // before adding anything new. Writes on this object are ordered
            // by actual possession and completion, never by actor id.
            if (temporary.TryGetValue(key, out var stack))
            {
                while (stack.Count != 0 && delta != 0 && (stack.Last.Value > 0) != (delta > 0))
                {
                    long amount = Math.Min(Math.Abs(delta), Math.Abs(stack.Last.Value));
                    long offset = delta > 0 ? amount : -amount;
                    stack.Last.Value += offset;
                    delta -= offset;
                    if (stack.Last.Value == 0) stack.RemoveLast();
                }
                if (stack.Count == 0) temporary.Remove(key);
            }
            if (!seconds.HasValue || delta == 0 || seconds.Value > long.MaxValue - now) return;
            long at = now + seconds.Value;
            if (!lapses.TryGetValue(at, out var batch))
            {
                lapses.Add(at, batch = new List<((long, string), LinkedListNode<long>)>());
                Schedule(at, () => { });
            }
            if (!temporary.TryGetValue(key, out stack)) temporary.Add(key, stack = new LinkedList<long>());
            batch.Add((key, stack.AddLast(delta)));
        }

        void Expire(long now)
        {
            if (!lapses.TryGetValue(now, out var batch)) return;
            foreach (var item in batch)
            {
                if (!temporary.TryGetValue(item.Key, out var stack) || item.Change.List != stack) continue;
                stack.Remove(item.Change);
                if (stack.Count == 0) temporary.Remove(item.Key);
                long amount = checked(Quantities[item.Key] - item.Change.Value);
                SetQuantity(item.Key.Object, item.Key.Property, amount, replace: false);
                MarkInterference(item.Key.Object, item.Key.Property);
                expired[item.Key] = amount;
            }
            lapses.Remove(now);
        }

        readonly List<Work> completed = new List<Work>();

        // Receipts retain the irreversible operation. An observer sees its
        // physical result after any simultaneous loss of an older part, and
        // does not learn a later hidden replacement at this cut.
        void ReportCompletedWork(long now)
        {
            foreach (var work in completed)
            {
                var actor = people[work.Actor];
                ObserveResult(work, now);
                foreach (var c in work.Rule.Changes)
                {
                    var key = (c.Object, c.Property);
                    expired.Remove(key);
                    foreach (var witness in people.Values)
                    {
                        long after = Quantities[key];
                        if (witness == actor)
                        {
                            Notice(actor, key, after, own: work.Proposal, at: now, source: work.Id);
                            continue;
                        }
                        if (!witness.Watched.Contains(c.Object) || !Meets(witness, actor) ||
                            witness.Body?.Alive == false) continue;

                        // The witness knows their last impression and the visible
                        // result, not the operation, its inputs or anyone's plans.
                        var language = witness.Mind.Language;
                        foreach (string meaning in witness.Mind.ObservedEffects(c.Object, c.Property, after))
                        {
                            if (witness.Player)
                                witness.Seen.Add(FormattableString.Invariant($"saw/{actor.Id}/{c.Object}/{meaning}"));
                            raised.Remove((witness.Id, c.Object, meaning));
                            language.WitnessAbility(actor.Id, c.Object, meaning);
                            witness.Mind.WitnessService(work.Id, now, actor.Id, c.Object, meaning);
                        }
                        witness.Mind.SawSupply(witness.Work?.Proposal, c.Object, c.Property, after);
                        if (transfers.TryGetValue(work.Kind, out var transfer) && transfer.Payee == witness.Id &&
                            transfer.ToObject == c.Object && transfer.Property == c.Property)
                            witness.Mind.SawIncome(actor.Id, c.Object, c.Property, after, now);
                        if (work.Began == work.From &&
                            work.WatchingEffects?.ContainsKey((witness, c.Object, c.Property)) == true)
                            witness.Mind.WitnessRenewal(now, c.Object, c.Property, after, now - work.From);
                        Notice(witness, key, after, at: now, source: work.Id);
                    }
                }
            }
            // A peer may have met the same need at this instant. Give each
            // person the whole visible cut before assessing their own effort.
            foreach (var work in completed)
            {
                var actor = people[work.Actor];
                ObserveTest(work, actor, now);
                actor.Mind.CheckImitation(work.Proposal);
                CheckUndertakings(now, work, actor);
                RecordPayment(work, now);
                actor.Mind.Feedback(work.Proposal, work.Id, (now - 1) / World.SecondsPerDay, actor.Place, true, now,
                    helpNoticed: work.HelpNoticed);
            }
            completed.Clear();
        }

        void RevealExpiries(long now)
        {
            foreach (var pair in expired)
            {
                // A replacement at this cut did not leave a visible gap.
                if (Quantities[pair.Key] != pair.Value) continue;
                foreach (var witness in people.Values)
                    if (witness.Watched.Contains(pair.Key.Object) && !witness.Away &&
                        !witness.Blind && witness.Body?.Alive != false)
                        Notice(witness, pair.Key, pair.Value, at: now);
            }
            expired.Clear();
        }
    }
}
