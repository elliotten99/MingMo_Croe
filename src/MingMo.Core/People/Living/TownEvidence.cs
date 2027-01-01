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

        bool Recheck(Inhabitant p, Proposal intent, long now)
        {
            if (!CanInspect(p, now) || !p.Mind.HasTimeToCheck(now, InspectionSeconds)) return false;
            var disputed = p.Mind.Disputed(intent).Select(x => x.Object)
                .Where(obj => !attemptedReview.Contains((p.Id, p.Place, obj))).Distinct().Take(2).ToArray();
            if (disputed.Length == 0) return false;
            if (disputed.Length == 1) p.Looking = (disputed.Single(), now, 0);
            return true;
        }
    }
}
