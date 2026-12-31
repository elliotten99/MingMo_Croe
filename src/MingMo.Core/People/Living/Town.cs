using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.People.Agency.Living;

namespace MingMo.Core.People.Living
{
    public sealed class TownAudit
    {
        readonly Town town;
        internal TownAudit(Town town) { this.town = town; }
        public long Quantity(long obj, string property) => town.Quantities[(obj, property)];
        public long Worked(long person) => town.Person(person).Spent;
        public Body Condition(long person) => town.Person(person).Body;
        public IReadOnlyList<string> Witness(long person) => town.Person(person).Seen.ToArray();
        public IReadOnlyList<WorkReceipt> Receipts => town.Results.Values.ToArray();
        public IReadOnlyList<(long At, long Actor, Proposal Intent)> Proposals => town.Decisions.ToArray();
        public IReadOnlyList<Utterance> Spoken => town.Spoken.ToArray();
        public IReadOnlyList<long> Kept => town.Kept.ToArray();
        public WorkReceipt Retry(long attempt, long actor, long operation) =>
            town.Receipt(attempt, actor, operation) ?? throw new ArgumentException("Unknown segment");
    }

    internal sealed partial class Town
    {
        readonly Dictionary<long, Inhabitant> people = new Dictionary<long, Inhabitant>();
        readonly Dictionary<long, Process> rules;
        readonly Dictionary<long, long> sites;
        readonly (long Person, long Operation, long From, long Until)[] permits;
        readonly SortedDictionary<long, List<Action>> arrivals = new SortedDictionary<long, List<Action>>();
        readonly Dictionary<long, (long Operation, long Seconds)> partial =
            new Dictionary<long, (long, long)>();
        internal readonly Dictionary<(long Object, string Property), long> Quantities;
        internal readonly Dictionary<long, WorkReceipt> Results = new Dictionary<long, WorkReceipt>();
        internal readonly List<(long At, long Actor, Proposal Intent)> Decisions =
            new List<(long, long, Proposal)>();
        long nextAttempt, prepared, start;

        internal Inhabitant Person(long person) => people[person];
        internal IReadOnlyList<string> PlayerPage() => people.Values.Single(x => x.Player).Seen.ToArray();
        internal bool ClosingAt(long instant) => prepared == instant;

        internal Town(TownOpening input)
        {
            Quantities = input.Quantities.ToDictionary(x => x.Key, x => x.Value);
            sites = new Dictionary<long, long>(input.Sites);
            rules = new Dictionary<long, Process>(input.Rules);
            permits = input.Permits.ToArray();
            foreach (var row in input.Residents)
            {
                var seed = row.Value;
                var p = new Inhabitant { Id = row.Key, Player = seed.Player, Place = seed.Place,
                    Body = seed.Body, Blind = seed.Blind, Deaf = seed.Deaf, Mind = new Resident(seed.Past) };
                p.Masked.UnionWith(seed.Masked);
                people.Add(p.Id, p);
                if (seed.Past.KnownMethods.Any(id => !rules.ContainsKey(id)))
                    throw new ArgumentException("Missing effect provider");
            }
            foreach (var r in rules.Values)
            {
                if (r.Rule.Changes.Any(c => !Quantities.ContainsKey((c.Object, c.Property))) ||
                    r.Rule.Requirements.Any(c => !Quantities.ContainsKey((c.Object, c.Property))) ||
                    r.Recipient.HasValue && (!people.ContainsKey(r.Recipient.Value) ||
                    people[r.Recipient.Value].Body == null || !r.Rule.Changes.Any(c => c.Delta == -r.Intake)))
                    throw new ArgumentException("Incomplete property or intake binding");
                foreach (var group in r.Rule.Requirements.GroupBy(q => (q.Object, q.Property)))
                    if (group.Max(x => x.Min) > group.Min(x => x.Max))
                        throw new ArgumentException("Contradictory requirements");
            }
            foreach (var grant in permits)
                if (!people.ContainsKey(grant.Person) || !rules.ContainsKey(grant.Operation) ||
                    grant.From < 0 || grant.From >= grant.Until) throw new ArgumentException("Invalid permit");

            foreach (var item in input.Holds)
            {
                var p = people[item.Person];
                if (item.From < 0 || item.From >= item.Until) throw new ArgumentException("Invalid time hold");
                p.Occupied.Add((item.From, item.Until));
                if (item.Known) p.Mind.LearnOccupation(item.From, item.Until);
                Schedule(item.From, () => { });
                Schedule(item.Until, () => p.Dirty = true);
            }
            var versions = new HashSet<(long, long, string)>();
            foreach (var c in input.Changes)
            {
                if (c.Quantity < 0 || !Quantities.ContainsKey((c.Object, c.Property)) ||
                    !versions.Add((c.At, c.Object, c.Property))) throw new ArgumentException("Invalid local change");
                Schedule(c.At, () => Quantities[(c.Object, c.Property)] = c.Quantity);
            }
            foreach (var view in input.Sight)
            {
                var p = people[view.Person];
                var place = sites[view.Object];
                Schedule(view.At, () =>
                {
                    if (p.Place != place || p.Blind || p.Body?.Alive == false) return;
                    p.Watched.Add(view.Object);
                    foreach (var q in Quantities.Where(x => x.Key.Object == view.Object))
                        Notice(p, q.Key, q.Value);
                });
            }
            foreach (var letter in input.Letters)
            {
                var p = people[letter.Person];
                Schedule(letter.At, () =>
                {
                    if (letter.Evidence.Actor != p.Id || !letter.Evidence.Recognized) return;
                    p.Mind.Notice(letter.Evidence);
                    p.Dirty = true;
                });
            }
            Arrive(0);
        }

        void Schedule(long at, Action delivery)
        {
            if (at < 0) throw new ArgumentOutOfRangeException(nameof(at));
            if (!arrivals.TryGetValue(at, out var group)) arrivals.Add(at, group = new List<Action>());
            group.Add(delivery);
        }

        void Arrive(long now)
        {
            if (!arrivals.TryGetValue(now, out var group)) return;
            foreach (var delivery in group) delivery();
            arrivals.Remove(now);
        }

        static void Notice(Inhabitant p, (long Object, string Property) key, long value)
        {
            p.Mind.Notice(key.Object, key.Property, value);
            p.Seen.Add(FormattableString.Invariant($"{key.Object}/{key.Property}={value}"));
            p.Dirty = true;
        }

        static bool Busy(Inhabitant p, long now) => p.Occupied.Any(s => s.From <= now && now < s.Until);
        static long[] Uses(Operation op) => op.Changes.Select(c => c.Object)
            .Concat(op.Requirements.Select(r => r.Object)).Distinct().ToArray();

        bool CanTouch(Inhabitant who, Process process) => who.Place == process.Site &&
            Uses(process.Rule).All(obj => sites[obj] == who.Place) &&
            (!process.Recipient.HasValue || people[process.Recipient.Value].Place == who.Place);

        bool Holds(Operation op) => op.Requirements.All(r =>
        {
            var actual = Quantities[(r.Object, r.Property)];
            return actual >= r.Min && actual <= r.Max;
        }) && op.Changes.All(c => c.Delta >= 0 || Quantities[(c.Object, c.Property)] >= -c.Delta);

        // Proposals from the same cut see no tentative allocations. A missing
        // component cannot reserve another one. There is no tie winner by id.
        void Gather(long now)
        {
            var requests = new List<Work>();
            foreach (var p in people.Values)
            {
                if (p.Player || p.Work != null || Speaking(p.Id) || !p.Dirty || p.Body?.Alive == false) continue;
                var intent = p.Mind.Consider(now, p.Place);
                Decisions.Add((now, p.Id, intent));
                p.Dirty = false;
                p.Review = p.Mind.NextReview(now);
                if (intent.Step == null) continue;
                var process = rules[intent.Step.Id];
                long credit = partial.TryGetValue(p.Id, out var saved) && saved.Operation == intent.Step.Id
                    ? saved.Seconds : 0;
                var work = new Work { Id = checked(++nextAttempt), Actor = p.Id, Proposal = intent,
                    Process = process, From = now, End = checked(now + (process.Rule.Seconds - credit)) };
                if (Busy(p, now) || p.Body?.CanWork == false || !CanTouch(p, process) ||
                    process.Recipient.HasValue && process.Recipient != p.Id)
                {
                    Post(work, now, Result.Blocked);
                    p.Dirty = false;
                    continue;
                }
                requests.Add(work);
            }
            if (requests.Count == 0) return;
            var held = new HashSet<long>(people.Values.Where(p => p.Work != null && !p.Work.Denied.HasValue)
                .SelectMany(p => Uses(p.Work.Rule)));
            var claims = requests.Where(w => Holds(w.Rule))
                .Select(w => new Claim(w.Id, Uses(w.Rule).Select(o => (o, 1L)).ToArray())).ToArray();
            var capacity = claims.SelectMany(x => x.Needs).Select(n => n.Resource).Distinct()
                .ToDictionary(o => o, o => held.Contains(o) ? 0L : 1L);
            var decisions = Contention.Resolve(claims, capacity);
            foreach (var w in requests)
            {
                if (!decisions.TryGetValue(w.Id, out var verdict) || verdict == ClaimResult.Impossible)
                    w.Denied = Result.Blocked;
                else if (verdict == ClaimResult.Contested) w.Denied = Result.Contested;
                people[w.Actor].Work = w;
            }
        }

        // This is a boundary on World.ElapsedSeconds, not a second calendar.
        internal long Prepare(long now, long target)
        {
            Gather(now);
            long next = Math.Min(target, checked((now / World.SecondsPerDay + 1) * World.SecondsPerDay));
            if (arrivals.Count != 0) next = Math.Min(next, arrivals.First().Key);
            next = Math.Min(next, NextWord(now) ?? next);
            foreach (var p in people.Values)
            {
                if (p.Review > now) next = Math.Min(next, p.Review.Value);
                if (p.Work != null) next = Math.Min(next, p.Work.End);
                long? left = p.Body?.Boundary(p.Work != null);
                if (left.HasValue && left.Value < next - now) next = checked(now + left.Value);
            }
            if (next <= now) throw new InvalidOperationException("No new causal input");
            foreach (var w in people.Values.Select(p => p.Work).Where(w => w != null &&
                w.End == next && !w.Denied.HasValue))
                foreach (var c in w.Rule.Changes)
                    _ = checked(Quantities[(c.Object, c.Property)] + c.Delta);
            start = now;
            return prepared = next;
        }

        internal void Publish(long now)
        {
            if (now != prepared) throw new InvalidOperationException("Stale cut");
            foreach (var p in people.Values)
            {
                var wasAlive = p.Body?.Alive;
                p.Body = p.Body?.Elapse(now - start, p.Work != null);
                if (wasAlive == true && !p.Body.Alive) p.Seen.Add("life_ended");
                if (p.Review == now) p.Dirty = true;
                if (p.Work != null) p.Spent = checked(p.Spent + (now - start));
            }
            // All bodies have paid for the preceding interval before any
            // transfer at its endpoint. Registration order cannot change intake.
            foreach (var p in people.Values)
                if (p.Work?.End == now) Complete(p.Work, now);
            Arrive(now);
            SpeakAt(now);
            foreach (var p in people.Values)
            {
                var w = p.Work;
                if (w == null) continue;
                if (p.Body?.CanWork == false) Post(w, now, Result.Exhausted);
                else if (Busy(p, now) || Speaking(p.Id)) Post(w, now, Result.Interrupted);
                else if (!w.Denied.HasValue && !Holds(w.Rule)) Post(w, now, Result.Blocked);
            }
            prepared = 0;
        }

        void Complete(Work work, long now)
        {
            if (work.Denied.HasValue) { Post(work, now, work.Denied.Value); return; }
            bool valid = work.Process.Authority == Authority.Unrestricted ||
                permits.Any(x => x.Person == work.Actor && x.Operation == work.Rule.Id &&
                    x.From <= now && now < x.Until);
            Post(work, now, valid ? Result.Done : work.Process.Authority == Authority.Use
                ? Result.UnauthorizedUse : Result.Ineffective);
        }

        internal WorkReceipt Receipt(long id, long person, long operation)
        {
            if (!Results.TryGetValue(id, out var original)) return null;
            if (original.Actor != person || original.Operation != operation)
                throw new InvalidOperationException("Conflicting segment replay");
            return original;
        }

        WorkReceipt Post(Work work, long now, Result result)
        {
            var previous = Receipt(work.Id, work.Actor, work.Rule.Id);
            if (previous != null) return previous;
            var p = people[work.Actor];
            var applied = result == Result.Done || result == Result.UnauthorizedUse;
            var updates = new List<(long Object, string Property, long Before, long After)>();
            if (applied)
            {
                foreach (var c in work.Rule.Changes)
                {
                    long before = Quantities[(c.Object, c.Property)];
                    updates.Add((c.Object, c.Property, before, checked(before + c.Delta)));
                }
                foreach (var u in updates)
                {
                    Quantities[(u.Object, u.Property)] = u.After;
                    foreach (var witness in people.Values)
                        if (witness.Id == p.Id || (witness.Watched.Contains(u.Object) && witness.Body?.Alive != false))
                            Notice(witness, (u.Object, u.Property), u.After);
                }
                if (work.Process.Recipient is long who)
                {
                    var recipient = people[who];
                    recipient.Body = recipient.Body.Drink(work.Process.Intake);
                    recipient.Dirty = true;
                }
                foreach (long obj in updates.Select(x => x.Object).Distinct())
                    Performed(now, p.Id, obj, work.Rule.Name);
            }
            p.Work = null;
            p.Dirty = true;
            if (result == Result.Interrupted)
            {
                partial[p.Id] = (work.Rule.Id, work.Rule.Seconds - (work.End - now));
                p.Dirty = !Busy(p, now);
            }
            else if (now > work.From)
            {
                partial.Remove(p.Id);
                p.Mind.Feedback(work.Proposal, work.Id, (now - 1) / World.SecondsPerDay, p.Place, applied);
            }
            return Results[work.Id] = new WorkReceipt(work, now, result, updates);
        }
    }
}
