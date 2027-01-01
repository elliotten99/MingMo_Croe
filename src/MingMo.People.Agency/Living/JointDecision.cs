using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    public sealed partial class Resident
    {
        // These are the speaker's own outstanding requests for relief. Only
        // an answer the speaker heard can free time in their expectations.
        readonly Dictionary<long, (Aim Goal, long Until)> appeals =
            new Dictionary<long, (Aim, long)>();

        public void AskedForHelp(Utterance words, Aim goal)
        {
            if (words.Kind != Saying.Ask || words.Speaker != Person || words.Target != goal.Object ||
                words.Action != goal.Effect) throw new ArgumentException();
            // Someone too weak to work may still ask for help outside
            // working hours. There is then no free interval to rely on.
            long end = free.SingleOrDefault(s => s.From <= words.At && words.At < s.Until).Until;
            if (end <= words.At) return;
            appeals.Add(words.Id, (goal, Math.Min(end, words.Due ?? end)));
        }

        // A reply may propose a date beyond this stretch of free time.
        // Only the original requester's own completed renewal carries the
        // appeal across the gap. Reliance still requires a heard assent.
        public void RenewAppeal(Utterance words)
        {
            if (!words.Complete || words.Kind != Saying.Ask || words.Speaker != Person ||
                !(words.Reference is long id) || !(words.Due is long until) ||
                !(Language.PendingCounter(id, words.At) is HearingRecord counter) ||
                counter.Speaker != words.To || counter.Target != words.Target || counter.Action != words.Action ||
                counter.Due != until || counter.Pay != words.Pay ||
                !appeals.TryGetValue(counter.Reference.Value, out var prior)) return;
            appeals.Remove(counter.Reference.Value);
            appeals[words.Id] = (prior.Goal, until);
        }

        bool ExpectingHelp(Aim aim, long now)
        {
            if (appeals.Count == 0) return false;
            foreach (var answer in Language.HeardLines())
            {
                if (answer.Kind != Saying.Accept || !answer.Complete || !(answer.Reference is long request) ||
                    !appeals.TryGetValue(request, out var plea) || plea.Goal.Key != aim.Key ||
                    Language.ExpectedWork(answer.Speaker, aim.Object, aim.Effect) != answer) continue;
                long end = Math.Min(plea.Until, answer.Due ?? plea.Until);
                if (end <= now) continue;
                RevisitAt(now, end);
                return true;
            }
            return false;
        }

        // Absence can change what the requester relies on. It cannot
        // cancel the other person's undertaking or settle an old account.
        public IEnumerable<Aim> MissingHelp(long now, Func<long, bool> present)
        {
            if (appeals.Count == 0) yield break;
            foreach (var answer in Language.HeardLines())
            {
                if (answer.Kind != Saying.Accept || !answer.Complete || !(answer.Reference is long request) ||
                    !appeals.TryGetValue(request, out var plea) || plea.Until <= now ||
                    Language.ExpectedWork(answer.Speaker, plea.Goal.Object, plea.Goal.Effect) != answer ||
                    present(answer.Speaker)) continue;
                appeals.Remove(request);
                yield return plea.Goal;
            }
        }

        void CloseAppeals(long obj, string property, long quantity)
        {
            if (appeals.Count == 0) return;
            foreach (var pair in appeals.ToArray())
                if (pair.Value.Goal.Object == obj && pair.Value.Goal.Property == property &&
                    pair.Value.Goal.Reached(quantity)) appeals.Remove(pair.Key);
        }

        // Consider an appeal only if the remaining work could still fit
        // after saying it. No borrowing the helper's tools, time or result.
        IReadOnlyList<Aim> Appeals(long now, long until,
            List<(Aim Aim, Route Route, long Until, long Remaining)> ways,
            Dictionary<Aim, List<long>> terms, IEnumerable<Aim> concerns, List<TimedRoute> scheduled)
        {
            var possible = new List<Aim>();
            foreach (var aim in concerns.Distinct())
            {
                if (aim.Reached(seen[(aim.Object, aim.Property)]) ||
                    aim.Undertaken || aim.Payment != null || aim.FromProvision ||
                    terms?.ContainsKey(aim) == true || Language.Description(aim.Object) == null ||
                    !TryOffer(aim.Effect, out var pay)) continue;
                var due = RequestBy(aim, now);
                int words = 3 + (due.HasValue ? 1 : 0) + (pay == null ? 0 : 1);
                if (words >= (due ?? until) - now) continue;
                var rest = ways.Where(w => w.Aim.Key != aim.Key && !w.Aim.Period.HasValue).ToList();
                var care = scheduled?.Where(t => t.Aim.Period.HasValue && t.Aim.Key != aim.Key).ToList()
                    ?? new List<TimedRoute>();
                if (rest.Count == 0 && care.Count == 0 || LeavesCare(now + words, care, rest)) possible.Add(aim);
            }
            return possible.AsReadOnly();
        }

        Verdict WeighTogether(long now, List<Offer> offers,
            List<(Aim Aim, Route Route, long Until, long Remaining)> ways,
            IReadOnlyDictionary<long, long> starts)
        {
            bool Fits(Offer first, HashSet<long> retained)
            {
                var allowed = retained == null || retained.Count == offers.Count ? starts :
                    JointWork.Starts(now, ways, free, seen, validUntil, retained);
                return allowed != null && allowed.TryGetValue(first.Key, out long at) && at == now;
            }
            return Choice.DecideCore(now, offers, grounds, Person, receipts.Values, false, seen, Fits);
        }

        readonly HashSet<long> confirmations = new HashSet<long>();

        public bool ResumeFavour(Utterance promise, Utterance question, HearingRecord reply, long now)
        {
            if (!Language.HeardHere(reply) || !reply.Complete || reply.Kind != Saying.Confirm ||
                reply.To != Person || reply.Speaker != promise.To || reply.Reference != question.Id ||
                reply.Target != promise.Target || reply.Action != promise.Action ||
                reply.At - question.At < question.Parts.Count || now - reply.At < reply.Parts.Count ||
                !question.Complete || question.Speaker != Person || question.To != reply.Speaker ||
                question.Kind != Saying.Clarify || question.Reference != promise.Id ||
                question.Target != promise.Target || question.Action != promise.Action ||
                !Language.AnswersRequest(promise) || !answered.Contains(promise.Reference.Value) ||
                !(promise.Due <= question.At) || promise.Pay != null || promise.Clause != null) return false;
            var goal = Interpretation(promise.Target, promise.Action);
            if (goal == null || !seen.TryGetValue((goal.Object, goal.Property), out long current) ||
                goal.Reached(current) || !confirmations.Add(promise.Id)) return false;
            undertakings.Add((goal, now, long.MaxValue));
            return true;
        }
    }
}
