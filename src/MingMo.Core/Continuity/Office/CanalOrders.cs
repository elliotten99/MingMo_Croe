using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;

namespace MingMo.Core.Continuity
{
    // A standing local mandate, a specific release paper and an independent
    // inspector. A day of receipt is a P2 fact, readable on the next cut.
    internal static class CanalOrders
    {
        internal const string Prefix = "v5/canal/";
        internal const string Family = "waterworks";
        private const string Operation = "repair";

        internal static void Validate(Opening opening, string site, Record probe)
        {
            var allowed = new[] { "damage", "deadline_day", "care", "handover", "refuse", "stock_limit",
                "wage", "effective_day", "last_day", "grant_received_day", "inspect_received_day" };
            if (probe == null || !opening.Regions.ContainsKey(site) || probe.Refs.Count != 0 ||
                probe.Text.Keys.Any(k => k != "origin") || probe.Numbers.Keys.Except(allowed).Any() ||
                !opening.Regions.ContainsKey(probe.S("origin", site)) ||
                probe.Numbers.Any(x => x.Value < 0 || x.Value > int.MaxValue) ||
                probe.N("wage", 1) == 0 || probe.N("effective_day", 1) == 0 ||
                probe.N("last_day", int.MaxValue) < probe.N("effective_day", 1) ||
                new[] { "care", "handover", "refuse" }.Any(k => probe.N(k) > 1))
                throw new ArgumentException("Invalid canal case at " + site);
        }

        internal static bool Unpledged(DomainState works, string site, string lot) =>
            !works.Rows.ContainsKey("repair_delivery/" + site + "/" + lot) &&
            BuildingWorks.Eligible(works, site, lot, Family, Operation);

        // Purchased and donated kits travel under their original cases. A
        // pending call in either recovery shift also has priority at the store.
        internal static bool HasSpareKit(WorldState closed, string site)
        {
            var works = closed.Domains["public"];
            if (OfficeRules.AvailableKits(works, site, Family, Operation) == 0) return false;
            if (works.Rows.TryGetValue("asset_office/" + site, out var building) &&
                building.S("status") == "started") return false;
            for (int i = 0; i <= 1; i++)
                if (works.Rows.TryGetValue("recovery_shift/" + site + "/" + (i == 0 ? "0" : "1"), out var call) &&
                    call.S("service") == "reconstruction" && call.N("work_month") >= closed.Month &&
                    call.N("material_limit") > 0) return false;
            foreach (string asset in new[] { "tools", "building_material" })
                if (!works.Rows["public_store/" + site + "/" + asset].Refs.Any(lot => Unpledged(works, site, lot)))
                    return false;
            return true;
        }

        internal static OfficeDecision Review(int day, Record order, Record probe, OfficeStage stage,
            string authority, bool staffed, long cash, long stock, bool permitted)
        {
            string site = order.S("site"), id = order.S("request");
            var request = new OfficeRequest
            {
                Id = id, Place = site, Applicant = order.S("applicant"), Releaser = order.S("releaser"),
                SentDay = (int)order.N("sent_day"), ReceivedDay = (int)order.N("received_day"),
                Cost = order.N("wage"), Material = 1, Stage = stage
            };
            var power = stage == OfficeStage.Submitted ? OfficePower.Register :
                stage == OfficeStage.Registered ? OfficePower.Release : OfficePower.Inspect;
            string officer = authority + "/" + site + (power == OfficePower.Inspect ? "/inspector" : "/deputy");
            var desk = new OfficeDesk
            {
                Officer = authority == "" ? "" : officer, Place = site, Day = day,
                Slots = staffed ? 1 : 0, Budget = cash, Stock = stock
            };
            int sent = (int)order.N("mandate_day");
            int received = power == OfficePower.Register ? request.ReceivedDay :
                (int)probe.N(power == OfficePower.Release ? "grant_received_day" : "inspect_received_day", sent);
            // A successor does not inherit the old controller's release paper.
            var grant = new OfficeGrant
            {
                Id = "canal-mandate/" + officer + "/" + power + "/" + order.S("tenure"), Place = site,
                Officer = officer, Power = power, SentDay = sent,
                ReceivedDay = permitted && authority == order.S("authority") && received < day ? received : 0,
                EffectiveDay = power == OfficePower.Release ? (int)probe.N("effective_day", sent) : sent,
                LastDay = power == OfficePower.Release ? (int)probe.N("last_day", int.MaxValue) : int.MaxValue
            };
            return OfficeRules.Plan(request, desk, grant);
        }

        // The monthly batch carries immutable event receipts. Only the live
        // case and its immediate predecessor stay in the daily working set.
        internal static List<Fact> Archive(int day, DomainState plan)
        {
            var facts = new List<Fact>();
            foreach (var pair in plan.Rows.Where(x => x.Key.StartsWith("canal/", StringComparison.Ordinal)))
            {
                var row = pair.Value;
                foreach (string action in new[] { "sent", "registered", "offer_sent", "offer", "released", "arrived",
                    "worked", "paid", "inspected", "reported", "dispatched", "water", "missed", "harvest", "review" })
                {
                    long when = row.N(action == "offer_sent" ? action : action + "_day");
                    if (when <= day - 30 || when > day) continue;
                    var f = new Fact { Topic = "canal_" + action, Subject = row.S("site"), Basis = row.S("request") };
                    f.Numbers["day"] = when;
                    f.Text["applicant"] = row.S("applicant");
                    f.Text["origin"] = row.S("origin");
                    f.Text["controller"] = row.S("authority");
                    void Amounts(params string[] keys) { foreach (string k in keys) f.Numbers[k] = row.N(k); }
                    void Parties(params string[] keys) { foreach (string k in keys) f.Text[k] = row.S(k); }
                    switch (action)
                    {
                        case "sent": Amounts("episode", "pledged", "deadline_day", "wage"); break;
                        case "registered": Parties("registered_by", "register_grant"); break;
                        case "offer_sent": case "offer": Parties("offer_edge"); Amounts("wage"); break;
                        case "released":
                            Parties("releaser", "release_grant", "payer", "fund", "supply", "worker", "work_edge", "carer");
                            Amounts("wage", "grant_received_day", "grant_effective_day", "grant_last_day", "care_mask");
                            f.Numbers["kits"] = 1;
                            foreach (var item in row.Numbers.Where(n => n.Key.StartsWith("input/", StringComparison.Ordinal)))
                                f.Numbers[item.Key] = item.Value;
                            f.Refs.AddRange(row.Refs.Where(x => x.StartsWith("sector/", StringComparison.Ordinal) ||
                                row.N("input/tools/" + x) != 0 || row.N("input/building_material/" + x) != 0));
                            break;
                        case "arrived": Parties("worker", "work_edge"); Amounts("work_stopped"); break;
                        case "worked":
                            Parties("worker", "foreman", "shift_permission");
                            Amounts("earned", "used_kits", "work_mask", "travel_mask", "worked_seconds",
                                "weather_stopped_seconds", "shift_count", "finished_at", "earned_at"); break;
                        case "paid":
                            Parties("worker", "fund", "payment_order", "return_edge");
                            Amounts("paid", "return_stopped"); break;
                        case "inspected": Parties("inspector", "inspect_grant"); Amounts("restored_capacity"); break;
                        case "reported": Parties("report_to"); Amounts("inspected_day"); break;
                        case "dispatched": Amounts("water_sent"); break;
                        case "water": Amounts("water_arrived"); break;
                        case "harvest": Parties("harvest_batch"); Amounts("harvest", "crop_need", "crop_used"); break;
                        case "review":
                            Parties("finding", "review_id");
                            Amounts("assessed", "rent_paid", "in_payment", "rent_uncovered", "next_willing");
                            f.Refs.AddRange(row.Refs); break;
                    }
                    facts.Add(f);
                }
            }
            return facts.OrderBy(f => f.N("day")).ThenBy(f => f.Basis, StringComparer.Ordinal).ToList();
        }

        internal static void CheckCase(int day, Opening opening, string site, Record probe, Record row)
        {
            void Require(bool ok)
            {
                if (!ok) throw new InvalidDataException("Invalid canal continuity at " + site);
            }
            long sent = row.N("sent_day"), filed = row.N("registered_day"), released = row.N("released_day");
            long worked = row.N("worked_day"), inspected = row.N("inspected_day"), paid = row.N("paid_day");
            string home = row.S("origin");
            Require(row.S("site") == site && home == probe.S("origin", site) &&
                row.S("applicant") == "region:" + site && row.S("payer") == site &&
                row.S("request") == "canal/" + site + "/" + sent.ToString(System.Globalization.CultureInfo.InvariantCulture) &&
                sent > 0 && sent <= day && row.N("received_day") == sent && row.N("episode") > 0 &&
                row.N("wage") == probe.N("wage", 1) && row.Numbers.Values.All(x => x >= 0));
            Require(row.S("stage") == (inspected != 0 ? "Inspected" : worked != 0 ? "Completed" :
                released != 0 ? "Released" : filed != 0 ? "Registered" : "Submitted"));
            if (filed > 0) Require(filed > sent && filed <= day && row.S("register_grant") != "");
            if (released > 0)
            {
                Require(filed > 0 && released > filed && released <= day && row.N("offer_day") >= filed &&
                    row.N("offer_day") < released && probe.N("grant_received_day", 1) > 0 &&
                    probe.N("grant_received_day", 1) < released && probe.N("effective_day", 1) <= released &&
                    probe.N("last_day", int.MaxValue) >= released && row.S("release_grant") != "" &&
                    row.S("worker") == "worker/" + home && row.N("work_mask") == 14 && row.N("travel_mask") == 1);
                if (worked > 0) Require(worked >= released && worked <= day && (home == site ?
                    (worked == released || row.N("shift_count") > 1 && row.N("weather_stopped_seconds") > 0) :
                    row.N("arrived_day") > released && worked > row.N("arrived_day")));
                if (inspected > 0) Require(worked > 0 && inspected > worked && inspected <= day &&
                    row.S("inspector") != row.S("releaser") && row.S("inspect_grant") != "" &&
                    probe.N("inspect_received_day", 1) > 0 && probe.N("inspect_received_day", 1) < inspected);
            }
            else Require(worked == 0 && inspected == 0);
            Require(paid == 0 || (worked > 0 && paid > worked && paid <= day && paid == row.N("pay_day")));
            long wage = row.N("wage");
            Require(row.N("paid") == (paid == 0 ? 0 : wage) && row.N("earned") == (worked == 0 ? 0 : wage) &&
                row.N("held_kits") == (released != 0 && worked == 0 ? 1 : 0) &&
                row.N("used_kits") == (worked == 0 ? 0 : 1) &&
                row.N("wage_held") == (paid == 0 && released != 0 ? wage : 0));
            if (home == site) return;
            void Trip(string leg, string from, string to, string departure, string due)
            {
                if (row.N(departure) == 0) return;
                Require(opening.Routes.TryGetValue(row.S(leg + "_edge"), out var edge) &&
                    edge.Origin == from && edge.Destination == to &&
                    row.N(due) - row.N(departure) - row.N(leg + "_stopped") == edge.TravelDays);
            }
            Trip("offer", site, home, "offer_sent", "offer_due");
            Trip("work", home, site, "released_day", "arrival_due");
            Trip("return", site, home, "return_day", "return_due");
        }
    }
}
