using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    public sealed partial class Methods
    {
        // A conjecture can justify making a missing input, but it must
        // never remain in the repertoire or serve as its own preparation.
        internal IEnumerable<Route> Preparing(Aim aim, Operation guess, long available)
        {
            LearnMeasured(guess);
            try
            {
                return Plans(aim, available).Where(r => r.Steps.Count > 1 &&
                    r.Steps.Last().Id == guess.Id && r.First.Id != guess.Id).ToArray();
            }
            finally { Forget(guess.Id); }
        }
    }

    public sealed partial class Resident
    {
        // Record the shape of the act as the person understood it. Keep
        // requirements and effects on the same thing together. Local handles,
        // names of particular objects and the order of registration do not travel.
        static string Field(string text) => text.Length.ToString(CultureInfo.InvariantCulture) + ":" + text;

        string Act(Aim aim, Operation step, Probe probe)
        {
            if (probe != null) return Field(probe.PracticeKey);
            var parts = step.Requirements.Select(r => (r.Object, Detail: "r" + Field(r.Property) +
                    FormattableString.Invariant($"{r.Min}/{r.Max}")))
                .Concat(step.Changes.Select(c => (c.Object, Detail: "c" + Field(c.Property) +
                    FormattableString.Invariant($"{c.Delta}/{step.Lifetime(c.Object, c.Property)}"))))
                .GroupBy(p => p.Object).Select(g => (g.Key == aim.Object ? "self" : "other") +
                    string.Concat(g.Select(p => Field(p.Detail)).OrderBy(s => s, StringComparer.Ordinal)));
            var origin = imitationHandles.Contains(step.Id) ? "observed/" : "act/";
            return Field(origin + Field(step.Name) + step.Seconds.ToString(CultureInfo.InvariantCulture) + "/" +
                string.Concat(parts.OrderBy(s => s, StringComparer.Ordinal).Select(Field)));
        }

        string Sequence(Aim aim, Route route, Probe last = null)
        {
            var prefix = begun.TryGetValue(aim.Key, out var earlier) && earlier.Supports(aim, route)
                ? earlier.Steps.ToString() : "";
            return prefix + string.Concat(route.Steps.Select((step, i) =>
                Act(aim, step, i + 1 == route.Steps.Count ? last : null)));
        }

        // Losing access to a prerequisite warrants a deliberate retry here.
        // It does not invalidate the skill on another object or elsewhere.
        readonly HashSet<(long Object, string Property, string Effect, string Role, long Place, string Method)>
            interruptedPractice = new HashSet<(long, string, string, string, long, string)>();

        IReadOnlyList<string> RecallPractice(Aim aim, long place)
        {
            var learned = habits.Recall(aim.Property, aim.Effect, role, place);
            if (interruptedPractice.Count == 0 || learned.Count == 0) return learned;
            return learned.Where(m => !interruptedPractice.Contains(
                (aim.Object, aim.Property, aim.Effect, role, place, m))).ToArray();
        }

        bool Recalls(Aim aim, long place, string method) => RecallPractice(aim, place).Contains(method);

        void PrepareTrial(Aim aim, Probe forecast, Operation step, long now, long limit, List<Proposal> candidates)
        {
            if (blocked.ContainsKey(step.Id) || limit <= now || step.Seconds >= limit - now ||
                undertakings.Count != 0 || earned.Count != 0 ||
                !step.Requirements.Any(r => seen.TryGetValue((r.Object, r.Property), out long n) && n < r.Min))
                return;

            long extra = pauses.Count == 0 ? 0 : pauses.Values.Max(v => v.Seconds);
            long span = limit - now;
            foreach (var route in methods.Preparing(aim, step, span + Math.Min(extra, long.MaxValue - span)))
            {
                long left = route.Seconds - Credit(route.First.Id);
                if (left > span || route.Steps.Any(s => blocked.ContainsKey(s.Id)) ||
                    !Estimate(aim, route, left, limit, now).Starts(now).Any(s => s.Earliest == now)) continue;
                // Preparing supplies must not alter what was to be tested.
                if (route.Steps.Take(route.Steps.Count - 1).Any(s => s.Changes.Any(c =>
                    c.Object == aim.Object && (c.Property == aim.Property ||
                        forecast.Hypotheses.Any(h => h.Viable && h.Conditions.ContainsKey(c.Property)))))) continue;
                bindings.TryGetValue(route.First.Id, out var binding);
                candidates.Add(new Proposal("prepare_trial", new[] { aim }, route.First, binding: binding)
                {
                    Preparation = route, IntendedTest = forecast,
                    Inputs = InputsFor(new[] { route }),
                    TailSeconds = new Dictionary<Aim, long> { [aim] = route.Seconds - route.First.Seconds }
                });
            }
        }

        // A current discriminating test or a cheaper, equally informative
        // trial still has its own reason. Familiarity cannot resolve a choice
        // between different needs, or override a contrary forecast.
        Proposal PracticedTrial(List<Proposal> options, long place)
        {
            var choice = SelectTrial(options);
            if (place <= 0 || options.Count == 0) return choice;
            bool Familiar(Proposal p)
            {
                var aim = p.Concerns[0];
                var route = new Route(new[] { p.Step }, p.Step.Seconds);
                return !p.Probe.Discriminates && Recalls(aim, place, Sequence(aim, route, p.Probe));
            }
            if (choice == null && options.All(p => p.Concerns[0].Key == options[0].Concerns[0].Key &&
                !p.Probe.Discriminates && p.Step.Seconds == options[0].Step.Seconds))
            {
                var recalled = options.Where(Familiar).Take(2).ToArray();
                if (recalled.Length == 1 && options.All(p => !CostsMore(recalled[0].Step, p.Step)))
                    choice = recalled[0];
            }
            if (choice != null)
            {
                choice.Automatic = Familiar(choice);
                var aim = choice.Concerns[0];
                if (begun.TryGetValue(aim.Key, out var trial) &&
                    trial.Supports(aim, new Route(new[] { choice.Step }, choice.Step.Seconds)))
                    choice.Continuing.Add(aim);
            }
            return choice;
        }

        static bool CostsMore(Operation a, Operation b) => a.Changes.Any(c => c.Delta < 0 &&
            !b.Changes.Any(d => c.Object == d.Object && c.Property == d.Property && d.Delta <= c.Delta));

        // A pause, a refused attempt or a coincident change supplies no
        // evidence. Compare only ways of meeting this very same need.
        readonly HashSet<(long Object, string Property, string Effect, string Role, long Place, string Method)>
            missed = new HashSet<(long, string, string, string, long, string)>();

        void LearnPractice(Trial trial, Aim aim, bool reached, long day, long place)
        {
            // A known contribution to any step prevents this sequence
            // from establishing or restoring an independent routine.
            if (trial.HelpNoticed && reached) return;
            string method = trial.Steps.ToString();
            var here = (aim.Object, aim.Property, aim.Effect, role, place, method);
            interruptedPractice.Remove(here);
            if (!reached) missed.Add(here);
            else missed.Remove(here);
            if (!reached || !trial.Automatic)
                habits.Observe(day, aim.Property, aim.Effect, role, place, method, reached, trial.Displaced);
        }

        // Deliberation still owns the decision. Never use familiarity to
        // break a conflict between purposes or dislodge work in progress.
        Verdict ReconsiderMethods(long now, List<Offer> offers,
            List<(Aim Aim, Route Route, long Until, long Remaining)> ways,
            Dictionary<Route, string> familiar, HashSet<long> failed)
        {
            bool Easier(Route alternative, Route habitual) =>
                alternative.Steps.Count == 1 && habitual.Steps.Count == 1 &&
                alternative.Seconds <= habitual.Seconds && !CostsMore(alternative.First, habitual.First) &&
                (alternative.Seconds < habitual.Seconds || CostsMore(habitual.First, alternative.First));

            bool Equivalent(Operation a, Operation b) => a.Seconds == b.Seconds &&
                a.Changes.Count == b.Changes.Count && a.Changes.All(c => b.Changes.Contains(c) &&
                    a.Lifetime(c.Object, c.Property) == b.Lifetime(c.Object, c.Property));

            var openings = new HashSet<long>();
            foreach (var pair in familiar)
            {
                var better = ways.Where(w => !failed.Contains(w.Route.First.Id) && Easier(w.Route, pair.Key))
                    .Select(w => w.Route.First.Id).Distinct().ToArray();
                if (better.Length == 0) openings.Add(pair.Key.First.Id);
                else openings.UnionWith(better);
            }
            if (openings.Count == 0 && failed.Count > 0)
                openings.UnionWith(offers.Where(o => !failed.Contains(o.Key)).Select(o => o.Key));
            // Seeing a second way to produce the very same changes need
            // not paralyse a worker who already knows how. This makes no
            // claim that the two activities share a physical realization.
            if (openings.Count == 0 && offers.Any(o => imitations.ContainsKey(o.Key)))
            {
                var familiarSteps = ways.Select(w => w.Route.First)
                    .Where(s => !imitationHandles.Contains(s.Id) && !failed.Contains(s.Id));
                foreach (var step in familiarSteps)
                    if (ways.All(w => Equivalent(w.Route.First, step))) openings.Add(step.Id);
            }
            // Only break a tie between equivalent, directly imitated acts.
            // Do not rank purposes, costs, or speculative tests by confidence.
            if (openings.Count == 0 && ways.Count > 1 && ways.All(w =>
                w.Route.Steps.Count == 1 && imitations.ContainsKey(w.Route.First.Id) &&
                w.Aim.Key == ways[0].Aim.Key && Equivalent(w.Route.First, ways[0].Route.First)))
            {
                foreach (var w in ways)
                {
                    var step = w.Route.First;
                    var belief = Judgment(step.Name, w.Aim.Property, w.Aim.Effect);
                    if (!failed.Contains(step.Id) && (belief == PracticeJudgment.Alone ||
                        belief == PracticeJudgment.Transferred)) openings.Add(step.Id);
                }
            }
            if (offers.Any(o => o.Started))
                openings.IntersectWith(offers.Where(o => o.Started).Select(o => o.Key));
            return Choice.Decide(now, offers.Select(o => new Offer(o.Key, o.Seconds, o.Until,
                openings.Contains(o.Key))), grounds, Person, receipts.Values, true, seen);
        }
    }
}
