using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    public sealed partial class Listener
    {
        internal bool FamiliarWork(HearingRecord heard) =>
            skills.TryGetValue(heard.Action, out var skill) && skill.cares && skill.capable &&
            experience.ContainsKey((heard.Speaker, heard.Action));
    }

    public sealed partial class Resident
    {
        // Use the existing pair calculation for a full watch and a service.
        // An ordinary deadline is an upper bound, not a booked start.
        bool LeavesCare(long ready, List<TimedRoute> care,
            List<(Aim Aim, Route Route, long Until, long Remaining)> ways,
            Aim request = null, long due = long.MaxValue)
        {
            if (care.Count == 0)
                return JointWork.Starts(ready, ways, free, seen, validUntil)?.Count > 0;
            var ordinary = ways.Select(w => (w.Aim, w.Route,
                Until: request != null && w.Aim.Key == request.Key ? Math.Min(due, w.Until) : w.Until,
                w.Remaining)).ToArray();
            var watches = care.GroupBy(r => r.Aim.Key).ToArray();
            int count = watches.Length + ordinary.Select(w => w.Aim.Key).Distinct().Count();
            if (count == 1) return care.Any(t => t.Starts(ready).Any(s => s.Latest >= ready));
            if (count == 2)
            {
                var timed = new List<TimedRoute>(care);
                foreach (var w in ordinary)
                    if (w.Remaining <= w.Until - ready)
                        timed.Add(Estimate(w.Aim, w.Route, w.Remaining, w.Until, ready));
                return Timing.NextJoint(ready, timed, seen).HasValue;
            }

            // With other debts as well, use only known fixed openings. Do
            // not rely on squeezing anything between later repetitions.
            // Cutting two occupied spans out of the same calendar would
            // conceal a collision between them. Check the actual uses first,
            // including those after the first, without expanding the series.
            if (watches.Any(g => g.Count() != 1)) return false;
            for (int i = 0; i < watches.Length; i++)
                for (int j = 0; j < i; j++)
                    if (!Timing.NextJoint(ready, new[] { watches[i].Single(), watches[j].Single() }, seen)
                        .HasValue) return false;
            var slots = free.ToList();
            var stock = new Dictionary<(long, string), long>(seen);
            foreach (var group in watches)
            {
                var watch = group.Single();
                if (watch.Openings?.Count != 1) return false;
                var (start, last) = watch.Openings[0];
                if (start != last || start < ready) return false;
                long end = start + watch.Durations[0] + (watch.Uses - 1) * watch.Cycle;
                foreach (var slot in slots.Where(s => s.From < end && s.Until > start).ToArray())
                {
                    slots.Remove(slot);
                    if (slot.From < start) slots.Add((slot.From, start));
                    if (slot.Until > end) slots.Add((end, slot.Until));
                }
                foreach (var c in watch.Route.First.Changes)
                {
                    var key = (c.Object, c.Property);
                    if (c.Delta >= 0 || key == (watch.Aim.Object, watch.Aim.Property)) continue;
                    if (!stock.TryGetValue(key, out long q) || watch.Uses > q / -c.Delta) return false;
                    stock[key] = q + watch.Uses * c.Delta;
                }
            }
            return ordinary.Length == 0 || JointWork.Starts(ready, ordinary, slots, stock, validUntil)?.Count > 0;
        }

        // Only a boundary still attainable on the worker's own clock can
        // make this reply the reason for missing it.
        public bool CanPauseToReply(Proposal active, long now, long speakingSeconds, long place = 0,
            HearingRecord question = null)
        {
            if (speakingSeconds <= 0) return true;
            if (now > long.MaxValue - speakingSeconds) return false;
            if (place > 0 || earned.Count != 0 || undertakings.Count > 1 || timeSensitive)
            {
                var care = new List<TimedRoute>();
                var ways = ReplyWork(now, place, active, care);
                long ready = now + speakingSeconds;
                // A familiar caller asking about something already in hand
                // can interrupt the current act. This adds no physical goal
                // and gives no license to ignore the other openings.
                if (question?.Kind == Saying.Ask && question.Complete && question.Target is long obj &&
                    question.Pay == null && question.Clause == null && !question.Due.HasValue &&
                    Language.HeardHere(question) && Interpretation(obj, question.Action) == null &&
                    Language.FamiliarWork(question) && care.Any(t => t.Aim.Object == obj) &&
                    active?.Step != null && active.ExpectedFinish is long end && end > now &&
                    end - now < active.Step.Seconds)
                    care.RemoveAll(t => t.Route.First.Id == active.Step.Id);
                // Never interrupt the last known opening for an otherwise
                // viable renewal, even if some other debt is already late.
                foreach (var group in care.GroupBy(t => t.Aim.Key))
                    if (!group.Any(t => t.Starts(now).Any(s => s.Latest >= ready))) return false;
                if (ways != null && (ways.Count != 0 || care.Count > 1) &&
                    LeavesCare(now, care, ways) && !LeavesCare(ready, care, ways)) return false;
            }
            if (active?.Step == null ||
                !(active.ExpectedFinish is long finish) || finish <= now) return true;

            foreach (var aim in active.Concerns)
            {
                var key = (aim.Object, aim.Property);
                if (!seen.TryGetValue(key, out long quantity) || aim.Reached(quantity)) continue;
                // ExpectedFinish already accounts for the actor's own effort
                // on the first step. Protect the remaining steps of this aim
                // without granting that credit a second time.
                long tail = 0;
                active.TailSeconds?.TryGetValue(aim, out tail);
                bool WouldMiss(long limit) => finish <= limit && tail <= limit - finish &&
                    speakingSeconds > limit - finish - tail;

                if (closes.TryGetValue(key, out long close) && WouldMiss(close)) return false;
                foreach (var term in undertakings)
                {
                    var goal = term.Goal;
                    if (term.From <= now && term.Until != long.MaxValue &&
                        goal.Object == aim.Object && goal.Property == aim.Property &&
                        goal.Effect == aim.Effect && goal.Range == aim.Range && WouldMiss(term.Until))
                        return false;
                }
            }
            return true;
        }
    }
}
