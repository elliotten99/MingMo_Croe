using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    // Opening evidence. A remembered effect is not a job or an assigned goal.
    public sealed class Background
    {
        public long Person { get; }
        public string Role { get; }
        public Listener Language { get; }
        public IEnumerable<long> KnownMethods => Skills.Select(s => s.Id);
        internal readonly List<Operation> Skills = new List<Operation>();
        internal readonly List<(string Effect, string Property, long Amount)> Observations =
            new List<(string, string, long)>();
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
            Observations.Add((effect, property, amount));
        public void Remember(long obj, string property, long amount) => Beliefs.Add((obj, property, amount));
        public void Learned(Operation operation) => Skills.Add(operation.Snapshot());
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
        public bool Automatic { get; }
        internal Proposal(string reason, Aim[] aims, Operation step = null, bool automatic = false)
        {
            Step = step;
            Reason = reason;
            Concerns = Array.AsReadOnly(aims);
            Automatic = automatic;
        }
    }

    // Private experience of one person. No lookup of physical feasibility,
    // permissions, settled time, other residents or unseen future events here.
    public sealed class Resident
    {
        readonly Methods methods = new Methods();
        readonly Ground[] grounds;
        readonly Dictionary<long, ChoiceEvidence> receipts = new Dictionary<long, ChoiceEvidence>();
        readonly Dictionary<(long, string), long> closes;
        readonly List<(long From, long Until)> free;
        readonly HashSet<long> blocked = new HashSet<long>();
        readonly Customs habits = new Customs();
        readonly Dictionary<(long, string, string), (long Source, string Opening, bool Automatic)> begun =
            new Dictionary<(long, string, string), (long, string, bool)>();
        readonly string role;
        readonly (long Object, Provision Share, string Effect, string Case)[] shares;
        readonly Dictionary<(long, string), long> seen = new Dictionary<(long, string), long>();
        public Listener Language { get; }
        public long Person => Language.Person;

        public Resident(Background prior)
        {
            Language = prior.Language.Copy();
            role = prior.Role;
            shares = prior.Shares.Where(s => prior.Interests.Contains(s.Effect)).ToArray();
            foreach (var skill in prior.Skills) methods.Learn(skill);
            foreach (var v in prior.Interests) methods.Value(v);
            foreach (var e in prior.Observations) methods.Experience(e.Effect, e.Property, e.Amount);
            foreach (var e in prior.Beliefs) Notice(e.Object, e.Property, e.Amount);
            free = prior.Free.ToList();
            closes = new Dictionary<(long, string), long>(prior.Deadlines);
            grounds = prior.Grounds.ToArray();
            if (grounds.GroupBy(g => g.Id).Any(g => g.Count() != 1))
                throw new ArgumentException("Ambiguous personal grounds");
        }

        public void Notice(ChoiceEvidence evidence)
        {
            if (evidence.Actor == Person && evidence.Recognized) receipts[evidence.Id] = evidence;
        }

        public void Notice(long obj, string property, long quantity)
        {
            methods.See(obj, property, quantity);
            seen[(obj, property)] = quantity;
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
                .Where(x => x > now).Select(x => (long?)x).Min();

        // Use the full known route to protect other windows, but propose only
        // its first operation. Rebind the remainder after personal feedback.
        public Proposal Consider(long now, long place)
        {
            var needs = new Dictionary<Aim, long>();
            foreach (var s in shares)
            {
                if (s.Share.Place != place || !seen.TryGetValue((s.Object, s.Share.Property), out var stock))
                    continue;
                var estimate = s.Share.Forecast(now, s.Case);
                if (estimate.FirstGap != null && estimate.RequiredNow > stock)
                    needs.Add(new Aim(s.Object, s.Share.Property, estimate.RequiredNow, s.Effect),
                        estimate.FirstGap.At);
            }
            var aims = methods.Concerns().Concat(needs.Keys).ToArray();
            var until = free.SingleOrDefault(x => x.From <= now && now < x.Until).Until;
            if (aims.Length == 0) return new Proposal("no_difference", aims);
            if (until <= now) return new Proposal("outside_known_time", aims);
            var ways = new List<(Aim Aim, Route Route, long Until)>();
            foreach (var aim in aims)
            {
                long limit = closes.TryGetValue((aim.Object, aim.Property), out var deadline)
                    ? Math.Min(until, deadline) : until;
                if (needs.TryGetValue(aim, out long due)) limit = Math.Min(limit, due);
                if (limit <= now) continue;
                foreach (var route in methods.Plans(aim, limit - now, needs.ContainsKey(aim)))
                    if (!route.Steps.Any(s => blocked.Contains(s.Id))) ways.Add((aim, route, limit));
            }
            if (ways.Count == 0) return new Proposal("missing_method_or_window", aims);

            // Alternative routes to one end do not demand two slots. When
            // their openings differ we need distinguishing personal evidence.
            var offers = new List<Offer>();
            var automatic = new HashSet<long>();
            foreach (var group in ways.GroupBy(w => w.Route.First.Id))
            {
                bool started = group.Any(w => begun.ContainsKey(Key(w.Aim)));
                if (group.Any(w => habits.Recall(w.Aim.Property, w.Aim.Effect, role, place)
                    .Contains(w.Route.First.Name))) automatic.Add(group.Key);
                offers.Add(new Offer(group.Key, group.Max(w => w.Route.Seconds), group.Min(w => w.Until),
                    started || automatic.Contains(group.Key)));
            }
            var verdict = Choice.Decide(now, offers, grounds, Person, receipts.Values);
            if (!verdict.First.HasValue) return new Proposal(verdict.Reason, aims);
            var chosen = ways.Where(x => x.Route.First.Id == verdict.First).ToArray();
            return new Proposal(verdict.Reason, chosen.Select(x => x.Aim).Distinct().ToArray(),
                chosen[0].Route.First, automatic.Contains(verdict.First.Value));
        }

        static (long, string, string) Key(Aim a) => (a.Object, a.Property, a.Effect);

        public void Feedback(Proposal proposal, long source, long day, long place, bool happened)
        {
            var step = proposal.Step;
            if (!happened) { blocked.Add(step.Id); return; }
            foreach (var aim in proposal.Concerns)
            {
                var key = Key(aim);
                if (!begun.TryGetValue(key, out var trial))
                    begun.Add(key, trial = (source, step.Name, proposal.Automatic));
                if (seen.TryGetValue((aim.Object, aim.Property), out long actual) && actual == aim.Target)
                {
                    habits.Record(trial.Source, day, aim.Property, aim.Effect, role, place, trial.Opening,
                        true, automatic: trial.Automatic);
                    begun.Remove(key);
                }
            }
        }
    }
}
