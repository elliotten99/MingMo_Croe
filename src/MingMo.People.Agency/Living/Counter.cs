using System;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    public sealed partial class Listener
    {
        internal HearingRecord PendingCounter(long id, long now)
        {
            if (!memory.TryGetValue(id, out var heard) || heard.Kind != Saying.Counter ||
                heard.To != Person || !heard.Target.HasValue || now - heard.At < heard.Parts.Count ||
                !(heard.Reference is long request) || conversation == null ||
                !conversation.Questions.TryGetValue(request, out var own) || own?.Kind != Saying.Ask ||
                own.To != heard.Speaker || own.Target != heard.Target || own.Action != heard.Action ||
                own.Pay != heard.Pay || own.Clause != null || !(own.Due < heard.Due) ||
                heard.At - own.At < own.Parts.Count) return null;
            return heard;
        }

        internal bool MatchingDate(HearingRecord heard)
        {
            if (!(heard.Reference is long id)) return true;
            if (conversation == null || !conversation.Questions.TryGetValue(id, out var own) || own == null)
                return false;
            if (own.Kind == Saying.Clarify)
                return own.To == heard.Speaker && own.Target == heard.Target && own.Action == heard.Action &&
                    heard.Clause == null && heard.At - own.At >= own.Parts.Count;
            return own.Kind == Saying.Counter && own.To == heard.Speaker && own.Target == heard.Target &&
                own.Action == heard.Action && own.Pay == heard.Pay && own.Due == heard.Due &&
                heard.Clause == null && heard.At - own.At >= own.Parts.Count;
        }

        internal bool HeardHere(HearingRecord heard) =>
            memory.TryGetValue(heard.Id, out var local) && local == heard;

        internal long WorkSeconds(string action) => skills[action].seconds;
    }

    public sealed partial class Resident
    {
        long? RequestLimit(Aim aim, long now)
        {
            var key = (aim.Object, aim.Property);
            if (!closes.TryGetValue(key, out long close))
            {
                if (!aim.Period.HasValue || aim.Period.Value.From == aim.Period.Value.Until) return null;
                close = long.MaxValue;
            }
            if (aim.Period.HasValue)
                close = Math.Min(close, aim.Period.Value.From > now
                    ? aim.Period.Value.From : aim.Period.Value.Until - 1);
            if (aim.FromProvision && seen.TryGetValue(key, out long stock))
                foreach (var item in shares)
                    if (item.Object == aim.Object && item.Share.Property == aim.Property &&
                        item.Share.ForecastSeen(now, stock, item.Case).FirstGap is Prefix gap)
                        close = Math.Min(close, gap.At);
            return close;
        }

        // The end of this stretch of free time is a requested date. The
        // known closure remains private and is checked again on a reply.
        public long? RequestBy(Aim aim, long now)
        {
            if (!(RequestLimit(aim, now) is long close) || close <= now)
                return null;
            var current = free.SingleOrDefault(x => x.From <= now && now < x.Until);
            return current.Until > now ? Math.Min(close, current.Until) : (long?)null;
        }

        // An explicit choice may renew the question, never commit the worker.
        public ReplyPlan AnswerCounter(long counterId, long now, bool agree)
        {
            var heard = Language.PendingCounter(counterId, now);
            if (heard == null) return null;
            if (!agree) return new ReplyPlan(heard, Saying.Refuse, "declined_date");
            var goal = Interpretation(heard.Target.Value, heard.Action);
            if (heard.Due - now <= heard.Parts.Count ||
                goal != null && closes.TryGetValue((goal.Object, goal.Property), out long close) && heard.Due > close)
                return null;
            return new ReplyPlan(heard, Saying.Ask, "renewed_date", heard.Pay, heard.Due);
        }

        ReplyPlan ReconsiderDate(HearingRecord heard, long now, long place)
        {
            if (Language.PendingCounter(heard.Id, now) != heard) return null;
            var intent = Consider(now, place);
            if (intent.Reason == "missing_method_or_window" && intent.Concerns.Count == 1)
            {
                var aim = intent.Concerns.Single();
                bool fits = aim.Object == heard.Target && aim.Effect == heard.Action
                    ? heard.Due <= RequestLimit(aim, now)
                    : Handovers(aim, now).Any(d => d.Part.Object == heard.Target &&
                        d.Part.Effect == heard.Action && heard.Due <= d.Latest);
                if (fits && Language.CanApproach(heard.Speaker, heard.Target.Value, heard.Action) &&
                    TryOffer(heard.Action, out var pay) && pay == heard.Pay &&
                    AnswerCounter(heard.Id, now, true) is ReplyPlan renewed)
                    return renewed;
            }
            return AnswerCounter(heard.Id, now, false);
        }

        public ReplyPlan AnswerRequest(HearingRecord heard, long now, long place, Proposal active = null)
        {
            if (!heard.Complete || heard.ListenerId != Person || heard.To != Person || !Language.HeardHere(heard) ||
                now < heard.At || now - heard.At < heard.Parts.Count) return null;
            if (heard.Kind == Saying.Counter) return ReconsiderDate(heard, now, place);
            if (heard.Kind != Saying.Ask || now > long.MaxValue - 3) return null;
            if (!Language.MatchingDate(heard))
                return new ReplyPlan(heard, Saying.Refuse, "different_terms");
            var plan = Language.Decide(heard, now, now + 3, WantsPay(heard, now, place));
            if (plan == null || plan.Kind != Saying.Accept && plan.Reason != "insufficient_time") return plan;

            var goal = Interpretation(heard.Target.Value, heard.Action);
            if (goal == null) return plan;
            var joint = WithCommitments(heard, plan, goal, now, place, active);
            if (joint != null) return joint;
            if (!heard.Due.HasValue || heard.Clause != null) return plan;
            long duration = Language.WorkSeconds(heard.Action);
            var refuse = new ReplyPlan(heard, Saying.Refuse, "no_known_window");
            if (!methods.Plans(goal, duration, true).Any(route => route.Steps.All(op => !blocked.ContainsKey(op.Id))))
                return refuse;
            long end = closes.TryGetValue((goal.Object, goal.Property), out long close) ? close : long.MaxValue;
            long? FinishAfter(int words)
            {
                if (now > long.MaxValue - words) return null;
                var starts = Timing.Starts(now + words, new[] { duration }, (0L, end), free);
                return starts.Count == 0 ? (long?)null : starts[0].Earliest + duration;
            }

            // Stating the date costs a phrase on the first assent as well
            // as on a renewed request. An answered counter is final.
            int parts = heard.Parts.Count;
            if (FinishAfter(parts) <= heard.Due)
                return new ReplyPlan(heard, Saying.Accept, "agreed_date", due: heard.Due);
            if (heard.Reference.HasValue) return refuse;
            // The proposal, renewed question and assent each repeat the date.
            return heard.Due - now > parts && FinishAfter(3 * parts) is long later
                ? new ReplyPlan(heard, Saying.Counter, "later_window", heard.Pay, later) : refuse;
        }
    }
}
