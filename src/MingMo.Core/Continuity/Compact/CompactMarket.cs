using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private static bool CompactOrder(Record order) => order.S("compact_proposal").Length!=0;

        // A local desk may use just its own stamped receipt. The buyer need
        // not know if the other government has processed the confirmation.
        private bool CompactReceipt(WorldState w,int day,Record terms,string site,out string proof)
        {
            string side = terms.S("issuer_seat")==site ? "issuer" : "partner";
            long read = terms.N(side+"_recognized");
            proof = terms.S(side=="issuer" ? "reply" : "confirmation");
            return terms.S(side+"_seat")==site && read>0 && read<day && day<=terms.N("until") &&
                proof.Length>0 && terms.N(side+"_suspended_day")==0 && CurrentSeat(w,terms,side);
        }

        private void SeekCompactGrain(int day,WorldState w,DomainState plan,SortedDictionary<string,long> room)
        {
            if (!DailyCompacts) return;
            foreach (var p in WithPrefix(w.Domains[DayFrame],Compact))
            {
                var terms = p.Value;
                foreach (string side in new[]{"issuer","partner"})
                {
                    string buyer=terms.S(side+"_seat");
                    if (!CompactReceipt(w,day,terms,buyer,out string proof)) continue;
                    string other=terms.S(side=="issuer" ? "partner" : "issuer");
                    string seller=opening.Polities[other].Seat;
                    var book = plan.Rows[Pantry+buyer];
                    if (book.N("seek")==0 || book.N("budget")==0) continue;
                    // One supplemental inquiry per recognized agreement and
                    // direction. Neither a price nor an allocation is promised.
                    string used = "compact_asked/"+terms.S("proposal");
                    if (book.N(used)>0) continue;
                    foreach (var route in opening.Routes.Values.Where(r=>r.Origin==seller && r.Destination==buyer))
                    {
                        if (!route.Listed || plan.Rows.ContainsKey(GrainOrder+route.Id)) continue;
                        var row = GrainContact(route);
                        if (row==null || !RequestGrain(day,w,plan,room,route,row,book)) continue;
                        row.Text["compact_proposal"]=terms.S("proposal");
                        row.Text["compact_buyer_receipt"]=proof;
                        row.Numbers["compact_until"]=terms.N("until");
                        book.Numbers[used]=terms.N("until");
                        break;
                    }
                }
            }
        }

        private bool RequestGrain(int day,WorldState w,DomainState plan,SortedDictionary<string,long> room,
            RouteSpec route, Record row, Record book, Record superseded = null)
        {
            string buyer=route.Destination;
            string key=GrainOrder+route.Id;
            plan.Rows.TryGetValue(key,out var prior);
            if (prior != superseded || prior != null && !ReplaceableReply(day,prior))
                throw new InvalidOperationException("Cannot overwrite an outstanding grain claim");
            if (!SendGrainLetter(day, plan, room, row, row.S("back"), "inquiry")) return false;
            row.Numbers["inquiry_day"] = day;
            row.Numbers["food_need"] = book.N("seek");
            if (book.N("bridge_seek") > 0)
            {
                row.Numbers["urgent_need"] = book.N("seek");
                row.Numbers["food_need"] = GrainMarket.Demand(book,2L*(GrainDays(row,true)+1L+GrainDays(row,false))+1);
            }
            row.Numbers["local_need"] = w.Accounts[buyer].Need;
            row.Numbers["buying_budget"] = book.N("budget");
            row.Text["basis"] = Key("grain_inquiry",buyer,route.Origin,Number(day));
            plan.Rows[key]=row;
            book.Text["stage"] = "inquiry";
            return true;
        }

        private bool CompactAuthorized(WorldState w,int day,Record order,string side)
        {
            if (!CompactOrder(order)) return true;
            if (!w.Domains[DayFrame].Rows.TryGetValue(Compact+order.S("compact_proposal"),out var terms) ||
                !CompactReceipt(w,day,terms,order.S(side),out string proof)) return false;
            return proof==order.S("compact_"+side+"_receipt");
        }

        private void QuoteCompact(WorldState w,int day,Record order)
        {
            order.Text["quote"]=Key("compact_grain",order.S("seller"),order.S("buyer"),Number(day));
            order.Numbers["expires"]=Math.Min(order.N("expires"),order.N("compact_until"));
            if (w.Domains[DayFrame].Rows.TryGetValue(Compact+order.S("compact_proposal"),out var terms) &&
                CompactReceipt(w,day,terms,order.S("seller"),out string proof))
                order.Text["compact_seller_receipt"]=proof;
            else
            {
                // An unopened market can refuse the request, but cannot
                // publish its stock-dependent price through this channel.
                order.Numbers["offered"]=order.Numbers["unit_price"]=0;
                order.Numbers.Remove("market_valid_until");
                order.Text.Remove("channel");
                order.Text.Remove("market_controller");
                order.Text.Remove("market_collector");
            }
        }
    }
}
