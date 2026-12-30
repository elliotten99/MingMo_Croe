using System;
using System.Globalization;
using System.Collections.Generic;
using MingMo.Core.People.Decisions;

namespace MingMo.Core.Continuity
{
    // One synthetic matching in the residual census. No claim that we know
    // which named inhabitant, employer or kinship corresponds to these slots.
    internal sealed class HearthChoice
    {
        internal const string Prefix = "v5/hearth/";
        internal const string First = "initiator", Second = "partner", Helper = "carer";
        readonly WorldOptions options;
        readonly Record local;
        readonly int day;
        readonly string region;

        internal HearthChoice(WorldOptions options, Record local, int day, string region)
        {
            this.options = options;
            this.local = local;
            this.day = day;
            this.region = region;
        }

        internal void Introduce(Record a, long serial)
        {
            a.Numbers["serial"] = serial;
            a.Numbers["introduced"] = day;
            a.Text["resolution"] = "synthetic_resident_slots";
            foreach (var role in new[] { First, Second, Helper })
            {
                string seat = region + "/" + role + "/" + serial.ToString(CultureInfo.InvariantCulture);
                options.Parameters.TryGetValue(Prefix + seat, out var profile);
                if (role == First && options.Parameters.TryGetValue("v5/initiative/" + seat, out var motive))
                {
                    if (motive == null || motive.Text.Count != 0 || motive.Refs.Count != 0)
                        throw new ArgumentException("Invalid hearth initiative " + seat);
                    foreach (var pair in motive.Numbers)
                    {
                        bool scale = pair.Key == "independence" || pair.Key == "resolve" ||
                            pair.Key == "hesitation" || pair.Key == "partner_trust";
                        long limit = scale ? 1000 : pair.Key == "primary_carer" ? 1 : -1;
                        if (pair.Value < 0 || pair.Value > limit)
                            throw new ArgumentException("Invalid hearth motive " + seat);
                        a.Numbers[role + "_" + pair.Key] = pair.Value;
                    }
                }
                a.Text[role] = "hearth/" + seat;
                a.Numbers[role + "_risk"] = profile?.N("risk", 1) ?? 1;
                a.Numbers[role + "_care"] = profile?.N("care") ?? 0;
            }
        }

        // Keeping an invitation open costs no second initiating shift.
        // Only the independent responders can actually accept it.
        internal bool KeepOpen(Record a)
        {
            long visit = a.N("partner_worked");
            string stamp = visit.ToString("D10", CultureInfo.InvariantCulture);
            if (!PersonContinuity.HeardDeferral(day, visit, a.S("work/partner/" + stamp),
                a.S("partner/" + stamp + "/accept"))) return true;

            long priority = a.N("initiator_independence", 1) + a.N("initiator_resolve");
            bool pause = day == visit + 1 && HearthInitiative.DeferToPartner(priority,
                a.N("initiator_partner_trust", 1), a.N("initiator_risk"), a.N("unsettled_visits"));
            a.Text["initiator_basis"] = pause ? "heed_partner" : "ask_again";
            a.Text["initiator_stage"] = pause ? "deferred" : "enquiring";
            a.Text["review/" + day.ToString("D10", CultureInfo.InvariantCulture)] = a.S("initiator_basis");
            a.Numbers["reply_basis_day"] = visit;
            return !pause;
        }

        // Evaluate only this case's previously attended shifts and missed
        // care, never another person's private priorities or today's votes.
        // Units are synthetic relative priorities, not money or probabilities.
        internal string Decide(Record a, string role, string action, bool stable, bool ward)
        {
            bool support = action == "return" || action == "self";
            long gain = 2 + (stable ? 2 : 0) + (ward ? 1 : 0);
            long trust = Math.Min(1, a.N("kept") + a.N("return_kept"));
            long disappointments = Math.Max(0, a.N("broken") + a.N("return_missed") - a.N("kept"));
            long risk = a.N(role + "_risk");
            long duty = a.N(role + "_care") + Math.Min(1, local.N("house_care_gap"));
            long moving = local.N("house_seek_move");
            // Filing creates a separate hearth. The applicants also undertake
            // a return obligation if there is still a dependent to care for.
            long exposure = action == "file" && ward ? 3 : 1;
            var actor = new Record {
                Text = { ["id"] = a.S(role), ["duty"] = a.S("source") + "/" + role },
                Numbers = { ["hours"] = 8, ["care"] = duty, ["risk"] = risk }
            };
            Record Option(string name, long benefit, long cost, long uncertainty, bool home) =>
                new Record {
                    Text = { ["id"] = name, ["action"] = name, ["target"] = a.S("link"), ["place"] = region },
                    Numbers = { ["benefit"] = benefit, ["cost"] = cost, ["risk"] = uncertainty,
                        ["hours"] = name == action ? 8 : 0, ["meets_duty"] = home ? 1 : 0 }
                };

            var proposal = Option(action, gain + trust, 1 + disappointments, exposure, false);
            var wait = Option("wait", 1 + (stable || support ? 0 : 2) + disappointments, 0, 0, true);
            var decline = Option("withdraw", risk / 2 + 2 * disappointments + 2 * moving + a.N("unsettled_visits"), 0, 0, false);
            string goal = "hearth_care";
            var methods = action == "self" ? new[] { proposal, wait } : new[] { proposal, wait, decline };
            bool initiative = role == First && !support;
            if (initiative)
            {
                var experience = PersonContinuity.HearthExperience(day, a.N("last_handoff"), a.N("last_miss"));
                var plan = HearthInitiative.Consider(a.N("initiator_independence", 1), a.N("initiator_resolve"),
                    risk, duty, ward, a.N("initiator_primary_carer") == 1, a.N("accepted") > 0,
                    day <= a.N("review_after"), experience,
                    a.N("initiator_hesitation") - (day - a.N("introduced")));
                goal = plan.Goal;
                a.Text["initiator_goal"] = goal;
                a.Text["initiator_basis"] = plan.Basis;
                if (!plan.ConsiderWork) methods = new[] { wait };
                // Resolve is private value. No promise, permission or
                // third-party obligation follows from willingness to persist.
                else proposal.Numbers["benefit"] += plan.Persistence;
            }
            var ballot = LocalChoice.Select(actor, day, region, goal, methods);
            string choice = ballot.S("choice");
            string key = role + "/" + day.ToString("D10", CultureInfo.InvariantCulture) + "/" + action;
            a.Text.Add(key, choice);
            if (initiative)
            {
                a.Text["initiator_stage"] = choice == "withdraw" ? "abandoned" :
                    choice == action ? (action == "request" ? "enquiring" : "planned") :
                    goal == "keep_household" ? "dismissed" :
                    a.S("initiator_basis") == "weigh_start" ? "considering" : "deferred";
                a.Text[key + "/basis"] = a.S("initiator_basis");
                a.Text[key + "/intent"] = ballot.S("intent");
            }
            // A fallback care shift has its own vote and attendance. Keep
            // the main proposal visible even if no helper could attend.
            if (action == "self" && a.N(role + "_decision") == day) return choice;
            a.Text[role + "_choice"] = choice;
            a.Text[role + "_intent"] = ballot.S("intent");
            a.Numbers[role + "_decision"] = day;
            a.Numbers[role + "_offer"] = ballot.N("score:" + action);
            a.Numbers[role + "_wait"] = ballot.N("score:wait");
            a.Numbers[role + "_withdraw"] = ballot.N("score:withdraw");
            return choice;
        }

        internal static void Validate(Record row, List<Record> cases)
        {
            long workers = 0;
            var seen = new HashSet<long>();
            string today = row.N("day").ToString("D10", CultureInfo.InvariantCulture);
            foreach (var a in cases)
            {
                long serial = a.N("serial");
                if (serial < 1 || serial > row.N("serial") || !seen.Add(serial) ||
                    (a.N("filed") > 0 && a.N("filing_consent") != a.N("filed")))
                    throw new InvalidOperationException("Invalid hearth contact or filing");
                foreach (var role in new[] { First, Second, Helper })
                {
                    string id = "hearth/" + a.S("region") + "/" + role + "/" + serial.ToString(CultureInfo.InvariantCulture);
                    if (a.S(role) != id) throw new InvalidOperationException("Reassigned hearth participant");
                    if (a.N(role + "_worked") != row.N("day")) continue;
                    string shift = a.S("work/" + role + "/" + today);
                    string vote = a.S(role + "/" + today + "/" + (shift == "answer" ? "accept" : shift));
                    if (vote == "" || (shift != "answer" && vote != shift))
                        throw new InvalidOperationException("Unbacked hearth attendance");
                    workers++;
                }
            }
            if (workers != row.N("formation") + row.N("care"))
                throw new InvalidOperationException("Unbalanced hearth attendance");
        }

        internal void Attend(Record a, string role, string shift)
        {
            if (a.N(role + "_worked") == day)
                throw new InvalidOperationException("Duplicate hearth shift");
            a.Numbers[role + "_worked"] = day;
            a.Text.Add("work/" + role + "/" + day.ToString("D10", CultureInfo.InvariantCulture), shift);
        }
    }
}
