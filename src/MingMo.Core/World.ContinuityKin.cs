using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private bool HearthAutonomy => atlas != null &&
            (!options.Parameters.TryGetValue("v5/autonomy", out var mode) || mode.N("enabled", 1) == 1);

        private void CheckHearthProfiles()
        {
            foreach (var p in options.Parameters.Where(p => p.Key.StartsWith(HearthChoice.Prefix, StringComparison.Ordinal)))
            {
                var parts = p.Key.Substring(HearthChoice.Prefix.Length).Split('/');
                if (atlas == null || parts.Length != 3 || !opening.Regions.TryGetValue(parts[0], out var site) ||
                    (parts[1] != HearthChoice.First && parts[1] != HearthChoice.Second && parts[1] != HearthChoice.Helper) ||
                    !long.TryParse(parts[2], out long serial) || serial < 1 || serial > site.People ||
                    Number(serial) != parts[2] || p.Value == null || p.Value.Text.Count != 0 || p.Value.Refs.Count != 0 ||
                    p.Value.Numbers.Count == 0 || p.Value.Numbers.Any(n =>
                        (n.Key != "care" && n.Key != "risk") || n.Value < 0 || n.Value > 1000))
                    throw new ArgumentException("Invalid hearth preferences " + p.Key);
            }
        }

        private static ILookup<string, Record> KinCases(DomainState frame) =>
            WithPrefix(frame, KinClock.Case).ToLookup(p => p.Value.S("region"), p => p.Value, StringComparer.Ordinal);

        // Teaching, treatment and compulsory duties have already reserved
        // workers. No family decision can read today's vital outcomes.
        private void PlanKinDay(int day, WorldState closed, DomainState plan)
        {
            var prior = closed.Domains[DayFrame];
            var env = closed.Domains["environment"];
            var groups = KinCases(prior);
            foreach (string id in opening.Regions.Keys)
            {
                string key = KinClock.Prefix + id;
                var old = day == 1 ? new Record() : prior.Rows[key];
                var family = env.Rows["social/" + id];
                var local = plan.Rows["local/" + id];
                var cases = groups[id].Where(a => a.N("ended") == 0 || day % 30 != 1)
                    .Select(a => EnvironmentRules.CloneRecord(a)).ToList();
                long places = closed.Assets.TryGetValue(id + "/housing", out var home) ? home.UsableCapacity : -1;
                var result = KinClock.Plan(day, id, old, family, local, places,
                    env.Rows["pressure/" + id].N("nutrition_debt_bp"), cases, env,
                    HearthAutonomy ? new HearthChoice(options, local, day, id) : null);
                plan.Rows.Add(key, result);
                foreach (var a in cases) plan.Rows.Add(KinClock.Case + a.S("link"), a);

                // Only the closing check may read the already reserved exits.
                // New adults cannot fill today's vacancies or inherit a visit.
                var vital = plan.Rows[VitalClock.Prefix + id];
                reservedCensus.TryGetValue(id, out var after);
                long people = after?.ObservedPeople ?? family.N("observed_people");
                long adults = people - (after?.Dependents ?? family.N("dependents"));
                long pending = after?.PendingAdults ?? family.N("pending_adults");
                long lost = family.N("pending_adults") + vital.N("matured") - pending;
                long adultLoss = vital.N("deaths") - vital.N("dependent_deaths");
                if (lost < 0 || lost > adultLoss) throw new InvalidOperationException("Invalid pending withdrawal");
                KinClock.Close(result, cases, pending, adults, people, after?.HouseholdUnits ?? family.N("household_units"),
                    lost, adultLoss - lost, cases.Count == 0 ? null :
                        after?.DependentCohorts.ToDictionary(c => c.Id, c => c.Count, StringComparer.Ordinal), false);
                local.Numbers["kin_days"] = result.N("month_formation") + result.N("month_care");
            }
        }

        // There is a single population register. Replace only its family
        // margins, once, after today's actual vital events and before a
        // possible social assessment or migration withdrawal.
        private void ApplyKinDay(int day, DomainState plan)
        {
            var env = state.Domains["environment"];
            bool detached = false;
            foreach (string id in opening.Regions.Keys)
            {
                var k = plan.Rows[KinClock.Prefix + id];
                if (k.N("formed") == 0) continue;
                if (!detached)
                {
                    env = state.Domains["environment"] = new DomainState { Rows = Table(env.Rows) };
                    detached = true;
                }
                var family = EnvironmentRules.CloneRecord(env.Rows["social/" + id]);
                if (k.N("day") != day || family.N("pending_adults") - 2 * k.N("formed") != k.N("pending_closed") ||
                    family.N("household_units") + k.N("formed") != k.N("units_closed") ||
                    k.N("units_closed") > family.N("observed_people"))
                    throw new InvalidOperationException("Family registration differs from living census");
                family.Numbers["pending_adults"] = k.N("pending_closed");
                family.Numbers["household_units"] = k.N("units_closed");
                env.Rows["social/" + id] = family;
            }
        }

        // Physical exits supersede local obligations. The existing passenger
        // manifest carries pending status, never the absent party's consent.
        private void SyncKinDay(int day, DomainState frame)
        {
            var env = state.Domains["environment"];
            var groups = KinCases(frame);
            var history = new List<Fact>();
            foreach (string id in opening.Regions.Keys)
            {
                var flow = frame.Rows[VitalClock.Prefix + id];
                var family = env.Rows["social/" + id];
                var k = frame.Rows[KinClock.Prefix + id];
                if (flow.N("outgoing") + flow.N("incoming") > 0)
                {
                    long total = flow.N("outgoing"), pending = 0, adults = total;
                    if (total > 0 && family.N("composition_enabled") == 1)
                    {
                        var batch = state.Batches[state.Month];
                        var trips = batch.Facts.TryGetValue("migration_pending_adults", out var rows)
                            ? rows.Where(f => f.Subject == id).ToList() : new List<Fact>();
                        adults = trips.Sum(f => f.N("adults"));
                        pending = trips.Sum(f => f.N("pending_adults"));
                    }
                    else if (total > 0)
                        pending = Math.Min(total, Math.Max(0, k.N("pending_closed") - family.N("pending_adults")));
                    long people = family.N("observed_people");
                    KinClock.Close(k, groups[id].ToList(), family.N("pending_adults"), people - family.N("dependents"),
                        people, family.N("household_units"), pending, adults - pending, KinClock.Wards(env, id), true);
                }
                if (day % 30 != 0) continue;
                // Keep ongoing rights in the live frame, and an immutable
                // dated case history in the same batch as the movement.
                foreach (var a in groups[id])
                {
                    var copy = EnvironmentRules.CloneRecord(a);
                    history.Add(new Fact { Topic = "hearth_agreement", Subject = id, Basis = a.S("link"),
                        Numbers = copy.Numbers, Text = copy.Text });
                }
            }
            if (history.Count > 0) state.Batches[state.Month].Facts.Add("kin", history);
        }

        private void ProjectKinMonth(string domain, MonthInput input, DomainState plan)
        {
            if (!UsesWorldDay || domain != "environment") return;
            foreach (string id in opening.Regions.Keys)
            {
                var k = plan.Rows[KinClock.Prefix + id];
                var summary = input.Environment.Rows["household/" + id];
                KinClock.Balance(k);
                long shifts = k.N("month_formation") + k.N("month_care");
                if (k.N("day") != input.Day || shifts + summary.N("house_work_days") != k.N("month_offered"))
                    throw new InvalidOperationException("Unbalanced family time");
                summary.Numbers["kin_days"] = shifts;
                foreach (string key in KinClock.Totals) summary.Numbers["kin_" + key] = k.N("month_" + key);
                summary.Numbers["kin_opening"] = k.N("month_opening");
                summary.Numbers["kin_progress"] = k.N("progress");
            }
        }

        private void ValidateKinDay(DomainState frame)
        {
            if (state.Day == 0) return;
            var env = state.Domains["environment"];
            var cases = KinCases(frame);
            foreach (string id in opening.Regions.Keys)
            {
                if (!frame.Rows.TryGetValue(KinClock.Prefix + id, out var row))
                    throw new InvalidDataException("Missing family attendance");
                KinClock.Validate(row, frame.Rows["local/" + id], env.Rows["social/" + id],
                    cases[id].ToList(), KinClock.Wards(env, id));
            }
        }

        // The same working windows as cultivation and workshops. A partial
        // visit cannot grant tomorrow's right. Filing awaits the census cut.
        private void ReadKinTime(DomainState view)
        {
            foreach (string id in opening.Regions.Keys)
            {
                string key = KinClock.Prefix + id;
                var old = Day == 0 ? new Record() : LatestClose.Domains[DayFrame].Rows[key];
                var row = view.Row(key);
                row.Numbers["closed_progress"] = old.N("progress");
                row.Numbers["last_formed"] = old.N("formed");
                if (secondInDay < Morning) continue;
                var today = reservedDay.Rows[key];
                long workers = today.N("formation") + today.N("care");
                long elapsed = ProductiveSeconds(secondInDay);
                row.Numbers["active"] = secondInDay < Noon || (secondInDay >= Afternoon && secondInDay < WorkClose)
                    ? workers : 0;
                row.Numbers["elapsed"] = workers > 0 ? elapsed : 0;
                row.Numbers["formation_seconds"] = checked(elapsed * today.N("formation"));
                row.Numbers["care_seconds"] = checked(elapsed * today.N("care"));
                if (secondInDay < WorkClose) continue;
                foreach (string metric in new[] { "requested", "accepted", "handoffs", "returned", "paired_shifts", "missed" })
                    row.Numbers[metric] = today.N(metric);
            }
        }
    }
}
