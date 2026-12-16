using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // A dated release controls the whole experiment, including days outside its window.
        private bool LocalFacultyEnabled => atlas != null && !options.Parameters.ContainsKey("v5/faculty") &&
            (!options.Parameters.TryGetValue("v5/autonomy", out var policy) || policy.N("enabled", 1) != 0);

        // The local register witnesses the incumbent tenure only. No appointment,
        // examination funds or additional post are conferred by this check.
        private static string FacultyTenure(WorldState cut, string id)
        {
            var j = cut.Jurisdictions[id];
            var book = cut.Domains["public"].Rows;
            if (string.IsNullOrEmpty(j.Controller) || !book.TryGetValue(id, out var desk) ||
                desk.S("controller") != j.Controller || desk.S("collector") != j.Collector ||
                !book.TryGetValue("selection/" + id, out var register) ||
                register.S("authority") != j.Controller || !AppointmentBook.Current(register, j)) return "";
            return Key(j.Controller, Number(j.ControllerSince), j.Collector, Number(j.CollectorSince), j.LegalPolity);
        }

        private Record ConsiderLocalFaculty(int day, WorldState closed, DomainState plan, string id,
            Record held, Record proposal)
        {
            if (proposal.N("office_teacher") != 1)
            {
                held.Text["faculty_hold"] = proposal.S("reason") == "no_teacher" ? "no_shift" : proposal.S("reason");
                return held;
            }
            string tenure = FacultyTenure(closed, id);
            if (tenure == "")
            {
                held.Text["faculty_hold"] = "authority";
                return held;
            }
            // The proposed attendance comes only from the preceding close's
            // local register. A lesson can serve more than one waiting cohort.
            string course = proposal.Numbers.First(n => n.Key.StartsWith("attend/", StringComparison.Ordinal)).Key.Substring(7);
            var member = Participant(plan, id, "clerk", 1, day, tenure);
            var actor = Outlook(member, plan.Rows["local/" + id], day, 8);
            actor.Text["permit"] = Key(LevyDesk + id, tenure, Number(day));
            actor.Text["permit_action"] = "teach";
            actor.Text["permit_target"] = course;
            actor.Numbers["permit_from"] = actor.Numbers["permit_through"] = day;
            // Value one reserved shift against the pupils it would serve.
            // Prior success can strengthen a marginal bid by at most one.
            long backlog = closed.Domains["public"].Rows[id].N("backlog");
            long benefit = checked(proposal.N("students") * member.N("public_duty") + Math.Min(1, member.N("helped")));
            var teach = OptionFor("teach", "teach", course, id, benefit, 1, 1, 8, permit: actor.S("permit"));
            var retain = OptionFor("retain", "retain", LevyDesk + id, id, 1 + backlog, 0, duty: 1);
            var choice = LocalChoice.Select(actor, day, id, "resume_lessons", new[] { retain, teach });
            choice.Text["seat"] = member.S("seat");
            choice.Text["permit"] = actor.S("permit");
            choice.Numbers["benefit"] = benefit;
            choice.Numbers["cost"] = teach.N("cost");
            choice.Numbers["risk"] = actor.N("risk");
            choice.Text["tenure"] = tenure;
            choice.Text["authority"] = closed.Jurisdictions[id].Controller;
            choice.Text["course"] = course;
            choice.Text["obstruction"] = held.S("reason");
            choice.Numbers["known_day"] = closed.Day;
            choice.Numbers["waiting"] = held.N("held");
            choice.Numbers["possible"] = proposal.N("students");
            choice.Numbers["backlog"] = backlog;
            choice.Numbers["spare"] = OfficeShift.Remaining(plan.Rows[LevyDesk + id]);
            plan.Rows.Add(Judgment + id + "/faculty", choice);
            var result = choice.S("choice") == "teach" ? proposal : held;
            result.Text["faculty_actor"] = member.S("id");
            result.Text["faculty_seat"] = member.S("seat");
            result.Text["faculty_choice"] = choice.S("choice");
            return result;
        }

        private static long NewCredits(IEnumerable<Record> roster, int day) =>
            roster.Where(c => c.N(TeachingClock.Last) == day).Sum(c => c.N("count"));

        private static void CloseLocalFaculty(DomainState frame, int day, string id, Record row, List<Record> roster)
        {
            // Count only credit retained after same-day losses. Occupied time
            // still counts even if no attending pupil survived to keep credit.
            long credited = NewCredits(roster, day);
            var choice = frame.Rows[Judgment + id + "/faculty"];
            choice.Numbers["credited"] = row.Numbers["faculty_credited"] = credited;
            Worked(frame.Rows[row.S("faculty_seat")], day, 0, row.N("office_seconds"), credited);
        }

        private bool ValidFaculty(DomainState frame, string id, Record row, List<Record> roster)
        {
            bool loan = row.N("office_teacher") == 1;
            if (!frame.Rows.TryGetValue(Judgment + id + "/faculty", out var vote))
                return row.S("faculty_actor") == "" && (!loan ||
                    row.S("office_mode") == "experiment" && FacultyRelease(state.Day) == id);
            string tenure = FacultyTenure(state, id);
            if (!LocalFacultyEnabled || tenure == "" || vote.S("tenure") != tenure ||
                vote.S("authority") != state.Jurisdictions[id].Controller ||
                vote.S("permit") != Key(LevyDesk + id, tenure, Number(state.Day)) ||
                vote.N("day") != state.Day || vote.N("known_day") != state.Day - 1 ||
                vote.S("obstruction") != "no_teacher" || vote.N("waiting") <= 0 || vote.N("spare") < 1 ||
                vote.S("seat") != row.S("faculty_seat") || vote.S("actor") != row.S("faculty_actor") ||
                vote.S("choice") != row.S("faculty_choice") || !frame.Rows.TryGetValue(vote.S("seat"), out var person) ||
                person.S("id") != vote.S("actor") || person.S("tenure") != tenure || person.S("role") != "clerk" ||
                person.N("index") != 1 || person.S("region") != id) return false;
            if (!loan) return vote.S("choice") == "retain" && row.S("reason") == "no_teacher" &&
                person.N("worked_day") != state.Day && row.N("held") == vote.N("waiting");
            return row.S("office_mode") == "local" && vote.Refs.Contains(vote.S("permit")) &&
                vote.S("choice") == "teach" && vote.S("target") == vote.S("course") &&
                row.N("attend/" + vote.S("course")) > 0 && row.N("students") == vote.N("possible") &&
                row.N("students") + row.N("held") == vote.N("waiting") && person.N("worked_day") == state.Day &&
                vote.N("credited") == row.N("faculty_credited") && vote.N("credited") <= row.N("students") &&
                vote.N("credited") == NewCredits(roster, state.Day);
        }
    }
}
