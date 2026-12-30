using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MingMo.Core.Continuity
{
    // Synthetic co-resident hearths. An application identifies two distinct
    // slots in PendingAdults, not a marriage, a biological link or a wallet.
    // It stays attached to the same local group until loss of custody.
    internal static class KinClock
    {
        internal const string Prefix = "kin/", Case = "kin_case/";
        // The old opening priced a new home at two worker-months. Do that
        // preparation together over 30 attended shifts. Enquiry and reply
        // are separate visits. One local review interval bounds an offer,
        // continuous absence and the voluntary return of support.
        internal const int Shifts = 30, Term = 10;
        internal static readonly string[] Totals = { "offered", "formation", "care", "paired_shifts",
            "requested", "answers", "accepted", "handoffs", "self_care", "returned", "missed", "unmet", "formed", "discarded" };

        static string Index(long n) => n.ToString("D10", CultureInfo.InvariantCulture);
        static void Add(Record row, string key, long n = 1) => row.Numbers[key] = checked(row.N(key) + n);
        static bool Open(Record a) => a.N("ended") == 0;
        static bool Preparing(Record a) => Open(a) && a.N("filed") == 0;
        static bool NeedsCare(Record a) => a.S("ward") != "" && a.N("released") == 0;

        static void End(Record a, Record row, string reason)
        {
            if (!Open(a)) return;
            if (Preparing(a))
            {
                Add(row, "discarded", a.N("progress"));
                // A declined or expired offer cannot come back tomorrow as
                // two freshly sampled willing residents. They still count
                // in the pending census, but no new contact is evidenced.
                if (a.N("serial") > 0 && reason != "migration" && reason != "adult_loss")
                    Add(row, "unmatched", 2);
            }
            a.Numbers["ended"] = row.N("day");
            a.Text["outcome"] = reason;
        }

        static void Missing(Record a, Record row, string reason)
        {
            long day = row.N("day");
            a.Text["action"] = reason;
            if (a.N("interrupted") == 0) a.Numbers["interrupted"] = day;
            if (day - a.N("interrupted") + 1 >= Term)
                End(a, row, a.N("serial") == 0 ? "withdrawn" : "window_expired");
        }

        static void HomeCare(Record a, Record row, ref long free, HearthChoice choice, bool stable)
        {
            if (!NeedsCare(a)) return;
            string role = Preparing(a) ? HearthChoice.First : HearthChoice.Helper;
            if (free > 0 && (choice == null || choice.Decide(a, role, "self", stable, true) == "self"))
            {
                choice?.Attend(a, role, "self");
                free--;
                Add(row, "self_care");
                a.Numbers["last_self"] = row.N("day");
            }
            else
            {
                Add(row, "unmet");
                a.Numbers["last_unmet"] = row.N("day");
            }
        }

        // Each ward denotes a slice of an existing dependent cohort. Prefer
        // a longer remaining need. No extra patient, ration, title or adult
        // care completion is posted. The slot expires with its own cohort.
        internal static Dictionary<string,long> Wards(DomainState env, string id, Dictionary<string,long> due = null,
            Dictionary<string,string> order = null)
        {
            var result = new Dictionary<string,long>(StringComparer.Ordinal);
            for (int i = 0; env.Rows.TryGetValue("social_age/" + id + "/" + Index(i), out var c); i++)
            {
                string cohort = c.S("id");
                result.Add(cohort, c.N("count"));
                order?.Add(cohort, c.S(DependentCohort.OrderField, cohort));
                due?.Add(cohort, c.N("mature_day") > 0 ? c.N("mature_day") : checked(30 * c.N("due_month")));
            }
            return result;
        }

        // The residual is one joint, anonymous allocation. Within that
        // residual choose pending applicants first and a separate supporting
        // adult from the non-pending group. This is a synthetic feasible
        // matching, never evidence of an individual's occupation or skill.
        internal static Record Plan(int day, string id, Record old, Record family, Record local,
            long places, long nutritionDebt, List<Record> cases, DomainState environment, HearthChoice choice)
        {
            long people = family.N("observed_people"), adults = people - family.N("dependents");
            long pending = family.N("pending_adults"), homes = family.N("household_units");
            long cap = local.N("house_work_cap");
            long reserved = checked(local.N("public_today") + local.N("service_today") + local.N("canal_today"));
            long free = cap - reserved;
            if (old.N("day") + 1 != day || local.N("day") != day || people != local.N("opened_people") ||
                cap > adults || reserved < 0 || free < 0 || pending < 0 || pending > adults)
                throw new InvalidOperationException("Family work requires a consecutive resident and work cut");

            var row = new Record();
            var n = row.Numbers;
            n["day"] = day;
            n["pending"] = pending;
            n["units"] = homes;
            n["capacity"] = places;
            n["offered"] = cap;
            n["prior_work"] = reserved;
            n["opening"] = old.N("progress");
            row.Text["basis"] = "synthetic_co_resident_hearth";
            // Existing residents split one hearth at the same address. This
            // confers no extra bed. Unmeasured capacity is not vacant stock.
            bool housed = homes > 0 && (places < 0 || places >= people);
            bool stable = housed && local.N("house_formation_open") == 1 && nutritionDebt < 2500;
            row.Text["condition"] = !housed ? "unhoused" : !stable ? "postpone" : "open";
            int pendingCases = cases.Count(Preparing);
            int filed = cases.Count(a => Open(a) && !Preparing(a));
            long helpers = adults - pending - 2L * filed;
            long spare = Math.Min(people - homes - pendingCases, homes - pendingCases - 2L * filed);
            if (choice != null && old.N("serial") > 0)
            {
                n["serial"] = old.N("serial");
                n["unmatched"] = old.N("unmatched");
            }
            long slots = Math.Min((pending - row.N("unmatched")) / 2 - pendingCases, Math.Min(spare, helpers - pendingCases));
            if (pendingCases * 2L > pending || helpers < pendingCases)
                throw new InvalidOperationException("Former participants no longer present");

            void Invite(Record a)
            {
                string answer = choice?.Decide(a, HearthChoice.First, "request", stable, NeedsCare(a)) ?? "request";
                if (answer != "request")
                {
                    a.Text["action"] = answer;
                    if (answer == "withdraw") End(a, row, "declined");
                    return;
                }
                if (free < 1)
                {
                    a.Text["action"] = "unavailable";
                    return;
                }
                choice?.Attend(a, HearthChoice.First, "request");
                a.Numbers["asked"] = day;
                a.Text["action"] = "request";
                free--;
                Add(row, "requested");
            }

            // A dated local offer identifies its own source hearth, receiver
            // and permitted task. A promise from yesterday is not a visit.
            foreach (var a in cases.Where(Open))
            {
                a.Text["action"] = "held";
                a.Numbers["day"] = day;
                if (!Preparing(a))
                {
                    if (NeedsCare(a) && day <= a.N("until"))
                    {
                        string reply = housed && free > 0
                            ? choice?.Decide(a, HearthChoice.First, "return", stable, true) ?? "return" : "";
                        if (reply == "return")
                        {
                            choice?.Attend(a, HearthChoice.First, "return");
                            free--;
                            Add(row, "returned");
                            Add(a, "return_kept");
                            a.Text["action"] = "return";
                            a.Numbers["last_return"] = day;
                        }
                        else
                        {
                            Add(row, "missed");
                            Add(a, "return_missed");
                            HomeCare(a, row, ref free, choice, stable);
                            a.Text["action"] = "missed_return";
                            if (reply == "withdraw") End(a, row, "return_withdrawn");
                        }
                    }
                    if (!NeedsCare(a) || day >= a.N("until")) End(a, row, "term_closed");
                    continue;
                }
                if (!housed || (choice == null && local.N("house_seek_move") != 0))
                {
                    End(a, row, !housed ? "lost_shelter" : "leaving");
                    continue;
                }
                if (a.N("asked") == 0)
                {
                    if (day - a.N("introduced") > Term) End(a, row, "lapsed");
                    else Invite(a);
                    continue;
                }
                if (a.N("accepted") == 0)
                {
                    if (day - a.N("asked") > Term) End(a, row, "lapsed");
                    else if (choice != null && !choice.KeepOpen(a)) a.Text["action"] = "wait";
                    else if (free >= (NeedsCare(a) ? 2 : 1))
                    {
                        // The second applicant responds, and any required
                        // temporary carer attends separately. Even a refusal
                        // takes a visit. No child has received care yet.
                        int visits = NeedsCare(a) ? 2 : 1;
                        free -= visits;
                        Add(row, "answers", visits);
                        string partner = choice?.Decide(a, HearthChoice.Second, "accept", stable, NeedsCare(a))
                            ?? (stable ? "accept" : "withdraw");
                        string helper = NeedsCare(a)
                            ? choice?.Decide(a, HearthChoice.Helper, "accept", stable, true) ?? "accept" : "accept";
                        choice?.Attend(a, HearthChoice.Second, "answer");
                        if (NeedsCare(a)) choice?.Attend(a, HearthChoice.Helper, "answer");
                        if (partner == "withdraw" || helper == "withdraw")
                        {
                            a.Text["action"] = "decline";
                            End(a, row, "declined");
                        }
                        else if (partner != "accept" || helper != "accept")
                        {
                            Add(a, "unsettled_visits");
                            a.Text["action"] = "reconsider";
                        }
                        else
                        {
                            a.Text["action"] = "accept";
                            a.Numbers["accepted"] = day;
                            if (NeedsCare(a))
                            {
                                a.Numbers["care_agreed"] = day;
                                a.Numbers["care_until"] = Math.Min(a.N("ward_due"), day + Shifts + Term);
                            }
                            Add(row, "accepted");
                        }
                    }
                    continue;
                }
                if (NeedsCare(a) && day > a.N("care_until"))
                {
                    End(a, row, "mandate_expired");
                    continue;
                }
                // The initiator can plan a visit before discovering today's
                // available hands. A vote does not spend or reserve a shift.
                bool ward = NeedsCare(a);
                string step = a.N("progress") + 1 == Shifts ? "file" : "prepare";
                string first = choice?.Decide(a, HearthChoice.First, step, stable, ward);
                if (first == "withdraw")
                {
                    HomeCare(a, row, ref free, choice, stable);
                    a.Text["action"] = "withdraw";
                    End(a, row, "withdrawn");
                    continue;
                }
                if (day <= a.N("review_after"))
                {
                    HomeCare(a, row, ref free, choice, stable);
                    Missing(a, row, "reconsider");
                    continue;
                }
                if ((choice == null && !stable) || free < 2)
                {
                    HomeCare(a, row, ref free, choice, stable);
                    Missing(a, row, stable ? "unavailable" : "hold");
                    continue;
                }
                if (NeedsCare(a) && free < 3)
                {
                    // No replacement. An applicant may stay home, the pair
                    // cannot prepare and only this case sees the failed visit.
                    HomeCare(a, row, ref free, choice, stable);
                    Add(row, "missed");
                    Add(a, "broken");
                    a.Numbers["last_miss"] = day;
                    a.Numbers["review_after"] = day + (a.N("broken") > a.N("kept") ? 2 : 1);
                    Missing(a, row, "self_care");
                    continue;
                }
                if (choice != null)
                {
                    string second = choice.Decide(a, HearthChoice.Second, step, stable, ward);
                    string helper = ward ? choice.Decide(a, HearthChoice.Helper, "handoff", stable, true) : "handoff";
                    if (first != step || second != step || helper != "handoff")
                    {
                        HomeCare(a, row, ref free, choice, stable);
                        if (second == "withdraw" || helper == "withdraw")
                        {
                            a.Text["action"] = "withdraw";
                            End(a, row, "withdrawn");
                        }
                        else
                        {
                            Add(a, "unsettled_visits");
                            Missing(a, row, "reconsider");
                        }
                        continue;
                    }
                    choice.Attend(a, HearthChoice.First, step);
                    choice.Attend(a, HearthChoice.Second, step);
                    if (step == "file") a.Numbers["filing_consent"] = day;
                }
                if (NeedsCare(a))
                {
                    choice?.Attend(a, HearthChoice.Helper, "handoff");
                    free--;
                    Add(row, "handoffs");
                    Add(a, "kept");
                    a.Numbers["last_handoff"] = day;
                }
                free -= 2;
                Add(row, "paired_shifts");
                Add(a, "progress");
                a.Numbers["last_pair"] = day;
                a.Numbers["interrupted"] = 0;
                a.Text["action"] = "joint";
            }

            if (stable && slots > 0 && free > 0)
            {
                var due = new Dictionary<string,long>(StringComparer.Ordinal);
                var order = new Dictionary<string,string>(StringComparer.Ordinal);
                var wards = Wards(environment, id, due, order);
                foreach (var a in cases.Where(a => Open(a) && NeedsCare(a))) wards[a.S("ward")]--;
                // Cohorts retain a stable local key. The key never follows
                // a newly arrived child merely because the totals match.
                var sources = wards.Where(x => x.Value > 0).OrderByDescending(x => due[x.Key])
                    .ThenBy(x => order[x.Key], StringComparer.Ordinal)
                    .Select(x => x.Key).ToArray();
                int source = 0;
                long requests = Math.Min(slots, free);
                for (long i = 0; i < requests; i++)
                {
                    string link = id + "/" + Index(day) + "/" + Index(i);
                    var a = new Record();
                    a.Numbers["day"] = day;
                    a.Text["link"] = link;
                    a.Text["region"] = id;
                    a.Text["source"] = "prior_hearth/" + link;
                    a.Text["applicants"] = "pending_pair/" + link;
                    if (source < sources.Length)
                    {
                        a.Text["ward"] = sources[source];
                        a.Numbers["ward_due"] = due[sources[source]];
                        if (--wards[sources[source]] == 0) source++;
                    }
                    if (choice != null)
                    {
                        Add(row, "serial");
                        choice.Introduce(a, row.N("serial"));
                    }
                    cases.Add(a);
                    Invite(a);
                }
            }
            foreach (var a in cases.Where(a => a.N("day") == day))
            {
                a.Text["visit/" + Index(day)] = a.S("action");
                if (a.N("last_handoff") == day) a.Text["care/" + Index(day)] = "handoff";
                if (a.N("last_self") == day) a.Text["care/" + Index(day)] = "self";
                if (a.N("last_unmet") == day) a.Text["care/" + Index(day)] = "unmet";
                if (a.N("last_return") == day) a.Text["care/" + Index(day)] = "return";
            }
            n["formation"] = checked(row.N("requested") + row.N("answers") + 2 * row.N("paired_shifts"));
            n["care"] = checked(row.N("handoffs") + row.N("self_care") + row.N("returned"));
            long used = cap - reserved - free;
            if (used != n["formation"] + n["care"] || free < 0)
                throw new InvalidOperationException("A family used a prior worker twice");
            local.Numbers["kin_formation_today"] = n["formation"];
            local.Numbers["kin_care_today"] = n["care"];
            local.Numbers["kin_today"] = used;
            local.Numbers["house_work_cap"] = cap - used;
            n["month_opening"] = day % 30 == 1 ? n["opening"] : old.N("month_opening");
            foreach (string key in Totals) n["month_" + key] = day % 30 == 1 ? 0 : old.N("month_" + key);
            return row;
        }

        // Work stands even if a resident exits at close. Without individual
        // evidence, revoke one potentially affected agreement per adult loss,
        // in contact order, rather than reassigning its progress to arrivals.
        internal static void Close(Record row, List<Record> cases, long pending, long adults, long people, long units,
            long pendingLoss, long otherLoss, Dictionary<string,long> wards, bool movement)
        {
            long day = row.N("day"), before = row.N("discarded");
            string reason = movement ? "migration" : "adult_loss";
            foreach (var a in cases.Where(Preparing).Take(checked((int)Math.Min(cases.Count, pendingLoss))))
                End(a, row, reason);
            foreach (var a in cases.Where(Open).Take(checked((int)Math.Min(cases.Count, otherLoss))))
                End(a, row, reason);

            // Keep disjoint source hearths and supporting adults. Filed pairs
            // now also occupy one new hearth and two non-pending adult slots.
            long available = adults - pending, room = people - units, homes = units, waiting = pending;
            foreach (var a in cases.Where(Open))
            {
                bool preparing = Preparing(a);
                if (available < (preparing ? 1 : 3) || homes < (preparing ? 1 : 2) ||
                    (preparing && (waiting < 2 || room < 1)))
                {
                    End(a, row, reason);
                    continue;
                }
                available -= preparing ? 1 : 3;
                homes -= preparing ? 1 : 2;
                if (preparing) { waiting -= 2; room--; }
                if (wards != null && NeedsCare(a))
                {
                    string key = a.S("ward");
                    if (!wards.TryGetValue(key, out var count) || count == 0)
                    {
                        a.Numbers["released"] = day;
                        a.Text["release"] = movement ? "away" : "no_longer_dependent";
                        if (!preparing) End(a, row, "released");
                    }
                    else wards[key] = count - 1;
                }
                if (!movement && preparing && a.N("progress") == Shifts)
                {
                    if (a.N("serial") > 0 && a.N("filing_consent") != day)
                        throw new InvalidOperationException("Missing joint filing decision");
                    a.Numbers["filed"] = day;
                    a.Text["hearth"] = "new_hearth/" + a.S("link");
                    a.Numbers["until"] = NeedsCare(a) ? Math.Min(a.N("ward_due"), day + Term) : day;
                    Add(row, "formed");
                    if (!NeedsCare(a)) End(a, row, "registered");
                }
            }
            row.Numbers["pairs"] = cases.Count(Preparing);
            row.Numbers["progress"] = cases.Where(Preparing).Sum(a => a.N("progress"));
            row.Numbers["pending_closed"] = movement ? pending : pending - 2 * row.N("formed");
            row.Numbers["units_closed"] = movement ? units : units + row.N("formed");
            if (row.N("unmatched") > 0)
                row.Numbers["unmatched"] = Math.Min(row.N("unmatched"), row.N("pending_closed") - 2 * row.N("pairs"));
            if (movement)
            {
                row.Numbers["departure_discarded"] = row.N("discarded") - before;
                Add(row, "month_discarded", row.N("departure_discarded"));
            }
            else
                foreach (string key in Totals) Add(row, "month_" + key, row.N(key));
            Balance(row);
        }

        internal static void CheckWindow(Record window)
        {
            long N(string name) => window.N("kin_" + name, -1);
            checked
            {
                if (Totals.Any(key => N(key) < 0) || N("opening") < 0 || N("progress") < 0 ||
                    N("formation") + N("care") != N("days") ||
                    N("days") + window.N("house_work_days") != N("offered") ||
                    N("opening") + N("paired_shifts") != N("progress") + N("discarded") + Shifts * N("formed") ||
                    N("formation") != 2 * N("paired_shifts") + N("requested") + N("answers") ||
                    N("accepted") > N("answers") || N("handoffs") > N("paired_shifts") ||
                    N("care") != N("handoffs") + N("returned") + N("self_care"))
                    throw new InvalidOperationException("Invalid family window");
            }
        }

        internal static void Balance(Record row)
        {
            checked
            {
                long progress = row.N("progress");
                if (row.N("opening") + row.N("paired_shifts") !=
                        progress + Shifts * row.N("formed") + row.N("discarded") ||
                    row.N("month_opening") + row.N("month_paired_shifts") !=
                        progress + Shifts * row.N("month_formed") + row.N("month_discarded") ||
                    row.N("unmatched") < 0 || 2 * row.N("pairs") + row.N("unmatched") > row.N("pending_closed") || progress > (Shifts - 1) * row.N("pairs") ||
                    row.N("handoffs") > row.N("paired_shifts") ||
                    row.N("offered") < row.N("formation") + row.N("care") + row.N("prior_work"))
                    throw new InvalidOperationException("Unbacked family progress or attendance");
            }
        }

        internal static void Validate(Record row, Record local, Record family, List<Record> cases,
            Dictionary<string,long> wards)
        {
            Balance(row);
            long active = cases.Count(Preparing), other = cases.Count(Open) - active;
            if (row.N("day") != local.N("day") ||
                row.N("units_closed") != family.N("household_units") ||
                row.N("pending_closed") != family.N("pending_adults") ||
                active != row.N("pairs") || row.N("progress") != cases.Where(Preparing).Sum(a => a.N("progress")) ||
                active + 2 * other > family.N("household_units") ||
                active + 3 * other > family.N("observed_people") - family.N("dependents") - family.N("pending_adults") ||
                row.N("formation") + row.N("care") != local.N("kin_today") ||
                row.N("offered") != local.N("kin_today") + local.N("house_work_cap") ||
                row.N("month_offered") != local.N("kin_days") + local.N("house_work_days") ||
                row.N("month_formation") + row.N("month_care") != local.N("kin_days"))
                throw new InvalidOperationException("Family evidence exceeds its resident census or attendance");

            if (row.N("serial") > 0) HearthChoice.Validate(row, cases);
            foreach (var a in cases)
            {
                long asked = a.N("asked"), accepted = a.N("accepted"), progress = a.N("progress");
                if ((asked < 1 && (a.N("introduced") < 1 || accepted != 0)) || asked > a.N("day") || a.N("day") > row.N("day") ||
                    (accepted != 0 && accepted <= asked) || (progress > 0 && accepted == 0) ||
                    progress < 0 || progress > Shifts || progress > a.N("day") - accepted ||
                    (a.N("filed") > 0 && (progress != Shifts || a.N("filed") != a.N("last_pair"))) ||
                    a.N("kept") > progress || a.N("return_kept") + a.N("return_missed") > Term ||
                    (a.N("kept") > 0 && (a.N("care_agreed") != accepted || a.N("last_handoff") <= accepted ||
                        a.N("last_handoff") > a.N("care_until"))) ||
                    (a.N("return_kept") > 0 && (a.N("last_return") <= a.N("filed") ||
                        a.N("last_return") > a.N("until"))) ||
                    (Open(a) && NeedsCare(a) && (!wards.ContainsKey(a.S("ward")) || --wards[a.S("ward")] < 0)))
                    throw new InvalidOperationException("Broken home or care agreement");
            }
        }
    }
}
