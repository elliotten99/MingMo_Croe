using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    public sealed partial class Listener
    {
        // The referent here is the listener's reading of the spoken name.
        // The petitioner's private object key never enters the comparison.
        internal bool AnswersRequest(Utterance own) =>
            own != null && own.Speaker == Person && own.To != Person &&
            own.Complete && own.Kind == Saying.Accept && own.Reference is long request &&
            memory.TryGetValue(request, out var heard) && heard.Complete && heard.Kind == Saying.Ask &&
            heard.To == Person && heard.Speaker == own.To && own.At - heard.At >= heard.Parts.Count &&
            heard.Target == own.Target && heard.Action == own.Action && heard.Pay == own.Pay &&
            (heard.Name == own.Name || names.TryGetValue(own.Name, out long alias) && alias == own.Target);
    }

    public sealed partial class Methods
    {
        internal bool Understands(string effect) => experiences.Any(e => e.Effect == effect);

        internal IReadOnlyList<string> RecognizedEffects(string property, long before, long after)
        {
            if (before == after || before < 0 || after < 0 || experiences.Count == 0)
                return Array.Empty<string>();

            // Resolve the meaning before filtering by the observed change.
            // Seeing one property cannot disambiguate two uses of a word.
            return experiences.GroupBy(e => e.Effect, StringComparer.Ordinal)
                .Where(group => group.Count() == 1).Select(group => group.Single())
                .Where(e => e.Property == property && !e.Range.Contains(before) && e.Range.Contains(after))
                .Select(e => e.Effect).OrderBy(effect => effect, StringComparer.Ordinal).ToArray();
        }

        internal Aim Interpretation(long obj, string effect)
        {
            var meanings = experiences.Where(e => e.Effect == effect).Take(2).ToArray();
            if (obj <= 0 || meanings.Length != 1) return null;
            var meaning = meanings[0];
            return new Aim(obj, meaning.Property, meaning.Range, effect);
        }
    }

    public sealed partial class Resident
    {
        readonly HashSet<long> answered = new HashSet<long>();
        readonly List<(Aim Goal, long From, long Until)> undertakings = new List<(Aim, long, long)>();

        public bool Understands(string effect) => methods.Understands(effect);
        public Aim Interpretation(long obj, string effect) => methods.Interpretation(obj, effect);
        public IReadOnlyList<string> RecognizedEffects(string property, long before, long after) =>
            methods.RecognizedEffects(property, before, after);

        // Called before Notice installs the new observation. No prior reading
        // means no basis for attributing a change to the work just witnessed.
        public IReadOnlyList<string> ObservedEffects(long obj, string property, long after) =>
            seen.TryGetValue((obj, property), out long before)
                ? RecognizedEffects(property, before, after) : Array.Empty<string>();

        public bool Undertake(Utterance own)
        {
            if (!Language.AnswersRequest(own) || own.Clause != null ||
                own.At > long.MaxValue - own.Parts.Count) return false;
            long from = own.At + own.Parts.Count;
            if (own.Due <= from) return false;
            var goal = Interpretation(own.Target, own.Action);
            if (goal == null || !answered.Add(own.Reference.Value)) return false;
            if (seen.TryGetValue((goal.Object, goal.Property), out long amount) && goal.Reached(amount))
                return false;
            undertakings.Add((goal, from, own.Due ?? long.MaxValue));
            if (own.Pay != null) AcceptTerms(own);
            return true;
        }

        // A completed favour does not turn into a standing preference.
        void WitnessUndertakings(long obj, string property, long quantity)
        {
            if (undertakings.Count != 0)
                undertakings.RemoveAll(u => u.Goal.Object == obj && u.Goal.Property == property &&
                    u.Goal.Reached(quantity));
        }

        IEnumerable<Aim> MergeUndertakings(long now, Dictionary<Aim, long> needs, IEnumerable<Aim> concerns,
            out Dictionary<Aim, List<long>> terms)
        {
            terms = null;
            if (undertakings.Count == 0) return concerns.Concat(needs.Keys);
            var result = concerns.Concat(needs.Keys).ToList();
            undertakings.RemoveAll(u => u.Until <= now);
            foreach (var item in undertakings)
            {
                var goal = item.Goal;
                if (item.From > now)
                {
                    RevisitAt(now, item.From);
                    continue;
                }
                if (!seen.TryGetValue((goal.Object, goal.Property), out long amount) ||
                    goal.Reached(amount)) continue;
                var aim = result.FirstOrDefault(a => a.Key == goal.Key);
                if (aim == null)
                {
                    // Only this instance gets a motive. A similar object or a
                    // later recurrence of the same gap still needs its own.
                    aim = new Aim(goal.Object, goal.Property, goal.Range, goal.Effect) { Undertaken = true };
                    result.Add(aim);
                }
                // An impossible early promise cannot erase a later one or
                // shorten the person's independent reason to do this work.
                terms ??= new Dictionary<Aim, List<long>>();
                if (!terms.TryGetValue(aim, out var deadlines))
                    terms.Add(aim, deadlines = new List<long>());
                deadlines.Add(item.Until);
                if (item.Until != long.MaxValue) RevisitAt(now, item.Until);
            }
            return result;
        }
    }
}
