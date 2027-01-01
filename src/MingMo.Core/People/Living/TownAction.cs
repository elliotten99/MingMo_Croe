using System.Collections.Generic;
using System.Linq;
using MingMo.People.Agency.Living;

namespace MingMo.Core.People.Living
{
    internal sealed partial class Town
    {
        readonly Dictionary<long, (long Player, Proposal Intent)> actions =
            new Dictionary<long, (long, Proposal)>();
        Proposal pendingAction;

        Inhabitant Controller => people.Values.Single(p => p.Player);
        internal IReadOnlyList<HearingRecord> PlayerHearing() => Controller.Mind.Language.HeardLines();
        internal IReadOnlyList<Operation> PlayerMethods() => Controller.Mind.ManualOptions();

        internal bool Answer(long now, long input, long player, long request, bool accept)
        {
            if (input <= 0 || searches.ContainsKey(input) || walksByInput.ContainsKey(input) || actions.ContainsKey(input) ||
                !people.TryGetValue(player, out var actor) || !actor.Player) return false;
            if (requests.TryGetValue(input, out var prior))
                return prior.Speaker == player && prior.Reference == request &&
                    (accept ? prior.Kind == Saying.Accept || prior.Kind == Saying.Confirm || prior.Kind == Saying.Ask : prior.Kind == Saying.Refuse);
            if (actor.Away || actor.Work != null || pendingAction != null || Speaking(player) ||
                actor.Body?.CanSpeak == false || Busy(actor, now)) return false;
            var heard = PlayerHearing().SingleOrDefault(h => h.Id == request);
            if (heard == null || heard.To != player || (heard.Kind != Saying.Ask && heard.Kind != Saying.Clarify && heard.Kind != Saying.Counter) ||
                !heard.Complete || !heard.Target.HasValue || accept && heard.Pay != null && !heard.PayTarget.HasValue ||
                spoken.Any(s => s.Speaker == player && s.Complete && s.Reference == request)) return false;
            var kind = !accept ? Saying.Refuse : heard.Kind == Saying.Clarify ? Saying.Confirm : Saying.Accept;
            long id = checked(lastLine + 1);
            var line = heard.Kind == Saying.Counter
                ? actor.Mind.AnswerCounter(request, now, accept)?.Say(id, now)
                : new Utterance(id, player, heard.Speaker, now, kind,
                    heard.Target.Value, heard.Name, heard.Action, reference: request, pay: accept ? heard.Pay : null);
            if (line == null) return false;
            lastLine = id;
            History.Request(input, line);
            requests.Add(input, line);
            talking.Add(player, new SpeechTurn(line));
            return true;
        }

        // Accept the player's intention without testing hidden conditions.
        // Gather will collect it with everybody else's at this same instant.
        internal bool Act(long now, long input, long player, long operation)
        {
            if (input <= 0 || searches.ContainsKey(input) || walksByInput.ContainsKey(input) || requests.ContainsKey(input)) return false;
            if (actions.TryGetValue(input, out var old))
                return old.Player == player && old.Intent.Step.Id == operation;
            if (!people.TryGetValue(player, out var actor) || !actor.Player || actor.Away ||
                pendingAction != null || actor.Work != null || Speaking(player) ||
                actor.Body?.Alive == false || Busy(actor, now)) return false;
            var intent = actor.Mind.ManualAction(operation);
            if (intent == null) return false;
            History.Action(now, input, player, operation);
            actions.Add(input, (player, intent));
            pendingAction = intent;
            actor.Dirty = true;
            return true;
        }

        Proposal TakeAction()
        {
            var pending = pendingAction;
            pendingAction = null;
            return pending;
        }

        bool StopAction(long now, long input, long player)
        {
            var action = actions[input];
            if (action.Player != player) return false;
            if (withdrawn.Contains(input)) return true;
            var actor = people[player];
            if (action.Intent == pendingAction) pendingAction = null;
            else if (actor.Work?.Proposal == action.Intent) Post(actor.Work, now, Result.Interrupted);
            else return false;
            History.Withdraw(now, input, player);
            withdrawn.Add(input);
            return true;
        }
    }
}
