using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core.Continuity
{
    // An admission grants a place, with zero credit. Each full lesson is a
    // joint morning and afternoon shift. The curriculum follows the original
    // cohort even if the destination's ordinary course is shorter.
    public static class TeachingClock
    {
        internal const string Prefix = "teaching/";
        internal const int Shifts = 30;
        internal const string Total = "curriculum_days", Earned = "attended_days", Last = "last_lesson_day";

        internal static long Needed(Record cohort)
        {
            long total = cohort.N(Total), earned = cohort.N(Earned, -1), last = cohort.N(Last);
            long start = checked(cohort.N("started_month") * Shifts);
            if (cohort.S("id").Length == 0 || cohort.N("count") < 1 || total < Shifts || total % Shifts != 0 ||
                start < Shifts || earned < 0 || earned > total || (earned == 0 ? last != 0 : last < checked(start + earned)) ||
                cohort.N("remaining") != Math.Max(1, (total - earned + Shifts - 1) / Shifts))
                throw new InvalidOperationException("Invalid course credit");
            return total - earned;
        }

        // Pure proposal. The preceding assignments already used the household
        // care allocation and professional roster; subtract each exactly once.
        public static Record Plan(int day, RegionSpec profile, Record prior, Record local, long adults,
            IReadOnlyList<Record> roster) => Plan(day, profile, prior, local, adults, roster, null);

        internal static Record Plan(int day, RegionSpec profile, Record prior, Record local, long adults,
            IReadOnlyList<Record> roster, Record release)
        {
            long seats = profile.N("training_slots"), group = profile.N("students_per_teacher");
            long occupied = checked(local.N("canal_today") + local.N("public_today") + local.N("service_today"));
            long cap = local.N("house_work_cap"), qualified = local.N("house_qualified_present");
            if (day < 1 || day != prior.N("day") + 1 || local.N("day") != day ||
                qualified < 0 || qualified > adults || seats < 0 || group <= 0 ||
                local.N("house_full_fit") < cap || local.N("house_full_fit") > adults ||
                cap < occupied || local.N("canal_today") < 0 || local.N("public_today") < 0 ||
                local.N("service_today") < 0 || local.N("house_occupied") < 0 || local.N("house_care_hold") < 0)
                throw new ArgumentException("Invalid classroom or work reservation");
            long free = cap - occupied;
            // Guaranteed lower bounds on available qualified and unqualified
            // adults from the same fitness and duty margins. Never infer a
            // second free professional from a separate credential count.
            long unavailable = checked(Math.Max(adults - local.N("house_full_fit"), local.N("house_light_only")) +
                local.N("house_occupied") +
                local.N("house_care_hold") + occupied);
            long mentors = Math.Max(0, qualified - unavailable);
            long learners = Math.Max(0, adults - qualified - unavailable);
            // Office staff are already held out of the household budget.
            // A loan covers one teacher only, never an extra learner.
            bool loan = mentors == 0 && release != null && CanTeach(release, local, adults, day);
            if (loan) mentors = 1;
            long places = loan ? Math.Min(seats, Math.Min(learners, Math.Min(group, free))) :
                Math.Min(seats, Math.Min(learners, Math.Min(checked(mentors * group),
                EnvironmentRules.Quotient((System.Numerics.BigInteger)free * group, group + 1, out _))));
            bool willing = local.N("house_training_open") == 1;
            long left = willing ? places : 0;
            var row = new Record();
            var n = row.Numbers;
            n["day"] = day;
            n["pre_class_cap"] = cap;
            n["committed"] = occupied;
            n["eligible_mentors"] = mentors;
            n["places"] = places;
            long active = 0, present = 0, due = 0;
            foreach (var c in roster.OrderBy(r => r.N("started_month")).ThenBy(r => r.S("id"), StringComparer.Ordinal))
            {
                long need = Needed(c), count = c.N("count");
                if (c.N("started_month") > (day - 1) / Shifts || c.N(Last) >= day)
                    throw new InvalidOperationException("Student not yet admitted");
                active = checked(active + count);
                if (need == 0) { due += count; continue; }
                long take = Math.Min(count, left);
                if (take == 0) continue;
                n.Add("attend/" + c.S("id"), take);
                present += take;
                left -= take;
            }
            if (active > adults - qualified)
                throw new InvalidOperationException("Qualification and training groups overlap");
            long teachers = present == 0 ? 0 : (present - 1) / group + 1;
            n["opening"] = active;
            n["students"] = present;
            n["teachers"] = teachers;
            n["held"] = active - due - present;
            long borrowed = loan ? teachers : 0;
            n["work_cap"] = cap - present - (teachers - borrowed);
            if (borrowed > 0)
            {
                n["office_teacher"] = borrowed;
                row.Text["office_source"] = "administration/" + profile.Id;
            }
            row.Text["reason"] = active == 0 ? "no_enrolment" : due == active ? "awaiting_review" :
                !willing ? "household" : seats == 0 ? "no_seat" : mentors == 0 ? "no_teacher" :
                places == 0 ? "no_capacity" : n["held"] > 0 ? "partial" : "attended";
            bool first = day % Shifts == 1;
            // An admitted place needs an actual teacher and a pupil's free
            // shift on each observed opening day. Closed days add no seats.
            long priorPlaces = first ? 0 : prior.N("month_places");
            n["month_places"] = !willing || places == 0 ? priorPlaces :
                priorPlaces == 0 ? places : Math.Min(priorPlaces, places);
            void Accumulate(string key, long value) =>
                n["month_" + key] = checked((first ? 0 : prior.N("month_" + key)) + value);
            Accumulate("days", 1);
            Accumulate("student_days", present);
            Accumulate("teacher_days", teachers);
            Accumulate("held_days", n["held"]);
            Accumulate("open_days", willing && places > 0 ? 1 : 0);
            Accumulate("available_days", cap + borrowed);
            if (borrowed > 0 || !first && prior.N("month_office_days") > 0)
                Accumulate("office_days", borrowed);
            return row;
        }

        // A free office shift proves attendance for light work. Subtract all
        // possible full-shift exclusions from the residual qualified roster
        // before releasing anyone. Never borrow the last day of a month.
        private static bool CanTeach(Record desk, Record local, long adults, int day)
        {
            long excluded = Math.Max(adults - local.N("house_full_fit"), local.N("house_light_only"));
            long assigned = desk.N("assigned");
            return desk.N("day") == day && assigned <= local.N("house_qualified_present") &&
                assigned <= local.N("house_occupied") - local.N("house_waiting_present") &&
                desk.N("free") <= desk.N("present") && desk.N("present") <= assigned &&
                OfficeShift.Remaining(desk) > excluded;
        }

        // A withdrawal at close cannot cancel already occupied shifts. When a
        // partial class loses an unidentified pupil, conservatively withhold
        // their new credit instead of transferring it to an absent peer.
        public static IEnumerable<Record> Credit(Record cohort, long opened, long attended, int day)
        {
            long count = cohort.N("count");
            long need = Needed(cohort);
            if (count > opened || attended < 0 || attended > opened || need == 0 && attended > 0 ||
                cohort.N(Last) >= day || checked(cohort.N("started_month") * Shifts) >= day)
                throw new InvalidOperationException("Invalid attendance roster");
            long credited = Math.Max(0, attended - (opened - count));
            if (credited == 0) { yield return cohort; yield break; }
            var present = EnvironmentRules.CloneRecord(cohort);
            present.Numbers["count"] = credited;
            present.Numbers[Last] = day;
            present.Numbers[Earned] = checked(cohort.N(Earned) + 1);
            // Keep one legal module open until the assessment is registered.
            present.Numbers["remaining"] = Math.Max(1, (need - 1 + Shifts - 1) / Shifts);
            yield return present;
            if (count == credited) yield break;
            var held = EnvironmentRules.CloneRecord(cohort);
            held.Text["id"] = "held/" + WorldSave.Digest(cohort.S("id"), day);
            held.Numbers["count"] = count - credited;
            yield return held;
        }
    }
}
