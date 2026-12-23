using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // Like the water reservation, these are detached, deterministically
        // reconstructed from a checkpoint and invisible until P2.
        private Dictionary<string, SocietyState> reservedCensus;
        public const string SevereRationExposureOption = "v5/vital/sole_food";

        // The regional staple account cannot establish the absence of other
        // food. An explicit sensitivity scenario alone makes that assumption.
        private bool SoleFoodExposure()
        {
            if (!options.Parameters.TryGetValue(SevereRationExposureOption, out var p)) return false;
            if (p == null || p.Numbers.Count != 1 || p.Text.Count != 1 || p.Refs.Count != 0 ||
                p.S("assumption") != "synthetic_no_other_food" || p.N("enabled", -1) < 0 || p.N("enabled") > 1)
                throw new ArgumentException("Sole food exposure requires an explicit synthetic assumption");
            return p.N("enabled") == 1;
        }

        private void PlanVitalDay(int day, WorldState closed, DomainState plan)
        {
            bool soleFood = SoleFoodExposure();
            var previous = closed.Domains[DayFrame];
            var environment = closed.Domains["environment"];
            var updates = new Dictionary<string, SocietyState>(StringComparer.Ordinal);
            if (day % 30 != 1)
                foreach (var p in WithPrefix(previous, VitalClock.Event))
                    plan.Rows.Add(p.Key, p.Value);
            foreach (var region in opening.Regions)
            {
                string id = region.Key, key = VitalClock.Prefix + id;
                var local = plan.Rows["local/" + id];
                var old = day == 1 ? new Record() : previous.Rows[key];
                var row = VitalClock.Propose(day, opening.NaturePolicy, previous.Rows["local/" + id], local,
                    old, closed.Accounts[id], environment.Rows["social/" + id], soleFood);
                if (day == 1 || row.N("births") > 0 || row.N("deaths") > 0 || row.N("next_maturity") == day || day % 30 == 0)
                {
                    var society = SocietyRules.ReadVitalCensus(environment, id);
                    SocietyRules.AdvanceVitalDay(society, row, id, day, options.Seed,
                        checked((int)region.Value.N("maturity_months", 216)), opening);
                    updates.Add(id, society);
                    row.Text["census"] = WorldSave.Digest(society);
                }
                plan.Rows.Add(key, row);
                VitalClock.RecordDay(plan, id, row);
                local.Numbers["births"] = row.N("births");
                local.Numbers["deaths"] = row.N("deaths");
                local.Numbers["matured"] = row.N("matured");
            }
            reservedCensus = updates;
        }

        private static void LimitResidentWork(Account account, Record family)
        {
            // Never undo a completed shift. Bound outstanding availability
            // by today's living adults and actual qualifications, once.
            long adults = account.People - family.N("dependents");
            account.QualifiedWorkers = family.N("qualified");
            account.QualifiedServiceWorkers = Math.Min(account.QualifiedServiceWorkers, account.QualifiedWorkers);
            account.ClericalServiceWorkers = Math.Min(account.ClericalServiceWorkers,
                Math.Min(family.N("clerical_qualified"), account.QualifiedServiceWorkers));
            long left = adults - account.QualifiedServiceWorkers;
            account.ServiceWorkers = Math.Min(account.ServiceWorkers, left);
            left -= account.ServiceWorkers;
            account.NonfarmWorkers = Math.Min(account.NonfarmWorkers, left);
            account.AbleWorkers = Math.Min(account.AbleWorkers, left - account.NonfarmWorkers);
        }

        private void ApplyVitalDay(int day, WorldState closed, DomainState plan)
        {
            if (reservedCensus == null || closed.Day + 1 != day || state == closed)
                throw new InvalidOperationException("Missing daily vital reservation");
            var env = state.Domains["environment"];
            if (reservedCensus.Count > 0)
            {
                env = state.Domains["environment"] = new DomainState { Rows = Table(env.Rows) };
                foreach (var update in reservedCensus)
                    SocietyRules.WriteVitalCensus(env, update.Key, update.Value);
            }
            foreach (string id in opening.Regions.Keys)
            {
                var row = plan.Rows[VitalClock.Prefix + id];
                var account = state.Accounts[id];
                if (account.People != row.N("exposed") || account.Births != closed.Accounts[id].Births ||
                    account.Deaths != closed.Accounts[id].Deaths)
                    throw new InvalidOperationException("Census changed before vital settlement");
                checked
                {
                    account.People += row.N("births") - row.N("deaths");
                    account.Births += row.N("births");
                    account.Deaths += row.N("deaths");
                }
                CloseDailyResidentExposure(account, row, day);
                LimitResidentWork(account, env.Rows["social/" + id]);
                VitalClock.Reconcile(row, account, day);
            }
        }

        // Called after physical movements for this day, including the final
        // day of a batch. A ticket in transit cannot supply labour or mouths.
        private void SyncVitalMovements(int day, DomainState frame)
        {
            var environment = state.Domains["environment"];
            var transfers = WithPrefix(environment, MigrationProgress.Staged).ToArray();
            var pending = transfers.ToLookup(p => p.Value.S("destination"), p => p.Value, StringComparer.Ordinal);
            if (pending.Any(g => !opening.Regions.ContainsKey(g.Key)))
                throw new InvalidOperationException("Unknown daily arrival destination");
            foreach (var entry in opening.Regions)
            {
                string id = entry.Key;
                var account = state.Accounts[id];
                var family = environment.Rows["social/" + id];
                if (account.MigrationIn == family.N("seen_migration_in") &&
                    account.MigrationOut == family.N("seen_migration_out") && !pending.Contains(id)) continue;
                var census = SocietyRules.ReadVitalCensus(environment, id);
                var movement = new PopulationSnapshot {
                    GroupIn = QualificationTransportRules.Snapshot(account, true, QualificationTransportEnabled),
                    GroupOut = QualificationTransportRules.Snapshot(account, false, QualificationTransportEnabled),
                    People = account.People, MigrationIn = account.MigrationIn, MigrationOut = account.MigrationOut,
                    ArrivalProgress = pending[id].ToList()
                };
                var row = frame.Rows[VitalClock.Prefix + id];
                long priorMatured = row.N("matured");
                SocietyRules.TransferVitalCensus(census, movement, row, day,
                    checked((int)entry.Value.N("maturity_months", 216)), checked((int)entry.Value.N("dependent_share_bp")), opening);
                row.Numbers["arrival_matured"] = row.N("matured") - priorMatured;
                row.Numbers["matured"] = priorMatured;
                foreach (string key in new[] { "incoming", "outgoing", "qualified_out", "training_out",
                    "identity_out", "clerical_in", "clerical_out" })
                    Add(row, "month_" + key, row.N(key));
                SocietyRules.WriteVitalCensus(environment, id, census);
                LimitResidentWork(account, environment.Rows["social/" + id]);
                VitalClock.Reconcile(row, account, day);
            }
            foreach (var p in transfers) environment.Rows.Remove(p.Key);
            CloseNutrition(day,frame,environment);
        }

        // The resident ration was debited before these physical transfers.
        // Apply its effect to the exposed census once. Newborns and arrivals
        // have no claim on a meal already consumed here.
        private void CloseNutrition(int day,DomainState frame,DomainState environment)
        {
            var crews = WithPrefix(frame,Outstation).Select(p => p.Value)
                .Where(c => c.N("day")==day && c.Numbers.ContainsKey("need_parts_today"))
                .ToDictionary(c => c.S("origin"),StringComparer.Ordinal);
            var books = new Dictionary<string,NutritionCohorts>(StringComparer.Ordinal);
            foreach (string id in opening.Regions.Keys)
            {
                var local = frame.Rows["local/" + id];
                var vital = frame.Rows[VitalClock.Prefix + id];
                var roster = NutritionCohorts.Read(local);
                if (roster.People != vital.N("exposed") || roster.Adults != roster.People - vital.N("dependents") ||
                    local.N("nutrition_posted") != 0)
                    throw new InvalidOperationException("Nutrition requires the opening census");
                crews.TryGetValue(id,out var crew);
                var result = roster.IssueResidents(local,day,crew);
                local.Numbers["nutrition_open_debt"] = local.N("nutrition_debt_total");
                local.Numbers["nutrition_after_meal"] = checked(result.Debt + (crew?.N("nutrition_debt_total") ?? 0));
                result.Census(vital,day);
                books.Add(id,result);
            }

            // The existing physical ticket carries these same histories.
            // Time en route alone certifies neither a meal nor a new debt.
            var trips = WithPrefix(frame,FreightLine).Select(p => p.Value)
                .Where(r => r.S("kind") == "migration").ToArray();
            foreach (var ticket in trips.Where(t => t.N("sent_day") == day))
            {
                var flow = state.FlowPools[ticket.Refs[0]];
                var source = books[flow.Origin];
                long children;
                if (CompositionEnabled || QualificationTransportEnabled)
                {
                    var facts = state.Batches[flow.StartMonth].Facts;
                    children = facts.TryGetValue("migration_progress",out var progress)
                        ? progress.Where(f => f.S("ticket") == flow.Id && f.S("kind") == "dependent")
                            .Sum(f => f.N("count")) : 0;
                }
                else
                {
                    // Untagged departures have no certified age composition.
                    children = (long)((System.Numerics.BigInteger)flow.People * (source.People - source.Adults) /
                        Math.Max(1,source.People));
                }
                var group = source.Depart(flow.People,children,day);
                group.Write(ticket);
                var local = frame.Rows["local/" + flow.Origin];
                Add(local,"nutrition_debt_out",group.Debt);
                Add(local,"nutrition_adults_out",group.Adults);
            }
            var arrivals = new Dictionary<string,NutritionCohorts>(StringComparer.Ordinal);
            foreach (var ticket in trips.Where(t => t.N("arrived_day") == day))
            {
                var flow = state.FlowPools[ticket.Refs[0]];
                var group = NutritionCohorts.Read(ticket);
                if (group.People != flow.People || flow.Status != "settled")
                    throw new InvalidOperationException("Missing travelling nutrition history");
                if (!arrivals.TryGetValue(flow.Destination,out var incoming))
                    incoming = arrivals[flow.Destination] = new NutritionCohorts();
                incoming.Arrive(group);
                Add(frame.Rows["local/" + flow.Destination],"nutrition_debt_in",group.Debt);
            }

            foreach (var pair in books)
            {
                string id = pair.Key;
                var local = frame.Rows["local/" + id];
                var vital = frame.Rows[VitalClock.Prefix + id];
                var family = environment.Rows["social/" + id];
                long people = state.Accounts[id].People;
                if (arrivals.TryGetValue(id,out var incoming))
                {
                    // Only a child on an arriving ticket could have reached
                    // the age threshold while travelling.
                    long progressed = trips.Where(t => t.N("arrived_day") == day && t.S("destination") == id)
                        .Sum(t => t.N("passage_matured"));
                    if (vital.N("arrival_matured") != progressed)
                        throw new InvalidOperationException("Traveller age and arrival margin disagree");
                    pair.Value.Arrive(incoming);
                }
                // Untagged local migration may change the age margin. It
                // cannot reclassify a travelling adult as a local child.
                long atHome = people - local.N("ration_away");
                pair.Value.Reconcile(atHome,atHome - family.N("dependents"),day);
                if (crews.TryGetValue(id,out var crew))
                {
                    if (crew.S("phase") != "home")
                    {
                        var fit = pair.Value.Fit();
                        local.Numbers["resident_light_home"] = fit.Light;
                        local.Numbers["resident_full_home"] = fit.Full;
                    }
                    pair.Value.Arrive(NutritionCohorts.Read(crew));
                }
                if (pair.Value.Debt != checked(local.N("nutrition_after_meal") - vital.N("nutrition_debt_removed") -
                    local.N("nutrition_debt_out") + local.N("nutrition_debt_in")))
                    throw new InvalidOperationException("Lost nutrition burden at " + id);
                // The preceding meal can support only adults who remained.
                // Neither a birthday nor an arrival widens its coverage.
                long adultExits = vital.N("deaths") - vital.N("dependent_deaths") + local.N("nutrition_adults_out");
                long stayers = vital.N("exposed") - vital.N("dependents") - adultExits;
                local.Numbers["nutrition_present_min"] = Math.Max(0,local.N("nutrition_fed_min") - adultExits);
                local.Numbers["nutrition_present_max"] = Math.Min(stayers,local.N("nutrition_fed_max"));
                pair.Value.Write(local);
                local.Numbers["nutrition_posted"] = 1;
            }
        }

        private void ProjectVitalMonth(string domain, MonthInput input, DomainState plan)
        {
            if (!UsesWorldDay || domain != "environment") return;
            foreach (string id in opening.Regions.Keys)
            {
                string key = VitalClock.Prefix + id;
                var row = plan.Rows[key];
                VitalClock.Reconcile(row, input.Accounts[id], input.Day);
                var summary = input.Environment.Row(key);
                foreach (var n in row.Numbers.Where(p => p.Key.StartsWith("month_", StringComparison.Ordinal)))
                    summary.Numbers[n.Key] = n.Value;
                summary.Numbers["opening_people"] = row.N("opening_people");
                summary.Numbers["sole_food"] = row.N("sole_food");
                summary.Numbers["rate_denominator"] = VitalClock.Unit;
                summary.Numbers["birth_remainder"] = row.N("birth_remainder");
                summary.Numbers["death_remainder"] = row.N("death_remainder");
            }
            foreach (var p in WithPrefix(plan, VitalClock.Event))
                input.Environment.Rows.Add(p.Key, EnvironmentRules.CloneRecord(p.Value));
        }

        private void CaptureVitalOpening(Batch batch)
        {
            // Earlier life readers start from the people actually present
            // at the start of this interval. Physical sales and reservations
            // have already used the live, pre-transfer account.
            foreach (string id in opening.Regions.Keys)
            {
                var row = reservedDay.Rows[VitalClock.Prefix + id];
                var account = batch.OpeningBalances[id];
                account.People = row.N("opening_people");
                account.Births -= row.N("month_births");
                account.Deaths -= row.N("month_deaths");
                account.MigrationIn -= row.N("month_incoming");
                account.MigrationOut -= row.N("month_outgoing");
            }
        }

        private void ValidateVitalDay(DomainState frame)
        {
            if (state.Day == 0) return;
            var environment = state.Domains["environment"];
            foreach (string id in opening.Regions.Keys)
            {
                var account = state.Accounts[id];
                var census = SocietyRules.ReadVitalCensus(environment, id);
                if (!frame.Rows.TryGetValue(VitalClock.Prefix + id, out var row) ||
                    census.ObservedPeople != account.People || census.SeenBirths != account.Births ||
                    census.SeenDeaths != account.Deaths || census.SeenMigrationIn != account.MigrationIn ||
                    census.SeenMigrationOut != account.MigrationOut || census.Qualified != account.QualifiedWorkers)
                    throw new InvalidDataException("Daily resident census and dated flows disagree");
                SocietyRules.CheckCohortDates(opening, census, row, state.Day);
                var local = frame.Rows["local/" + id];
                var book = NutritionCohorts.Read(local);
                if (local.N("nutrition_posted") != 1 || book.People != account.People ||
                    book.Adults != account.People - census.Dependents)
                    throw new InvalidDataException("Nutrition history and resident census disagree");
                VitalClock.Reconcile(row, account, state.Day);
            }
        }
    }
}
