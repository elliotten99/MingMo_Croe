using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    public sealed partial class Resident
    {
        // Recover only effort the speaker can account for. A live operation
        // has not yet passed through Pause, which already covers older cuts.
        List<(Aim Aim, Route Route, long Until, long Remaining)> ReplyWork(
            long now, long place, Proposal active, Aim extra = null)
        {
            var ways = new List<(Aim Aim, Route Route, long Until, long Remaining)>();
            long latest = free.Count == 0 ? now : free.Max(s => s.Until);
            long Paid(Operation op) => active?.Step?.Id == op.Id &&
                active.ExpectedFinish is long end && end > now
                    ? Math.Max(Credit(op.Id), op.Seconds - (end - now)) : Credit(op.Id);
            long paid = pauses.Count == 0 ? 0 : pauses.Values.Max(p => p.Seconds);
            if (active?.Step != null) paid = Math.Max(paid, Paid(active.Step));

            bool Include(Aim aim, long until)
            {
                var key = (aim.Object, aim.Property);
                if (!seen.TryGetValue(key, out long current) || aim.Reached(current)) return false;
                long due = Math.Min(latest, until);
                if (closes.TryGetValue(key, out long close)) due = Math.Min(due, close);
                if (due <= now) return false;
                int previous = ways.Count;
                long available = due - now;
                long horizon = available + Math.Min(paid, long.MaxValue - available);
                foreach (var route in methods.Plans(aim, horizon, true))
                {
                    if (route.Steps.Any(op => blocked.ContainsKey(op.Id) || imitationHandles.Contains(op.Id))) continue;
                    if (aim.Payment != null && (route.Steps.Count != 1 ||
                        !IsTransfer(route.First, aim.Object, aim.Payment))) continue;
                    long left = route.Seconds - Paid(route.First);
                    if (left <= available && free.Any(slot =>
                        Math.Min(slot.Until, due) - Math.Max(slot.From, now) >= left))
                        ways.Add((aim, route, due, left));
                }
                return ways.Count > previous;
            }

            // A personal need counts only where the person already sees a
            // way of meeting it. Do not invent work for an unsolved shortage.
            foreach (var aim in methods.Concerns())
                if (extra == null || extra.Key != aim.Key) Include(aim, long.MaxValue);
            foreach (var item in shares)
            {
                if (item.Share.Place != place || !seen.TryGetValue((item.Object, item.Share.Property), out long stock))
                    continue;
                var forecast = item.Share.ForecastSeen(now, stock, item.Case);
                if (forecast.FirstGap == null) continue;
                var aim = new Aim(item.Object, item.Share.Property, forecast.RequiredNow, item.Effect, minimum: true);
                if (extra == null || extra.Key != aim.Key) Include(aim, forecast.FirstGap.At);
            }
            // The same physical effect may answer two requests. The older
            // date must still constrain it when a later request is weighed.
            foreach (var term in undertakings)
                if (term.From <= now && term.Until > now && !Include(term.Goal, term.Until)) return null;
            foreach (var debt in PaymentConcerns())
                if (!Include(debt, long.MaxValue)) return null;
            if (extra != null && ways.Count != 0 && !Include(extra, long.MaxValue)) return null;
            return ways;
        }

        // An earlier date in a request is not evidence of a spare slot.
        // The new service is hypothetical until the speaker finishes assent.
        ReplyPlan WithCommitments(HearingRecord heard, ReplyPlan plan, Aim goal, long now, long place, Proposal active)
        {
            var refuse = new ReplyPlan(heard, Saying.Refuse, "no_joint_window");
            var ways = ReplyWork(now, place, active, goal);
            if (ways == null) return refuse;
            if (ways.Count == 0) return null;
            long? Finish(int words)
            {
                if (now > long.MaxValue - words) return null;
                return JointWork.Earliest(goal, now + words, ways, free, seen, validUntil);
            }

            int assent = heard.Pay == null ? 3 : 4;
            if (!heard.Due.HasValue) return Finish(assent).HasValue ? plan : refuse;
            if (plan.Kind == Saying.Accept && Finish(assent + 1) <= heard.Due)
                return new ReplyPlan(heard, Saying.Accept, "agreed_date", due: heard.Due);
            int parts = heard.Parts.Count;
            return !heard.Reference.HasValue && heard.Clause == null && heard.Due - now > parts &&
                Finish(3 * parts) is long later && later > heard.Due
                ? new ReplyPlan(heard, Saying.Counter, "later_joint_window", heard.Pay, later) : refuse;
        }
    }
}
