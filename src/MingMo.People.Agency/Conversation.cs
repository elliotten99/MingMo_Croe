using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core.People.Agency
{
    // The public transcript and an individual's recollection are different views.
    public sealed class Exchange
    {
        internal Exchange(Request request, string opening, string preface, string answer, string reason)
        {
            Request = request;
            Opening = opening;
            Response = request.Reply == Answer.None ? "" : preface + answer;
            this.preface = preface;
            Reason = request.Reply == Answer.None ? "unanswered" : reason;
        }

        readonly string preface;
        public Request Request { get; }
        public string Opening { get; }
        public string Response { get; }
        public string Reason { get; }

        public string HeardReply(string person)
        {
            switch (Request.ReplyHearingBy(person))
            {
                case Hearing.Clear: return Response;
                case Hearing.Partial: return preface + "……";
                default: return "";
            }
        }
    }

    // A disposition to help is independent of noticing work for oneself.
    // Only the shared day's request and verified work can create and clear a debt.
    public sealed class Conversation
    {
        readonly AgencyDay day;
        readonly Dictionary<string, string> words = new Dictionary<string, string>();
        readonly HashSet<(string person, string purpose)> concerns = new HashSet<(string, string)>();

        public Conversation(AgencyDay day) => this.day = day ?? throw new ArgumentNullException(nameof(day));

        public void Word(string key, string text)
        {
            Practice.RequireName(key);
            Practice.RequireName(text);
            words[key] = text;
        }

        public void Care(string person, string purpose)
        {
            Practice.RequireName(person);
            Practice.RequireName(purpose);
            concerns.Add((person, purpose));
        }

        string Say(string key) => words.TryGetValue(key, out string text) ? text : key;

        public Exchange Ask(string id, PracticeWorld site, string speaker, string other, string purpose,
            int due, string condition = "", bool complete = true,
            IReadOnlyDictionary<string, Hearing> replies = null, bool spendMinute = true, int availableAt = 0)
        {
            var seen = day.Person(speaker).Work.Notice(site).Where(n => n.Purpose == purpose).ToArray();
            if (seen.Length != 1) return null;
            var previous = day.Feedback(speaker, other);
            if (previous == PromiseState.Overdue) return null;
            string trigger = seen[0].Trigger;
            var helper = day.Person(other);
            bool Cares(Resident p) => concerns.Contains((p.Work.Person, purpose)) ||
                p.Work.Notice(site).Any(n => n.Trigger == trigger && n.Purpose == purpose);

            // The reply is based on the helper's own estimate, including unseen
            // defects they may still discover once they actually try the work.
            (string reason, string answer) Consider()
            {
                if (helper.Work.Place != site.Place || !complete) return ("unanswered", "");
                if (condition != "" && !site.Has(condition))
                    return ("condition", "眼下还没等到这时候，我不能应你。");
                if (!Cares(helper)) return ("unwilling", "这事我不接，你问问旁人吧。");
                if (day.Voice.Pending(other).Any()) return ("engaged", "先前答应的事还没办完，我腾不开手。");
                string recalled = helper.Habits.Recall(trigger, purpose, helper.Role, site.Place);
                var plan = helper.Work.Plan(site, helper.Work.Undertake(trigger, purpose), recalled);
                if (plan == null) return ("no_method", "眼下我想不出怎么" + Say(purpose) + "。");
                int until = helper.Windows.TryGetValue(purpose, out var limit) ? Math.Min(limit.due, due) : due;
                if (Math.Max((long)day.Now + 1, availableAt) + plan.Minutes > until)
                    return ("too_late", "我这会儿抽不开身，怕是赶不上了。");
                return ("accepted", "我来" + Say(purpose) + "，先" + Say(plan.Method) + "。");
            }

            var decision = Consider();
            // Legacy explicit willingness must survive this one exchange.
            var local = day.Residents.Where(p => p.Work.Place == site.Place).ToArray();
            var prior = local.ToDictionary(p => p.Work.Person, p => day.Voice.IsWilling(p.Work.Person, purpose));
            Request request;
            try
            {
                foreach (var person in local)
                    day.Willing(person.Work.Person, purpose, person == helper ? decision.reason == "accepted" : Cares(person));
                request = spendMinute
                    ? day.Ask(id, site, speaker, other, purpose, due, complete, condition, true, replies)
                    : day.Speak(id, site, speaker, other, purpose, due, complete, condition, true, replies);
            }
            finally
            {
                foreach (var pair in prior) day.Willing(pair.Key, purpose, pair.Value);
            }
            if (request == null) return null;
            // Speech may return a prior utterance on replay. Its own new
            // obligation must not retroactively change what was said.
            if (request.Transcript != null) return request.Transcript;
            string opening = Say(trigger) + "，";
            if (complete)
            {
                if (previous == PromiseState.Late) opening += "上回迟了，这回";
                if (condition != "") opening += "若是" + Say(condition) + "，";
                opening += "能帮我" + Say(purpose) + "吗？";
            }
            else opening += "能不能……";
            return request.Transcript = new Exchange(request, opening, "你说的这件事，", decision.answer, decision.reason);
        }
    }
}
