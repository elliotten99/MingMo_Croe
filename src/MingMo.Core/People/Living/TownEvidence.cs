using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.People.Agency.Living;

namespace MingMo.Core.People.Living
{
    internal sealed partial class Town
    {
        // Only the speaker's own words may enter the journal. The message
        // carries neither a host reading nor the listener's interpretation.
        internal bool Discuss(long now, long input, long player, long to, long obj, string property, bool ask)
        {
            if (input <= 0 || searches.ContainsKey(input) || walksByInput.ContainsKey(input) ||
                actions.ContainsKey(input) || !people.TryGetValue(player, out var p) || !p.Player) return false;
            var kind = ask ? Saying.Inquire : Saying.Report;
            if (requests.TryGetValue(input, out var prior))
                return prior.Kind == kind && prior.Speaker == player && prior.To == to &&
                    prior.Target == obj && prior.Action == property;
            if (to <= 0 || to == player || obj <= 0 || string.IsNullOrWhiteSpace(property) ||
                p.Work != null || pendingAction != null || p.Away || Speaking(player) ||
                p.Body?.CanSpeak == false || Busy(p, now)) return false;
            string name = p.Mind.Language.Description(obj);
            if (name == null) return false;
            long id = checked(lastLine + 1);
            var line = ask ? new Utterance(id, player, to, now, kind, obj, name, property)
                : p.Mind.Report(id, to, now, obj, property);
            if (line == null) return false;
            History.Request(input, line);
            lastLine = id;
            requests.Add(input, line);
            talking.Add(player, new SpeechTurn(line));
            return true;
        }

        // A disagreement can justify spending time checking. It cannot
        // settle the matter, release a blocked method or do the work.
        readonly HashSet<(long Person, long Place, long Object)> attemptedReview =
            new HashSet<(long, long, long)>();

        readonly Dictionary<long, Proposal> pendingClues = new Dictionary<long, Proposal>();

        bool Recheck(Inhabitant p, Proposal intent, long now)
        {
            pendingClues.Remove(p.Id);
            if (!CanInspect(p, now) || !p.Mind.HasTimeToCheck(now, InspectionSeconds)) return false;
            bool CanCheck((long Object, string Property) item) =>
                !attemptedReview.Contains((p.Id, p.Place, item.Object)) ||
                p.Mind.CanReviewAgain(item.Object, item.Property, now);

            // A concrete contradiction can distinguish one of several
            // uncertain inputs. Words alone do not replace a measurement.
            var disputed = p.Mind.Disputed(intent).Where(CanCheck)
                .Select(x => x.Object).Distinct().Take(2).ToArray();
            if (disputed.Length != 0)
            {
                if (intent.Step != null && (disputed.Length != 1 ||
                    !p.Mind.CanPauseToReply(intent, now, InspectionSeconds, p.Place))) return false;
                if (p.Review - now < InspectionSeconds) return false;
                if (disputed.Length == 1) p.Looking = (disputed.Single(), now, 0);
                return true;
            }
            var clues = p.Mind.ClueTargets(intent, InspectionSeconds).Where(CanCheck).ToArray();
            if (clues.Length == 0) return false;
            var sitesToCheck = clues.Select(c => c.Object).Distinct().Take(2).ToArray();
            if (sitesToCheck.Length == 1)
            {
                p.Looking = (sitesToCheck.Single(), now, 0);
                return true;
            }

            // With several possible checks, the person may have grounds
            // to ask about just one. Do not consult the listener's knowledge.
            if (p.Body?.CanSpeak == false) return false;
            var questions = (from other in people.Values
                             where Meets(p, other)
                             from item in p.Mind.ClueQuestions(other.Id, now, intent)
                             where clues.Contains(item)
                             select (other.Id, item.Object, item.Property)).Distinct().ToArray();
            if (questions.Length != 1)
            {
                pendingClues[p.Id] = intent;
                if (questions.Length != 0)
                    presentWitnesses[p.Id] = questions.Select(q => q.Id).Distinct().ToArray();
                return false;
            }
            var q = questions.Single();
            var line = new Utterance(checked(++lastLine), p.Id, q.Id, now, Saying.Inquire,
                q.Object, p.Mind.Language.Description(q.Object), q.Property);
            talking.Add(p.Id, new SpeechTurn(line));
            return true;
        }
    }
}
