using System;
using System.Globalization;

namespace MingMo.Core.Continuity
{
    // Two regional constituencies (recipient households and a local work
    // party), never individual genealogies. The mandate covers just the
    // marginal volunteer place on one kind of recovery work. No cash box.
    internal static class MutualClock
    {
        internal const string Prefix = "mutual/", Topic = "mutual_attendance";
        private const int Term = 90, Reply = 7;

        internal static bool Enabled(WorldOptions options)
        {
            if (!options.Parameters.TryGetValue("v5/mutual", out var rule)) return true;
            if (rule == null || rule.Numbers.Count != 1 || rule.Text.Count != 0 || rule.Refs.Count != 0 ||
                (rule.N("enabled", -1) != 0 && rule.N("enabled") != 1))
                throw new ArgumentException("Expected v5/mutual with enabled = 0 or 1");
            return rule.N("enabled") == 1;
        }

        // The board already checked demand, stores, other work and consent.
        // A group may withdraw one volunteer. It cannot create a substitute
        // or offer a seat already declined by the resident assembly.
        internal static long Review(MonthInput input, DomainPlan plan, string id, Record shift, Record current,
            Fact social, Fact completed, string service, long request, long substitutes)
        {
            if (!input.Environment.Rows.TryGetValue(Prefix + id, out var group)) return 0;
            int month = input.Month;
            bool due = shift.N("work_month") == month - 1 && shift.N("requested") > 0;
            long completedSlots = completed?.N("volunteer_workers") ?? 0;
            long paid = completed?.N("substitutes_worked") ?? 0;
            long present = due ? Math.Min(shift.N("requested"), Math.Max(0,
                World.RoutineWorkers(social) - shift.N("ordinary_work"))) : 0;
            if (paid > (completed?.N("grant_sessions") ?? 0) || completedSlots + paid > present ||
                paid > shift.N("substitutes") || completedSlots > shift.N("requested") - shift.N("substitutes"))
                throw new InvalidOperationException("Unmatched volunteer or substitute attendance");
            long substitutesPresent = due ? Math.Max(0, present - (shift.N("requested") - shift.N("substitutes"))) : 0;
            long rank = due ? shift.N("mutual_rank") : 0;
            bool missed = rank > present;
            bool active = group.S("state") == "active" && group.S("authority") == input.Jurisdictions[id].Controller &&
                group.N("until") >= (month + 1L) * 30 && request > substitutes;
            bool pending = current.N("work_month") == month && current.N("mutual_rank") > 0 &&
                current.S("mutual_mandate") == group.S("mandate");
            bool applies = active && (pending || service == group.S("service"));
            bool broken = missed && shift.S("mutual_mandate") == group.S("mandate");
            string choice = !applies ? "ordinary" : pending ? "await_receipt" : broken ? "missed_pledge" : "pledged";
            long withdrawn = applies && choice != "pledged" ? 1 : 0;
            if (due || active)
            {
                var report = new Fact { Topic = Topic, Subject = id,
                    Basis = Prefix + "receipt/" + id + "/" + month.ToString(CultureInfo.InvariantCulture) };
                report.Text["choice"] = choice;
                report.Text["mandate"] = group.S("mandate");
                report.Text["service"] = service;
                report.Numbers["month"] = month;
                report.Numbers["asked"] = request;
                report.Numbers["paid_places"] = substitutes;
                report.Numbers["withdrawn"] = withdrawn;
                report.Numbers["approved"] = request - withdrawn;
                if (due)
                {
                    report.Text["prior_service"] = shift.S("service");
                    report.Text["prior_mandate"] = shift.S("mutual_mandate");
                    report.Numbers["prior_month"] = month - 1;
                    report.Numbers["promised"] = shift.N("requested");
                    report.Numbers["attended"] = present;
                    report.Numbers["volunteers"] = completedSlots;
                    report.Numbers["substitutes_due"] = shift.N("substitutes");
                    report.Numbers["substitutes_present"] = substitutesPresent;
                    report.Numbers["unconfirmed"] = substitutesPresent - paid;
                    report.Numbers["paid"] = paid;
                    report.Numbers["missed"] = shift.N("requested") - present;
                    report.Numbers["unissued"] = present - completedSlots - paid;
                    report.Numbers["member_missing"] = missed ? 1 : 0;
                    report.Numbers["member_kept"] = rank > 0 && completedSlots >= rank ? 1 : 0;
                    report.Refs.Add(shift.S("basis"));
                    if (completed != null) report.Refs.AddRange(completed.Refs);
                }
                plan.Facts.Add(report);
            }
            // Assign the last volunteer slot explicitly. The original order
            // remains the sole labour and substitute payment authorisation.
            shift.Numbers["mutual_rank"] = choice == "pledged" ? request - substitutes : 0;
            shift.Text["mutual_mandate"] = choice == "pledged" ? group.S("mandate") : "";
            return withdrawn;
        }

        private static void Add(Record r, string key, long delta = 1) =>
            r.Numbers[key] = checked(r.N(key) + delta);

        private static void End(Record r, int day, string reason)
        {
            r.Text["state"] = "closed";
            r.Text["reason"] = reason;
            r.Numbers["ended"] = day;
            r.Numbers["members"] = 0;
            r.Numbers["until"] = 0;
            Add(r, "closures");
        }

        // Only a posted receipt may change confidence. One report counts
        // once however many workers it covers. Unused materials or a vanished
        // need are not evidence that the volunteers failed to turn up.
        private static bool Observe(Record r, Fact report, int day)
        {
            if (report == null || report.N("month") <= r.N("last_month")) return false;
            r.Numbers["last_month"] = report.N("month");
            r.Text["last_report"] = report.Basis;
            r.Text["last_choice"] = report.S("choice");
            Add(r, "declined", report.N("withdrawn"));
            if (report.N("prior_month") == 0) return false;
            string service = report.S("prior_service");
            bool helped = report.N("volunteers") + report.N("paid") > 0;
            Add(r, "volunteers", report.N("volunteers"));
            Add(r, "paid", report.N("paid"));
            Add(r, "absent", report.N("missed"));
            Add(r, "unissued", report.N("unissued"));
            string towardCrew = "house_trust/" + service, towardBoard = "crew_trust/" + service;
            int trust = report.N("missed") > 0 ? -1 : helped ? 1 : 0;
            r.Numbers[towardCrew] = Math.Min(3, Math.Max(0, r.N(towardCrew) + trust));
            int backing = report.N("unconfirmed") > 0 ? -1 : helped ? 1 : 0;
            r.Numbers[towardBoard] = Math.Min(3, Math.Max(0, r.N(towardBoard) + backing));
            if (report.N("member_missing") != 0 && r.S("state") == "active" &&
                report.S("prior_mandate") == r.S("mandate"))
                End(r, day, "missing_worker");
            Add(r, "pledges_kept", report.N("member_kept"));
            if (!helped) return false;
            r.Text["agenda"] = service;
            r.Numbers["served/" + service] = day;
            return true;
        }

        // Meetings use whole local shifts, after care and existing work
        // have been honoured. A proposal, an answer and a joint decision
        // occupy three different days. The proposal alone confers no right.
        internal static Record Plan(int day, string id, Record old, string authority, long homes,
            bool stable, long free, string kin, string crew, Fact receipt, long stopped)
        {
            var r = EnvironmentRules.CloneRecord(old);
            if (old.N("day") != day - 1 || free < 0) throw new InvalidOperationException("Invalid local meeting day");
            r.Numbers["day"] = day;
            r.Numbers["today"] = 0;
            r.Numbers["stopped_seconds"] = 0;
            if (day == 1) r.Text["state"] = "unformed";
            r.Text["action"] = "";
            if (day % 30 == 1) r.Numbers["month_days"] = 0;
            if (kin != "") { r.Text["kin"] = kin; r.Numbers["kin_day"] = day - 1; }
            if (crew != "") { r.Text["crew"] = crew; r.Numbers["crew_day"] = day - 1; }
            bool served = Observe(r, receipt, day);
            string state = r.S("state", "unformed");
            if (state == "active")
            {
                if (day > r.N("until")) End(r, day, "term");
                else if (authority != r.S("authority") || homes < 2) End(r, day, "lost_parties");
                else if (!stable || r.N("house_trust/" + r.S("service")) == 0) End(r, day, "households_withdrew");
                else if (r.N("crew_trust/" + r.S("service")) == 0) End(r, day, "crew_withdrew");
                return r;
            }
            bool Meet(string action, int count)
            {
                r.Text["action"] = action;
                r.Numbers["today"] = count;
                Add(r, "month_days", count);
                Add(r, "person_days", count);
                r.Numbers["stopped_seconds"] = stopped;
                Add(r, "person_seconds", checked(count * (World.ProductiveSeconds(World.SecondsPerDay) - stopped)));
                Add(r, "lost_seconds", checked(count * stopped));
                return stopped == 0;
            }
            if (state == "invited" || state == "answered")
            {
                if (authority != r.S("authority") || homes < 2 || day - r.N("invited") > Reply)
                    End(r, day, "lapsed");
                else if (state == "invited" && free >= 1)
                {
                    if (!Meet("answer", 1)) return r;
                    r.Numbers["answered"] = day;
                    r.Text["crew_vote"] = r.N("crew_trust/" + r.S("service")) > 0 ? "yes" : "decline";
                    if (r.S("crew_vote") == "decline") End(r, day, "crew_declined");
                    else r.Text["state"] = "answered";
                }
                else if (state == "answered" && free >= 2)
                {
                    if (!Meet("vote", 2)) return r;
                    r.Text["house_vote"] = stable && r.N("house_trust/" + r.S("service")) > 0 ? "yes" : "decline";
                    if (r.S("house_vote") == "decline") End(r, day, "households_declined");
                    else
                    {
                        r.Text["state"] = "active";
                        r.Numbers["members"] = 2;
                        r.Numbers["formed"] = day;
                        r.Numbers["until"] = day + Term - 1L;
                        Add(r, "formations");
                    }
                }
                return r;
            }
            string agenda = r.S("agenda");
            bool Known(string key) => r.N(key) > r.N("ended") && day - r.N(key) <= Term;
            if (served && day > r.N("ended") && homes >= 2 && free >= 1 &&
                (Known("kin_day") || Known("crew_day") ||
                    old.N("served/" + agenda) > r.N("ended") && day - old.N("served/" + agenda) <= Term))
            {
                if (!Meet("invite", 1)) return r;
                r.Text["state"] = "invited";
                r.Text["house_vote"] = r.Text["crew_vote"] = r.Text["reason"] = "";
                r.Text["service"] = agenda;
                r.Text["authority"] = authority;
                r.Text["inviter"] = "recipient_households/" + id;
                r.Text["respondent"] = "recovery_crew/" + id;
                r.Text["invitation_basis"] = receipt.Basis;
                r.Text["mandate"] = Prefix + "mandate/" + id + "/" + day.ToString(CultureInfo.InvariantCulture);
                r.Numbers["invited"] = day;
                r.Numbers["answered"] = r.Numbers["formed"] = 0;
            }
            return r;
        }
    }
}
