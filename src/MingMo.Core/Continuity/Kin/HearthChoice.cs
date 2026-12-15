using System;
using System.Globalization;
using System.Collections.Generic;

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
                a.Text[role] = "hearth/" + seat;
                a.Numbers[role + "_risk"] = profile?.N("risk", 1) ?? 1;
                a.Numbers[role + "_care"] = profile?.N("care") ?? 0;
            }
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
            var ballot = LocalChoice.Select(actor, day, region, "hearth_care",
                action == "self" ? new[] { proposal, wait } : new[] { proposal, wait, decline });
            string choice = ballot.S("choice");
            string key = role + "/" + day.ToString("D10", CultureInfo.InvariantCulture) + "/" + action;
            a.Text.Add(key, choice);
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
