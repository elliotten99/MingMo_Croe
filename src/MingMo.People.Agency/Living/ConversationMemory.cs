using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    public sealed partial class Listener
    {
        // Keep the two roles separate. Seeing the other person keep a promise
        // tells me nothing about their requests when I am the one helping.
        sealed class Conversation
        {
            internal readonly Dictionary<long, Utterance> Questions = new Dictionary<long, Utterance>();
            internal readonly Dictionary<(long Other, long Target, string Action), HearingRecord> Expected =
                new Dictionary<(long, long, string), HearingRecord>();
            internal readonly HashSet<(long Attempt, long Target, string Action)> Seen =
                new HashSet<(long, long, string)>();
            internal readonly Dictionary<(long Other, string Action, Saying Question), (long At, bool Accepted)> Lessons =
                new Dictionary<(long, string, Saying), (long, bool)>();

            internal void Learn(long other, string action, Saying question, long at, bool accepted)
            {
                var key = (other, action, question);
                if (!Lessons.TryGetValue(key, out var prior) || prior.At < at)
                    Lessons[key] = (at, accepted);
            }
        }

        Conversation conversation;
        HashSet<(long Actor, long Target, string Effect)> abilities;

        void CopyConversationTo(Listener copy)
        {
            if (abilities != null)
                copy.abilities = new HashSet<(long, long, string)>(abilities);
            if (conversation == null) return;
            var next = copy.conversation = new Conversation();
            foreach (var item in conversation.Questions) next.Questions.Add(item.Key, item.Value);
            foreach (var item in conversation.Expected) next.Expected.Add(item.Key, item.Value);
            next.Seen.UnionWith(conversation.Seen);
            foreach (var item in conversation.Lessons) next.Lessons.Add(item.Key, item.Value);
        }

        bool? AskAgain(long other, string action) =>
            conversation != null && conversation.Lessons.TryGetValue((other, action, Saying.Ask), out var lesson)
                ? lesson.Accepted : (bool?)null;

        bool? AnswerAgain(long other, string action) =>
            conversation != null && conversation.Lessons.TryGetValue((other, action, Saying.Clarify), out var lesson)
                ? lesson.Accepted : (bool?)null;

        // A personally recognized result can precede any conversation.
        // It says what the other person did here, not what they owe me.
        public void WitnessAbility(long actor, long target, string effect)
        {
            if (actor <= 0 || actor == Person || target <= 0 || string.IsNullOrWhiteSpace(effect)) return;
            abilities ??= new HashSet<(long, long, string)>();
            abilities.Add((actor, target, effect));
        }

        public bool SawAbility(long actor, long target, string effect) =>
            abilities != null && abilities.Contains((actor, target, effect));

        public bool CanApproach(long other, long target, string effect)
        {
            if (other <= 0 || other == Person || target <= 0 || string.IsNullOrWhiteSpace(effect)) return false;
            if (AskAgain(other, effect).HasValue || experience.ContainsKey((other, effect)))
                return WouldAsk(other, effect);
            return SawAbility(other, target, effect);
        }

        public void RememberOwn(Utterance words)
        {
            if (!words.Complete || words.Speaker != Person || words.To == Person) return;
            if ((words.Kind == Saying.Ask || words.Kind == Saying.Refuse) &&
                words.Reference is long id && PendingCounter(id, words.At) is HearingRecord counter &&
                words.To == counter.Speaker && words.Target == counter.Target && words.Action == counter.Action)
                conversation.Questions[counter.Reference.Value] = null;
            if (words.Kind != Saying.Ask && words.Kind != Saying.Clarify && words.Kind != Saying.Counter) return;
            conversation ??= new Conversation();
            conversation.Questions.TryAdd(words.Id, words);
        }

        public void RememberHeard(HearingRecord heard)
        {
            if (conversation == null || !heard.Complete || heard.ListenerId != Person || heard.To != Person ||
                !memory.TryGetValue(heard.Id, out var local) || local != heard ||
                !(heard.Reference is long id) || !conversation.Questions.TryGetValue(id, out var own) ||
                own == null || own.To != heard.Speaker || own.Target != heard.Target || own.Action != heard.Action ||
                heard.At - own.At < own.Parts.Count || heard.At > long.MaxValue - heard.Parts.Count) return;

            if (own.Kind == Saying.Counter)
            {
                if (heard.Kind == Saying.Refuse) conversation.Questions[id] = null;
                return;
            }
            // A refusal answers either question. A confirmation answers only
            // a clarification, and an assent alone is no evidence of delivery.
            var yes = own.Kind == Saying.Ask ? Saying.Accept : Saying.Confirm;
            if (heard.Kind != yes && heard.Kind != Saying.Refuse) return;
            if (heard.Kind == Saying.Accept && own.Reference is long reference &&
                memory.TryGetValue(reference, out var prior) && prior.Kind == Saying.Counter &&
                heard.Due != own.Due) return;
            long end = heard.At + heard.Parts.Count;
            conversation.Questions[id] = null; // replaying either line cannot reopen the question
            if (heard.Kind == Saying.Accept)
            {
                // A visible change alone cannot establish a separate condition.
                if (heard.Clause == null && heard.Pay == own.Pay && !(heard.Due <= end))
                    conversation.Expected[(own.To, own.Target, own.Action)] = heard;
                return;
            }
            // Declining the offered terms is not a judgement about every
            // future request for the same service.
            if (own.Pay == null)
                conversation.Learn(own.To, own.Action, own.Kind, end, heard.Kind == Saying.Confirm);
        }

        public IReadOnlyList<string> ExpectedFrom(long other, long target) =>
            conversation == null || conversation.Expected.Count == 0 ? Array.Empty<string>() :
                conversation.Expected.Keys.Where(k => k.Other == other && k.Target == target)
                    .Select(k => k.Action).OrderBy(action => action, StringComparer.Ordinal).ToArray();

        // The host supplies only a personally recognized effect of visible work.
        // Work settling at the same cut as the final words precedes those words.
        public void WitnessWork(long attempt, long at, long actor, long target, string action)
        {
            var key = (actor, target, action);
            if (conversation == null || attempt <= 0 || at < 0 ||
                !conversation.Expected.TryGetValue(key, out var heard) ||
                at - heard.At <= heard.Parts.Count ||
                !conversation.Seen.Add((attempt, target, action))) return;
            conversation.Expected.Remove(key);
            if (heard.Due < at) return;
            conversation.Learn(actor, action, Saying.Ask, at, true);
        }
    }
}
