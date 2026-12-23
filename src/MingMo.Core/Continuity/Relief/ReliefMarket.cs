using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // The local office can send a question to its own established
        // contacts. It cannot inspect their stock or their suppliers.
        private void SeekRelief(int day, WorldState closed, DomainState plan, SortedDictionary<string,long> room)
        {
            foreach (var route in opening.Routes.Values)
            {
                string buyer = route.Destination;
                if (!plan.Rows.TryGetValue(Fund+buyer, out var fund) || fund.N("available") == 0 ||
                    !route.Listed || plan.Rows[Pantry+buyer].N("seek") == 0) continue;
                string ticket = Key("food_relief",route.Id);
                if (plan.Rows.ContainsKey(GrainOrder+ticket)) continue;
                var row = GrainContact(route);
                if (row == null) continue;
                row.Text["purpose"] = FoodGrant;
                row.Text["out"] = ticket;
                row.Text["local_leg"] = route.Id;
                row.Numbers["inquiry_day"] = day;
                row.Numbers["food_need"] = plan.Rows[Pantry+buyer].N("seek");
                row.Numbers["local_need"] = closed.Accounts[buyer].Need;
                row.Numbers["buying_budget"] = fund.N("available");
                if (!GrainMarket.Emergency(row) ||
                    !SendGrainLetter(day, plan, room, row, row.S("back"), "inquiry")) continue;
                row.Text["basis"] = Key("relief_inquiry",buyer,route.Origin,Number(day));
                plan.Rows.Add(GrainOrder+ticket, row);
            }
        }

        // One introduction. If the first market has no surplus, its own
        // broker can forward the request to one of its bilateral contacts.
        // Rotation depends only on the broker's previous referrals.
        private bool ForwardRelief(int day, DomainState plan, SortedDictionary<string,long> room, Record row)
        {
            string broker = row.S("seller"), buyer = row.S("buyer");
            if (row.S("via").Length != 0 || plan.Rows[Pantry+broker].N("sale") > 0 ||
                day-row.N("inquiry_day") > 30) return false;
            var choices = opening.Routes.Values.Where(r => r.Destination == broker && r.Origin != buyer &&
                r.Listed && GrainContact(r) != null).ToArray();
            if (choices.Length == 0) return false;
            string turn = "relief_referral/"+buyer;
            var seller = plan.Rows[Pantry+broker];
            for (int index=0; index<choices.Length; index++)
            {
                var route = choices[(seller.N(turn)+index)%choices.Length];
                string edge = GrainReturn(route).Id;
                if (!SendGrainLetter(day, plan, room, row, edge, "inquiry")) continue;
                row.Text["via"] = broker;
                row.Text["seller"] = route.Origin;
                row.Text["seller_leg"] = route.Id;
                row.Text["broker_leg"] = edge;
                row.Numbers["broker_received"] = row.N("inquiry_received");
                row.Numbers["forwarded_day"] = day;
                row.Numbers.Remove("inquiry_received");
                Add(seller, turn, index+1);
                return true;
            }
            return false;
        }

        private static bool LocalGrainLicense(int day, WorldState closed, Record order, Jurisdiction j)
        {
            if (!closed.Domains["economy"].Rows.TryGetValue("market_register/"+order.S("seller"), out var register) ||
                register.N("valid_until") < BusinessMonthForDay(day) || register.S("controller") != j.Controller ||
                register.S("collector") != j.Collector) return false;
            order.Numbers["market_valid_until"] = register.N("valid_until");
            return true;
        }

        private static List<string> GrainPath(Record order, bool reverse)
        {
            string last = IndirectGrain(order) ? order.S("local_leg") : order.S("out");
            var path = new List<string> { reverse ? order.S("back") : last };
            if (order.S("via").Length != 0)
            {
                if (reverse) path.Add(order.S("broker_leg"));
                else path.Insert(0, order.S("seller_leg"));
            }
            return path;
        }

        private int GrainDays(Record order, bool reverse) =>
            GrainPath(order,reverse).Sum(edge => opening.Routes[edge].TravelDays);

        private bool ValidGrainPath(Record order)
        {
            if(order.S("stage")=="return_post")
            {
                var frame=state.Domains[DayFrame];
                if(order.N("broker_day")!=0 || order.N("remaining")!=0 || order.N("escrow")<=0 ||
                    !frame.Rows.TryGetValue(Outstation+order.S("out"),out var crew) ||
                    crew.S("post_order")!=GrainOrder+order.S("out"))return false;
            }
            var route = GrainPath(order, false);
            var back = GrainPath(order, true);
            string site = order.S("seller");
            for (int i=0; i<route.Count; i++)
            {
                if (!opening.Routes.TryGetValue(route[i],out var leg) || leg.Origin != site ||
                    !opening.Routes.TryGetValue(back[route.Count-1-i],out var other) ||
                    other.Origin != leg.Destination || other.Destination != site) return false;
                site = leg.Destination;
            }
            if (site != order.S("buyer")) return false;
            if (Introduction(order))
                return route.Count==2 && opening.Routes[route[0]].Destination==order.S("via") &&
                    order.S("out")==Key(Introduced,order.S("via"),Number(order.N("inquiry_day"))) &&
                    order.N("worked_day")>0 && order.N("inquiry_day")>order.N("worked_day") &&
                    order.N("urgent_request")==0 && IntroductionProof(order);
            if (!ReliefOrder(order)) return route.Count == 1;
            return order.S("out") == Key("food_relief",order.S("local_leg")) &&
                (route.Count == 1 || opening.Routes[route[0]].Destination == order.S("via")) &&
                order.Numbers.Where(p => p.Key.StartsWith(GrantShare,StringComparison.Ordinal))
                    .Sum(p => p.Value) == checked(order.N("requested") * order.N("unit_price"));
        }

        // Existing correspondence consumes one slot on every unpassed
        // section. A forwarded inquiry starts at the broker, not the buyer.
        private bool SendReliefLetter(int day, DomainState plan, SortedDictionary<string,long> room,
            Record row, string edge, string stage)
        {
            var path = stage == "inquiry" ? new List<string>{edge} : GrainPath(row,stage == "order");
            if (ReliefRoom(day, room, path, Array.Empty<string>()) < 1) return false;
            foreach (string id in HireLegs(path))
                if (!StartTradeLeg(day,plan,room,row,id,SecondsPerDay))
                    throw new InvalidOperationException("Missing relief courier reservation");
            row.Text["stage"] = stage;
            row.Text["edge"] = path[0];
            if (path.Count > 1) row.Text["second_edge"] = path[1];
            row.Numbers["remaining"] = row.Numbers["leg_days"] = path.Sum(id => opening.Routes[id].TravelDays);
            return true;
        }

        private static string[] LetterPath(Record letter) => letter.S("second_edge").Length == 0 ?
            new[]{letter.S("edge")} : new[]{letter.S("edge"),letter.S("second_edge")};

        // Same physical corridor charge as TakeLot, including one courier
        // per return leg. Never reserve only the first half of a route.
        private long ReliefRoom(int day, SortedDictionary<string,long> room,
            IReadOnlyList<string> route, IReadOnlyList<string> back)
        {
            if (atlas!=null && route.Count!=0) return IsClosed(route[0],CloseAt(day)) ? 0 : room[route[0]];
            long capacity = SectionRoom(room,route,back);
            string Physical(string edge) => corridorEdges[edge][0];
            foreach (var group in route.Concat(back).GroupBy(Physical, StringComparer.Ordinal))
            {
                if (group.Any(edge => IsClosed(edge,CloseAt(day)))) return 0;
                long left = group.Min(edge => room[edge]) - back.Count(edge => Physical(edge) == group.Key);
                if (left < 0) return 0;
                int legs = route.Count(edge => Physical(edge) == group.Key);
                if (legs > 0) capacity = Math.Min(capacity,left/legs);
            }
            return capacity;
        }
    }
}
