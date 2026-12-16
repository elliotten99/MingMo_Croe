using System;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private bool warningEnabled;

        private void OpenWarnings() => warningEnabled = WarningClock.Enabled(options);

        // Send only after the actual local water posting. Daily field
        // notices share the postal roads and interruption calendar. They
        // cannot enter monthly statistics or authorize unrelated business.
        private void DispatchWarnings(int day, DomainState frame)
        {
            if (!warningEnabled) return;
            Func<string,string,Economy.Path> roads = null;
            foreach (var source in opening.Regions.Values)
            {
                long spill = frame.Rows[HealthClock.Prefix + source.Id].N("new_flood");
                if (spill == 0) continue;
                string downstream = opening.Basins[source.Basin].Downstream;
                foreach (var target in opening.Regions.Values.Where(r => r.Basin == downstream))
                {
                    Add(frame.Row("clock"), "warnings", 1);
                    var bag = frame.Row(WarningClock.Post + Number(day) + "/" + source.Id + "/" + target.Id);
                    bag.Text["from"] = source.Id;
                    bag.Text["to"] = target.Id;
                    bag.Numbers["observed_at"] = CloseAt(day - 1) + FieldClose;
                    bag.Numbers["spill"] = spill;
                    var route = (roads ??= PostRoads(day))(source.Id, target.Id);
                    if (route == null)
                    {
                        bag.Text["state"] = "undeliverable";
                        continue;
                    }
                    bag.Numbers["sent_at"] = CloseAt(day);
                    bag.Numbers["legs"] = route.Edges.Length;
                    for (int i = 0; i < route.Edges.Length; i++)
                        bag.Text["post_edge/" + Number(i)] = route.Edges[i];
                    DescribePassage(bag, Position(route.Edges, CloseAt(day), CloseAt(day)));
                }
            }
        }

        private void WarningAttendance(Record work, string id, int day, int through)
        {
            WarningClock.Attend(work, ProductiveSeconds(through), FarmLost(id, day, through), CloseAt(day - 1) + WorkClose);
        }

        private void PlanWarningDay(int day, WorldState prior, DomainState plan)
        {
            if (!warningEnabled) return;
            var closed = prior.Domains[DayFrame];
            if (closed.Rows["clock"].N("warnings") == 0) return;
            foreach (var p in WithPrefix(closed, WarningClock.Post))
            {
                var old = p.Value;
                long sent = old.N("sent_at");
                if (sent == 0 || day - sent / SecondsPerDay > WarningClock.Lifetime) continue;
                if (old.N("delivered_at") == 0)
                {
                    Add(plan.Row("clock"), "warnings", 1);
                    var bag = plan.Rows[p.Key] = EnvironmentRules.CloneRecord(old);
                    DescribePassage(bag, TravelToday(plan, day, PostPath(old), sent, old.N("stopped"), "post"));
                    continue;
                }
                // Only yesterday's receipts are readable. Concurrent
                // warnings share one roster and one housing reservation.
                var response = plan.Row(WarningClock.Work + old.S("to"));
                response.Refs.Add(p.Key);
                response.Numbers["received_at"] = Math.Max(response.N("received_at"), old.N("delivered_at"));
                response.Numbers["decision_at"] = CloseAt(day - 1) + Morning;
            }
            foreach (var p in WithPrefix(plan, WarningClock.Work))
            {
                string id = p.Key.Substring(WarningClock.Work.Length);
                plan.Rows.TryGetValue(SettlementClock.Prefix + id, out var places);
                WarningClock.Reserve(p.Value, plan.Rows["local/" + id], places);
            }
        }

        private void ReadWarningTime(DomainState view)
        {
            if (!warningEnabled) return;
            foreach (var p in WithPrefix(LatestClose.Domains[DayFrame], WarningClock.Post))
            {
                var bag = view.Rows[p.Key] = EnvironmentRules.CloneRecord(p.Value);
                if (bag.N("sent_at") > 0 && bag.N("delivered_at") == 0)
                    DescribePassage(bag, Position(PostPath(bag), bag.N("sent_at"), ElapsedSeconds));
            }
            if (secondInDay < Morning) return;
            foreach (var p in WithPrefix(reservedDay, WarningClock.Work))
            {
                string id = p.Key.Substring(WarningClock.Work.Length);
                var work = view.Rows[p.Key] = EnvironmentRules.CloneRecord(p.Value);
                WarningAttendance(work, id, Day + 1, secondInDay);
            }
        }

        private void ValidateWarnings(DomainState frame)
        {
            if (!warningEnabled) return;
            foreach (string id in opening.Regions.Keys)
            {
                frame.Rows.TryGetValue(WarningClock.Work + id, out var work);
                frame.Rows.TryGetValue(SettlementClock.Prefix + id, out var places);
                WarningClock.Validate(work, frame.Rows["local/" + id], places);
            }
        }
    }
}
