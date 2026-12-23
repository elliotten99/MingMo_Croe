using System;
using System.Linq;
using MingMo.Core.People.Decisions;
using MingMo.Core.People.Livelihood;
using MingMo.Core.People.Nature;

namespace MingMo.Core.Continuity
{
    // Aggregate intentions only. Call after creating the local P1 rows and
    // before allocating discretionary labour. Use min(free, house_work_cap)
    // once for the entire pool. Neither these margins nor the priority proves
    // consent, a joint skill/shift intersection, treatment or a completed move.
    public static class HouseholdClock
    {
        // Occupied already includes the travelling party. Qualification
        // bounds may exclude the unfit still here, never those same hands twice.
        internal static long LightHere(Record local) =>
            local.N("house_present_light",Math.Max(0,local.N("house_light_fit")-local.N("journey_workers")));

        internal static long FullHere(Record local) =>
            local.N("house_present_full",Math.Max(0,local.N("house_full_fit")-local.N("journey_workers")));

        internal static long FullExclusions(Record local,long adults) =>
            Math.Max(adults-local.N("journey_workers")-FullHere(local),local.N("house_light_only"));

        public static void Plan(int day, Opening opening, WorldOptions options, WorldState closed, DomainState frame)
        {
            var prior = closed.Domains[World.DayFrame];
            if (day < 1 || day != closed.Day + 1L || closed.Month != closed.Day / 30 || frame == prior)
                throw new ArgumentException("Household decisions require the preceding closed day.");

            bool general = options.Parameters.TryGetValue("qualification_transport", out var transport) &&
                transport.N("enabled") == 1;
            var environment = closed.Domains["environment"];
            var batch = closed.Month == 0 ? null : closed.Batches[closed.Month];
            var reports = batch?.Facts["environment"].Where(f => f.Topic == "region_social_settled")
                .ToDictionary(f => f.Subject, StringComparer.Ordinal);
            foreach (var region in opening.Regions)
            {
                string id = region.Key, key = "local/" + id;
                var row = frame.Rows[key];
                var old = prior.Rows[key];
                if (row == old || old.N("day") != closed.Day)
                    throw new ArgumentException("Detached household proposal required.");
                var family = environment.Rows["social/" + id];
                var report = reports?[id];
                if (report != null)
                {
                    var society = CommittedSociety.Read(batch.Id, report);
                    if (society.Month != closed.Month || society.Day != batch.CutoffExclusive ||
                        society.Day != closed.Month * 30L)
                        throw new ArgumentException("Stale household settlement.");
                }
                var residents = closed.Accounts[id];
                long paid = KnownPaidWorkers(closed, residents, prior);
                Choose(day, region.Value, residents, family, report, batch?.Regions[id].Deaths ?? 0,
                    general, paid, old, row);
            }
        }

        private static long KnownPaidWorkers(WorldState closed, Account residents, DomainState prior)
        {
            if (closed.Month == 0 ||
                !closed.Accounts.TryGetValue(WageGroupCustody.HolderId(residents.Id), out var wallet) ||
                wallet.N("last_wage_month") != closed.Month) return 0;
            var holding = WageGroupCustody.ReadHolding(residents.Id, closed.Month + 1, residents, wallet, true);
            if (holding.PresentPaidWorkers == 0) return 0;
            string id = WagePaymentNotice.Topic + "/" + Uri.EscapeDataString(holding.PayBasis);
            if (!closed.SignalPools.TryGetValue(id, out var mail) || mail.Status != "received") return 0;
            long when = mail.Values.N("received_day");
            string stamp = mail.Values.S("received_commit");
            if (when < 1 || when > closed.Day || !ResidentArrivalReview.DayStamp(stamp, when)) return 0;

            // Only one committed batch is in scope. Neither its private notice
            // nor the holder's money is published to the regional frame.
            string scope = closed.Batches[closed.Month].Id;
            var reached = new DecisionReadPoint(scope, stamp, when, (int)when, DecisionReadPhase.DayClosed);
            var cut = when == closed.Day ? reached : new DecisionReadPoint(scope,
                prior.Rows["clock"].S("chain"), closed.Day, closed.Day, DecisionReadPhase.DayClosed);
            return WagePaymentNotice.Read(closed, holding, id, reached, cut, closed.Day + 1) == null
                ? 0 : holding.PresentPaidWorkers;
        }

        // The closing skill census predates this month's physical transfers.
        // Only complete tagged movements narrow the anonymous-exit bound.
        private static long PresentQualifications(Account residents, Record family, bool general, long familyLoss)
        {
            long skilled = family.N("qualified");
            long remaining = Math.Max(0, skilled - familyLoss);
            if (family.N("composition_enabled") == 1)
            {
                long Moved(bool inbound, long total, long fallback)
                {
                    if (total == 0) return 0;
                    var movement = QualificationTransportRules.Snapshot(residents, inbound, general);
                    string side = inbound ? "_in" : "_out";
                    long known = checked(movement["clerical"] - family.N("seen_clerical" + side) +
                        movement["other_qualified"] - family.N("seen_other_qualified" + side));
                    long unknown = movement["other_residents"] - family.N("seen_other_residents" + side);
                    return known >= 0 && unknown >= 0 && known == total - unknown ? known : fallback;
                }
                remaining = Math.Max(0, skilled - Moved(false, familyLoss, familyLoss));
                remaining = checked(remaining + Moved(true,
                    residents.MigrationIn - family.N("seen_migration_in"), 0));
            }
            return Math.Min(residents.People, remaining);
        }

        private static void Choose(int day, RegionSpec profile, Account residents, Record family,
            Fact report, long deaths, bool general, long paid, Record old, Record row)
        {
            long people = residents.People;
            long departures = residents.MigrationOut - family.N("seen_migration_out");
            // A closing vitality report already reflects the daily deaths.
            bool dailyDeaths = old.Numbers.ContainsKey("deaths");
            if (dailyDeaths) deaths = 0;
            long exits = checked(departures + deaths);
            long Present(long count, long lost) => Math.Min(people, Math.Max(0, count - lost));

            // The social report precedes deaths and transfers. Composition
            // closure already removed the deaths from the saved family state.
            long familyLoss = family.N("composition_enabled") == 1 ? departures : exits;
            long adults = Present(family.N("observed_people") - family.N("dependents"), familyLoss);
            long qualified = PresentQualifications(residents, family, general, familyLoss);
            bool timedCare = old.Numbers.TryGetValue("treatment_pending", out long pendingCare);
            long waiting = timedCare ? Present(pendingCare, Math.Max(0, residents.MigrationOut -
                old.N("treatment_seen_departures"))) : Present(family.N("care_waiting"), familyLoss);
            long gap = timedCare ? Math.Min(waiting, old.N("treatment_unserved")) : waiting;
            long load = Vitality.Assess(old, residents, adults, gap, row);

            // Teaching and care are booked from today's roster. A report of
            // last month's attendance must not reserve another full shift.
            long productive = adults - waiting;
            if (report != null)
            {
                // Re-estimate from the last assignment mix. Yesterday's net
                // production cap included one-off canal shifts and health holds.
                // Carrying it forward would prevent recovery indefinitely.
                // The shelter rule separately limits the final monthly pool.
                // Prior housing damage still informs the formation choice.
                long committed = checked((timedCare ? waiting : report.N("care_need") + report.N("care_workers")) +
                    report.N("qualified_service_workers") +
                    (report.Numbers.ContainsKey("kin_days") ? 0 : report.N("household_formation_workers")));
                // The daily closed census already accounts for maturation,
                // arrivals, departures and deaths since the last monthly count.
                productive = dailyDeaths ? Math.Max(0, adults - committed)
                    : Present(report.N("working_age") - committed, exits);
            }
            // Yesterday's escorts remain residents. Remove them from each
            // home margin before care, leaving the health census intact.
            long away = old.N("crew_away");
            if (away < 0 || away > adults) throw new ArgumentException("Invalid escort roster.");
            if (away > 0) row.Numbers["journey_workers"] = away;
            productive = Math.Max(0, productive - away);
            // Do not subtract whole people from an already rounded aggregate
            // when their actual stratum is known. The first dawn of a new
            // assignment has only the headcount from departure.
            long light = old.N("resident_light_home", Math.Max(0, row.N("house_light_fit") - away));
            long atHome = old.N("resident_full_home", Math.Max(0, row.N("house_full_fit") - away));
            if (away > 0)
            {
                row.Numbers["house_present_light"] = light;
                row.Numbers["house_present_full"] = atHome;
            }
            long free = Math.Min(productive, light);
            long unit = profile.N("care_labor_per_slot", 1);
            long help = Math.Min(waiting, free / unit) * unit;
            // Lighter attendance and full shifts draw from one time budget.
            // A pending case cannot fill a retained office seat. A resident
            // rebuilding capacity can take one light shift, never a full one.
            row.Numbers["house_light_limit"] = Math.Min(light, Math.Max(0, adults - waiting - away));
            long lightOnly = old.N("health_light_next");
            long full = Math.Max(0, Math.Min(atHome, productive - lightOnly));
            row.Numbers["house_light_only"] = lightOnly;
            row.Numbers["house_full_limit"] = full;
            long cap = Math.Min(free - help, full);
            bool shortage = old.N("eaten") < old.N("need") && load > 0;
            bool scarce = shortage || (people > 0 && residents.Grain == 0 && profile.NeedPerMonth > 0);
            // Use yesterday's local assessment. A shortage forecast may lead
            // to a search, never to automatic departure, wages or admission.
            bool advance = old.N("advance_warning")==1 && residents.Grain>0 &&
                residents.Grain<=old.N("grain_after_ration");
            bool move = cap > 0 && (advance || (scarce && (residents.MigrationPressure > 0 || load >= 5000)));
            if (old.Numbers.ContainsKey("harvest_cut"))
                row.Numbers["house_future_pressure"] = advance ? 1 : 0;
            bool buffer = residents.Grain >= old.N("review_requirement");
            // Nutrition has already restricted the residents fit to attend.
            // The group can still have qualified hands while some recover.
            // A missed ration held back in the pantry is not a failed issue.
            // Each desk must still find actual participants and time below.
            bool uncovered = old.N("need") - old.N("eaten") > old.N("paced_grain");
            bool stable = cap > 0 && gap == 0 && buffer && !uncovered &&
                (profile.NeedPerMonth == 0 || residents.Grain > 0);
            bool training = stable && qualified > 0 && adults > qualified && profile.N("training_slots") > 0;
            bool formation = stable && cap >= 2 && residents.Grain >= residents.Need &&
                (report?.N("housing_work_loss") ?? 0) == 0;
            bool pair = formation && Present(family.N("pending_adults"), familyLoss) >= 2;
            string choice = people == 0 ? "absent" : move ? "seek_move" : scarce ? "seek_food" :
                gap > 0 ? "care" : load > 0 || cap == 0 ? "recover" :
                paid > 0 ? "paid_work" : pair ? "form_home" : training ? "learn" : "home_work";

            var n = row.Numbers;
            n["house_social_day"] = report?.N("day") ?? 0;
            n["house_care_gap"] = gap;
            n["house_students"] = report?.N("students") ?? 0;
            n["house_training_completed"] = report?.N("training_completed") ?? 0;
            n["house_new_qualifications"] = report?.N("new_qualifications") ?? 0;
            n["house_matured"] = report?.N("matured") ?? 0;
            n["house_new_households"] = report?.N("new_households") ?? 0;
            n["house_seen_arrivals"] = residents.MigrationIn;
            n["house_seen_births"] = residents.Births;
            n["house_health_load"] = load;
            n["house_waiting_present"] = waiting;
            n["house_care_hold"] = help;
            n["house_care_pool"] = free;
            n["house_occupied"] = adults - productive;
            n["house_work_cap"] = cap;
            n["house_paid_present"] = paid;
            n["house_qualified_present"] = qualified;
            n["house_training_open"] = training ? 1 : 0;
            n["house_formation_open"] = formation ? 1 : 0;
            n["house_seek_move"] = move ? 1 : 0;
            n["house_choice_day"] = choice == old.S("house_choice") ? old.N("house_choice_day") : day;
            row.Text["house_choice"] = choice;
        }
    }
}
