using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;

namespace MingMo.Core.Continuity
{
    // Synthetic service units. An old one-slot worker-month is 30 attended
    // shifts. The local store issues one whole course on admission to a
    // qualified slot. Each subsequent shift still needs qualified workers.
    // A completed ordinary course never becomes a medicated one retroactively.
    public static class TreatmentClock
    {
        internal const int Start = 8 * 3600, End = 16 * 3600, Shifts = 30;
        internal const string Prefix = "treatment/";
        private const int Scale = Shifts * 10000;

        // Equivalent anonymous cases stay together until their histories
        // diverge. Q is an admission with no service, M a qualified course,
        // H household care and A ordinary care with an actual public handover.
        internal static string Key(int day, int done, char kind, int away = 0) =>
            day.ToString("D10", CultureInfo.InvariantCulture) + "/" +
            done.ToString("D2", CultureInfo.InvariantCulture) + "/" + kind +
            (away == 0 ? "" : "/" + away.ToString("D10", CultureInfo.InvariantCulture));

        internal static IEnumerable<(string Key, int Day, int Done, char Kind, long Count, int Away)> Cases(Record row,
            string prefix = "case/", long? through = null)
        {
            foreach (var pair in row.Numbers)
            {
                if (!pair.Key.StartsWith(prefix, StringComparison.Ordinal)) continue;
                string key = pair.Key.Substring(prefix.Length);
                if ((key.Length != 15 && (key.Length != 26 || key[15] != '/')) || key[10] != '/' || key[13] != '/' || pair.Value <= 0)
                    throw new ArgumentException("Malformed service cohort");
                int day = int.Parse(key.Substring(0, 10), NumberStyles.None, CultureInfo.InvariantCulture);
                int done = int.Parse(key.Substring(11, 2), NumberStyles.None, CultureInfo.InvariantCulture);
                char kind = key[14];
                int away = key.Length == 15 ? 0 : int.Parse(key.Substring(16), NumberStyles.None, CultureInfo.InvariantCulture);
                if (day <= 0 || done >= Shifts || done + (long)away > (through ?? row.N("day")) - day ||
                    (key.Length != 15 && away <= 0) ||
                    (done == 0 ? kind != 'Q' : "MAH".IndexOf(kind) < 0))
                    throw new ArgumentException("Unbacked service progress");
                yield return (key, day, done, kind, pair.Value, away);
            }
        }

        private static void Add(Record row, string key, long amount)
        {
            if (amount != 0) row.Numbers[key] = checked(row.N(key) + amount);
        }

        // Leaving this queue releases a place, never a past shift. Separate
        // the reason for leaving in the health ledger and preserve any carried
        // service on the physical traveller's ticket.
        internal static void Remove(Record row, string key, int done, long count)
        {
            long available = row.N("case/" + key);
            if (count <= 0 || count > available) throw new ArgumentException("Invalid case withdrawal");
            if (count == available) row.Numbers.Remove("case/" + key);
            else row.Numbers["case/" + key] = available - count;
            Add(row, "exits", count);
            Add(row, "month_exits", count);
            Add(row, "waiting", -count);
            long work = checked(count * done);
            Add(row, "withdrawn_shifts", work);
            Add(row, "month_withdrawn", work);
            Add(row, "progress", -work);
            long active = Math.Min(count, row.N("attended/" + key));
            Add(row, "attended/" + key, -active);
            Add(row, "unserved", active - count);
        }

        internal static void Withdraw(Record row, long count, bool afterCut = false, Record ticket = null)
        {
            if (count < 0) throw new ArgumentException("Negative withdrawals");
            if (count == 0) return;
            // Prior support is a lower bound, depleted only once by the
            // pressure window. Boundary transfers precede the next window.
            if (!afterCut)
            {
                row.Numbers["supported"] = Math.Max(0, row.N("supported") - count);
                row.Numbers["supported_medicated"] = Math.Max(0, row.N("supported_medicated") - count);
            }
            foreach (var c in Cases(row).ToArray())
            {
                long lost = Math.Min(count, c.Count);
                Remove(row, c.Key, c.Done, lost);
                if (ticket != null) Add(ticket, "health/case/" + c.Key, lost);
                if ((count -= lost) == 0) break;
            }
        }

        internal static void Receive(Record row, string key, int done, long count)
        {
            long work = checked(count * done);
            Add(row, "case/" + key, count);
            Add(row, "waiting", count);
            Add(row, "unserved", count);
            Add(row, "progress", work);
            Add(row, "received", count);
            Add(row, "received_shifts", work);
            Add(row, "month_received", count);
            Add(row, "month_received_shifts", work);
        }

        // Detached daily proposal. World supplies the authoritative closed
        // queue and verified aid cap, then separately commits each real debit.
        public static Record Plan(int day, RegionSpec region, Record prior, Record local,
            long adults, long frailty, long stock, long aid) =>
            Plan(day, region, prior, local, adults, frailty, stock, aid, null);

        internal static Record Plan(int day, RegionSpec region, Record prior, Record local,
            long adults, long frailty, long stock, long aid, Record health)
        {
            long waiting = prior.N("waiting"), held = local.N("house_care_hold");
            long unit = region.N("care_labor_per_slot", 1);
            long seats = region.N("care_slots"), medical = region.N("medicine_care_slots");
            long free = local.N("house_care_pool"), fit = local.N("house_light_fit");
            long away = local.N("journey_workers");
            long lightHere = local.N("house_present_light",Math.Max(0,fit-away));
            long fullHere = local.N("house_present_full",Math.Max(0,local.N("house_full_fit")-away));
            long full = local.N("house_full_limit", local.N("house_full_fit"));
            if (prior.N("day") != day - 1 || local.N("day") != day || waiting < 0 ||
                waiting > adults || waiting != local.N("house_waiting_present") || unit <= 0 ||
                seats < 0 || medical < 0 || stock < 0 || held < 0 || held > free || aid < 0 ||
                free > fit || fit > adults || free > adults - waiting || held % unit != 0 ||
                local.N("house_occupied") < waiting || local.N("house_occupied") > adults ||
                local.N("house_qualified_present") < 0 || local.N("house_qualified_present") > adults ||
                away < 0 || away > local.N("house_occupied") ||
                lightHere < 0 || lightHere > Math.Min(fit,adults-away) || fullHere > lightHere ||
                fullHere > local.N("house_full_fit") ||
                free != Math.Min(lightHere, adults - local.N("house_occupied")) ||
                full < 0 || full > fullHere ||
                region.N("care_need_bp") < 0 || region.N("care_need_bp") > 10000 ||
                frailty < 0 || frailty > 10000 || prior.N("carry") < 0 || prior.N("carry") >= Scale)
                throw new ArgumentException("Invalid daily service cut");

            var row = new Record();
            var n = row.Numbers;
            n["day"] = day;
            n["opening"] = waiting;
            n["stock"] = stock;
            n["aid_capacity"] = aid;
            // Known qualifications, light fitness, and freedom from all
            // other duties are margins. Take their guaranteed intersection.
            long other = checked(local.N("canal_today") + local.N("public_today"));
            if (local.N("canal_today") < 0 || local.N("public_today") < 0 ||
                other > Math.Min(free - held, full))
                throw new ArgumentException("Concurrent duties reuse reserved caregivers");
            long qualified = Math.Max(0, local.N("house_qualified_present") - (adults - fit)
                - local.N("house_occupied") - other);
            n["eligible"] = Math.Min(free, qualified);
            long staffed = held / unit, skilled = Math.Min(medical, n["eligible"] / unit);
            long publicSeats = Math.Min(aid, local.N("public_care_today") / unit);
            if (local.N("public_care_today") < 0 || local.N("public_care_today") > local.N("public_today"))
                throw new ArgumentException("Unstaffed public relief");

            // FIFO within each compatible queue. Interrupted courses remain
            // in the queue. Today's vacant seat cannot replace a missed shift.
            long total = 0, progress = 0;
            foreach (var c in Cases(prior))
            {
                total = checked(total + c.Count);
                progress = checked(progress + c.Count * c.Done);
                long left = c.Count;
                void Serve(long count, char kind, bool handover)
                {
                    if (count == 0) return;
                    left -= count;
                    seats -= count;
                    Add(row, "shift/" + c.Key, count);
                    Add(row, "served", count);
                    if (handover)
                    {
                        publicSeats -= count;
                        Add(row, "aid", count);
                    }
                    else
                    {
                        staffed -= count;
                        Add(row, "workers", checked(count * unit));
                    }
                    if (kind == 'M')
                    {
                        skilled -= count;
                        Add(row, "qualified_workers", checked(count * unit));
                        if (c.Done == 0)
                        {
                            stock -= count;
                            Add(row, "issued", count);
                        }
                    }
                    if (c.Done + 1 == Shifts)
                    {
                        Add(row, "completed", count);
                        if (kind == 'M') Add(row, "medicated", count);
                        if (kind == 'A') Add(row, "assisted", count);
                    }
                    else
                    {
                        string key = Key(c.Day, c.Done + 1, kind, c.Away);
                        Add(row, "case/" + key, count);
                        Add(row, "attended/" + key, count);
                    }
                }
                if (c.Kind == 'M' || c.Kind == 'Q')
                {
                    long take = Math.Min(Math.Min(left, seats), Math.Min(staffed, skilled));
                    Serve(c.Kind == 'M' ? take : Math.Min(take, stock), 'M', false);
                }
                if (c.Kind != 'M')
                {
                    Serve(Math.Min(left, Math.Min(seats, publicSeats)), 'A', true);
                    Serve(Math.Min(left, Math.Min(seats, staffed)), c.Kind == 'A' ? 'A' : 'H', false);
                }
                Add(row, "case/" + c.Key, left);
            }
            if (total != waiting || progress != prior.N("progress") || row.N("workers") > held)
                throw new ArgumentException("Queue and held labour disagree");

            // New need accrues at the end of each actual day of exposure.
            // Previously observed pressure can raise this rate only for the
            // shortfall. The same people cannot be admitted twice today.
            long restricted = checked(waiting + (health?.N("light_open") ?? 0));
            if (restricted > adults) throw new ArgumentException("Repeated care eligibility");
            var exposure = BigInteger.Max((BigInteger)adults * region.N("care_need_bp") +
                (health?.N("environment_units") ?? 0),
                (BigInteger)adults * frailty - (BigInteger)restricted * 10000);
            long incident = EnvironmentRules.Quotient(exposure + prior.N("carry"), Scale, out long carry);
            n["carry"] = adults == restricted ? 0 : carry;
            n["admitted"] = Math.Min(adults - restricted, incident);
            Add(row, "case/" + Key(day, 0, 'Q'), n["admitted"]);
            n["waiting"] = checked(waiting - row.N("completed") + n["admitted"]);
            n["unserved"] = n["waiting"] - (row.N("served") - row.N("completed"));
            n["progress"] = checked(progress + row.N("served") - row.N("completed") * Shifts);
            n["last_service_day"] = row.N("served") == 0 ? prior.N("last_service_day") : day;
            n["last_issue_day"] = row.N("issued") == 0 ? prior.N("last_issue_day") : day;
            n["last_qualified_day"] = row.N("qualified_workers") == 0 ? prior.N("last_qualified_day") : day;
            n["last_completion_day"] = row.N("completed") == 0 ? prior.N("last_completion_day") : day;
            bool first = day % 30 == 1;
            void Count(string name, long units) =>
                n["month_" + name] = checked((first ? 0 : prior.N("month_" + name)) + units);
            n["month_opening"] = first ? waiting : prior.N("month_opening");
            n["prior_completed"] = first ? prior.N("supported") : prior.N("prior_completed");
            n["prior_medicated"] = first ? prior.N("supported_medicated") : prior.N("prior_medicated");
            n["supported"] = checked((first ? 0 : prior.N("supported")) + row.N("completed"));
            n["supported_medicated"] = checked((first ? 0 : prior.N("supported_medicated")) + row.N("medicated"));
            n["month_progress_open"] = first ? progress : prior.N("month_progress_open");
            Count("days", 1);
            Count("offered_days", held);
            Count("served", row.N("served"));
            Count("withdrawn", 0);
            Count("received", 0);
            Count("received_shifts", 0);
            Count("patient_days", waiting);
            Count("worker_days", row.N("workers"));
            Count("qualified_days", row.N("qualified_workers"));
            Count("aid_days", row.N("aid"));
            Count("exits", 0);
            foreach (string field in new[] { "admitted", "completed", "medicated", "issued", "assisted" })
                Count(field, row.N(field));

            // Release only the unused part of the pre-booked household pool,
            // before production or new work is assigned. No past shift changes.
            n["work_cap"] = Math.Min(full, free - row.N("workers"));
            return row;
        }
    }
}
