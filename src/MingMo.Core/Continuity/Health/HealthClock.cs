using System;
using System.IO;
using System.Linq;
using System.Numerics;

namespace MingMo.Core.Continuity
{
    // Synthetic regional restrictions on the SAME adults as the service
    // ledger. No named illness, individual diagnosis, death or extra worker.
    internal static partial class HealthClock
    {
        internal const string Prefix = "health/";
        private const int LightDays = 3;
        private const int RestDays = 2 * TreatmentClock.Shifts;
        // Scenario scales only: a tenth of the old service term on light
        // duty and one quarter of the rate ceiling for exposed adult-days.
        private const int ExposureBp = 2500;
        private static string Light(int days) => "light/" + days;
        private static void Add(Record r, string key, long n) => r.Numbers[key] = checked(r.N(key) + n);
        private static long Share(long group, long n, long total) =>
            (long)((BigInteger)group * n / Math.Max(1, total));

        // Use occupied places and measured regional overflow as coarse
        // environmental witnesses. A full soil-capacity equivalent bounds
        // one exposed region-day. Do not infer drinking water, a clinical
        // risk, or a separate service from an irrigation shortfall.
        internal static Record Open(int day, RegionSpec spec, Record prior, Record local, long adults, long places, long held)
        {
            long people = local.N("opened_people"), waiting = local.N("house_waiting_present");
            long light = prior.N("light"), eligible = adults - waiting - light;
            if (prior.N("day") + 1 != day || eligible < 0 || adults > people || places < -1 ||
                local.N("house_light_only") != light)
                throw new InvalidOperationException("Health assessment requires yesterday's resident roster");

            var r = new Record();
            r.Text["basis"] = "synthetic_daily_restriction/1";
            r.Text["exit_overlap"] = "upper_bound_waiting_then_light";
            var n = r.Numbers;
            n["day"] = day;
            n["adults"] = adults;
            n["people"] = people;
            n["waiting_open"] = waiting;
            n["light_open"] = light;
            n["light_term"] = LightDays;
            n["rest_term"] = RestDays;
            n["eligible"] = eligible;
            n["provisional_open"] = prior.N("provisional");
            n["places"] = places;
            n["crowded"] = places < 0 ? 0 : Math.Max(0, people - places);
            n["sheltered"] = places < 0 ? 0 : Math.Min(people, places);
            long before = day % 30 == 1 ? 0 : prior.N("flood_seen");
            n["flood_seen"] = Math.Max(before, local.N("flood_exposure_water"));
            n["new_flood"] = r.N("flood_seen") - before;
            long capacity = Math.Max(1, spec.SoilCapacity);
            n["flood_capacity"] = capacity;
            n["flood_share"] = Share(eligible, Math.Min(capacity, r.N("new_flood")), capacity);
            WarningClock.Shelter(r, held);
            n["crowd_share"] = Share(eligible, r.N("crowded"), people);
            // A common dwelling hazard can underlie both indicators. Assume
            // overlap and replace the ordinary rate for this share only.
            n["exposed"] = Math.Max(r.N("flood_share"), r.N("crowd_share"));
            n["exposure_bp"] = ExposureBp;
            n["environment_units"] = checked(r.N("exposed") * Math.Max(0, ExposureBp - spec.N("care_need_bp")));
            return r;
        }

        // A resident rest day earns one unit. A completed visit adds one
        // more. A full course still needs exactly 30 real visits. Unattended
        // rest never posts a visit, medicine, public credit or completion.
        internal static void Close(Record r, Record prior, Record queue, long adultDeaths)
        {
            long day = r.N("day");
            var n = r.Numbers;
            n["household"] = queue.N("served") - queue.N("aid");
            n["public"] = queue.N("aid");
            n["unattended"] = queue.N("opening") - queue.N("served");
            n["completed"] = queue.N("completed");
            n["onset"] = queue.N("admitted");
            foreach (var c in TreatmentClock.Cases(queue).ToArray())
            {
                long elapsed = day - c.Day - c.Away;
                if (elapsed + c.Done < RestDays) continue;
                TreatmentClock.Remove(queue, c.Key, c.Done, c.Count);
                Add(r, "rested", c.Count);
                Add(r, "rested_shifts", checked(c.Count * c.Done));
            }
            n["released"] = prior.N(Light(1));
            for (int i = 1; i < LightDays; i++) n[Light(i)] = prior.N(Light(i + 1));
            n[Light(LightDays)] = checked(r.N("completed") + r.N("rested"));
            n["light"] = checked(r.N("light_open") - r.N("released") + r.N(Light(LightDays)));
            n["adult_deaths"] = adultDeaths;
            Withdraw(r, queue, adultDeaths, null);
        }

        // Same conservative overlap as TreatmentClock: without joint IDs
        // clear potentially absent patients first, then light-only adults.
        // Each adult is withdrawn at most once. For travel the same records
        // remain on the original physical manifest, including prior shifts.
        internal static void Withdraw(Record r, Record queue, long count, Record ticket)
        {
            if (count == 0) return;
            string suffix = ticket == null ? "lost" : "out";
            long before = queue.N("progress"), cases = Math.Min(count, queue.N("waiting"));
            TreatmentClock.Withdraw(queue, count, ticket != null && r.N("day") % 30 == 0, ticket);
            long shifts = before - queue.N("progress");
            long light = Math.Min(count - cases, r.N("light"));
            if (ticket != null) Add(r, "adult_departures", count);
            Add(r, "cases_" + suffix, cases);
            Add(r, "shifts_" + suffix, shifts);
            Add(r, "light_" + suffix, light);
            Add(r, "light", -light);
            if (ticket != null)
            {
                ticket.Numbers["health_waiting"] = cases;
                ticket.Numbers["health_shifts"] = shifts;
                ticket.Numbers["health_light"] = light;
            }
            for (int i = 1; light > 0 && i <= LightDays; i++)
            {
                long part = Math.Min(light, r.N(Light(i)));
                light -= part;
                Add(r, Light(i), -part);
                if (ticket != null && part > 0) Add(ticket, "health/" + Light(i), part);
            }
        }

        internal static void CheckTicket(Record ticket)
        {
            var cases = TreatmentClock.Cases(ticket, "health/case/", ticket.N("sent_day")).ToArray();
            long light = 0;
            for (int i = 1; i <= LightDays; i++)
            {
                long part = ticket.N("health/" + Light(i));
                if (part < 0) throw new InvalidDataException("Negative light duty on a journey");
                light = checked(light + part);
            }
            if (ticket.N("health_adults") < 0 || ticket.N("health_provisional") < 0 ||
                cases.Sum(c => c.Count) != ticket.N("health_waiting") ||
                cases.Sum(c => checked(c.Count * c.Done)) != ticket.N("health_shifts") ||
                light != ticket.N("health_light") ||
                light + ticket.N("health_waiting") > ticket.N("health_adults") + ticket.N("health_provisional") ||
                ticket.N("health_adults") + ticket.N("health_provisional") > ticket.N("cohort_people", ticket.N("nutrition_people")))
                throw new InvalidDataException("Traveller restriction exceeds the manifest");
        }

        internal static void Receive(Record r, Record queue, Record ticket, bool confirmed = false)
        {
            CheckTicket(ticket);
            int journey = checked((int)(ticket.N("arrived_day") - ticket.N("sent_day")));
            if (journey < (confirmed ? 0 : 1) || r.N("day") != ticket.N("arrived_day"))
                throw new InvalidOperationException("Care transferred outside the arrival cut");
            foreach (var c in TreatmentClock.Cases(ticket, "health/case/", ticket.N("sent_day")))
                TreatmentClock.Receive(queue, TreatmentClock.Key(c.Day, c.Done, c.Kind, checked(c.Away + journey)),
                    c.Done, c.Count);
            for (int i = 1; i <= LightDays; i++) Add(r, Light(i), ticket.N("health/" + Light(i)));
            Add(r, "cases_in", ticket.N("health_waiting"));
            Add(r, "shifts_in", ticket.N("health_shifts"));
            Add(r, "light_in", ticket.N("health_light"));
            Add(r, "light", ticket.N("health_light"));
        }

        private static readonly string[] Totals = {
            "new_flood", "crowded", "exposed", "waiting_open", "light_open", "onset",
            "household", "public", "unattended", "completed", "rested", "rested_shifts", "released",
            "cases_lost", "cases_out", "cases_in", "shifts_lost", "shifts_out", "shifts_in",
            "light_lost", "light_out", "light_in", "provisional_in", "provisional_confirmed",
            "provisional_lost", "provisional_out", "provisional_released"
        };

        internal static void Settle(Record r, Record old, Record queue, Record local)
        {
            long day = r.N("day");
            bool first = day % 30 == 1;
            r.Numbers["waiting"] = queue.N("waiting");
            r.Numbers["progress"] = queue.N("progress");
            r.Numbers["closed_adults"] = local.N("nutrition_adults");
            r.Numbers["unrestricted"] = r.N("closed_adults") - r.N("waiting") - r.N("light");
            r.Numbers["month_patients"] = first ? r.N("waiting_open") : old.N("month_patients");
            r.Numbers["month_light"] = first ? r.N("light_open") : old.N("month_light");
            foreach (string field in Totals)
                r.Numbers["month_" + field] = checked((first ? 0 : old.N("month_" + field)) + r.N(field));
            // The fractional rate is local and anonymous. It cannot pass
            // to an entirely replaced or newly matured adult population.
            if (r.N("adults") <= r.N("adult_deaths") + r.N("adult_departures"))
                queue.Numbers["carry"] = 0;
            local.Numbers["health_light_next"] = r.N("light");
            Check(r, queue, local);
        }

        internal static void Check(Record r, Record queue, Record local)
        {
            long light = 0;
            for (int i = 1; i <= LightDays; i++)
            {
                if (r.N(Light(i)) < 0) throw new InvalidDataException("Negative recovery cohort");
                light = checked(light + r.N(Light(i)));
            }
            if (r.N("day") != queue.N("day") || queue.N("day") != local.N("day") ||
                r.N("adults") > local.N("opened_people") || r.N("closed_adults") != local.N("nutrition_adults") ||
                r.N("unrestricted") < 0 || r.N("waiting") != queue.N("waiting") ||
                r.N("progress") != queue.N("progress") || r.N("unattended") < 0 ||
                r.N("unrestricted") + r.N("waiting") + light != r.N("closed_adults") ||
                r.N("provisional") > local.N("nutrition_people") - r.N("closed_adults") ||
                r.N("provisional_open") + r.N("provisional_in") != r.N("provisional") + r.N("provisional_out") +
                    r.N("provisional_lost") + r.N("provisional_released") + r.N("provisional_confirmed") ||
                r.N("light") != light || light != local.N("health_light_next") ||
                r.N("light_open") != local.N("house_light_only") ||
                r.N("waiting_open") != local.N("house_waiting_present") ||
                queue.N("work_cap") > local.N("house_full_limit") ||
                queue.N("work_cap") + queue.N("workers") > local.N("house_light_limit") ||
                r.N("waiting_open") + r.N("light_open") + queue.N("work_cap") > r.N("adults") ||
                r.N("waiting_open") + r.N("onset") + r.N("cases_in") !=
                    r.N("waiting") + r.N("completed") + r.N("rested") + r.N("cases_out") + r.N("cases_lost") ||
                queue.N("month_progress_open") + queue.N("month_served") + queue.N("month_received_shifts") !=
                    queue.N("progress") + queue.N("month_withdrawn") + queue.N("month_completed") * TreatmentClock.Shifts ||
                r.N("waiting_open") != r.N("household") + r.N("public") + r.N("unattended") ||
                r.N("cases_lost") + r.N("light_lost") > r.N("adult_deaths") ||
                r.N("cases_out") + r.N("light_out") > r.N("adult_departures") ||
                r.N("completed") != queue.N("completed") ||
                r.N("completed") + r.N("rested") > r.N("waiting_open") ||
                r.N("cases_in") != queue.N("received") || r.N("shifts_in") != queue.N("received_shifts") ||
                r.N("cases_lost") + r.N("cases_out") + r.N("rested") != queue.N("exits") ||
                r.N("shifts_lost") + r.N("shifts_out") + r.N("rested_shifts") != queue.N("withdrawn_shifts") ||
                r.N("light_open") + r.N("completed") + r.N("rested") + r.N("light_in") !=
                    light + r.N("light_lost") + r.N("light_out") + r.N("released") ||
                r.N("month_patients") + r.N("month_onset") + r.N("month_cases_in") !=
                    r.N("waiting") + r.N("month_completed") + r.N("month_rested") +
                    r.N("month_cases_lost") + r.N("month_cases_out") ||
                r.N("month_light") + r.N("month_completed") + r.N("month_rested") + r.N("month_light_in") !=
                    light + r.N("month_released") + r.N("month_light_lost") + r.N("month_light_out"))
                throw new InvalidDataException("Unbalanced resident health or service history");
        }
    }
}
