using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Foreign = MingMo.Core.Continuity.ForeignMarket;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private bool foreignEnabled;

        private void OpenForeign(DomainState frame)
        {
            foreignEnabled = Foreign.Open(options,opening,frame);
            if (foreignEnabled && !rules.ContainsKey("nonfarm"))
                throw new ArgumentException("Boundary trade requires the textile ledger");
        }

        private void PlanForeign(int day, WorldState closed, DomainState plan, SortedDictionary<string,long> room)
        {
            if (!foreignEnabled) return;
            foreach (var p in WithPrefix(closed.Domains[DayFrame],Foreign.Prefix))
                plan.Rows.Add(p.Key,EnvironmentRules.CloneRecord(p.Value));

            var desk = plan.Rows[Foreign.Desk];
            foreach (var bill in TradeRows(plan,Foreign.Order).ToArray())
                AdvanceForeign(day,plan,room,desk,bill);
            if (day<desk.N("first_day") || desk.S("pending")!="" || desk.N("received")>=desk.N("units")) return;

            var cash = plan.Rows["local/"+desk.S("buyer")];
            var candidates = Foreign.Candidates(desk,cash.N("available_cash"),TradeRows(plan,Foreign.Quote));
            foreach (var quote in candidates)
            {
                if (!CanDispatch(BookingAt(day,MarketIssue),room,quote.S("out"))) continue;
                long amount = quote.N("total");
                long free = Math.Min(cash.N("available_cash"),desk.N("budget")-desk.N("spent"));
                string id = Foreign.Order+Number(checked(desk.N("attempts")+1));
                if (!ApproveLocal(plan,day,MarketIssue,desk.S("buyer"),quote.S("partner"),
                    "foreign_order",id,amount,free,desk))
                {
                    desk.Numbers["no_signer_day"]=day;
                    return;
                }
                var bill = EnvironmentRules.CloneRecord(quote);
                if (!SendForeign(day,plan,room,bill,"order","out"))
                    throw new InvalidOperationException("Authorized foreign order lost its courier");
                Add(cash,"available_cash",-amount);
                Add(desk,"attempts",1);
                bill.Text["version"]=desk.Text["pending"]=id;
                bill.Text["buyer"]=desk.S("buyer");
                bill.Text["previous"]=desk.S("last_read");
                bill.Numbers["ordered_day"]=day;
                bill.Numbers["escrow"]=amount;
                if (desk.S("last_result")!="" && desk.S("last_result")!="ship")
                    bill.Numbers["cost_change"]=amount-desk.N("last_cost");
                plan.Rows.Add(id,bill);
                return;
            }
        }

        private bool SendForeign(int day,DomainState plan,SortedDictionary<string,long> room,
            Record bill,string stage,string direction)
        {
            string edge=bill.S(direction);
            if (!StartTradeLeg(day,plan,room,bill,edge)) return false;
            bill.Text["stage"]=stage;
            bill.Numbers[stage+"_sent_day"]=day;
            return true;
        }

        private void AdvanceForeign(int day,DomainState plan,SortedDictionary<string,long> room,Record desk,Record bill)
        {
            string partner=bill.S("partner"), stage=bill.S("stage");
            var depot=plan.Rows[Foreign.Depot+partner];
            if (bill.N("remaining")>0)
            {
                string kind=stage=="remit"?"money":stage=="reply" && bill.N("cargo")==1?"goods":"post";
                if (!TravelTradeLeg(day,plan,bill,kind)) return;
                bill.Numbers[stage+"_arrived_at"]=bill.N("leg_arrived_at");
                bill.Numbers[stage+"_received_day"]=day;
                if (stage=="order") bill.Text["stage"]="decide";
                else if (stage=="reply")
                {
                    bill.Text["stage"]="read";
                    if (bill.S("decision")=="ship")
                    {
                        bill.Numbers["accepted_day"]=day;
                        bill.Numbers["cargo"]=0;
                    }
                    else
                    {
                        bill.Numbers["refund"]=bill.N("escrow");
                        bill.Numbers["escrow"]=0;
                    }
                }
                else if (stage=="remit")
                {
                    bill.Text["stage"]="paid";
                    bill.Numbers["paid_day"]=day;
                    bill.Numbers["paid"]=bill.N("escrow");
                    bill.Numbers["escrow"]=0;
                    Add(depot,"outstanding",-bill.N("paid"));
                    Add(depot,"received",bill.N("ask"));
                    Add(depot,"freight",bill.N("fee"));
                }
                else throw new InvalidOperationException("Unknown boundary shipment");
                return;
            }
            // Decisions use the last close. A newly arrived bag is still
            // sealed today. A delayed reply retains its earmarked piece.
            if (stage=="decide")
            {
                string decision=bill.Text["decision"]=Foreign.Decide(depot,bill);
                bill.Numbers["decided_day"]=day;
                if (decision=="ship" || decision=="local")
                {
                    Add(depot,"stock",-1);
                    if (decision=="local") Add(depot,"allocated",1);
                    else
                    {
                        if (bill.S("displaced")!="") Add(depot,"displaced",1);
                        Add(depot,"outstanding",bill.N("total"));
                        bill.Numbers["cargo"]=1;
                    }
                }
                stage=bill.Text["stage"]="reply_due";
            }
            if (stage=="reply_due") SendForeign(day,plan,room,bill,"reply","back");
            if (stage=="read")
            {
                if (desk.S("pending")!=bill.S("version")) throw new InvalidOperationException("Unmatched reply");
                desk.Text["last_result"]=bill.S("decision");
                desk.Text["last_read"]=bill.S("version");
                desk.Numbers["last_cost"]=bill.N("total");
                desk.Numbers["read_day"]=bill.Numbers["read_day"]=day;
                if (bill.S("decision")!="ship")
                {
                    desk.Numbers["declined/"+partner]=day;
                    desk.Text.Remove("pending");
                    bill.Text["stage"]="declined";
                    return;
                }
                Add(desk,"received",1);
                Add(desk,"spent",bill.N("total"));
                stage=bill.Text["stage"]="remit_due";
            }
            if (stage=="remit_due" && SendForeign(day,plan,room,bill,"remit","out"))
                desk.Text.Remove("pending");
        }

        private void ApplyForeign(int day, DomainState plan)
        {
            foreach (var bill in TradeRows(plan,Foreign.Order))
            {
                if (bill.N("ordered_day")!=day) continue;
                if (!ConfirmLocal(plan.Rows[Foreign.Desk],day,MarketIssue,bill.S("buyer"),bill.S("partner"),
                    "foreign_order",bill.S("version"),bill.N("escrow")))
                    throw new InvalidOperationException("Unmatched foreign authorization");
                HoldTradeCash(state.Accounts[bill.S("buyer")],bill.N("escrow"));
            }
        }

        private void DeliverForeign(int day, DomainState frame)
        {
            if (!foreignEnabled) return;
            void Credit(string id,long amount)
            {
                var account=state.Accounts[id];
                account.Silver=checked(account.Silver+amount);
            }
            foreach (var bill in TradeRows(frame,Foreign.Order).ToArray())
            {
                string buyer=bill.S("buyer"), partner=bill.S("partner"), station=bill.S("station");
                if (bill.N("reply_received_day")==day && bill.N("refund")>0)
                    Credit(buyer,bill.N("refund"));
                // An assignment to the station's own clothing pool competes
                // with the export. Either transfer moves the same piece once.
                bool local=bill.N("decided_day")==day && bill.S("decision")=="local";
                if (local || bill.N("accepted_day")==day)
                {
                    state.Domains["nonfarm"]=WorldSave.Copy(state.Domains["nonfarm"]);
                    PostTradeCloth(local?station:buyer,"coarse",1);
                    if (local) continue;
                    var purchase=frame.Row(TradeUse+bill.S("version"));
                    purchase.Text["grade"]="coarse";
                    purchase.Text["buyer"]=buyer;
                    purchase.Text["seller"]=partner;
                    purchase.Text["version"]=bill.S("version");
                    purchase.Numbers["accepted_day"]=day;
                    purchase.Numbers["departed_day"]=bill.N("reply_sent_day");
                    purchase.Numbers["ordered_day"]=bill.N("ordered_day");
                    purchase.Numbers["fee"]=bill.N("fee");
                    purchase.Numbers["total"]=bill.N("total");
                    Add(frame.Row(TradeBook+buyer),"total_accepted",1);
                }
                if (bill.N("paid_day")==day)
                {
                    Credit(partner,bill.N("ask"));
                    Credit(station,bill.N("fee"));
                    frame.Rows[TradeUse+bill.S("version")].Numbers["paid_day"]=day;
                }
            }
        }

        private void ForeignCustody(Record total)
        {
            if (!foreignEnabled) return;
            var frame=state.Domains[DayFrame];
            long held=TradeRows(frame,Foreign.Order).Sum(x=>x.N("escrow"));
            if (secondInDay>=MarketIssue)
                held+=TradeRows(reservedDay,Foreign.Order).Where(x=>x.N("ordered_day")==OpenDayPhase).Sum(x=>x.N("escrow"));
            Add(total,"silver",held);
            Add(total,"foreign_escrow",held);
            Add(total,"cloth",TradeRows(frame,Foreign.Depot).Sum(x=>x.N("stock")));
            Add(total,"cloth",TradeRows(frame,Foreign.Order).Sum(x=>x.N("cargo")));
        }

        // Research projection of the same active leg. The buyer's desk is
        // updated only by a readable response, never from this network view.
        private void ReadForeignTime(DomainState view)
        {
            if (!foreignEnabled) return;
            foreach (var p in WithPrefix(LatestClose.Domains[DayFrame],Foreign.Order))
            {
                var bill=p.Value;
                if (bill.N("remaining")<=0) continue;
                string edge=bill.S("edge");
                var leg=view.Row("route/"+p.Key);
                DescribePassage(leg,Position(edge,CloseAt(bill.N("leg_start_day")),ElapsedSeconds,ClockTicket(bill)));
                leg.Text["route"]=edge;
                leg.Text["origin"]=opening.Routes[edge].Origin;
                leg.Text["destination"]=opening.Routes[edge].Destination;
                leg.Text["kind"]="boundary_"+(bill.N("cargo")==1?"cloth":bill.S("stage"));
                leg.Text["stage"]=bill.S("stage");
                leg.Numbers["load"]=1;
            }
        }

        private void ValidateForeign(DomainState frame)
        {
            if (!foreignEnabled) return;
            var initial=new DomainState();
            Foreign.Open(options,opening,initial);
            foreach (var quote in WithPrefix(initial,Foreign.Quote))
            {
                string partner=quote.Value.S("partner");
                var depot=frame.Rows[Foreign.Depot+partner];
                var bills=TradeRows(frame,Foreign.Order).Where(x=>x.S("partner")==partner).ToArray();
                var shipped=bills.Where(x=>x.S("decision")=="ship").ToArray();
                long allocated=bills.LongCount(x=>x.S("decision")=="local");
                if (depot.N("stock")<0 || depot.N("allocated")!=allocated ||
                    initial.Rows[Foreign.Depot+partner].N("stock")!=depot.N("stock")+allocated+shipped.Length ||
                    depot.N("outstanding")!=shipped.Where(x=>x.N("paid_day")==0).Sum(x=>x.N("total")) ||
                    depot.N("received")!=shipped.Where(x=>x.N("paid_day")>0).Sum(x=>x.N("ask")) ||
                    depot.N("freight")!=shipped.Where(x=>x.N("paid_day")>0).Sum(x=>x.N("fee")))
                    throw new InvalidDataException("Unbalanced boundary consignment");
                foreach (var bill in bills)
                {
                    if (quote.Value.Numbers.Any(x=>bill.N(x.Key)!=x.Value) ||
                        quote.Value.Text.Any(x=>bill.S(x.Key)!=x.Value) ||
                        bill.N("escrow")+bill.N("refund")+bill.N("paid")!=bill.N("total") ||
                        bill.N("cargo")!=(bill.S("decision")=="ship" && bill.N("accepted_day")==0?1:0) ||
                        bill.N("read_day")>0 && bill.N("read_day")!=bill.N("reply_received_day")+1)
                        throw new InvalidDataException("Invalid boundary invoice");
                    foreach (string stage in new[]{"order","reply","remit"})
                    {
                        long sent=bill.N(stage+"_sent_day"), end=bill.N(stage+"_received_day");
                        if (sent==0) continue;
                        var pos=Position(bill.S(stage=="reply"?"back":"out"),CloseAt(sent),CloseAt(end==0?state.Day:end),bill);
                        if (pos.Arrival!=bill.N(stage+"_arrived_at") || end>state.Day || sent>state.Day ||
                            end>0 && DaysRequired(pos.Arrival)!=end)
                            throw new InvalidDataException("Invalid boundary crossing");
                    }
                }
            }
        }
    }
}
