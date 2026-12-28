using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private static readonly Record OrdinaryCanal = new Record();

        private Record CanalProbe(string site) =>
            options.Parameters.TryGetValue(CanalOrders.Prefix + site, out var probe) ? probe : OrdinaryCanal;

        private void OpenCanals(DomainState frame)
        {
            foreach (var setting in options.Parameters.Where(p => p.Key.StartsWith(CanalOrders.Prefix, StringComparison.Ordinal)))
                CanalOrders.Validate(opening, setting.Key.Substring(CanalOrders.Prefix.Length), setting.Value);
            foreach (string site in opening.Regions.Keys)
            {
                var probe = CanalProbe(site);
                var cfg = opening.Regions[site];
                frame.Row("local/" + site).Numbers["canal_damage"] = probe.N("damage",
                    probe == OrdinaryCanal ? 0 : cfg.N("irrigation_asset_units", cfg.WaterNeed));
            }
        }

        private static long CrewAvailable(WorldState closed, DomainState plan, string home)
        {
            var population = closed.Accounts[home];
            var local = plan.Rows["local/" + home];
            long cap = local.N("house_work_cap", population.AbleWorkers);
            return Math.Max(0, Math.Min(cap, population.People) - local.N("canal_today"));
        }

        // Count the indivisible day withheld from other jobs, including days
        // travelling and the otherwise uncommitted replacement's care day.
        private static void BookCrew(DomainState plan, string home, string kind)
        {
            var local = plan.Rows["local/" + home];
            Add(local, "canal_today", 1);
            Add(local, "canal_" + kind, 1);
            Add(local, "canal_workers", 1);
        }

        private void PlanCanals(int day, WorldState closed, DomainState plan, SortedDictionary<string,long> room)
        {
            var previous = closed.Domains[DayFrame];
            var occupied = new HashSet<string>(StringComparer.Ordinal);
            var bids = new SortedDictionary<string,List<CanalShifts.Bid>>(StringComparer.Ordinal);
            foreach (string site in opening.Regions.Keys)
            {
                var old = previous.Rows["local/" + site];
                var local = plan.Rows["local/" + site];
                local.Numbers["canal_damage"] = old.N("canal_damage");
                local.Numbers["canal_wear"] = old.N("canal_wear");
                local.Numbers["canal_workers"] = day % 30 == 1 ? 0 : old.N("canal_workers");
                if (previous.Rows.TryGetValue("canal/" + site, out var prior))
                    plan.Rows.Add("canal/" + site, EnvironmentRules.CloneRecord(prior));
                if (previous.Rows.TryGetValue("canal/previous/" + site, out var last))
                    plan.Rows.Add("canal/previous/" + site, EnvironmentRules.CloneRecord(last));
            }
            // Existing journeys are prior claims. No offer can call the same
            // worker at home while he is on either leg or awaiting his return.
            foreach (string site in opening.Regions.Keys)
            {
                if (!plan.Rows.TryGetValue("canal/" + site, out var order)) continue;
                if (order.N("offer_due") > 0 && order.N("offer_day") == 0 &&
                    Arrived(day, plan, order, "offer", "offer_due"))
                    order.Numbers["offer_day"] = day;
                ReviewSeason(day, closed, order);
                if (order.N("released_day") == 0 || order.N("paid") != 0) continue;
                if (order.S("origin") != site) ContinueCanalJourney(day, closed, plan, room, order, occupied);
                else if (order.N("worked_day") == 0) ResumeLocalCanal(day, closed, plan, order, occupied);
            }
            foreach (string site in opening.Regions.Keys)
            {
                var local = plan.Rows["local/" + site];
                if (local.N("canal_damage") == 0) continue;
                var probe = CanalProbe(site);
                var order = plan.Row("canal/" + site);
                if (order.S("stage") == "" || order.S("stage") == "Inspected")
                {
                    FileCanal(day, closed, plan, site, order, probe);
                    continue;
                }
                // A completion proposed on this cut is not yet inspectable.
                if (order.N("worked_day") == day || order.S("stage") == "Released") continue;
                ReviewCanal(day, closed, plan, room, bids, order, probe);
            }

            foreach (var group in bids)
            {
                string home = group.Key;
                long free = occupied.Contains(home) ? 0 : CrewAvailable(closed, plan, home);
                var choices = CanalShifts.Select(day, home, group.Value, free, closed.Accounts[home].People);
                var care = choices.Care.SingleOrDefault();
                if (care != null && care.CoveredMask != 0) BookCrew(plan, home, "care");
                foreach (var choice in choices.Choices)
                {
                    var bid = group.Value.Single(b => b.Case.S("request") == choice.Job);
                    var order = bid.Case;
                    order.Text["reason"] = choice.Reason;
                    if (care != null)
                    {
                        order.Text["carer"] = care.Carer;
                        order.Numbers["care_mask"] = care.CoveredMask;
                    }
                    if (!choice.Accepted) continue;
                    if (bid.Route != null && !CanDispatch(BookingAt(day,CanalIssue),room,bid.Route.Id))
                    {
                        DeniedCarrier(plan, room, bid.Route.Id, BookingAt(day,CanalIssue));
                        order.Text["reason"] = "route_full";
                        continue;
                    }
                    if (!FundCanal(day,plan,bid,choice.Worker,choice.Reserved))
                    {
                        order.Text["reason"] = "contribution_withheld";
                        continue;
                    }
                    if (bid.Route != null && !StartCanalLeg(day,room,plan,bid.Route))
                        throw new InvalidOperationException("Canal release lost its booked route");
                    var payer = plan.Rows["local/" + order.S("site")];
                    Add(payer, "available_cash", -choice.Reserved);
                    BookCrew(plan, home, bid.Route == null ? "shift" : "away");
                    order.Text["release_grant"] = bid.Decision.GrantId;
                    order.Text["releaser"] = bid.Decision.Officer;
                    order.Text["worker"] = choice.Worker;
                    order.Numbers["travel_mask"] = choice.TravelMask;
                    order.Numbers["work_mask"] = choice.WorkMask;
                    order.Numbers["released_day"] = day;
                    order.Numbers["wage_held"] = choice.Reserved;
                    order.Text["payment_order"] = choice.Job + "/pay/" + choice.Worker;
                    order.Text["shift_permission"] = choice.Job + "/attendance";
                    order.Text["foreman"] = bid.Decision.Officer;
                    order.Numbers["grant_received_day"] = bid.Probe.N("grant_received_day", order.N("mandate_day"));
                    order.Numbers["grant_effective_day"] = bid.Probe.N("effective_day", order.N("mandate_day"));
                    order.Numbers["grant_last_day"] = bid.Probe.N("last_day", int.MaxValue);
                    order.Text["stage"] = "Released";
                    order.Numbers["held_kits"] = 1;
                    string site = order.S("site");
                    if (order.S("supply") == "public")
                    {
                        var works = closed.Domains["public"];
                        foreach (string item in new[] { "tools", "building_material" })
                        {
                            var stock = works.Rows["public_store/" + site + "/" + item];
                            string lot = stock.Refs.First(x => CanalOrders.Unpledged(works, site, x));
                            order.Numbers["input/" + item + "/" + lot] = 1;
                            if (!order.Refs.Contains(lot)) order.Refs.Add(lot);
                        }
                    }
                    else order.Refs.Add("sector/" + site + "/" + Number(closed.Day));
                    if (bid.Route != null)
                    {
                        order.Text["work_edge"] = bid.Route.Id;
                        order.Numbers["arrival_due"] = checked(day + bid.Route.TravelDays);
                    }
                    else PlanCanalShift(day, order);
                }
            }
        }

        private void FileCanal(int day, WorldState closed, DomainState plan, string site, Record prior, Record probe)
        {
            if (prior.S("stage") != "") plan.Rows["canal/previous/" + site] = prior;
            long episode = checked(prior.N("episode") + 1);
            string id = "canal/" + site + "/" + Number(day);
            var order = plan.Rows["canal/" + site] = new Record();
            order.Numbers["episode"] = episode;
            order.Numbers["wage"] = probe.N("wage", 1);
            order.Numbers["sent_day"] = order.Numbers["received_day"] = day;
            order.Numbers["deadline_day"] = episode == 1 ? probe.N("deadline_day", day + 9L) : day + 9L;
            order.Text["site"] = site;
            order.Text["request"] = id;
            order.Text["origin"] = probe.S("origin", site);
            order.Text["authority"] = closed.Jurisdictions[site].Controller;
            order.Numbers["controller_since"] = closed.Jurisdictions[site].ControllerSince;
            order.Numbers["mandate_day"] = checked(1 + 30 * order.N("controller_since"));
            order.Text["tenure"] = Number(closed.Jurisdictions[site].ControllerSince);
            order.Text["applicant"] = "region:" + site;
            order.Text["payer"] = site;
            order.Text["fund"] = id + "/escrow";
            order.Text["stage"] = "Submitted";
            order.Text["reason"] = "RequestInTransit";
            order.Numbers["pledged"] = prior.N("next_willing", 1);
            if (prior.S("review_id") != "") order.Refs.Add(prior.S("review_id"));
        }

        private RouteSpec CanalRoad(int day,string from, string to, SortedDictionary<string,long> room) =>
            opening.Routes.Values.Where(e => e.Origin == from && e.Destination == to && CanDispatch(BookingAt(day,CanalIssue),room,e.Id)).OrderBy(e => e.TravelDays).ThenBy(e => e.Id, StringComparer.Ordinal).FirstOrDefault();

        private bool StartCanalLeg(int day,SortedDictionary<string,long> room, DomainState plan, RouteSpec edge)
        {
            if (edge == null || !CanDispatch(BookingAt(day,CanalIssue),room,edge.Id)) return false;
            DebitCorridor(room, edge.Id, 1);
            var road = plan.Row("road/" + edge.Id);
            Add(road, "load", 1);
            Add(road, "new_load", 1);
            return true;
        }

        // A closure pauses an existing trip in place. Today's arrival releases
        // room only at close. Keep estimated and actual receipt days separate.
        private bool Arrived(int day, DomainState plan, Record order, string leg, string due)
        {
            string edge = order.S(leg + "_edge");
            long started = order.N(leg == "offer" ? "offer_sent" : leg == "work" ? "released_day" : "return_day");
            var position = TravelToday(plan, day, new[]{edge}, CloseAt(started), order.N(leg + "_stopped_seconds"),
                leg == "offer" ? "post" : "people",1,order);
            order.Numbers[leg + "_stopped"] = DaysRequired(position.Lost);
            order.Numbers[leg + "_stopped_seconds"] = position.Lost;
            order.Numbers[due] = started + opening.Routes[edge].TravelDays + DaysRequired(position.Lost);
            if (position.Remaining == 0)
            {
                order.Numbers[leg + "_arrived_at"] = position.Arrival;
                return true;
            }
            Add(plan.Row("road/" + edge), "load", 1);
            return false;
        }

        private void ContinueCanalJourney(int day, WorldState closed, DomainState plan, SortedDictionary<string,long> room,
            Record order, HashSet<string> occupied)
        {
            string home = order.S("origin");
            if (!occupied.Add(home)) throw new InvalidOperationException("Worker already away");
            bool fit = CrewAvailable(closed, plan, home) > 0;
            string site = order.S("site");
            if (order.N("arrived_day") == 0 && Arrived(day, plan, order, "work", "arrival_due"))
                order.Numbers["arrived_day"] = day;
            // Today's arrival can be witnessed only at today's cut. It
            // cannot cover an earlier shift, even when there is no delay.
            if (order.N("arrived_day") > 0 && order.N("arrived_day") < day && order.N("worked_day") == 0)
            {
                if (!fit) order.Text["reason"] = "worker_unavailable";
                else if (order.S("authority") != closed.Jurisdictions[site].Controller ||
                    order.N("controller_since") != closed.Jurisdictions[site].ControllerSince)
                    order.Text["reason"] = "authority_changed";
                else if (CrewAvailable(closed, plan, site) == 0) order.Text["reason"] = "no_foreman";
                else if (!CoverCanalCare(closed, plan, order)) order.Text["reason"] = "worker_unavailable";
                else
                {
                    BookCrew(plan, site, "office");
                    PlanCanalShift(day, order);
                }
            }
            else if (order.N("worked_day") > 0 && order.N("return_day") == 0)
            {
                var edge = CanalRoad(day,site, home, room);
                if (!StartCanalLeg(day,room, plan, edge))
                {
                    DeniedCarrier(plan, room, site + ">" + home, BookingAt(day,CanalIssue));
                    order.Text["return_status"] = "route_unavailable";
                }
                else
                {
                    order.Text["return_status"] = "travelling";
                    order.Text["return_edge"] = edge.Id;
                    order.Numbers["return_day"] = day;
                    order.Numbers["return_due"] = checked(day + edge.TravelDays);
                }
            }
            else if (order.N("return_day") > 0 && Arrived(day, plan, order, "return", "return_due"))
                order.Numbers["pay_day"] = day;
            if (fit) BookCrew(plan, home, order.N("attempt_day") == day ? "shift" : "away");
        }

        private void ReviewCanal(int day, WorldState closed, DomainState plan, SortedDictionary<string,long> room,
            SortedDictionary<string,List<CanalShifts.Bid>> bids, Record order, Record probe)
        {
            string site = order.S("site"), home = order.S("origin");
            var stage = (OfficeStage)Enum.Parse(typeof(OfficeStage), order.S("stage"));
            var local = plan.Rows["local/" + site];
            closed.Domains["environment"].Rows.TryGetValue("social/" + site, out var family);
            long skilled = local.N("house_qualified_present", family?.N("qualified") ?? closed.Accounts[site].QualifiedWorkers);
            bool staffed = skilled >= (stage == OfficeStage.Completed ? 2 : 1) && CrewAvailable(closed, plan, site) > 0;
            bool publicKit = false;
            long stock = 0;
            if (stage == OfficeStage.Registered)
            {
                if (order.N("offer_sent") == 0)
                {
                    SendCanalOffer(day, plan, room, order);
                    return;
                }
                if (order.N("offer_day") == 0 || order.N("offer_day") >= day) { order.Text["reason"] = "terms_unknown"; return; }
                // Review a shortage when the store or budget changes, otherwise
                // at the next local review. Do not use an office slot every day.
                if (day % 10 != 0 && order.N("reviewed_day") > order.N("registered_day") &&
                    order.S("reason") == "contribution_withheld") return;
                publicKit = CanalOrders.HasSpareKit(closed, site);
                if (publicKit || (order.N("pledged") == 1 && HasKit(closed.Accounts[site])))
                    stock = Math.Min(1, probe.N("stock_limit", 1));
                if (day % 10 != 0 && ((order.S("reason") == "ShortStock" && stock == 0) ||
                    (order.S("reason") == "ShortBudget" && local.N("available_cash") < order.N("wage"))))
                    return;
            }
            var office = closed.Domains["public"].Rows[site];
            bool recovery = !options.Parameters.TryGetValue("local_recovery", out var policy) ||
                (policy.N("service_enabled", 1) != 0 && (stage != OfficeStage.Registered || policy.N("material_issue_enabled", 1) != 0));
            string authority = closed.Jurisdictions[site].Controller;
            long budget = order.N("pledged") == 1 ? local.N("available_cash") : 0;
            var decision = CanalOrders.Review(day, order, probe, stage, authority, staffed, budget, stock,
                recovery && office.S("controller") == authority &&
                order.N("controller_since") == closed.Jurisdictions[site].ControllerSince);
            order.Text["reason"] = decision.Reason.ToString();
            // A funded shortage review is evidence of a competing use, never
            // a claim on stock. Reconsider at the next ten-day desk review or
            // on expiry of the received mandate, whichever comes first.
            order.Numbers.Remove("pledge_through");
            if (decision.Reason == OfficeReason.ShortStock && order.N("pledged") == 1 &&
                probe.N("stock_limit", 1) > 0)
                order.Numbers["pledge_through"] = Math.Min(day + 10L - day % 10, probe.N("last_day", int.MaxValue));
            if (decision.SendReturn)
            {
                BookCrew(plan, site, "office");
                Add(order, "office_days", 1);
                order.Numbers["reviewed_day"] = day;
            }
            if (decision.Reason != OfficeReason.None)
            {
                if (decision.Reason == OfficeReason.ShortBudget && order.N("pledged") == 0)
                    order.Text["reason"] = "contribution_withheld";
                return;
            }
            if (decision.Stage == OfficeStage.Registered)
            {
                order.Text["stage"] = "Registered";
                order.Text["registered_by"] = decision.Officer;
                order.Text["register_grant"] = decision.GrantId;
                order.Numbers["registered_day"] = day;
                SendCanalOffer(day, plan, room, order);
            }
            else if (decision.Stage == OfficeStage.Inspected)
            {
                order.Text["stage"] = "Inspected";
                order.Text["inspector"] = decision.Officer;
                order.Text["inspect_grant"] = decision.GrantId;
                order.Numbers["inspect_received_day"] = probe.N("inspect_received_day", order.N("mandate_day"));
                order.Numbers["inspected_day"] = day;
                order.Numbers["report_due"] = checked(day + 1);
                order.Text["report_to"] = decision.Recipient;
                order.Numbers["restored_capacity"] = local.N("canal_damage");
                local.Numbers["canal_damage"] = 0;
            }
            else if (decision.Stage == OfficeStage.Released)
            {
                // Exclude unfunded offers before they can displace another
                // district bidding for the same worker.
                Participant(plan,site,"steward",1,day);
                if (AuthorizedSteward(plan,site)==null || order.S("payer")!=site)
                {
                    order.Text["reason"]="contribution_withheld";
                    return;
                }
                RouteSpec road = null;
                if (home != site && (road = CanalRoad(day,home, site, room)) == null)
                {
                    DeniedCarrier(plan, room, home + ">" + site, BookingAt(day,CanalIssue));
                    order.Text["reason"] = "route_unavailable";
                    return;
                }
                order.Text["supply"] = publicKit ? "public" : "pledge";
                if (!bids.TryGetValue(home, out var group))
                    bids.Add(home, group = new List<CanalShifts.Bid>());
                group.Add(new CanalShifts.Bid { Case = order, Probe = probe, Decision = decision, Route = road });
            }
        }

        private void SendCanalOffer(int day, DomainState plan, SortedDictionary<string,long> room, Record order)
        {
            if (order.S("origin") == order.S("site")) order.Numbers["offer_day"] = day;
            else
            {
                var edge = CanalRoad(day,order.S("site"), order.S("origin"), room);
                if (!StartCanalLeg(day,room, plan, edge))
                {
                    order.Text["reason"] = "route_unavailable";
                    return;
                }
                order.Text["offer_edge"] = edge.Id;
                order.Numbers["offer_due"] = checked(day + edge.TravelDays);
            }
            order.Numbers["offer_sent"] = day;
        }

        private void ApplyCanals(int day, WorldState closed, DomainState plan)
        {
            foreach (string site in opening.Regions.Keys)
            {
                if (!plan.Rows.TryGetValue("canal/" + site, out var order)) continue;
                if (order.N("released_day") == day)
                {
                    long wage = order.N("wage_held");
                    var sponsor = state.Accounts[site];
                    if (!CanalFunded(day,plan,site,order) || wage != order.N("wage") || wage <= 0 || wage > UntaggedCapital(sponsor) ||
                        order.S("release_grant") == "" || order.S("authority") != closed.Jurisdictions[site].Controller ||
                        order.N("offer_day") >= day || plan.Rows["local/" + site].N("available_cash") < 0)
                        throw new InvalidOperationException("Invalid canal release");
                    sponsor.Silver -= wage;
                    if (order.S("supply") == "public") IssueCanalKit(site, order);
                    else RemoveKit(sponsor);
                }
            }
        }

        private static void VerifyCanalShifts(int day, DomainState plan)
        {
            foreach(var p in WithPrefix(plan,"canal/"))
            {
                var order=p.Value;
                if (order.N("worked_day") != day || p.Key!="canal/"+order.S("site")) continue;
                CheckCanalWork(day, order);
                if(CanalSeconds((int)order.N("work_mask"),CanalEnd)!=CanalWork ||
                    order.N("work_arrived_at")>CloseAt(day-1))
                    throw new InvalidOperationException("Trade time and work overlap");
                var proof = CanalShifts.Verify(order, day, false);
                if (!proof.Performed || proof.Due != order.N("wage_held") || order.N("held_kits") != 1 ||
                    order.S("stage") != "Released")
                    throw new InvalidOperationException("Canal attendance or material does not match the reserved shift");
            }
        }

        private void IssueCanalKit(string site, Record order)
        {
            if (!CanalOrders.HasSpareKit(state, site)) throw new InvalidOperationException("Canal stock changed");
            var warehouse = new DomainState { Rows = Table(state.Domains["public"].Rows) };
            state.Domains["public"] = warehouse;
            Record Detached(string key) => warehouse.Rows[key] = EnvironmentRules.CloneRecord(warehouse.Rows[key]);
            var store = Detached("recovery/" + site);
            var receipt = new Fact { Topic = "canal_material_issued", Subject = site, Basis = order.S("request") };
            foreach (string item in new[] { "building_material", "tools" })
            {
                Detached("public_store/" + site + "/" + item);
                LocalInstitutions.Consume(warehouse, site, item, 1, receipt, lot => CanalOrders.Unpledged(warehouse, site, lot));
                Add(store, item, -1);
                Add(store, item + "_used", 1);
            }
            if (receipt.Numbers.Any(x => order.N(x.Key) != x.Value))
                throw new InvalidOperationException("Canal kit reservation differs from issued lots");
        }

        private void CanalCustody(Record result)
        {
            if (!UsesWorldDay) return;
            foreach (string site in opening.Regions.Keys)
            {
                if (!state.Domains[DayFrame].Rows.TryGetValue("canal/" + site, out var order)) continue;
                Add(result, "silver", order.N("wage_held"));
                Add(result, "canal/wages_held", order.N("wage_held"));
                Add(result, "canal/kits_held", order.N("held_kits"));
                if (order.S("supply") == "pledge")
                {
                    Add(result, "sector/timber", order.N("held_kits"));
                    Add(result, "sector/iron_tools", order.N("held_kits"));
                }
            }
        }

        private void DeliverCanals(int day, DomainState plan)
        {
            foreach (var region in opening.Regions)
            {
                string site = region.Key;
                var local = plan.Rows["local/" + site];
                if (plan.Rows.TryGetValue("canal/" + site, out var order))
                {
                    // The proposal remains immutable if a later P2 check fails.
                    // Here we are writing only the detached closing receipt.
                    if (order.N("worked_day") == day)
                    {
                        order.Numbers["held_kits"] = 0;
                        order.Numbers["used_kits"] = 1;
                        order.Numbers["earned"] = order.N("wage");
                        order.Numbers["earned_at"] = CloseAt(day-1)+CanalEnd;
                        order.Text["stage"] = "Completed";
                        order.Text["reason"] = "awaiting_inspection";
                    }
                    if (order.N("pay_day") == day)
                    {
                        var proof = CanalShifts.Verify(order, day, true);
                        if (!proof.Performed || proof.Paid != order.N("earned") || proof.Arrears != 0)
                            throw new InvalidOperationException("Unmatched canal wage receipt");
                        var home = state.Accounts[order.S("origin")];
                        home.Silver = checked(home.Silver + proof.Paid);
                        Add(home, "canal_wages", proof.Paid);
                        order.Text["return_status"] = "received";
                        order.Numbers["paid_day"] = day;
                        order.Numbers["paid"] = proof.Paid;
                        order.Numbers["wage_held"] = 0;
                    }
                    if (order.N("report_due") == day) order.Numbers["reported_day"] = day;
                    ObserveCanal(day, local, order);
                }

                // Synthetic silting from actual use, separate from flood damage
                // in the monthly infrastructure ledger. One job at a time.
                long normal = region.Value.N("irrigation_asset_units", region.Value.WaterNeed);
                if (normal <= 0 || local.N("canal_damage") != 0) continue;
                if (order?.N("inspected_day") == day) local.Numbers["canal_wear"] = 0;
                else Add(local, "canal_wear", local.N("water_released"));
                if (local.N("canal_wear") >= checked(6 * normal) &&
                    (order == null || (order.N("review_day") > 0 && order.N("review_day") < day &&
                    order.N("paid") > 0 && order.N("reported_day") > 0)))
                    local.Numbers["canal_damage"] = Math.Max(1, normal / 4);
            }
            if (day % 30 == 0)
            {
                var events = CanalOrders.Archive(day, plan);
                if (events.Count > 0) state.Batches[state.Month].Facts.Add("canal", events);
            }
        }

        private void ValidateCanals(DomainState frame)
        {
            var away = new HashSet<string>(StringComparer.Ordinal);
            foreach (string site in opening.Regions.Keys)
            {
                if (!frame.Rows.TryGetValue("local/" + site, out var local) || local.N("canal_damage") < 0 ||
                    local.N("canal_wear") < 0 || local.N("canal_workers") < local.N("canal_today") ||
                    local.N("canal_today") != local.N("canal_care") + local.N("canal_office") +
                        local.N("canal_away") + local.N("canal_shift") || local.N("canal_today") < 0 ||
                    local.N("canal_today") > local.N("house_work_cap", long.MaxValue))
                    throw new InvalidDataException("Invalid canal load at " + site);
                if (!frame.Rows.TryGetValue("canal/" + site, out var order)) continue;
                CanalOrders.CheckCase(state.Day, opening, site, CanalProbe(site), order);
                CheckCanalWork(state.Day, order);
                if (order.S("origin") != site && order.N("released_day") > 0 &&
                    order.N("paid") == 0 && !away.Add(order.S("origin")))
                    throw new InvalidDataException("Duplicate canal worker");
            }
        }

        private void ObserveCanal(int day, Record local, Record order)
        {
            string site = order.S("site");
            long inspection = order.N("inspected_day");
            if (inspection > 0 && day > inspection)
            {
                if (order.N("dispatched_day") == 0 && local.N("water_sent") > 0)
                {
                    order.Numbers["dispatched_day"] = day;
                    order.Numbers["water_sent"] = local.N("water_sent");
                }
                if (order.N("water_day") == 0 && order.N("dispatched_day") == day - 1 && local.N("water_arrived") > 0)
                {
                    order.Numbers["water_day"] = day;
                    order.Numbers["water_arrived"] = local.N("water_arrived");
                }
            }
            if (day <= order.N("deadline_day"))
            {
                Add(order, "window_need", local.N("water_need"));
                Add(order, "window_used", local.N("water_used"));
                if (local.N("water_shortfall") > 0 && order.N("missed_day") == 0)
                    order.Numbers["missed_day"] = day;
            }
            if (day % 30 == 0 && order.N("harvest_month") == 0)
            {
                var batch = state.Batches[state.Month];
                var crop = batch.Facts["environment"].FirstOrDefault(f => f.Subject == site &&
                    f.Topic == "region_environment_settled" && f.N("harvest") == 1);
                if (crop != null)
                {
                    order.Text["harvest_batch"] = batch.Id;
                    order.Numbers["harvest_month"] = state.Month;
                    order.Numbers["harvest_day"] = day;
                    order.Numbers["harvest"] = crop.N("production");
                    order.Numbers["crop_need"] = crop.N("crop_water_need");
                    order.Numbers["crop_used"] = crop.N("crop_water_used");
                }
            }
        }

        private static void ReviewSeason(int day, WorldState closed, Record order)
        {
            string site = order.S("site");
            long harvest = order.N("harvest_month");
            if (harvest == 0 || closed.Month <= harvest || order.N("reported_day") == 0 ||
                order.N("review_day") > 0 || day <= order.N("deadline_day")) return;
            var claims = closed.RentClaims.Values.Where(c => c.Region == site && c.Payer == site &&
                c.DueMonth == harvest + 1).ToList();
            // Rent is first offered on a day strictly after maturity and
            // registration. Review only a cut that includes that opportunity.
            // Lack of cash or a blocked road still counts as an unmet claim.
            foreach (var claim in claims)
                if (claim.Assessed > claim.Paid && closed.Domains[DayFrame].Rows.TryGetValue(
                    ContractLine + "rent/" + claim.Id, out var contract) &&
                    closed.Day <= Math.Max(contract.N("opened_day"), contract.N("due_day"))) return;
            foreach (var claim in claims) order.Refs.Add(claim.Id);
            order.Numbers["assessed"] = claims.Sum(c => c.Assessed);
            order.Numbers["in_payment"] = claims.Sum(c => c.InPayment);
            order.Numbers["rent_paid"] = claims.Sum(c => c.Paid);
            order.Numbers["rent_uncovered"] = claims.Sum(c => c.Assessed - c.InPayment - c.Paid);
            order.Numbers["review_day"] = day;
            order.Text["review_id"] = order.S("request") + "/review/" + Number(day);
            bool loss = order.N("crop_used") < order.N("crop_need") && order.N("missed_day") > 0;
            order.Text["finding"] = loss ? "window_shortfall" : order.N("rent_uncovered") > 0 ?
                "rent_priority" : "service_confirmed";
            order.Numbers["next_willing"] = !loss && order.N("rent_uncovered") == 0 ? 1 : 0;
        }
    }
}
