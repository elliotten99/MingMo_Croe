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
            long now, long place, Proposal active, List<TimedRoute> care, Aim extra = null)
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
                    if (left > available || !free.Any(slot =>
                        Math.Min(slot.Until, due) - Math.Max(slot.From, now) >= left)) continue;
                    if (aim.Period.HasValue)
                    {
                        var forecast = Estimate(aim, route, left, due, now);
                        if (forecast.Starts(now).Count != 0) care.Add(forecast);
                    }
                    else ways.Add((aim, route, due, left));
                }
                return ways.Count > previous;
            }

            // A personal need counts only where the person already sees a
            // way of meeting it. Do not invent work for an unsolved shortage.
            foreach (var aim in methods.Concerns(occasions.Count == 0 ? null : validUntil))
            {
                if (!Recognize(aim, now, out var period)) continue;
                aim.Period = period;
                if (extra != null && extra.Key == aim.Key) continue;
                if (period.HasValue)
                {
                    bool replacing = aim.Reached(seen[(aim.Object, aim.Property)]);
                    if (replacing && !NeedsRenewal(aim, now)) continue;
                    long from = replacing ? RenewalAt(aim) : period.Value.From;
                    long limit = from > now ? from : period.Value.Until - 1;
                    if (closes.TryGetValue((aim.Object, aim.Property), out long close))
                        limit = Math.Min(close, limit);
                    // A full series may be out of reach while the immediate
                    // renewal is still affordable. Do not spend its inputs.
                    var local = new List<TimedRoute>();
                    bool handled = Sustain(aim, now, limit, false,
                        new List<(Aim, Route, long, long)>(), local, (_, __, ___) => { }, Paid);
                    var series = handled ? null : RenewalOptions(aim, now, limit, false, Paid);
                    care.AddRange(series != null && series.Count != 0 ? series : local);
                    if (replacing || handled) continue;
                }
                Include(aim, long.MaxValue);
            }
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
            if (extra != null && (ways.Count != 0 || care.Count != 0) && !Include(extra, long.MaxValue)) return null;
            return ways;
        }

        // An earlier date in a request is not evidence of a spare slot.
        // The new service is hypothetical until the speaker finishes assent.
        ReplyPlan WithCommitments(HearingRecord heard, ReplyPlan plan, Aim goal, long now, long place, Proposal active)
        {
            var refuse = new ReplyPlan(heard, Saying.Refuse, "no_joint_window");
            var care = new List<TimedRoute>();
            var ways = ReplyWork(now, place, active, care, goal);
            if (ways == null) return refuse;
            if (ways.Count == 0) return null;
            long? Finish(int words)
            {
                if (now > long.MaxValue - words) return null;
                long ready = now + words;
                long? first = JointWork.Earliest(goal, ready, ways, free, seen, validUntil);
                if (!first.HasValue || care.Count == 0) return first;
                bool Supports(long due) => LeavesCare(ready, care, ways, goal, due);
                if (Supports(first.Value)) return first;
                long low = first.Value, high = ways.Where(w => w.Aim.Key == goal.Key).Min(w => w.Until);
                if (!Supports(high)) return null;
                // Feasibility is monotone in the offered deadline. Narrow
                // the bound without walking through seconds or renewals.
                while (high - low > 1)
                {
                    long mid = low + (high - low) / 2;
                    if (Supports(mid)) high = mid;
                    else low = mid;
                }
                return high;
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
