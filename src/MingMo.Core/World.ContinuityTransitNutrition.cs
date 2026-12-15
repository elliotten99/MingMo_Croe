using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        public const string PassageFoodOption = "v5/passage/sole_food";
        private const string PassageFacts = "passage_food";

        private bool PassageSoleFood()
        {
            if (!options.Parameters.TryGetValue(PassageFoodOption, out var p)) return false;
            if (p == null || p.Numbers.Count != 1 || p.Text.Count != 1 || p.Refs.Count != 0 ||
                p.S("assumption") != "synthetic_no_other_food" || p.N("enabled", -1) < 0 || p.N("enabled") > 1)
                throw new ArgumentException("Unobserved travel food requires an explicit synthetic assumption");
            return p.N("enabled") == 1;
        }

        private static void PassageRecord(Batch batch, Fact fact)
        {
            if (!batch.Facts.TryGetValue(PassageFacts, out var log))
                batch.Facts.Add(PassageFacts, log = new List<Fact>());
            log.Add(fact);
        }

        // Last call on remaining road room, after the actual passenger count
        // and personal baggage have been settled. Reserve only freely held
        // household stock. Exclude this cut's new deliveries, marked lots,
        // prior obligations and stocks in another owner's account.
        private void PackPassageFood(WorldState draft, Batch batch, SortedDictionary<string, long> room)
        {
            var trips = batch.PostedFlows.Select(id => draft.FlowPools[id]).Where(t => t.Kind == "migration")
                .GroupBy(t => Key(t.Origin, t.Destination, Key(t.Route.ToArray())))
                .OrderBy(g => g.Key, StringComparer.Ordinal);
            foreach (var party in trips)
            {
                var group = party.OrderBy(p => p.Id, StringComparer.Ordinal).ToArray();
                var lead = group[0];
                var origin = draft.Accounts[lead.Origin];
                var profile = opening.Regions[lead.Origin];
                long people = group.Sum(p => p.People);
                long days = Math.Max(1, lead.Route.Sum(id => opening.Routes[id].TravelDays));
                long scale = checked(30L * profile.People);
                long units = TravelFood.Units(people, profile.NeedPerMonth, days, 0, scale, out long remainder);
                long planned = checked(units + (remainder > 0 ? 1 : 0));
                long owners = group.Sum(p => p.Load - p.People);
                var lanes = HireLegs(lead.Route).GroupBy(HireKey).ToArray();
                long free = lanes.Length == 0 ? 0 : Math.Min(SectionRoom(room,lead.Route),
                    lanes.Min(e => room[e.Key] / e.Count()));
                long protectedStock = RetailReserve(draft, origin);
                long marked = new[] { "unverified", "business" }.Sum(k => origin.N(StockBook + "grain/" + k + "/units"));
                long arrivals = batch.SettledFlows.Select(k => draft.FlowPools[k]).Where(p =>
                    p.Destination == lead.Origin && p.Grain > 0 && reservedDay.Rows.TryGetValue(FreightLine + p.Id,
                        out var entry) && entry.S("state") == "arriving").Sum(p => p.Grain);
                long stock = Math.Max(0, origin.Grain - marked - protectedStock - arrivals);
                if (draft.Assets.TryGetValue(lead.Origin + "/granary", out var store))
                    stock = Math.Min(stock, store.UsableCapacity);
                long amount = Math.Min(Math.Min(stock, free), planned);
                // Identical journeys share a pot. A single carrier bears its
                // physical weight. Separate title to any private grain remains.
                long before = origin.Grain;
                origin.Grain -= amount;
                foreach (var lane in lanes) DebitCorridor(room, lane.Key, checked(amount * lane.Count()));
                foreach (var p in group)
                {
                    long personal = p.Load - p.People, packed = p == lead ? amount : 0;
                    if (p.Grain != 0 || personal < 0 || p.StartMonth != batch.Month ||
                        p.Status != "in_transit" || p.People <= 0)
                        throw new InvalidOperationException("Invalid departure manifest");
                    p.Load = checked(p.Load + packed);
                    p.Grain = packed;
                    var fact = new Fact { Topic = TravelFood.Pack, Subject = p.Origin, Basis = p.Id,
                        Text = { ["lead"] = lead.Id, ["destination"] = p.Destination,
                            ["basis"] = "synthetic_household_travel_ration/1",
                            ["outcome"] = planned == 0 ? "no_demand" : amount == planned ? "packed" :
                                free < planned && free <= stock ? "road_full" : "protected_or_absent" },
                        Numbers = { ["day"] = batch.CutoffExclusive, ["people"] = p.People,
                            ["group"] = people, ["planned_days"] = days, ["rate"] = profile.NeedPerMonth,
                            ["denominator"] = scale, ["required"] = p == lead ? planned : 0,
                            ["opening"] = before, ["reserve"] = protectedStock, ["marked"] = marked,
                            ["excluded_arrivals"] = arrivals, ["free"] = stock, ["road_room"] = free,
                            ["packed"] = packed, ["private"] = personal, ["private_total"] = owners, ["load"] = p.Load },
                        Refs = { p.Id } };
                    if (personal > 0)
                    {
                        var wallets = draft.Accounts.Values.Where(a => OwnsPassengerGrain(a, p.Id)).ToArray();
                        if (wallets.Sum(a => a.Grain) != personal) throw new InvalidOperationException("Lost baggage owner");
                        foreach (var w in wallets) fact.Refs.Add(w.S("custody_receipt"));
                    }
                    PassageRecord(batch, fact);
                }
            }
        }

        private static bool OwnsPassengerGrain(Account a, string id) =>
            IsBeneficiary(a) && a.S("custody_status") == "transit" && a.S("custody_journey") == id &&
            a.S("grain_site") == id && a.N("beneficiary_count") == 1 && a.Grain > 0;

        private void PlanPassageFood(int day, WorldState closed, DomainState plan)
        {
            bool sole = PassageSoleFood();
            var trips = WithPrefix(plan, FreightLine).Select(p => p.Value)
                .Where(r => r.S("kind") == "migration" && r.N("arrived_day") == 0);
            foreach (var party in trips.GroupBy(r => r.S("passage_lead"), StringComparer.Ordinal))
            {
                var head = plan.Rows[FreightLine + party.Key];
                long size = head.N("passage_group"), rate = head.N("passage_rate"), scale = head.N("passage_scale");
                if (party.Sum(r => r.N("nutrition_people")) != size)
                    throw new InvalidOperationException("Split party outside its journey");
                long due = TravelFood.Units(size, rate, 1, head.N("passage_carry"), scale, out long rest);
                long owners = 0;
                foreach (var row in party)
                {
                    foreach (string key in row.Numbers.Keys.Where(k => k.StartsWith(TravelFood.Debit,
                        StringComparison.Ordinal)).ToArray()) row.Numbers.Remove(key);
                    row.Numbers["passage_private_people"] = 0;
                    row.Numbers["passage_private_wait"] = 0;
                    if (row.N("passage_private_stock") == 0) continue;
                    long before = 0, held = 0;
                    foreach (var wallet in closed.Accounts.Values.Where(a => OwnsPassengerGrain(a, row.Refs[0])))
                    {
                        if (wallet.N("acquired_day") <= 0 || wallet.N("acquired_day") > row.N("sent_day"))
                            throw new InvalidOperationException("Unpurchased private passage ration");
                        before = checked(before + wallet.Grain);
                        // Never let possession by one anonymous worker stand
                        // in for the rest of the travellers' private meals.
                        long age = day - row.N("sent_day");
                        long elapsed = TravelFood.Units(1, rate, age, wallet.N("passage_private_start"), scale, out _);
                        long need = Math.Max(0, elapsed - wallet.N("passage_private_used"));
                        long draw = Math.Min(Math.Min(wallet.Grain, need), due - owners);
                        if (draw <= 0)
                        {
                            Add(row, "passage_private_wait", 1);
                            continue;
                        }
                        row.Numbers[TravelFood.Debit + wallet.Id] = draw;
                        Add(row, "passage_private_people", 1);
                        held = checked(held + draw);
                        owners = checked(owners + draw);
                    }
                    if (before != row.N("passage_private_stock"))
                        throw new InvalidOperationException("Private passenger food left custody");
                    row.Numbers["passage_private_used"] = held;
                }
                long commonNeed = due - owners;
                long used = Math.Min(commonNeed, head.N("passage_stock"));
                long eaten = checked(used + owners);
                var n = head.Numbers;
                n["passage_carry"] = rest;
                n["passage_need"] = due;
                n["passage_eaten"] = eaten;
                n["passage_uncovered"] = due - eaten;
                Add(head, "passage_need_total", due);
                Add(head, "passage_eaten_total", eaten);
                Add(head, "passage_gap_total", due - eaten);
                bool empty = head.N("passage_stock") == 0 && rate > 0;
                foreach (var row in party)
                {
                    var flow = closed.FlowPools[row.Refs[0]];
                    long held = row.N("passage_private_stock") > 0 ? row.N("passage_private_used") : 0;
                    long at = CloseAt(day - 1) + HouseholdMeal;
                    var pos = Position(flow.Route, CloseAt(row.N("sent_day")), at,row);
                    row.Text["passage_where"] = pos.Remaining == 0 ? "awaiting_intake" :
                        pos.Waiting ? "stopped" : "en_route";
                    TravelFood.Close(row, day, row == head ? used : 0, held, HouseholdMeal, pos.Lost);
                    var roster = NutritionCohorts.Read(row);
                    long before = roster.Debt;
                    row.Numbers["passage_empty_day"] = 0;
                    row.Numbers["passage_sole"] = sole ? 1 : 0;
                    // An unused private lot with no debit due is neither
                    // evidence of eating nor evidence of an empty bag.
                    long pending = used == 0 ? row.N("passage_private_wait") : 0;
                    bool uncovered = (due > eaten || empty && commonNeed == 0) &&
                        roster.People > row.N("passage_private_people") + pending;
                    row.Text["passage_evidence"] = uncovered ? sole ? "synthetic_sole" : "unobserved" :
                        due > 0 ? "issued" : "below_unit";
                    if (uncovered) Add(row, sole ? "passage_sole_days" : "passage_unknown_days", 1);
                    var after = roster.Travel(commonNeed, used, row.N("passage_private_people"),
                        pending, row.N("health_waiting"), day, empty, sole, row);
                    // Maturation is recorded at the same close as at home.
                    long turning = 0;
                    if (closed.Batches[flow.StartMonth].Facts.TryGetValue("migration_progress", out var progress))
                        turning = progress.Where(f => f.S("ticket") == flow.Id && f.S("kind") == "dependent" &&
                            f.N("mature_day") == day).Sum(f => f.N("count"));
                    after.Mature(turning, day);
                    Add(row, "passage_matured", turning);
                    row.Numbers["passage_matured_today"] = turning;
                    after.Write(row);
                    row.Numbers["passage_debt_before"] = before;
                    Add(row, "passage_added", Math.Max(0, after.Debt - before));
                    Add(row, "passage_recovered", Math.Max(0, before - after.Debt));
                }
            }
        }
        private void ApplyPassageFood(int day, WorldState closed, DomainState plan) =>
            PostPassengerMeals(state, day, closed, plan);

        private static void PostPassengerMeals(WorldState state, int day, WorldState closed, DomainState plan)
        {
            bool detached = false;
            foreach (var pair in WithPrefix(plan, FreightLine))
            {
                var row = pair.Value;
                if (row.N("passage_day") != day) continue;
                long used = row.N("passage_used"), personal = row.N("passage_private_used");
                if (used + personal == 0) continue;
                string id = row.Refs[0];
                var old = state.FlowPools[id];
                if (old.Status != "in_transit" || old.Kind != "migration" || old.Grain - used != row.N("passage_stock") ||
                    old.Load - used - personal != row.N("load") || day != closed.Day + 1)
                    throw new InvalidOperationException("Passage draw exceeds the current load");
                if (!detached)
                {
                    state.FlowPools = Table(state.FlowPools);
                    detached = true;
                }
                var flow = state.FlowPools[id] = WorldSave.Copy(old);
                flow.Grain -= used;
                flow.Load -= used + personal;
                var sponsor = state.Accounts[flow.Origin];
                sponsor.Consumed = checked(sponsor.Consumed + used);
                if (used > 0) Add(sponsor, "passage_consumed", used);
                long drawn = 0;
                foreach (var p in row.Numbers.Where(x => x.Key.StartsWith(TravelFood.Debit, StringComparison.Ordinal)))
                {
                    var owner = state.Accounts[p.Key.Substring(TravelFood.Debit.Length)];
                    if (!OwnsPassengerGrain(owner, id) || p.Value <= 0 || p.Value > owner.Grain)
                        throw new InvalidOperationException("Private traveller draw lacks a packed lot");
                    owner.Grain -= p.Value;
                    owner.Consumed = checked(owner.Consumed + p.Value);
                    Add(owner, "passage_private_used", p.Value);
                    owner.Numbers["passage_private_day"] = day;
                    Add(owner, "passage_consumed", p.Value);
                    drawn = checked(drawn + p.Value);
                }
                if (drawn != personal) throw new InvalidOperationException("Unmatched passenger debit");
            }
        }

        private void ClosePassageFood(int day, DomainState frame)
        {
            foreach (var pair in WithPrefix(frame, FreightLine))
            {
                var r = pair.Value;
                if (r.S("kind") != "migration") continue;
                var flow = state.FlowPools[r.Refs[0]];
                if (r.N("sent_day") == day)
                {
                    var pack = state.Batches[flow.StartMonth].Facts[PassageFacts]
                        .Single(f => f.Topic == TravelFood.Pack && f.Basis == flow.Id);
                    TravelFood.Start(r, pack, flow.People);
                    if(atlas!=null)r.Numbers["charter_units"]=flow.Load;
                }
                if (r.N("arrived_day") == day && r.S("passage_lead") == flow.Id)
                {
                    var host = state.Accounts[flow.Destination];
                    long scale = checked(opening.Regions[host.Id].People * 30);
                    long added = TravelFood.Credit(host, scale, r.N("passage_carry"), r.N("passage_scale"));
                    r.Numbers["passage_to_host"] = added;
                    r.Numbers["passage_host_scale"] = scale;
                    Add(frame.Rows["local/" + host.Id], "passage_in_points", added);
                }
                TravelFood.Validate(r, flow, day);
                if (day % 30 != 0) continue;
                // The physical freight journal is recorded before the census.
                // This separate receipt witnesses that same ticket after the
                // ration, age and admission margins are fixed.
                var fact = new Fact { Topic = "passage_rations", Subject = flow.Origin, Basis = flow.Id,
                    Text = { ["destination"] = flow.Destination, ["lead"] = r.S("passage_lead") },
                    Refs = { flow.Id } };
                foreach (var n in r.Numbers.Where(p => p.Key.StartsWith("passage_", StringComparison.Ordinal)))
                    fact.Numbers[n.Key] = n.Value;
                foreach (string field in new[] { "sent_day", "arrived_day", "load", "stopped_seconds",
                    "nutrition_people", "nutrition_adults", "nutrition_debt_total" })
                    fact.Numbers[field] = r.N(field);
                PassageRecord(state.Batches[state.Month], fact);
            }
        }

        private void ValidatePassageFood(DomainState frame)
        {
            foreach (var p in WithPrefix(frame, FreightLine))
            {
                var r = p.Value;
                if (r.S("kind") != "migration") continue;
                var trip = state.FlowPools[r.Refs[0]];
                var facts = state.Batches[trip.StartMonth].Facts[PassageFacts];
                var pack = facts.Single(f => f.Topic == TravelFood.Pack && f.Basis == trip.Id);
                if (pack.N("packed") != r.N("passage_packed") || pack.N("private") != r.N("passage_private_packed") ||
                    pack.S("lead") != r.S("passage_lead") || pack.N("denominator") != r.N("passage_scale") ||
                    pack.N("rate") != r.N("passage_rate") || pack.N("group") != r.N("passage_group") ||
                    pack.N("people") != trip.People || pack.Subject != trip.Origin ||
                    (trip.Status == "in_transit" && state.Accounts.Values.Where(w => OwnsPassengerGrain(w, trip.Id))
                        .Sum(w => w.Grain) != r.N("passage_private_stock")))
                    throw new InvalidDataException("Passage stock has no departure evidence");
                TravelFood.Validate(r, trip, state.Day);
            }
        }

        private void ReadPassageFood(string key, Record previous, Record view)
        {
            bool posted = secondInDay >= HouseholdMeal;
            var from = posted ? reservedDay.Rows[key] : previous;
            foreach (var p in from.Numbers.Where(x => x.Key.StartsWith("passage_", StringComparison.Ordinal) &&
                !x.Key.StartsWith("passage_owner/", StringComparison.Ordinal) &&
                !x.Key.StartsWith("passage_matured", StringComparison.Ordinal)))
                view.Numbers[p.Key] = p.Value;
            view.Text["passage_lead"] = from.S("passage_lead");
            view.Text["passage_where"] = from.S("passage_where");
            view.Text["passage_evidence"] = from.S("passage_evidence");
            view.Numbers["passage_posted_today"] = posted ? 1 : 0;
        }
    }
}
