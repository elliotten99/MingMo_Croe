using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core.People.Agency
{
    public enum Hearing { Missed, Partial, Clear }
    public enum Answer { None, Declined, Accepted }
    public enum Reaction { Unaware, NeedsRest, Interested, Pass, Decline, Agree, Silent }
    public enum PromiseState { None, Open, Kept, Overdue, Late }

    // The utterance is a snapshot. Moving, changing one's mind or hearing
    // another request cannot retroactively alter what was heard or agreed.
    public sealed class Request
    {
        readonly Dictionary<string, Reaction> reactions;
        readonly Dictionary<string, Hearing> replyHearing = new Dictionary<string, Hearing>();
        readonly Dictionary<string, PromiseState> knowledge = new Dictionary<string, PromiseState>();

        internal Request(string id, string speaker, string addressee, string goal,
            int now, int due, bool complete, string condition, bool conditionMet, bool respond,
            Dictionary<string, Reaction> reactions, IReadOnlyDictionary<string, Hearing> replies)
        {
            Id = id;
            Speaker = speaker;
            Addressee = addressee;
            Goal = goal;
            AskedAt = now;
            Due = due;
            Complete = complete;
            Condition = condition;
            ConditionMet = conditionMet;
            Respond = respond;
            this.reactions = reactions;
            foreach (string listener in reactions.Keys)
            {
                // Noise can obscure the answer, never reveal it outside the room.
                replyHearing[listener] = listener != addressee && replies != null &&
                    replies.TryGetValue(listener, out var heard) ? heard : Hearing.Clear;
            }
            switch (ReactionOf(addressee))
            {
                case Reaction.Agree:
                    Reply = Answer.Accepted;
                    State = PromiseState.Open;
                    foreach (string witness in reactions.Keys)
                        if (ReplyHeardBy(witness) == Answer.Accepted) knowledge[witness] = State;
                    break;
                case Reaction.Decline:
                    Reply = Answer.Declined;
                    break;
            }
        }

        public string Id { get; }
        public string Speaker { get; }
        public string Addressee { get; }
        public string Goal { get; }
        public int AskedAt { get; }
        public int Due { get; }
        public bool Complete { get; }
        public string Condition { get; }
        public bool ConditionMet { get; }
        public bool Respond { get; }
        public Answer Reply { get; }
        public PromiseState State { get; private set; }
        public int? DoneAt { get; private set; }
        internal Exchange Transcript { get; set; }
        internal string DoneAtPlace { get; private set; }

        public Reaction ReactionOf(string person) =>
            reactions.TryGetValue(person, out var result) ? result : Reaction.Unaware;

        public Hearing HeardBy(string person) =>
            !reactions.ContainsKey(person) ? Hearing.Missed : Complete ? Hearing.Clear : Hearing.Partial;

        public Hearing ReplyHearingBy(string person) =>
            Reply != Answer.None && replyHearing.TryGetValue(person, out var heard) ? heard : Hearing.Missed;

        public Answer ReplyHeardBy(string person) =>
            ReplyHearingBy(person) == Hearing.Clear ? Reply : Answer.None;

        public PromiseState KnownBy(string person) =>
            knowledge.TryGetValue(person, out var result) ? result : PromiseState.None;

        internal void Expire(int now)
        {
            if (now <= Due) return;
            if (State == PromiseState.Open) State = PromiseState.Overdue;
            // Even on timely completion elsewhere, a witness only knows
            // their deadline passed without confirmation.
            foreach (string witness in reactions.Keys)
                if (KnownBy(witness) == PromiseState.Open) knowledge[witness] = PromiseState.Overdue;
        }

        internal void Finish(int now, string place)
        {
            DoneAt = now;
            DoneAtPlace = place;
            State = now <= Due ? PromiseState.Kept : PromiseState.Late;
        }

        internal bool Witness(string person)
        {
            if (!knowledge.ContainsKey(person) || !DoneAt.HasValue || KnownBy(person) == State) return false;
            knowledge[person] = State;
            return true;
        }
    }

    // Offline conversation memory. Absolute time is shared with the actor's
    // work clock. Crossing midnight carries promises and observations forward.
    public sealed class Speech
    {
        readonly Dictionary<string, (string place, bool listening)> people =
            new Dictionary<string, (string, bool)>();
        readonly HashSet<(string person, string goal)> willing = new HashSet<(string, string)>();
        readonly Dictionary<string, Request> requests = new Dictionary<string, Request>();
        int clock;

        static string Key(string value) => string.IsNullOrWhiteSpace(value)
            ? throw new ArgumentException("A nonempty identity is required.") : value;

        public void Place(string person, string place, bool listening = true) =>
            people[Key(person)] = (Key(place), listening);

        internal bool IsWilling(string person, string goal) => willing.Contains((person, goal));

        public void Willing(string person, string goal, bool willing = true)
        {
            var key = (Key(person), Key(goal));
            if (willing) this.willing.Add(key);
            else this.willing.Remove(key);
        }

        public Request Ask(string id, string speaker, string addressee, string goal,
            int now, int due, bool complete = true, string condition = "",
            bool conditionMet = true, bool respond = true,
            IReadOnlyDictionary<string, Hearing> replies = null)
        {
            Key(speaker);
            Key(addressee);
            Key(goal);
            if (condition != "" || !conditionMet) Key(condition);
            if (requests.TryGetValue(Key(id), out var old))
            {
                if (old.Speaker == speaker && old.Addressee == addressee && old.Goal == goal &&
                    old.AskedAt == now && old.Due == due && old.Complete == complete &&
                    old.Condition == condition && old.ConditionMet == conditionMet && old.Respond == respond)
                    return old;
                throw new ArgumentException("Conflicting utterance identity.", nameof(id));
            }
            if (speaker == addressee || !people.TryGetValue(speaker, out var source) || due < now)
                throw new ArgumentException("A local speaker, another person and a valid deadline are required.");
            Advance(now);
            var reactions = new Dictionary<string, Reaction>();
            foreach (var listener in people)
            {
                string person = listener.Key;
                if (!listener.Value.listening || listener.Value.place != source.place) continue;
                bool interested = willing.Contains((person, goal));
                if (!complete) reactions[person] = Reaction.NeedsRest;
                else if (person != addressee) reactions[person] = interested ? Reaction.Interested : Reaction.Pass;
                else if (!respond) reactions[person] = Reaction.Silent;
                else reactions[person] = interested && conditionMet ? Reaction.Agree : Reaction.Decline;
            }
            var request = new Request(id, speaker, addressee, goal, now, due, complete,
                condition, conditionMet, respond, reactions, replies);
            requests.Add(id, request);
            return request;
        }

        public IEnumerable<Request> Pending(string person) => requests.Values.Where(r =>
            r.Addressee == person && r.Reply == Answer.Accepted && !r.DoneAt.HasValue).ToArray();

        public void Advance(int now)
        {
            if (now < clock) throw new ArgumentOutOfRangeException(nameof(now));
            if (now == clock) return;
            clock = now;
            foreach (Request request in requests.Values) request.Expire(now);
        }

        // Called by the offline host only after successful verification of
        // the actual effect. Saying yes, attempting or failing never calls this.
        public bool Fulfill(string id, string person, string goal, int now)
        {
            if (!requests.TryGetValue(id, out var request) || request.Reply != Answer.Accepted ||
                request.Addressee != person || request.Goal != goal || request.DoneAt.HasValue) return false;
            Advance(now);
            var place = people[person].place;
            request.Finish(now, place);
            foreach (var witness in people)
                if (witness.Value.place == place) request.Witness(witness.Key);
            return true;
        }

        // Explicit later inspection must be at the site of the work.
        public bool Observe(string id, string observer) =>
            requests.TryGetValue(id, out var request) && people.TryGetValue(observer, out var location)
            && location.place == request.DoneAtPlace && request.Witness(observer);

        public PromiseState Feedback(string speaker, string addressee)
        {
            // Simultaneous contradictory evidence has no unique conclusion.
            var latest = requests.Values.Where(r => r.Speaker == speaker && r.Addressee == addressee &&
                    r.KnownBy(speaker) != PromiseState.None && r.KnownBy(speaker) != PromiseState.Open)
                .GroupBy(r => r.DoneAt.HasValue && r.KnownBy(speaker) != PromiseState.Overdue
                    ? r.DoneAt.Value : r.Due)
                .OrderByDescending(group => group.Key).FirstOrDefault();
            if (latest == null) return PromiseState.None;
            var states = latest.Select(r => r.KnownBy(speaker)).Distinct().ToArray();
            return states.Length == 1 ? states[0] : PromiseState.None;
        }
    }
}
