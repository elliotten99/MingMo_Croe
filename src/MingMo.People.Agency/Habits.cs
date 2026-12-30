using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core.People.Agency
{
    // An opening move is learned only after the intended effect was verified.
    // The trigger and purpose define the problem. Place or role may vary, but
    // transfer across either needs a contrast with the other held fixed.
    public sealed class Habits
    {
        private sealed class History
        {
            internal string Candidate, Established;
            internal int FirstDay;
            internal readonly HashSet<string> Failed = new HashSet<string>();
        }

        private readonly Dictionary<(string trigger, string purpose, string role, string place), History>
            histories = new Dictionary<(string, string, string, string), History>();
        private readonly HashSet<string> witnessed = new HashSet<string>();

        internal void Record(string source, int day, string trigger, string purpose,
            string role, string place, string opening, bool success, bool independent, bool deliberate)
        {
            if (!witnessed.Add(source)) return;
            var key = (trigger, purpose, role, place);
            if (!histories.TryGetValue(key, out var history))
                histories[key] = history = new History();
            if (!success)
            {
                history.Failed.Add(opening);
                if (history.Candidate == opening) history.Candidate = null;
                return;
            }
            if (!independent) return;
            // Being left with only one tool is no evidence against a working habit.
            if (!deliberate && history.Established != null && history.Established != opening
                && !history.Failed.Contains(history.Established)) return;
            history.Failed.Remove(opening);
            if (history.Candidate != opening)
            {
                history.Candidate = opening;
                history.FirstDay = day;
            }
            else if (day > history.FirstDay) history.Established = opening;
        }

        public string Recall(string trigger, string purpose, string role, string place)
        {
            histories.TryGetValue((trigger, purpose, role, place), out var here);
            if (here?.Established != null)
                return here.Failed.Contains(here.Established) ? null : here.Established;

            var comparable = histories.Where(x => x.Key.trigger == trigger && x.Key.purpose == purpose
                && (x.Key.role == role || x.Key.place == place) && x.Value.Candidate != null).ToArray();
            var alternatives = comparable.Select(x => x.Value.Candidate).Distinct().ToArray();
            if (alternatives.Length != 1 || here?.Failed.Contains(alternatives[0]) == true) return null;

            bool Contrast(IEnumerable<History> samples)
            {
                var valid = samples.Where(h => !h.Failed.Contains(alternatives[0])).ToArray();
                return valid.Length >= 2 && (valid.Any(h => h.Established == alternatives[0])
                    || valid.Select(h => h.FirstDay).Distinct().Count() >= 2);
            }
            return Contrast(comparable.Where(x => x.Key.role == role).Select(x => x.Value)) ||
                Contrast(comparable.Where(x => x.Key.place == place).Select(x => x.Value))
                ? alternatives[0] : null;
        }
    }
}
