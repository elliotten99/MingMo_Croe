using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private Record PlanHealthDay(int day, string id, WorldState closed, DomainState plan, long adults)
        {
            string key = HealthClock.Prefix + id;
            var old = day == 1 ? new Record() : closed.Domains[DayFrame].Rows[key];
            long places = closed.Assets.TryGetValue(id + "/housing", out var home) ? home.UsableCapacity : -1;
            closed.Domains[DayFrame].Rows.TryGetValue(SettlementClock.Prefix + id, out var shelter);
            var row = HealthClock.Open(day, opening.Regions[id], old, plan.Rows["local/" + id], adults, places,
                shelter?.N("warning_held") ?? 0);
            plan.Rows.Add(key, row);
            return row;
        }

        private void CloseHealthDay(string id, WorldState closed, DomainState plan, Record queue)
        {
            string key = HealthClock.Prefix + id;
            var old = closed.Day == 0 ? new Record() : closed.Domains[DayFrame].Rows[key];
            var vital = plan.Rows[VitalClock.Prefix + id];
            HealthClock.Close(plan.Rows[key], old, queue, vital.N("deaths") - vital.N("dependent_deaths"));
        }

        // Census, traveller age and ration histories are already committed.
        // Withdraw before receiving, even on a boundary with both movements.
        private void SyncHealthDay(int day, WorldState closed, DomainState frame)
        {
            var trips = WithPrefix(frame, FreightLine).Select(p => p.Value)
                .Where(t => t.S("kind") == "migration").ToArray();
            var sent = trips.Where(t => t.N("sent_day") == day).ToLookup(t => t.S("origin"));
            var arrivals = trips.Where(t => t.N("arrived_day") == day).ToLookup(t => t.S("destination"));
            var held = WithPrefix(closed.Domains[DayFrame], HealthClock.Held).ToLookup(p => p.Value.S("region"));
            var history = new List<Fact>();
            foreach (string id in opening.Regions.Keys)
            {
                string key = HealthClock.Prefix + id;
                var local = frame.Rows["local/" + id];
                var old = day == 1 ? new Record() : closed.Domains[DayFrame].Rows[key];
                var row = frame.Rows[key];
                var queue = frame.Rows[TreatmentClock.Prefix + id];
                if (sent.Contains(id) || arrivals.Contains(id) || held.Contains(id))
                {
                    bool tagged = CompositionEnabled || QualificationTransportEnabled;
                    long confirmed = 0;
                    Dictionary<string, long> split = null;
                    if (!tagged)
                    {
                        // Reconcile untagged exits to the actual civilian age
                        // margins, not the provisional ration allocation.
                        var vital = frame.Rows[VitalClock.Prefix + id];
                        long incoming = vital.N("incoming");
                        confirmed = incoming - (long)((System.Numerics.BigInteger)incoming *
                            opening.Regions[id].N("dependent_share_bp") / 10000);
                        long departing = checked(row.N("adults") - row.N("adult_deaths") +
                            vital.N("matured") + confirmed - local.N("nutrition_adults"));
                        if (departing < 0 || departing > vital.N("outgoing"))
                            throw new InvalidOperationException("Untagged adult movement exceeds census");
                        split = Economy.Apportion(sent[id].ToDictionary(
                            t => t.Refs[0], t => t.N("nutrition_people"), StringComparer.Ordinal), departing, day);
                    }
                    foreach (var ticket in sent[id])
                    {
                        long count = tagged ? ticket.N("nutrition_adults") : split[ticket.Refs[0]];
                        ticket.Numbers["health_adults"] = count;
                        HealthClock.Withdraw(row, queue, count, ticket);
                    }
                    if (tagged)
                        foreach (var ticket in arrivals[id]) HealthClock.Receive(row, queue, ticket);
                    else
                        SyncUnknownAges(id, day, frame, held[id], sent[id], arrivals[id], confirmed);
                }
                HealthClock.Settle(row, old, queue, local);
                if (day % 30 != 0) continue;
                var copy = EnvironmentRules.CloneRecord(row);
                history.Add(new Fact { Topic = "resident_health", Subject = id, Basis = row.S("basis"),
                    Numbers = copy.Numbers, Text = copy.Text });
            }
            if (history.Count > 0) state.Batches[state.Month].Facts.Add("health", history);
        }

        // The only uncertain case is the optional untagged travel mode.
        // Keep the history attached to the census's actual arrival cohort,
        // including deaths or onward departures before its upper age bound.
        private void SyncUnknownAges(string id, int day, DomainState frame,
            IEnumerable<KeyValuePair<string, Record>> held, IEnumerable<Record> sent,
            IEnumerable<Record> arrivals, long confirmed)
        {
            var r = frame.Rows[HealthClock.Prefix + id];
            var queue = frame.Rows[TreatmentClock.Prefix + id];
            var vital = frame.Rows[VitalClock.Prefix + id];
            long matured = vital.N("matured");
            var census = SocietyRules.ReadVitalCensus(state.Domains["environment"], id);
            var current = census.DependentCohorts.ToDictionary(c => c.Id, c => c, StringComparer.Ordinal);
            reservedCensus.TryGetValue(id, out var before);
            void Keep(string key, Record h, long residents)
            {
                if (HealthClock.Burden(h) == 0) return;
                h.Numbers["health_adults"] = 0;
                h.Numbers["health_provisional"] = HealthClock.Burden(h);
                h.Numbers["cohort_people"] = residents;
                HealthClock.CheckTicket(h);
                frame.Rows.Add(key, h);
                Add(r, "provisional", HealthClock.Burden(h));
                Add(r, "provisional_shifts", h.N("health_shifts"));
            }

            foreach (var pair in held)
            {
                var h = EnvironmentRules.CloneRecord(pair.Value);
                string cohort = h.S("cohort");
                HealthClock.RestAtHome(h, r);
                long previous = h.N("cohort_people");
                if (h.N("due") == day)
                {
                    long live = Math.Min(matured, previous);
                    matured -= live;
                    HealthClock.ReduceHold(h, r, previous - live, 0, sent);
                    h.Numbers["health_provisional"] = HealthClock.Burden(h);
                    Add(r, "provisional_confirmed", HealthClock.Burden(h));
                    HealthClock.Receive(r, queue, h, true);
                    continue;
                }
                long alive = before == null ? previous :
                    before.DependentCohorts.SingleOrDefault(c => c.Id == cohort)?.Count ?? 0;
                long present = current.TryGetValue(cohort, out var c) ? c.Count : 0;
                HealthClock.ReduceHold(h, r, previous - alive, alive - present, sent);
                Keep(pair.Key, h, present);
            }

            var newcomers = new Record { Text = { ["region"] = id },
                Numbers = { ["sent_day"] = day, ["arrived_day"] = day } };
            foreach (var ticket in arrivals)
            {
                HealthClock.CheckTicket(ticket);
                long admit = Math.Min(confirmed, HealthClock.Burden(ticket));
                HealthClock.AdmitUnknown(r, queue, ticket, newcomers, admit);
                confirmed -= admit;
            }
            if (HealthClock.Burden(newcomers) == 0) return;
            var group = current["unknown_arrival/" + Number(day)];
            newcomers.Text["cohort"] = group.Id;
            newcomers.Numbers["due"] = group.MatureDay;
            Keep(HealthClock.Held + id + "/" + Number(day), newcomers, group.Count);
        }

        private void ValidateHealthDay(DomainState frame)
        {
            if (state.Day == 0) return;
            foreach (var p in WithPrefix(frame, FreightLine))
                if (p.Value.S("kind") == "migration") HealthClock.CheckTicket(p.Value);
            var provisional = WithPrefix(frame, HealthClock.Held).ToLookup(p => p.Value.S("region"), p => p.Value);
            if (provisional.Any(g => !opening.Regions.ContainsKey(g.Key)))
                throw new InvalidDataException("Provisional age history outside the census");
            foreach (string id in opening.Regions.Keys)
            {
                if (!frame.Rows.TryGetValue(HealthClock.Prefix + id, out var row) ||
                    provisional[id].Sum(HealthClock.Burden) != row.N("provisional") ||
                    provisional[id].Sum(h => h.N("health_shifts")) != row.N("provisional_shifts"))
                    throw new InvalidDataException("Missing regional health ledger");
                if (provisional.Contains(id))
                {
                    var ages = SocietyRules.ReadVitalCensus(state.Domains["environment"], id).DependentCohorts;
                    foreach (var h in provisional[id])
                    {
                        HealthClock.CheckTicket(h);
                        var cohort = ages.SingleOrDefault(c => c.Id == h.S("cohort"));
                        if (cohort == null || cohort.AgeBasis != "unknown_arrival_conservative_wait" ||
                            cohort.MatureDay != h.N("due") || cohort.Count != h.N("cohort_people") ||
                            h.N("sent_day") != state.Day || h.N("arrived_day") != state.Day)
                            throw new InvalidDataException("Provisional history detached from its age evidence");
                    }
                }
                HealthClock.Check(row, frame.Rows[TreatmentClock.Prefix + id], frame.Rows["local/" + id]);
            }
        }

        // The service window is live in ReadTreatmentTime. Today's incidence,
        // exposure increment and discharge remain private until the day closes.
        private void ReadHealthTime(DomainState view)
        {
            if (Day == 0) return;
            foreach (string id in opening.Regions.Keys)
            {
                string key = HealthClock.Prefix + id;
                view.Rows[key] = EnvironmentRules.CloneRecord(LatestClose.Domains[DayFrame].Rows[key]);
            }
        }
    }
}
