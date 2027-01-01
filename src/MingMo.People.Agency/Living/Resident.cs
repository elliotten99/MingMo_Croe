using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    // Opening evidence. A remembered effect is not a job or an assigned goal.
    public sealed partial class Background
    {
        public long Person { get; }
        public string Role { get; }
        public Listener Language { get; }
        public IEnumerable<long> KnownPatterns => Patterns.Select(x => x.Id);
        public IEnumerable<long> KnownMethods => Skills.Select(s => s.Id);
        internal readonly List<Affordance> Patterns = new List<Affordance>();
        internal readonly List<Operation> Skills = new List<Operation>();
        internal readonly List<(string Effect, string Property, QuantityRange Range)> Observations =
            new List<(string, string, QuantityRange)>();
        internal readonly HashSet<string> Interests = new HashSet<string>();
        internal readonly List<Ground> Grounds = new List<Ground>();
        internal readonly List<(long Object, string Property, long Amount)> Beliefs =
            new List<(long, string, long)>();
        internal readonly List<(long From, long Until)> Free = new List<(long, long)>();
        internal readonly Dictionary<(long, string), long> Deadlines = new Dictionary<(long, string), long>();

        public Background(long person, string role)
        {
            Person = person;
            Language = new Listener(person);
            Role = Operation.Text(role);
        }

        internal readonly List<(long Object, Provision Share, string Effect, string Case)> Shares =
            new List<(long, Provision, string, string)>();

        public void DependOn(long obj, Provision share, string effect, string hypothesis = "")
        {
            if (share.Person != Person || obj <= 0 || Shares.Any(s =>
                s.Object == obj && s.Share.Property == share.Property))
                throw new ArgumentException("Expected a unique personal source");
            Shares.Add((obj, share.Copy(), Operation.Text(effect), hypothesis));
        }

        public void Care(string effect) => Interests.Add(Operation.Text(effect));
        public void Experienced(string effect, string property, long amount) =>
            Experienced(effect, property, new QuantityRange(amount, amount));
        public void Experienced(string effect, string property, QuantityRange range) =>
            Observations.Add((effect, property, range));
        public void Remember(long obj, string property, long amount) => Beliefs.Add((obj, property, amount));
        public void Learned(Operation operation) => Skills.Add(operation.Snapshot());
        public void Learned(Affordance rule) => Patterns.Add(rule.Seal());
        public void Reason(Ground ground) => Grounds.Add(ground);
        public void ExpectTime(long from, long until)
        {
            if (from < 0 || until <= from || Free.Any(x => x.From < until && x.Until > from))
                throw new ArgumentException("Overlapping or invalid personal time");
            Free.Add((from, until));
        }
        public void ExpectClose(long obj, string property, long until) =>
            Deadlines.Add(Operation.Key(obj, property), until);
    }

    public sealed class Proposal
    {
        public Operation Step { get; }
        public string Reason { get; }
        public IReadOnlyList<Aim> Concerns { get; }
        public bool Automatic { get; internal set; }
        internal object ChosenBy, MotionOwner;
        internal long MotionWitness;
        internal string PracticedMotion;
        internal bool? MotionEffective;
        internal bool Settled;
        internal Route Preparation;
        internal Probe IntendedTest;
        internal IReadOnlyCollection<string> Displaced;
        public Binding Binding { get; }
        public Probe Probe { get; }
        public IReadOnlyList<Probe> Explanations { get; internal set; } = Array.Empty<Probe>();
        public IReadOnlyList<Aim> Shareable { get; internal set; } = Array.Empty<Aim>();
        public IReadOnlyList<long> AtRisk { get; internal set; } = Array.Empty<long>();
        public bool DeliberateSwitch { get; internal set; }
        // Estimated from the person's own knowledge, never a reservation.
        public long? ReconsiderAt { get; internal set; }
        public long? ExpectedFinish { get; internal set; }
        public bool Restoring { get; internal set; }
        public IReadOnlyList<(Aim Aim, long First, long Earliest, long Latest)> Opportunities { get; internal set; }
            = Array.Empty<(Aim, long, long, long)>();
        internal IReadOnlyList<(long Object, string Property, long Slack)> Clues { get; set; }
        internal HashSet<(long Object, string Property)> Inputs { get; set; }
        internal IReadOnlyDictionary<Aim, long> TailSeconds { get; set; }
        internal Aim[] Expected { get; }
        internal bool NewSupply;
        internal readonly Dictionary<(long, string), (long Before, long After)> Observed =
            new Dictionary<(long, string), (long, long)>();
        internal readonly HashSet<Aim> Continuing = new HashSet<Aim>();
        internal Proposal(string reason, Aim[] aims, Operation step = null, bool automatic = false,
            Binding binding = null, bool deliberateSwitch = false, Aim[] expected = null, Probe probe = null)
        {
            Step = step;
            Reason = reason;
            Concerns = Array.AsReadOnly(aims);
            Automatic = automatic;
            Binding = binding;
            Probe = probe;
            DeliberateSwitch = deliberateSwitch;
            Expected = expected ?? Array.Empty<Aim>();
        }
    }

    // Private experience of one person. No lookup of physical feasibility,
    // permissions, settled time, other residents or unseen future events here.
    public sealed partial class Resident
    {
        readonly Methods methods = new Methods();
        readonly Ground[] grounds;
        readonly Dictionary<long, (Operation Step, long Seconds)> pauses =
            new Dictionary<long, (Operation, long)>();
        long Credit(long id) => pauses.TryGetValue(id, out var work) ? work.Seconds : 0;

        // Only effort the person actually spent can shorten an anticipated
        // continuation. No information about an unseen damaged object here.
        public long OwnEffort(Operation step, long elapsed)
        {
            if (elapsed < 0) throw new ArgumentOutOfRangeException(nameof(elapsed));
            long prior = Credit(step.Id);
            return prior + Math.Min(elapsed, step.Seconds - 1 - prior);
        }

        public void Pause(Operation step, long seconds)
        {
            if (seconds <= 0) throw new ArgumentOutOfRangeException(nameof(seconds));
            pauses[step.Id] = (step.Snapshot(), Math.Min(seconds, step.Seconds - 1));
        }
        readonly Affordance[] patterns;
        AffordanceView measurements = new AffordanceView();
        readonly Dictionary<long, Binding> bindings = new Dictionary<long, Binding>();
        readonly Dictionary<string, long> occurrences = new Dictionary<string, long>();
        readonly HashSet<long> reserved;
        long nextOccurrence = long.MaxValue;
        readonly Dictionary<long, ChoiceEvidence> receipts = new Dictionary<long, ChoiceEvidence>();
        readonly HashSet<long> withdrawn = new HashSet<long>();
        readonly Dictionary<(long, string), long> closes;
        readonly List<(long From, long Until)> free;
        readonly Dictionary<long, Operation> blocked = new Dictionary<long, Operation>();
        readonly Customs habits = new Customs();
        sealed class Trial
        {
            internal HashSet<(string Trigger, string Purpose)> Shared;
            internal Aim Goal;
            internal bool HelpNoticed;
            internal readonly System.Text.StringBuilder Steps = new System.Text.StringBuilder();
            internal IReadOnlyCollection<string> Displaced;
            internal bool Automatic;
            internal readonly Dictionary<(long, string), (long Before, long After)> Progress =
                new Dictionary<(long, string), (long, long)>();

            // A continuation must still use a result of the old attempt.
            internal bool Supports(Aim aim, Route route)
            {
                if (Goal.Key != aim.Key) return false;
                foreach (var op in route.Steps)
                {
                    foreach (var r in op.Requirements)
                        if (Progress.TryGetValue((r.Object, r.Property), out var v) &&
                            (v.Before < r.Min || v.Before > r.Max) && v.After >= r.Min && v.After <= r.Max)
                            return true;
                    foreach (var c in op.Changes)
                        if (Progress.TryGetValue((c.Object, c.Property), out var value) &&
                            ((c.Object == aim.Object && c.Property == aim.Property) ||
                            (c.Delta < 0 && value.Before < -c.Delta && value.After >= -c.Delta)))
                            return true;
                }
                return false;
            }
        }
        readonly Dictionary<(long, string, string, QuantityRange, (long, long)?), Trial> begun =
            new Dictionary<(long, string, string, QuantityRange, (long, long)?), Trial>();
        string role;
        readonly (long Object, Provision Share, string Effect, string Case)[] shares;
        readonly Dictionary<long, (Dictionary<(long, string), long> Seen, AffordanceView View)> memories =
            new Dictionary<long, (Dictionary<(long, string), long>, AffordanceView)>();
        Dictionary<(long, string), long> seen = new Dictionary<(long, string), long>();
        public Listener Language { get; }
        public long Person => Language.Person;

        public Resident(Background prior)
        {
            Language = prior.Language.Copy();
            LearnWays(prior);
            prices = new Dictionary<string, Compensation>(prior.Prices);
            role = prior.Role;
            occasions = new Dictionary<string, (long, string, string)>(prior.Occasions);
            timeSensitive = occasions.Count != 0 || prior.Skills.Any(s => s.HasDurations);
            shares = prior.Shares.Where(s => prior.Interests.Contains(s.Effect))
                .Select(s => (s.Object, s.Share.Copy(), s.Effect, s.Case)).ToArray();
            foreach (var skill in prior.Skills) methods.Learn(skill);
            foreach (var v in prior.Interests) methods.Value(v);
            foreach (var e in prior.Observations) methods.Experience(e.Effect, e.Property, e.Range);
            foreach (var e in prior.Beliefs) Notice(e.Object, e.Property, e.Amount);
            free = Timing.Slots(prior.Free).ToList();
            closes = new Dictionary<(long, string), long>(prior.Deadlines);
            grounds = prior.Grounds.ToArray();
            patterns = prior.Patterns.ToArray();
            reserved = new HashSet<long>(prior.KnownMethods.Concat(patterns.Select(x => x.Id)));
            if (reserved.Count != prior.Skills.Count + patterns.Length)
                throw new ArgumentException("Repeated skill identity");
            reserved.UnionWith(grounds.SelectMany(g => new[] { g.First, g.Other }));
            if (grounds.GroupBy(g => g.Id).Any(g => g.Count() != 1))
                throw new ArgumentException("Ambiguous personal grounds");
        }

        // Intake is an event the person experienced. A fall in visible
        // stock, by itself, says nothing about who consumed it.
        public bool RecordIntake(long attempt, long place, long at, long obj, string property, long amount)
        {
            foreach (var item in shares)
                if (item.Object == obj && item.Share.Place == place && item.Share.Property == property)
                    return item.Share.RecordIntake(attempt, at, amount);
            return false;
        }

        public void Notice(ChoiceEvidence evidence) => Receive(evidence);

        public bool Receive(ChoiceEvidence evidence)
        {
            if (evidence.Actor != Person || !evidence.Recognized || withdrawn.Contains(evidence.Id)) return false;
            // A retraction is final for this receipt. A fresh agreement needs
            // its own source. Conflicting copies cannot win by arrival order.
            if (evidence.Revoked || receipts.TryGetValue(evidence.Id, out var old) &&
                (old.First != evidence.First || old.Other != evidence.Other || old.From != evidence.From ||
                 old.Until != evidence.Until || old.Concede != evidence.Concede || old.Condition != evidence.Condition))
            {
                withdrawn.Add(evidence.Id);
                return receipts.Remove(evidence.Id);
            }
            return receipts.TryAdd(evidence.Id, evidence);
        }

        // A new portion may arrive while a failed attempt is still costing
        // time. Remember that evidence even if failure is reported later.
        public void SawSupply(Proposal attempt, long obj, string property, long after)
        {
            if (!seen.TryGetValue((obj, property), out long before) || after <= before) return;
            bool Restocked(Operation op) => op.Changes.Any(c => c.Object == obj && c.Property == property &&
                c.Delta < 0 && after >= -c.Delta && !op.Lifetime(obj, property).HasValue);
            if (attempt?.Step != null && Restocked(attempt.Step)) attempt.NewSupply = true;
            foreach (var prior in blocked.Values.Where(Restocked).ToArray()) blocked.Remove(prior.Id);
        }

        public void Notice(long obj, string property, long quantity, bool inspected = false, Proposal own = null) =>
            Notice(obj, property, quantity, inspected, own, null);

        public void Notice(long obj, string property, long quantity, bool inspected, Proposal own, long? at)
        {
            var key = (obj, property);
            bool received = ObserveLevel(key, quantity, at);
            if (own == null && !received && validUntil.ContainsKey(key) && seen.TryGetValue(key, out long before) &&
                (before != quantity || inspected && at >= validUntil[key]))
                ObserveDuration(key, before - quantity, at);
            if (own != null && seen.TryGetValue(key, out long initial))
                own.Observed[key] = (initial, quantity);
            // Post delivers the actor's own changes before Feedback. A bystander
            // instead sees external facts, which can immediately end an episode.
            if (seen.TryGetValue((obj, property), out long old) && old != quantity)
            {
                foreach (var entry in begun.ToArray())
                {
                    if (own != null && own.Concerns.Any(a => a.Key == entry.Key)) continue;
                    var trial = entry.Value;
                    if (entry.Key.Item1 == obj && entry.Key.Item2 == property && trial.Goal.Reached(quantity))
                        begun.Remove(entry.Key);
                    else if (trial.Progress.Remove((obj, property)) && trial.Progress.Count == 0)
                        begun.Remove(entry.Key);
                }
            }
            // Fresh inspection can confirm that a lost prerequisite is back.
            // Clock ticks, unrelated changes and old memories cannot.
            if (blocked.Count != 0 && (inspected || old != quantity))
                foreach (var failed in blocked.Values.Where(op =>
                    op.Requirements.Any(r => r.Object == obj && r.Property == property &&
                        (inspected || (old < r.Min || old > r.Max) && quantity >= r.Min && quantity <= r.Max)) ||
                    op.Changes.Any(c => c.Object == obj && c.Property == property &&
                        (inspected || c.Delta < 0 && old < -c.Delta && quantity >= -c.Delta ||
                         c.Delta > 0 && old > long.MaxValue - c.Delta && quantity <= long.MaxValue - c.Delta))).ToArray())
                    blocked.Remove(failed.Id);
            if (pauses.Count != 0 && seen.TryGetValue(key, out long remembered) && remembered != quantity)
                foreach (var entry in pauses.Values.Where(x =>
                    x.Step.Changes.Any(c => c.Object == obj && c.Property == property) ||
                    x.Step.Requirements.Any(c => c.Object == obj && c.Property == property)).ToArray())
                    pauses.Remove(entry.Step.Id);
            measurements.Observe(obj, property, quantity);
            methods.See(obj, property, quantity);
            seen[(obj, property)] = quantity;
            WitnessUndertakings(obj, property, quantity);
            CloseAppeals(obj, property, quantity);
            if (own == null) ReleaseUnworked(obj, property, quantity);
            RefreshImitations();
        }

        public void NoticeContact(long a, long b, bool touching) => measurements.Touch(a, b, touching);

        // Instance handles are private to this mind. Their numeric values have
        // no ordering significance and cannot supply a right or an objection.
        void Rebind()
        {
            foreach (var id in bindings.Keys) methods.Forget(id);
            bindings.Clear();
            foreach (var pattern in patterns)
            {
                long Handle(IReadOnlyDictionary<string, long> participants)
                {
                    var key = pattern.Id + "/" + string.Join("/", participants.OrderBy(x => x.Key,
                        StringComparer.Ordinal).Select(x => x.Value));
                    if (occurrences.TryGetValue(key, out var prior)) return prior;
                    while (reserved.Contains(nextOccurrence)) nextOccurrence--;
                    return occurrences[key] = nextOccurrence--;
                }
                foreach (var binding in pattern.Expand(measurements, Handle))
                {
                    bindings.Add(binding.Step.Id, binding);
                    methods.LearnMeasured(binding.Step);
                }
            }
        }

        // A return restores the last impression of that site, including its
        // mistakes. No new object or property is inferred from arrival.
        public void ResumeAt(long previous, long destination, string newRole)
        {
            if (previous <= 0 || destination <= 0) throw new ArgumentException();
            if (newRole != null && newRole != role)
            {
                role = Operation.Text(newRole);
                begun.Clear();
            }
            if (previous == destination) return;
            foreach (var key in seen.Keys) methods.Hide(key.Item1, key.Item2);
            memories[previous] = (seen, measurements);
            if (memories.TryGetValue(destination, out var snapshot))
            {
                seen = snapshot.Seen;
                measurements = snapshot.View;
                foreach (var pair in seen) methods.See(pair.Key.Item1, pair.Key.Item2, pair.Value);
            }
            else
            {
                seen = new Dictionary<(long, string), long>();
                measurements = new AffordanceView();
            }
            RefreshImitations();
        }

        public void LearnOccupation(long start, long end)
        {
            if (start < 0 || end <= start) throw new ArgumentException();
            foreach (var slot in free.Where(x => x.From < end && start < x.Until).ToArray())
            {
                free.Remove(slot);
                if (slot.From < start) free.Add((slot.From, start));
                if (slot.Until > end) free.Add((end, slot.Until));
            }
        }

        public long? NextReview(long now) =>
            free.SelectMany(x => new[] {x.From, x.Until}).Concat(closes.Values)
                .Concat(reconsider.HasValue ? new[] { reconsider.Value } : Array.Empty<long>())
                .Concat(validUntil.Values)
                .Concat(receipts.Values.Select(e => e.From))
                .Concat(receipts.Values.Where(e => e.Until < long.MaxValue).Select(e => e.Until + 1))
                .Where(x => x > now).Select(x => (long?)x).Min();

        // Use the full known route to protect other windows, but propose only
        // its first operation. Rebind the remainder after personal feedback.
        public Proposal Consider(long now, long place)
        {
            reconsider = null;
            var opportunities = !timeSensitive ? null : new List<(Aim, long, long, long)>();
            var result = Propose(now, place, opportunities);
            result.ChosenBy = trialOwner;
            if (opportunities != null) result.Opportunities = opportunities.AsReadOnly();
            result.ReconsiderAt = reconsider;
            if (result.Step != null)
                result.ExpectedFinish = checked(now + (result.Step.Seconds - Credit(result.Step.Id)));
            return result;
        }

        Proposal Propose(long now, long place, List<(Aim, long, long, long)> opportunities)
        {
            var needs = new Dictionary<Aim, long>();
            foreach (var s in shares)
            {
                if (s.Share.Place != place || !seen.TryGetValue((s.Object, s.Share.Property), out var stock))
                    continue;
                if (s.Share.ReviewAfter(now, s.Case) is long dueForReview) RevisitAt(now, dueForReview);
                var estimate = s.Share.ForecastSeen(now, stock, s.Case);
                if (estimate.FirstGap != null && estimate.RequiredNow > stock)
                    needs.Add(new Aim(s.Object, s.Share.Property, estimate.RequiredNow, s.Effect, minimum: true),
                        estimate.FirstGap.At);
            }
            var personal = methods.Concerns(occasions.Count == 0 ? null : validUntil);
            var aims = MergeUndertakings(now, needs, personal, out var terms).Concat(PaymentConcerns()).Where(aim =>
            {
                if (!Recognize(aim, now, out var period)) return false;
                if (!aim.Undertaken && terms?.ContainsKey(aim) != true && ExpectingHelp(aim, now))
                    return false;
                aim.Period = period;
                return !aim.Reached(seen[(aim.Object, aim.Property)]) || NeedsRenewal(aim, now);
            }).ToArray();
            var until = free.SingleOrDefault(x => x.From <= now && now < x.Until).Until;
            if (aims.Length == 0) return new Proposal("no_difference", aims);
            if (until <= now) return new Proposal("outside_known_time", aims);
            Rebind();
            var ways = new List<(Aim Aim, Route Route, long Until, long Remaining)>();
            var scheduled = timeSensitive ? new List<TimedRoute>() : null;
            var availableNow = timeSensitive ? new HashSet<Route>() : null;
            void Openings(Aim goal, Route route, IReadOnlyList<(long Earliest, long Latest)> slots)
            {
                foreach (var slot in slots)
                {
                    opportunities.Add((goal, route.First.Id, slot.Earliest, slot.Latest));
                    RevisitAt(now, slot.Earliest);
                    if (slot.Latest < long.MaxValue) RevisitAt(now, slot.Latest + 1);
                }
                if (slots[0].Earliest == now) availableNow.Add(route);
            }
            // Do not spend another supply just to open early. Expose an
            // earlier phase only when the usual one cannot preserve the need
            // or cannot coexist with the other concern at any later start.
            List<(Aim Aim, long Limit)> alternativesToCheck = null;
            void Renewals(Aim aim, long limit, bool earlier)
            {
                if (!aim.Period.HasValue) return;
                if (Sustain(aim, now, limit, earlier, ways, scheduled, Openings)) return;
                foreach (var plan in RenewalOptions(aim, now, limit, earlier, op => Credit(op.Id)))
                {
                    Openings(aim, plan.Route, plan.Openings);
                    scheduled.Add(plan);
                    ways.Add((aim, plan.Route, plan.Openings.Last().Latest + plan.Durations[0], plan.Durations[0]));
                }
            }
            foreach (var aim in aims)
            {
                // Other openings may be reserved in thought, but one route
                // must fit a single stretch and only its first act starts.
                bool lookAhead = aims.Length > 1 && !aims.Any(x => x.Period.HasValue) && free.Count > 1;
                long limit = lookAhead ? free.Max(slot => slot.Until) : until;
                if (aim.Period.HasValue)
                    limit = aim.Period.Value.From > now ? aim.Period.Value.From : aim.Period.Value.Until - 1;
                if (aim.Reached(seen[(aim.Object, aim.Property)]))
                    limit = RenewalAt(aim);
                if (closes.TryGetValue((aim.Object, aim.Property), out long deadline)) limit = Math.Min(limit, deadline);
                if (needs.TryGetValue(aim, out long due)) limit = Math.Min(limit, due);
                if (limit <= now) continue;
                int before = ways.Count;
                void TryWindow(long limit)
                {
                    long available = lookAhead ? free.Max(slot =>
                        Math.Min(limit, slot.Until) - Math.Max(now, slot.From)) : limit - now;
                    if (available <= 0) return;
                    Renewals(aim, limit, false);
                    long extra = pauses.Count == 0 ? 0 : pauses.Values.Max(x => x.Seconds);
                    long horizon = available + Math.Min(extra, long.MaxValue - available);
                    foreach (var route in methods.Plans(aim, horizon, aim.Undertaken))
                    {
                        if (aim.Payment != null && (route.Steps.Count != 1 ||
                            !IsTransfer(route.First, aim.Object, aim.Payment))) continue;
                        long remaining = route.Seconds - Credit(route.First.Id);
                        if (remaining > available || route.Steps.Any(s => blocked.ContainsKey(s.Id))) continue;
                        if (timeSensitive)
                        {
                            var forecast = Estimate(aim, route, remaining, limit, now);
                            var slots = forecast.Starts(now);
                            if (slots.Count == 0) continue;
                            Openings(aim, route, slots);
                            scheduled.Add(forecast);
                        }
                        ways.Add((aim, route, limit, remaining));
                    }
                    if (ways.Count == before) Renewals(aim, limit, true);
                    else if (aims.Length == 2 && aim.Period.HasValue && aim.Period.Value.From > now &&
                        aim.Period.Value.From < aim.Period.Value.Until && !aim.Reached(seen[(aim.Object, aim.Property)]))
                        (alternativesToCheck ??= new List<(Aim, long)>()).Add((aim, limit));
                }

                if (terms != null && terms.TryGetValue(aim, out var dates))
                {
                    // Keep the earliest promise that can still be honoured.
                    // Missing one does not cancel a later one or a personal need.
                    foreach (long date in dates.Distinct().OrderBy(d => d))
                    {
                        TryWindow(Math.Min(limit, date));
                        if (ways.Count > before || date >= limit) break;
                    }
                    if (ways.Count > before || aim.Undertaken || dates.Any(d => d >= limit)) continue;
                }
                TryWindow(limit);
            }
            // An unsolved watch can need help while another task still has
            // time. Ask only if saying the words leaves that task possible.
            Proposal WithHelp(Proposal proposal)
            {
                if (aims.Length > 1 && aims.Any(x => x.Period.HasValue))
                    proposal.Shareable = Appeals(now, until, ways, terms,
                        aims.Where(x => !ways.Any(w => w.Aim.Key == x.Key)), scheduled);
                return proposal;
            }
            // Form a possible experiment from this person's own evidence.
            // When there is a known solution it takes a practiced, still
            // applicable alternative to put the conjecture alongside it.
            var tests = new Dictionary<Route, Proposal>();
            // An unrelated unsolved shortage need not erase a practiced
            // alternative for the one end with a feasible opening.
            var focus = aims.Length == 1 ? aims[0] : contrasts.Count != 0 && ways.Count != 0 &&
                ways.All(w => w.Aim.Key == ways[0].Aim.Key) ? ways[0].Aim : null;
            if (contrasts.Count != 0 && focus != null && terms == null && !focus.Period.HasValue)
            {
                var aim = focus;
                var candidates = new List<Proposal>();
                bool known = ways.Count != 0;
                var direct = Explore(now, until, new[] { aim }, needs, Array.Empty<(Aim, Route, long, long)>(),
                    place, candidates);
                if (!known && direct.Step != null) return direct;
                if (!known && candidates.Any(p => p.Probe != null)) return direct;
                foreach (var p in candidates)
                {
                    var route = p.Preparation ?? new Route(new[] { p.Step }, p.Step.Seconds);
                    var forecast = p.IntendedTest ?? p.Probe;
                    if (known && (p.Probe != null && p != direct || forecast.Discriminates ||
                        !Recalls(aim, place, Sequence(aim, route, forecast)))) continue;
                    long remaining = route.Seconds - Credit(route.First.Id);
                    long limit = until;
                    if (closes.TryGetValue((aim.Object, aim.Property), out long close)) limit = Math.Min(limit, close);
                    if (needs.TryGetValue(aim, out long due)) limit = Math.Min(limit, due);
                    if (remaining > limit - now) continue;
                    if (timeSensitive)
                    {
                        var plan = Estimate(aim, route, remaining, limit, now);
                        var slots = plan.Starts(now);
                        if (slots.Count == 0) continue;
                        Openings(aim, route, slots);
                        scheduled.Add(plan);
                    }
                    tests.Add(route, p);
                    p.Explanations = direct.Explanations;
                    ways.Add((aim, route, limit, remaining));
                }
                if (ways.Count == 0) return direct;
            }
            if (ways.Count == 0) return WithHelp(Explore(now, until, aims, needs, ways, place));

            // An experiment can precede known work only when doing the
            // known work first would lose the chance, and FitsProbe has
            // already protected the time and inputs needed afterwards.
            if (contrasts.Count != 0 && aims.Any(x => closes.ContainsKey((x.Object, x.Property)) &&
                !ways.Any(w => w.Aim.Key == x.Key)))
            {
                var unresolved = aims.Where(x => !ways.Any(w => w.Aim.Key == x.Key)).ToArray();
                var attempt = Explore(now, until, unresolved, needs, ways, place);
                if (attempt.Probe?.Discriminates == true &&
                    closes.TryGetValue((attempt.Probe.Object, attempt.Probe.Property), out long end))
                {
                    long slack = end - now - (attempt.Step.Seconds - Credit(attempt.Step.Id));
                    if (ways.All(w => w.Route.First.Seconds - Credit(w.Route.First.Id) > slack))
                        return attempt;
                }
            }

            int ends = ways.Select(w => w.Aim.Key).Distinct().Count();
            var starts = ends > 1 ? JointWork.Starts(now, ways, free, seen, validUntil) : null;
            bool pair = starts == null && timeSensitive && ends == 2;
            bool joint = ends > 1 && !pair;
            bool rolling = joint && starts == null && timeSensitive;
            if (joint && starts == null && !rolling) return new Proposal("uncertain_joint_window", aims);
            if (joint && !rolling && starts.Count != 0 && starts.Values.Min() > now)
            {
                RevisitAt(now, starts.Values.Min());
                return new Proposal("waiting_for_window", aims);
            }
            if (!joint && !pair && !ways.Any(w => w.Aim.Period.HasValue))
            {
                ways.RemoveAll(w => w.Remaining > until - now);
                if (ways.Count == 0) return new Proposal("waiting_for_window", aims);
            }
            if (pair && alternativesToCheck != null && !Timing.NextJoint(now, scheduled, seen).HasValue)
                foreach (var option in alternativesToCheck) Renewals(option.Aim, option.Limit, true);
            if (timeSensitive)
            {
                if (availableNow.Count == 0) return WithHelp(new Proposal("waiting_for_effect", aims));
                // With two concerns a future opening still needs its time.
                // Do not offer it as a present substitute for the same end.
                if (!pair && !joint) ways.RemoveAll(w => !availableNow.Contains(w.Route));
            }

            // Alternative routes to one end do not demand two slots. When
            // their openings differ we need distinguishing personal evidence.
            var offers = new List<Offer>();
            bool alternatives = ends == 1;
            var automatic = new Dictionary<Route, string>();
            var failed = new HashSet<long>();
            var recollections = new Dictionary<(long, string, string), IReadOnlyList<string>>();
            foreach (var group in ways.GroupBy(w => w.Route.First.Id))
            {
                var present = group.Where(w => joint && !rolling ? w.Remaining <= until - now :
                    !(pair || rolling) || availableNow.Contains(w.Route)).ToArray();
                bool started = present.Length != 0 && pauses.ContainsKey(group.Key) || present.Any(w =>
                    begun.TryGetValue(w.Aim.Key, out var trial) && trial.Supports(w.Aim, w.Route));
                bool allFailed = alternatives && present.Length > 0;
                foreach (var option in present)
                {
                    var aim = option.Aim;
                    var context = (aim.Object, aim.Property, aim.Effect);
                    if (!recollections.TryGetValue(context, out var recalled))
                        recollections.Add(context, recalled = RecallPractice(aim, place));
                    if (recalled.Count == 0 && missed.Count == 0)
                    {
                        allFailed = false;
                        continue;
                    }
                    tests.TryGetValue(option.Route, out var test);
                    string path = Sequence(aim, option.Route, test?.IntendedTest ?? test?.Probe);
                    if (recalled.Contains(path)) automatic[option.Route] = path;
                    if (!missed.Contains((aim.Object, aim.Property, aim.Effect, role, place, path)) ||
                        !habits.Avoids(aim.Property, aim.Effect, role, place, path)) allFailed = false;
                }
                if (allFailed) failed.Add(group.Key);
                long seconds = pair || joint ? group.First().Route.First.Seconds - Credit(group.Key)
                    : group.Max(w => w.Remaining);
                offers.Add(new Offer(group.Key, seconds, group.Min(w => w.Until), started));
            }
            if (reviewingStep.HasValue) reviewingAvailable = offers.Any(o => o.Key == reviewingStep.Value);
            var verdict = rolling ? Choice.DecideCore(now, offers, grounds, Person, receipts.Values, false, seen,
                    (head, retained) => LeavesOpenings(now, head.Key, scheduled, retained))
                : joint ? WeighTogether(now, offers, ways, starts) : pair
                ? Choice.DecideCore(now, offers, grounds, Person, receipts.Values, false, seen,
                    (head, retained) => Timing.Together(now, head.Key, scheduled, retained, seen))
                : Choice.Decide(now, offers, grounds, Person, receipts.Values, true, seen);
            if (alternatives && verdict.Reason == "undetermined" && !offers.Any(o => pauses.ContainsKey(o.Key)))
                verdict = ReconsiderMethods(now, offers, ways, automatic, failed);
            if (pair && (verdict.Reason == "no_joint_window" || verdict.Reason == "accepted_risk") &&
                scheduled.Any(r => r.Cycle > 0) && Timing.NextJoint(now, scheduled, seen) is long later && later > now)
            {
                RevisitAt(now, later);
                return new Proposal("waiting_for_effect", aims);
            }
            if (!verdict.First.HasValue)
            {
                ReviewChoice(now, until, ways, starts);
                var hold = new Proposal(verdict.Reason, aims);
                // A known opening or change of evidence may arrive before
                // a check could finish. At that boundary decide afresh.
                long budget = (NextReview(now) ?? until) - now - 1;
                if (budget >= 3 && (alternatives || starts != null))
                {
                    if (verdict.Reason == "undetermined")
                        AttachClues(hold, now, ways.Select(w => (w.Route, w.Until, w.Remaining)), verdict, budget);
                    CheckConditions(hold, now, budget, offers, ways, alternatives);
                    if (verdict.Reason == "no_joint_window" && starts != null && starts.Count == 0)
                        CheckShortage(hold, now, budget, ways);
                }
                if ((joint || pair) && verdict.Reason == "no_joint_window")
                {
                    hold.Shareable = Appeals(now, until, ways, terms, aims, scheduled);
                    return hold;
                }
                return WithHelp(hold);
            }
            var chosen = ways.Where(x => x.Route.First.Id == verdict.First &&
                (!(pair || rolling) || availableNow.Contains(x.Route)) && (!joint || rolling || x.Remaining <= until - now)).ToArray();
            bindings.TryGetValue(verdict.First.Value, out var binding);
            var displaced = automatic.Where(pair => alternatives && pair.Key.First.Id != verdict.First &&
                grounds.Any(g => g.First == verdict.First && g.Other == pair.Key.First.Id &&
                    verdict.Grounds.TryGetValue(g.Id, out var standing) && standing == Standing.Supported))
                .Select(pair => pair.Value).Distinct().ToArray();
            bool switched = displaced.Length > 0;
            bool byHabit = !switched && chosen.Any(w => automatic.ContainsKey(w.Route));
            // A conjecture is physically tested only when the present act
            // is the experiment itself. Its preparation is ordinary work.
            if (chosen.Length == 1 && tests.TryGetValue(chosen[0].Route, out var candidate))
            {
                candidate.Automatic = byHabit;
                candidate.DeliberateSwitch = switched;
                candidate.Displaced = displaced;
                if (begun.TryGetValue(chosen[0].Aim.Key, out var prior) &&
                    prior.Supports(chosen[0].Aim, chosen[0].Route)) candidate.Continuing.Add(chosen[0].Aim);
                return candidate;
            }
            var proposal = new Proposal(rolling && verdict.Reason == "preserved" ? "next_opening" : verdict.Reason,
                chosen.Select(x => x.Aim).Distinct().ToArray(),
                chosen[0].Route.First, byHabit, binding, switched,
                chosen.Where(w => w.Route.Steps.Count == 1).Select(w => w.Aim).ToArray());
            proposal.Displaced = displaced;
            proposal.AtRisk = verdict.AtRisk;
            proposal.TailSeconds = chosen.GroupBy(w => w.Aim).ToDictionary(g => g.Key,
                g => g.Min(w => w.Route.Seconds - w.Route.First.Seconds));
            if (reports.Count != 0)
                proposal.Inputs = InputsFor(chosen.Select(w => w.Route));
            proposal.Restoring = chosen.Any(w => w.Aim.Period.HasValue && w.Aim.Period.Value.From <= now &&
                !w.Aim.Reached(seen[(w.Aim.Object, w.Aim.Property)]));
            foreach (var w in chosen)
                if (begun.TryGetValue(w.Aim.Key, out var trial) && trial.Supports(w.Aim, w.Route))
                    proposal.Continuing.Add(w.Aim);
            return WithHelp(proposal);
        }

        // For imitation, the measured start of a change bounds a retrial.
        // It does not tell the witness that someone had to prepare that level.
        public bool RepeatingObservation(Proposal proposal) =>
            proposal.ChosenBy == trialOwner && imitationHandles.Contains(proposal.Step.Id);

        // A person may recognize a useful intermediate change without
        // caring about it as an end in itself. Use only their own forecast.
        public IReadOnlyList<Aim> ExpectedEffects(Proposal proposal)
        {
            var effects = new List<Aim>(proposal.Concerns);
            foreach (var change in proposal.Step.Changes)
            {
                if (!seen.TryGetValue((change.Object, change.Property), out long before) ||
                    change.Delta < -before || change.Delta > long.MaxValue - before) continue;
                foreach (var effect in RecognizedEffects(change.Property, before, before + change.Delta))
                    effects.Add(Interpretation(change.Object, effect));
            }
            return effects;
        }

        public void Feedback(Proposal proposal, long source, long day, long place, bool happened) =>
            Feedback(proposal, source, day, place, happened, null);

        public void Feedback(Proposal proposal, long source, long day, long place, bool happened, long? at,
            bool helpNoticed = false, bool attemptFailed = false)
        {
            if (day < 0 || place <= 0) throw new ArgumentOutOfRangeException();
            // A motion and its feedback may describe the same attempt,
            // but another person's demonstration can never pay for ours.
            if (proposal.ChosenBy != trialOwner || proposal.Settled || motionWitnesses.ContainsKey(source) ||
                proposal.MotionOwner != null && proposal.MotionWitness != source ||
                recordedMotions.Contains(source) && proposal.MotionOwner != trialOwner ||
                !habits.Witness(source)) return;
            proposal.Settled = true;
            var step = proposal.Step;
            pauses.Remove(step.Id);
            if (!happened)
            {
                if (!proposal.NewSupply) blocked[step.Id] = step;
                if (attemptFailed) RecordSetback(proposal, place);
                return;
            }
            if (at.HasValue) Performed(proposal, at.Value);
            if (earned.Count != 0) RecognizeTransfer(proposal);
            if (at.HasValue) RememberDurations(proposal, at.Value);
            // The same opening can support two distinct purposes. Keep its
            // evidence together even if the later steps finish on different days.
            bool matched = true;
            if (proposal.Probe != null && !Tried(proposal, source, out matched))
            {
                foreach (var goal in proposal.Concerns) begun.Remove(goal.Key);
                return;
            }
            RecordIntermediate(proposal, helpNoticed || proposal.Continuing.Any(a =>
                begun.TryGetValue(a.Key, out var prior) && prior.HelpNoticed));
            HashSet<(string, string)> shared = null;
            foreach (var aim in proposal.Concerns)
            {
                var key = aim.Key;
                if (!proposal.Continuing.Contains(aim) || !begun.TryGetValue(key, out var trial))
                {
                    if (proposal.Concerns.Count > 1) shared ??= new HashSet<(string, string)>();
                    begun[key] = trial = new Trial { Shared = shared, Goal = aim,
                        Automatic = proposal.Automatic, Displaced = proposal.Displaced };
                }
                if (proposal.DeliberateSwitch) trial.Displaced = proposal.Displaced;
                // A change of course can invalidate the habitual opening.
                // Judge the actual sequence, including its finishing act.
                trial.Automatic = proposal.Automatic && !(trial.Displaced?.Count > 0);
                trial.HelpNoticed |= helpNoticed;
                trial.Steps.Append(Act(aim, step, proposal.Probe));
                foreach (var observed in proposal.Observed)
                    trial.Progress[observed.Key] = observed.Value;
                if (!seen.TryGetValue((aim.Object, aim.Property), out long actual)) continue;
                bool reached = aim.Reached(actual);
                if (!reached && !proposal.Expected.Contains(aim)) continue;
                // Seeing a need met by someone else ends this episode. It
                // neither proves nor disproves the technique we were trying.
                if (reached && (!proposal.Observed.TryGetValue((aim.Object, aim.Property), out var own) ||
                    aim.Reached(own.Before) || !aim.Reached(own.After)))
                {
                    begun.Remove(key);
                    continue;
                }
                // The physical operation may have succeeded while its expected
                // benefit did not. This differs from a blocked attempt.
                if (!reached) blocked[step.Id] = step;
                bool fresh = trial.Shared == null || trial.Shared.Add((aim.Property, aim.Effect));
                // A useful surprise is still contrary evidence for the
                // particular prediction that motivated the experiment.
                RecordHandsOn(proposal, aim, reached && matched, trial.HelpNoticed);
                if (!reached || fresh) LearnPractice(trial, aim, reached && matched, day, place);
                begun.Remove(key);
            }
        }
    }
}
