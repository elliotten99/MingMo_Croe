using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private static string ClassKey(string kind, string id, int index) =>
            "social_" + kind + "/" + id + "/" + index.ToString("D10", CultureInfo.InvariantCulture);

        private static List<Record> ClassRows(DomainState environment, string id, string kind = "training")
        {
            var rows = new List<Record>();
            while (environment.Rows.TryGetValue(ClassKey(kind, id, rows.Count), out var row))
            {
                if (row.S("region") != id) throw new InvalidOperationException("Wrong local class");
                rows.Add(row);
            }
            return rows;
        }

        // Clerical instruction remains within the existing paid office roster.
        // This supplies a strict ceiling; the board still checks the original
        // authorisation, local demand, credits and unspent sessions at review.
        private static long ProfessionalPairs(Account account, Record local, Record office)
        {
            long staff = account.QualifiedServiceWorkers, clerks = account.ClericalServiceWorkers;
            long absent = Math.Max(0, staff - Math.Min(local.N("house_light_limit", local.N("house_light_fit")) - local.N("house_work_cap")
                - local.N("house_care_hold"), local.N("house_qualified_present")));
            long other = local.N("canal_office"), clericalUse = 0;
            if (office != null)
            {
                absent = Math.Max(absent, staff - office.N("free"));
                other = checked(office.N("review_today") + office.N("service_today") + office.N("extra_today"));
                clericalUse = checked(office.N("clerical_today") + office.N("extra_clerical_today"));
            }
            return Math.Max(0, Math.Min(clerks - absent - clericalUse,
                staff - clerks - absent - (other - clericalUse)));
        }

        // A synthetic, dated local permission to release at most one spare
        // qualified shift per day. No new resident, salary, seat or licence.
        private string FacultyRelease(int day)
        {
            if (!options.Parameters.TryGetValue("v5/faculty", out var request)) return null;
            if (request == null || request.Text.Count != 2 || request.Numbers.Count != 2 ||
                request.Refs.Count != 0 || request.S("basis") != "synthetic_office_release" ||
                !opening.Regions.ContainsKey(request.S("region")) || request.N("first_day") < 1 ||
                request.N("last_day") < request.N("first_day") || request.N("last_day") > int.MaxValue)
                throw new ArgumentException("Office teaching requires a local release window");
            return request.N("first_day") <= day && day <= request.N("last_day") ? request.S("region") : null;
        }

        private void PlanTeachingDay(int day, WorldState closed, DomainState plan)
        {
            var environment = closed.Domains["environment"];
            string release = FacultyRelease(day);
            bool autonomous = LocalFacultyEnabled;
            foreach (var region in opening.Regions)
            {
                string id = region.Key, key = TeachingClock.Prefix + id;
                var old = day == 1 ? new Record() : closed.Domains[DayFrame].Rows[key];
                var local = plan.Rows["local/" + id];
                var vital = plan.Rows[VitalClock.Prefix + id];
                var office = plan.Rows[LevyDesk + id];
                var roster = ClassRows(environment, id);
                long adults = vital.N("exposed") - vital.N("dependents");
                Record Proposal(Record desk) => TeachingClock.Plan(day, region.Value, old, local, adults, roster, desk);
                var row = Proposal(id == release ? office : null);
                if (autonomous && row.S("reason") == "no_teacher")
                    row = ConsiderLocalFaculty(day, closed, plan, id, row, Proposal(office));
                if (row.N("office_teacher") > 0)
                {
                    if (!OfficeShift.Reserve(office, "faculty"))
                        throw new InvalidOperationException("Missing shared office shift");
                    row.Numbers["office_clerk"] = office.N("faculty_clerical_today");
                    row.Numbers["office_seconds"] = WorkLength;
                    row.Text["office_mode"] = autonomous ? "local" : "experiment";
                }
                long pairs = ProfessionalPairs(closed.Accounts[id], local, office);
                row.Numbers["review_day"] = old.N("review_day");
                row.Numbers["last_completed"] = old.N("last_completed");
                row.Numbers["last_certified"] = old.N("last_certified");
                row.Numbers["clerical_pairs"] = day % 30 == 1 ? pairs : Math.Min(pairs, old.N("clerical_pairs"));
                row.Numbers["clerical_pending"] = Math.Max(0, old.N("clerical_pending") -
                    (vital.N("qualified_deaths") - vital.N("clerical_deaths")));
                local.Numbers["student_today"] = row.N("students");
                local.Numbers["teacher_today"] = row.N("teachers") - row.N("office_teacher");
                local.Numbers["teaching_today"] = row.N("students") + local.N("teacher_today");
                local.Numbers["house_work_cap"] = row.N("work_cap");
                plan.Rows.Add(key, row);
            }
        }

        // Day-end deaths have removed their actual subgroups from this one
        // census. The attendance was worked, but only survivors retain credit.
        // Update before monthly review and the transfer of migrant progress.
        private void ApplyTeachingDay(int day, WorldState closed, DomainState plan)
        {
            DomainState environment = null;
            foreach (string id in opening.Regions.Keys)
            {
                var row = plan.Rows[TeachingClock.Prefix + id];
                if (row.N("students") == 0) continue;
                if (environment == null)
                    environment = state.Domains["environment"] = new DomainState { Rows = Table(state.Domains["environment"].Rows) };
                var before = ClassRows(closed.Domains["environment"], id).ToDictionary(r => r.S("id"), StringComparer.Ordinal);
                int index = 0;
                foreach (var cohort in ClassRows(environment, id))
                {
                    string name = cohort.S("id");
                    foreach (var credited in TeachingClock.Credit(cohort, before[name].N("count"), row.N("attend/" + name), day))
                        environment.Rows[ClassKey("training", id, index++)] = credited;
                }
            }
        }

        private void ProjectTeachingMonth(string domain, MonthInput input, DomainState plan)
        {
            if (!UsesWorldDay || (domain != "environment" && domain != "public")) return;
            foreach (string id in opening.Regions.Keys)
            {
                string key = TeachingClock.Prefix + id;
                var row = plan.Rows[key];
                if (domain == "public")
                {
                    input.Environment.Row(key).Numbers["clerical_pairs"] = row.N("clerical_pairs");
                    continue;
                }
                var summary = input.Environment.Rows["household/" + id];
                long kinDays = plan.Rows["local/" + id].N("kin_days");
                summary.Numbers["kin_days"] = kinDays;
                if (kinDays < 0 || row.N("month_days") != 30 || row.N("day") != input.Day ||
                    row.N("month_available_days") != checked(row.N("month_teacher_days") +
                        row.N("month_student_days") + kinDays + summary.N("house_work_days")))
                    throw new InvalidOperationException("Classroom shifts are not covered by the common budget");
                foreach (var p in row.Numbers.Where(p => p.Key.StartsWith("month_", StringComparison.Ordinal)))
                    summary.Numbers["teaching_" + p.Key.Substring(6)] = p.Value;
                summary.Numbers["teaching_clerical_pending"] = row.N("clerical_pending");
            }
        }

        // Arrivals and the newly admitted may attend tomorrow. Attendance
        // remains with each census row, including during a move or a pause.
        private void SyncTeachingDay(int day, DomainState frame)
        {
            var environment = state.Domains["environment"];
            foreach (string id in opening.Regions.Keys)
            {
                var vital = frame.Rows[VitalClock.Prefix + id];
                var row = frame.Rows[TeachingClock.Prefix + id];
                var roster = ClassRows(environment, id);
                if (row.S("faculty_choice") == "teach")
                    CloseLocalFaculty(frame, day, id, row, roster);
                row.Numbers["active"] = roster.Sum(c => c.N("count"));
                row.Numbers["ready"] = roster.Where(c => TeachingClock.Needed(c) == 0).Sum(c => c.N("count"));
                row.Numbers["credit_days"] = roster.Sum(c => checked(c.N(TeachingClock.Earned) * c.N("count")));
                row.Numbers["pending"] = ClassRows(environment, id, "pending").Sum(c => c.N("count"));
                if (day % 30 == 0)
                {
                    var batch = state.Batches[state.Month];
                    var report = batch.Facts["environment"].Single(f => f.Subject == id && f.Topic == "region_social_settled");
                    row.Numbers["enrolled"] = report.N("enrolled");
                    row.Numbers["review_day"] = day;
                    row.Numbers["completed"] = row.Numbers["last_completed"] = report.N("training_completed");
                    row.Numbers["certified"] = row.Numbers["last_certified"] = report.N("new_qualifications");
                    row.Numbers["clerical_pending"] = batch.Facts["public"].SingleOrDefault(f =>
                        f.Subject == id && f.Topic == "clerical_training_completed")?.N("trained") ?? 0;
                }
                row.Numbers["clerical_pending"] = Math.Max(0, row.N("clerical_pending") -
                    (vital.N("qualified_out") - vital.N("clerical_out")));
            }
        }

        private void ValidateTeachingDay(DomainState frame)
        {
            if (state.Day == 0) return;
            foreach (var p in opening.Regions)
            {
                string id = p.Key;
                var local = frame.Rows["local/" + id];
                var roster = ClassRows(state.Domains["environment"], id);
                var office = frame.Rows[LevyDesk + id];
                if (!frame.Rows.TryGetValue(TeachingClock.Prefix + id, out var row) ||
                    row.N("office_teacher") != office.N("faculty_today") ||
                    row.N("office_clerk") != office.N("faculty_clerical_today") ||
                    row.N("office_seconds") != row.N("office_teacher") * WorkLength ||
                    row.N("office_teacher") > 0 && (row.N("office_teacher") != 1 ||
                        row.N("teachers") != 1 || row.N("students") == 0 ||
                        row.S("office_source") != LevyDesk + id) ||
                    !ValidFaculty(frame, id, row, roster) ||
                    row.N("day") != state.Day || row.N("month_days") != (state.Day - 1) % 30 + 1 ||
                    row.N("students") != local.N("student_today") || row.N("teachers") != local.N("teacher_today") + row.N("office_teacher") ||
                    row.N("students") > Math.Min(p.Value.N("training_slots"), row.N("teachers") * p.Value.N("students_per_teacher")) ||
                    row.N("teachers") > row.N("eligible_mentors") || roster.Any(c => c.N(TeachingClock.Last) > state.Day) ||
                    row.N("active") != roster.Sum(c => c.N("count")) ||
                    row.N("pending") != ClassRows(state.Domains["environment"], id, "pending").Sum(c => c.N("count")) ||
                    row.N("ready") != roster.Where(c => TeachingClock.Needed(c) == 0).Sum(c => c.N("count")) ||
                    row.N("credit_days") != roster.Sum(c => checked(c.N(TeachingClock.Earned) * c.N("count"))) ||
                    local.N("teaching_today") != row.N("students") + local.N("teacher_today") ||
                    local.N("kin_today") < 0 || row.N("pre_class_cap") !=
                        local.N("house_work_cap") + local.N("teaching_today") + local.N("kin_today") ||
                    local.N("house_work_cap") < row.N("committed"))
                    throw new InvalidDataException("Invalid school attendance cut");
            }
        }

        private void ReadTeachingTime(DomainState view)
        {
            bool started = secondInDay >= Morning;
            foreach (string id in opening.Regions.Keys)
            {
                string key = TeachingClock.Prefix + id;
                var row = view.Row(key);
                var old = Day == 0 ? new Record() : LatestClose.Domains[DayFrame].Rows[key];
                Record current = started ? reservedDay.Rows[key] : null;
                long students = current?.N("students") ?? 0;
                int elapsed = students > 0 ? ProductiveSeconds(secondInDay) : 0;
                foreach (string name in new[] { "active", "pending", "review_day", "ready", "credit_days" })
                    row.Numbers[name] = old.N(name);
                row.Numbers["completed"] = old.N("last_completed");
                row.Numbers["certified"] = old.N("last_certified");
                row.Numbers["held"] = current?.N("held") ?? 0;
                row.Numbers["eligible_mentors"] = current?.N("eligible_mentors") ?? 0;
                row.Numbers["students"] = students;
                row.Numbers["teachers"] = current?.N("teachers") ?? 0;
                if (current != null && current.S("faculty_actor") != "")
                {
                    row.Text["faculty_actor"] = current.S("faculty_actor");
                    row.Text["faculty_choice"] = current.S("faculty_choice");
                }
                if (current?.N("office_teacher") == 1)
                {
                    row.Text["office_source"] = current.S("office_source");
                    row.Text["office_mode"] = current.S("office_mode");
                    row.Numbers["office_teacher"] = 1;
                    row.Numbers["office_clerk"] = current.N("office_clerk");
                    row.Numbers["office_seconds"] = elapsed;
                }
                row.Numbers["elapsed"] = elapsed;
                row.Numbers["remaining"] = students == 0 ? 0 : WorkLength - elapsed;
                row.Text["state"] = !started ? "before" : students == 0 ? current.S("reason") :
                    secondInDay >= WorkClose ? "finished" : secondInDay >= Noon && secondInDay < Afternoon ? "recess" : "teaching";
                foreach (var cohort in ClassRows(LatestClose.Domains["environment"], id))
                {
                    string name = cohort.S("id");
                    long attending = current?.N("attend/" + name) ?? 0;
                    void Show(string suffix, long count, long seconds)
                    {
                        if (count == 0) return;
                        var course = view.Row(key + "/" + name + suffix);
                        course.Numbers["count"] = count;
                        course.Numbers[TeachingClock.Last] = cohort.N(TeachingClock.Last);
                        course.Numbers["elapsed"] = checked(cohort.N(TeachingClock.Earned) * WorkLength + seconds);
                        course.Numbers["remaining"] = checked(TeachingClock.Needed(cohort) * WorkLength - seconds);
                        course.Text["state"] = course.N("remaining") == 0 ? "awaiting_review" :
                            suffix == "/attending" ? row.S("state") : started ? "held" : "before";
                    }
                    Show("/attending", attending, elapsed);
                    Show("/waiting", cohort.N("count") - attending, 0);
                }
            }
        }
    }
}
