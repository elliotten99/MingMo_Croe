using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.People.Agency.Living;

namespace MingMo.Core.People.Living
{
    public sealed partial class TownAudit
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
        readonly Dictionary<long, (Affordance Pattern, long Site, Authority Authority)> patterns;
        readonly Dictionary<(long A, long B), bool> contacts;
        readonly (long Person, long Operation, long From, long Until)[] permits;
        readonly SortedDictionary<long, List<Action>> arrivals = new SortedDictionary<long, List<Action>>();
        readonly Dictionary<(long Actor, long Step), (Operation Rule, long Seconds, long Began)> partial =
            new Dictionary<(long, long), (Operation, long, long)>();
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
            foreach (var q in Quantities) physical.Read(q.Key, q.Value);
            sites = new Dictionary<long, long>(input.Sites);
            rules = new Dictionary<long, Process>(input.Rules);
            permits = input.Permits.ToArray();
            patterns = input.Patterns.ToDictionary(x => x.Key, x => x.Value);
            contacts = input.Contacts.ToDictionary(x => x.Key, x => x.Value);
            if (patterns.Keys.Any(rules.ContainsKey) ||
                contacts.Keys.Any(c => !sites.ContainsKey(c.A) || !sites.ContainsKey(c.B)))
                throw new ArgumentException("Ambiguous rule or unknown participant");
            foreach (var row in input.Residents)
            {
                var seed = row.Value;
                var p = new Inhabitant { Id = row.Key, Player = seed.Player, Place = seed.Place,
                    Body = seed.Body, Blind = seed.Blind, Deaf = seed.Deaf, Mind = new Resident(seed.Past) };
                p.Masked.UnionWith(seed.Masked);
                people.Add(p.Id, p);
                if (seed.Past.KnownMethods.Any(id => !rules.ContainsKey(id)) ||
                    seed.Past.KnownPatterns.Any(id => !patterns.ContainsKey(id)))
                    throw new ArgumentException("Missing effect provider");
            }
            foreach (var r in rules.Values)
            {
                if (r.Rule.Changes.Any(c => !Quantities.ContainsKey((c.Object, c.Property))) ||
                    r.Rule.Requirements.Any(c => !Quantities.ContainsKey((c.Object, c.Property))) ||
                    r.Recipient.HasValue && (!people.ContainsKey(r.Recipient.Value) ||
                    people[r.Recipient.Value].Body == null || !r.Rule.Changes.Any(c => c.Delta == -r.Intake) ||
                    r.Rule.Changes.Any(c => c.Delta == -r.Intake && r.Rule.Lifetime(c.Object, c.Property).HasValue)))
                    throw new ArgumentException("Incomplete property or intake binding");
                foreach (var group in r.Rule.Requirements.GroupBy(q => (q.Object, q.Property)))
                    if (group.Max(x => x.Min) > group.Min(x => x.Max))
                        throw new ArgumentException("Contradictory requirements");
            }
            foreach (var grant in permits)
                if (!people.ContainsKey(grant.Person) || !(rules.ContainsKey(grant.Operation) || patterns.ContainsKey(grant.Operation)) ||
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
                Schedule(c.At, () => SetQuantity(c.Object, c.Property, c.Quantity));
            }
            foreach (var view in input.Sight)
            {
                var p = people[view.Person];
                if (!sites.ContainsKey(view.Object)) throw new ArgumentException("Unknown object");
                InspectAt(view.At, () => LookAt(p, view.Object, view.At));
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
            RegisterWindows(input);
            RegisterTrips(input);
            RegisterPassages(input);
            Arrive(0);
            SampleConditions(0);
            Relocate();
            RegisterNeeds(input);
            RegisterMotions(input);
            RegisterPayments(input);
        }

        void SetQuantity(long obj, string property, long amount, bool replace = true, long source = 0)
        {
            if (Quantities[(obj, property)] == amount) return;
            physical.Read((obj, property), amount, source);
            Quantities[(obj, property)] = amount;
            if (replace)
            {
                temporary.Remove((obj, property));
                MarkInterference(obj, property);
            }
            ConditionChanged(obj, property);
            // A change to the workpiece can destroy progress even if the
            // actor will only discover this on coming back.
            foreach (var entry in partial.Where(e =>
                e.Value.Rule.Requirements.Any(r => r.Object == obj && r.Property == property) ||
                e.Value.Rule.Changes.Any(c => c.Object == obj && c.Property == property)).ToArray())
                partial.Remove(entry.Key);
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

        static void Notice(Inhabitant p, (long Object, string Property) key, long value, bool inspected = false, Proposal own = null, long? at = null, bool personal = false, long source = 0)
        {
            if (at.HasValue && !p.Blind && p.Watched.Contains(key.Object) && !personal)
                p.Mind.RecordSight(at.Value, key.Object, key.Property, value);
            p.Readings.Read(key, value, source);
            p.Mind.Notice(key.Object, key.Property, value, inspected, own, at);
            p.Seen.Add(FormattableString.Invariant($"{key.Object}/{key.Property}={value}"));
            p.Dirty = true;
        }

        static bool Busy(Inhabitant p, long now) => p.Looking.HasValue || p.Occupied.Any(s => s.From <= now && now < s.Until);

        // The actor supplies participants, never effects. Resample the actual
        // dimensions and contacts only after the intent has been recorded.
        Process Materialize(long person, Proposal intent, out bool fits)
        {
            fits = true;
            if (intent.Probe != null) return TestMotion(people[person], intent, out fits);
            var choice = intent.Binding;
            if (choice == null)
                return imitations.TryGetValue((person, intent.Step.Id), out var attempt)
                    ? attempt : rules[intent.Step.Id];
            var source = patterns[choice.DefinitionId];
            var actual = new AffordanceView();
            var used = new HashSet<long>(choice.Objects.Values);
            foreach (var q in Quantities.Where(x => used.Contains(x.Key.Object)))
                actual.Observe(q.Key.Object, q.Key.Property, q.Value);
            foreach (var pair in contacts.Where(c => used.Contains(c.Key.A) && used.Contains(c.Key.B)))
                actual.Touch(pair.Key.A, pair.Key.B, pair.Value);
            var observed = source.Pattern.Bind(actual, choice.DefinitionId, choice.Objects);
            fits = observed.Status == FitStatus.Ready;
            // A failed attempt still has its physical duration, but no effects.
            return new Process { Site = source.Site, Authority = source.Authority,
                Rule = observed.Step ?? new Operation(intent.Step.Id, source.Pattern.Name, source.Pattern.Seconds) };
        }

        bool CanTouch(Inhabitant who, Work work) => who.Place == work.Process.Site &&
            work.Participants.All(obj => sites.TryGetValue(obj, out var site) && site == who.Place) &&
            (!work.Process.Recipient.HasValue || people[work.Process.Recipient.Value].Place == who.Place);

        bool Holds(Operation op) => op.Requirements.All(r =>
        {
            var actual = Quantities[(r.Object, r.Property)];
            return actual >= r.Min && actual <= r.Max;
        }) && op.Changes.All(c => c.Delta >= 0
            ? Quantities[(c.Object, c.Property)] <= long.MaxValue - c.Delta
            : Quantities[(c.Object, c.Property)] >= -c.Delta);

        // Proposals from the same cut see no tentative allocations. A missing
        // component cannot reserve another one. There is no tie winner by id.
        void Gather(long now)
        {
            var requests = new List<Work>();
            foreach (var p in people.Values)
            {
                if (p.Away || p.Looking.HasValue || p.Work != null || Speaking(p.Id) || !p.Dirty || p.Body?.Alive == false) continue;
                if (p.Player && pendingAction == null) continue;
                if (!p.Player && !p.Blind && !Busy(p, now))
                    foreach (var key in p.Mind.ChecksDue(now))
                        if (p.Watched.Contains(key.Object) && sites[key.Object] == p.Place)
                            Notice(p, key, Quantities[key], inspected: true, at: now);
                var intent = p.Player ? TakeAction() : p.Mind.Consider(now, p.Place);
                unsolved.Remove(p.Id);
                pendingHelp.Remove(p.Id);
                presentWitnesses.Remove(p.Id);
                Decisions.Add((now, p.Id, intent));
                p.Dirty = false;
                p.Review = p.Player ? null : p.Mind.NextReview(now);
                if (!p.Player && Recheck(p, intent, now)) continue;
                if (intent.Step == null)
                {
                    ConsiderTalk(now, p, intent);
                    continue;
                }
                if (intent.Shareable.Count != 0)
                {
                    ConsiderTalk(now, p, intent);
                    if (Speaking(p.Id)) continue;
                }
                var process = Materialize(p.Id, intent, out bool fits);
                if (!p.Player && !Able(p, process) && needs.ContainsKey(p.Id))
                {
                    ConsiderTalk(now, p, intent);
                    continue;
                }
                long credit = partial.TryGetValue((p.Id, intent.Step.Id), out var saved) && saved.Rule.Id == process.Rule.Id
                    ? saved.Seconds : 0;
                long remaining = process.Rule.Seconds - credit;
                var work = new Work { Id = checked(++nextAttempt), Actor = p.Id, Proposal = intent,
                    Process = process, From = now, Began = credit > 0 ? saved.Began : now };
                if (!fits || !CanTransfer(work)) work.Denied = Result.Blocked;
                if (remaining > long.MaxValue - now || Busy(p, now) || !Able(p, process) || !CanTouch(p, work) ||
                    process.Recipient.HasValue && process.Recipient != p.Id)
                {
                    Post(work, now, Result.Blocked);
                    // A failed attempt during an unexpected occupation is
                    // evidence of being busy. Its end will wake the person.
                    if (!p.Player && Busy(p, now)) p.Review = null;
                    p.Dirty = false;
                    continue;
                }
                work.End = checked(now + remaining);
                requests.Add(work);
            }
            DepartOnFoot(now);
            if (requests.Count == 0) return;
            var held = new HashSet<long>(people.Values.Where(p => p.Work != null && !p.Work.Denied.HasValue)
                .SelectMany(p => p.Work.Participants));
            var claims = requests.Where(w => !w.Denied.HasValue && Holds(w.Rule))
                .Select(w => new Claim(w.Id, w.Participants.Select(o => (o, 1L)).ToArray())).ToArray();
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
            foreach (var work in requests) BeginObservation(work, now);
        }

        // This is a boundary on World.ElapsedSeconds, not a second calendar.
        internal long Prepare(long now, long target)
        {
            Gather(now);
            ContinueObservations(now);
            long next = Math.Min(target, checked((now / World.SecondsPerDay + 1) * World.SecondsPerDay));
            if (arrivals.Count != 0) next = Math.Min(next, arrivals.First().Key);
            next = Math.Min(next, NextWord(now) ?? next);
            next = Math.Min(next, NextWalk(now));
            if (reunited.Count != 0 || revisitReleased)
                next = Math.Min(next, checked(now + 1));
            revisitReleased = false;
            foreach (var p in people.Values)
            {
                if (p.Review > now) next = Math.Min(next, p.Review.Value);
                if (p.Work != null) next = Math.Min(next, p.Work.End);
                if (p.Looking.HasValue) next = Math.Min(next, p.Looking.Value.From + InspectionSeconds);
                if (NeedBoundary(p) is long due && due < next - now) next = checked(now + due);
                long? left = p.Body?.Boundary(Exerting(p));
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

        bool revisitReleased;

        internal void Publish(long now)
        {
            if (now != prepared) throw new InvalidOperationException("Stale cut");
            foreach (var p in people.Values)
            {
                var wasAlive = p.Body?.Alive;
                p.Body = p.Body?.Elapse(now - start, Exerting(p));
                if (wasAlive == true && !p.Body.Alive) p.Seen.Add("life_ended");
                if (p.Review == now) p.Dirty = true;
                if (p.Work != null) p.Spent = checked(p.Spent + (now - start));
            }
            // All bodies have paid for the preceding interval before any
            // transfer at its endpoint. Registration order cannot change intake.
            foreach (var p in people.Values)
                if (p.Work?.End == now) Complete(p.Work, now);
            Expire(now);
            ReportCompletedWork(now);
            Arrive(now);
            RevealExpiries(now);
            SampleConditions(now);
            SpeakAt(now);
            WalkAt(now);
            Relocate();
            InspectAtBoundary(now);
            SenseNeeds(now);
            AttendanceChanged(now);
            ContinueObservations(now);
            foreach (var p in people.Values)
            {
                var w = p.Work;
                if (w == null) continue;
                if (!Able(p, w.Process)) Post(w, now, Result.Exhausted);
                else if (p.Away || Busy(p, now) || Speaking(p.Id)) Post(w, now, Result.Interrupted);
                else if (!w.Denied.HasValue && (!Holds(w.Rule) || !CanTransfer(w))) Post(w, now, Result.Blocked);
                else if (p.Dirty && !p.Player)
                {
                    // Use only evidence that reached this person during the
                    // interval, never a new host cut or hidden world change.
                    long paid = Math.Max(1, p.Mind.OwnEffort(w.Proposal.Step, now - w.From));
                    p.Dirty = false;
                    if (p.Mind.ShouldStop(w.Proposal, now, p.Place, paid))
                        Post(w, now, Result.SetAside);
                    else p.Review = p.Mind.NextReview(now);
                }
                // An interruption here is later than this cut's exchange.
                // Give deferred questions a real next cut, independent of
                // the caller's next requested observation time.
                if (p.Work == null && unanswered.Values.Any(h => h.ListenerId == p.Id))
                    revisitReleased = true;
            }
            prepared = 0;
        }

        void Complete(Work work, long now)
        {
            if (work.Process.Light && people[work.Actor].Body?.Alive == false)
            {
                Post(work, now, Result.Exhausted);
                return;
            }
            if (!CanTransfer(work)) { Post(work, now, Result.Blocked); return; }
            if (work.Denied.HasValue) { Post(work, now, work.Denied.Value); return; }
            bool valid = work.Process.Authority == Authority.Unrestricted ||
                permits.Any(x => x.Person == work.Actor && x.Operation == work.Kind &&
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
            var previous = Receipt(work.Id, work.Actor, work.Kind);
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
                TracePreparation(work);
                foreach (var u in updates)
                {
                    SetQuantity(u.Object, u.Property, u.After, replace: false, source: work.Id);
                    ApplyDuration(now, work.Rule.Lifetime(u.Object, u.Property),
                        (u.Object, u.Property), u.After - u.Before);
                }
                if (work.Process.Recipient is long who)
                {
                    var recipient = people[who];
                    recipient.Body = recipient.Body.Drink(work.Process.Intake);
                    SenseIntake(recipient, work.Proposal, now);
                    recipient.Dirty = true;
                }
            }
            if (p.Player) p.Seen.Add(FormattableString.Invariant($"work/{work.Proposal.Step.Id}/{result}/{now - work.From}"));
            p.Work = null;
            p.Dirty = true;
            if (result == Result.Interrupted || result == Result.SetAside)
            {
                if (!work.Denied.HasValue && !work.Replaced && Holds(work.Rule))
                {
                    long effort = work.Rule.Seconds - (work.End - now);
                    partial[(p.Id, work.Proposal.Step.Id)] = (work.Rule, effort, work.Began);
                }
                long effortSeen = p.Mind.OwnEffort(work.Proposal.Step, now - work.From);
                if (effortSeen > 0) p.Mind.Pause(work.Proposal.Step, effortSeen);
                p.Dirty = !p.Away && !Busy(p, now);
            }
            else if (now > work.From)
            {
                partial.Remove((p.Id, work.Proposal.Step.Id));
                if (applied) completed.Add(work);
                else p.Mind.Feedback(work.Proposal, work.Id, (now - 1) / World.SecondsPerDay, p.Place, false, now,
                    attemptFailed: result == Result.Blocked || result == Result.Ineffective);
            }
            var receipt = Results[work.Id] = new WorkReceipt(work, now, result, updates);
            if (applied && work.Process.Recipient is long eater) RecordIntake(work, people[eater], now);
            return RecordCompletion(receipt);
        }
    }
}
