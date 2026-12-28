using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string FoodGrant = "food_relief", AidQuote = "food_relief_quote";
        private const string GrantBalance = "v5/food_relief_silver", AidStock = "v5/food_relief_grain";
        private const string IssuedToday = "v5/relief_issued_today", IssuedTotal = "v5/relief_issued_total";
        private const string GrantShare = "v5/food_grant/", Fund = "relief/";
        private static bool IsGrant(FlowPool p) => p.Kind == "relief" && p.Purpose == FoodGrant;
        private static bool IsReliefShipment(FlowPool p) =>
            p.Kind == "trade" && p.Authorization.StartsWith(AidQuote+"/", StringComparison.Ordinal);
        private static bool ReliefOrder(Record order) => order.S("purpose") == FoodGrant;

        // The source entries partition GrantBalance. Only the total is a stock.
        // Neither stock belongs to general capital, taxable sales or seed grain.
        private static void ReceiveGrant(Account holder, FlowPool pool)
        {
            Add(holder, GrantBalance, pool.Silver);
            Add(holder, GrantShare+pool.Id, pool.Silver);
        }

        private static bool ReceiveReliefGrain(WorldState draft, Account holder, FlowPool pool)
        {
            if (!IsReliefShipment(pool)) return false;
            var receipt = Orders(draft.Domains[DayFrame]).SingleOrDefault(o => o.S("goods") == pool.Id);
            if (receipt == null || !ReliefOrder(receipt) || receipt.S("stage") != "cargo" ||
                receipt.S("quote") != pool.Authorization || receipt.S("buyer") != pool.Destination ||
                receipt.N("held_grain") != pool.Grain || receipt.N("silver") != pool.Silver)
                throw new InvalidOperationException("Food shipment lacks signed relief custody");
            Add(holder, AidStock, pool.Grain);
            return true;
        }

        private static long PrepareReliefMeal(Account holder, RationPosting posting, long gap)
        {
            long stock = holder.N(AidStock);
            if (stock == 0 && holder.N(IssuedToday) == 0) return 0;
            long issue = Math.Min(stock, gap);
            posting.Quantities[AidStock] = stock-issue;
            posting.Quantities[IssuedToday] = issue;
            posting.Quantities[IssuedTotal] = checked(holder.N(IssuedTotal)+issue);
            return issue;
        }

        private static void ReliefCustody(Record total, Account holder)
        {
            long silver = holder.N(GrantBalance), grain = holder.N(AidStock);
            Add(total, "food_relief_silver", silver);
            Add(total, "food_relief_grain", grain);
            Add(total, "silver", silver);
            Add(total, "grain", grain);
        }

        private static bool ReadableGrant(WorldState closed, string buyer, string id, int day, out string receipt)
        {
            receipt = "";
            if (!closed.FlowPools.TryGetValue(id, out var pool) || !IsGrant(pool) ||
                pool.Id != id || pool.Silver <= 0 || pool.Destination != buyer || pool.Status != "settled") return false;
            string local = "region:"+buyer;
            receipt = Key("stat", Number(pool.SettledMonth), pool.Origin, local, "relief_arrived", FoodGrant);
            return closed.SignalPools.TryGetValue(receipt, out var letter) && letter.Id == receipt &&
                letter.Topic == "relief_arrived" && IsPost(letter) && TermsCurrent(letter,day) &&
                letter.Recipient == local && letter.Source == pool.Origin && letter.Values.Refs.Contains(id);
        }

        // Arrival puts money in custody. Spending requires the authentic
        // return addressed to this office. Newer returns do not replace the
        // authorization of an unspent earlier grant.
        private static void PlanReliefFunds(int day, WorldState closed, DomainState plan, string buyer)
        {
            var account = closed.Accounts[buyer];
            if (account.N(GrantBalance) == 0) return;
            var fund = plan.Row(Fund+buyer);
            foreach (var share in account.Numbers.Where(p => p.Key.StartsWith(GrantShare, StringComparison.Ordinal)))
            {
                if (!ReadableGrant(closed, buyer, share.Key.Substring(GrantShare.Length), day, out var note)) continue;
                fund.Numbers[share.Key] = share.Value;
                if (!fund.Refs.Contains(note)) fund.Refs.Add(note);
                Add(fund, "available", share.Value);
            }
        }

        // Sign an exact split, in the order of the authoritative account keys.
        // A reference in a proposed purse is not evidence of readable money.
        private const string GrantPart = "authority/part/";
        private bool SignGrantParts(int day,Account holder,Record fund,Record receipt,long charge)
        {
            long balance=fund.N("available");
            if(charge<=0 || charge>balance || balance>holder.N(GrantBalance))return false;
            foreach(var share in fund.Numbers)
            {
                if(!share.Key.StartsWith(GrantShare,StringComparison.Ordinal) || share.Value==0)continue;
                string id=share.Key.Substring(GrantShare.Length);
                if(share.Value<0 || share.Value>balance || share.Value>holder.N(share.Key) ||
                   !ReadableGrant(state,holder.Id,id,day,out string note) || !fund.Refs.Contains(note) ||
                   holder.N(share.Key)>state.FlowPools[id].Silver)return false;
                balance-=share.Value;
                if(charge==0)continue;
                long take=Math.Min(charge,share.Value);
                receipt.Numbers[GrantPart+share.Key]=take;
                if(!receipt.Refs.Contains(note))receipt.Refs.Add(note);
                charge-=take;
            }
            return balance==0 && charge==0;
        }

        private static void ReserveRelief(Record fund,Record order,Record receipt,long charge)
        {
            Add(fund,"available",-charge);
            foreach(var part in receipt.Numbers.Where(p=>p.Key.StartsWith(GrantPart,StringComparison.Ordinal)))
            {
                string key=part.Key.Substring(GrantPart.Length);
                if(part.Value<=0 || part.Value>charge || part.Value>fund.N(key))
                    throw new InvalidOperationException("Food order exceeds received authority");
                order.Numbers[key]=part.Value;
                Add(fund,key,-part.Value);
                charge-=part.Value;
            }
            if(charge!=0)throw new InvalidOperationException("Food order missing grant allocation");
        }

        // Several grants can cover one purchase. Equal totals do not permit
        // changing grants in escrow, which would also misdirect a later refund.
        private bool ConfirmGrantParts(int day,Account holder,Record order,Record receipt,long charge)
        {
            int parts=0;
            var proofs=new HashSet<string>(StringComparer.Ordinal);
            foreach(var share in order.Numbers.Where(p=>p.Key.StartsWith(GrantShare,StringComparison.Ordinal)))
            {
                string id=share.Key.Substring(GrantShare.Length);
                if(share.Value<=0 || share.Value>charge || share.Value>holder.N(share.Key) ||
                    receipt.N(GrantPart+share.Key)!=share.Value ||
                    !ReadableGrant(state,holder.Id,id,day,out string note) || !receipt.Refs.Contains(note))
                    return false;
                proofs.Add(note);
                parts++;
                charge-=share.Value;
            }
            return charge==0 && proofs.Count==receipt.Refs.Count &&
                parts==receipt.Numbers.Keys.Count(k=>k.StartsWith(GrantPart,StringComparison.Ordinal));
        }

        private static void MoveRelief(Account holder, Record order, long amount, bool refund)
        {
            if (amount <= 0 || (!refund && amount > holder.N(GrantBalance)))
                throw new InvalidOperationException("Invalid grant transfer");
            Add(holder, GrantBalance, refund ? amount : -amount);
            foreach (var share in order.Numbers.Where(p => p.Key.StartsWith(GrantShare, StringComparison.Ordinal)))
            {
                long take = Math.Min(share.Value, amount);
                Add(holder, share.Key, refund ? take : -take);
                if (holder.N(share.Key) < 0) throw new InvalidOperationException("Grant already spent");
                if (holder.N(share.Key) == 0) holder.Numbers.Remove(share.Key);
                amount -= take;
                if (amount == 0) return;
            }
            throw new InvalidOperationException("Unattributed grant transfer");
        }

        private void ReadReliefBalances(DomainState view)
        {
            foreach (string region in opening.Regions.Keys)
            {
                var a = state.Accounts[region];
                if (!a.Numbers.ContainsKey(GrantBalance)) continue;
                var row = view.Row(Fund+region);
                row.Numbers["silver"] = a.N(GrantBalance);
                row.Numbers["grain"] = a.N(AidStock);
                row.Numbers["issued_total"] = a.N(IssuedTotal);
                row.Numbers["issue_day"] = a.N(RationDay);
                row.Numbers["issued"] = a.N(IssuedToday);
            }
        }

        private void ReadReliefTime(DomainState view)
        {
            ReadReliefBalances(view);
            foreach (string region in opening.Regions.Keys)
                if (view.Rows.ContainsKey(Fund+region)) PlanReliefFunds(OpenDayPhase==0?Day:OpenDayPhase,state,view,region);
            foreach (var order in Orders(LatestClose.Domains[DayFrame]).Where(ReliefOrder))
            {
                string ticket = "route/granary/"+order.S("out");
                var row = view.Row(ticket);
                row.Text["purpose"] = FoodGrant;
                row.Text["via"] = order.S("via");
                if (row.S("stage").Length > 0) continue;
                row.Text["stage"] = order.S("stage");
                row.Text["buyer"] = order.S("buyer");
                row.Text["seller"] = order.S("seller");
                row.Numbers["escrow"] = order.N("escrow");
            }
        }

        private void ValidateRelief()
        {
            var orders = Orders(state.Domains[DayFrame]).Where(ReliefOrder).ToLookup(o => o.S("buyer"),StringComparer.Ordinal);
            var sent = state.FlowPools.Values.Where(IsReliefShipment).ToLookup(f => f.Destination,StringComparer.Ordinal);
            var grants = state.FlowPools.Values.Where(f => IsGrant(f) && f.Status=="settled")
                .ToLookup(f => f.Destination,StringComparer.Ordinal);
            foreach (string region in opening.Regions.Keys)
            {
                var a = state.Accounts[region];
                long balance = 0;
                foreach (var item in a.Numbers.Where(p => p.Key.StartsWith(GrantShare, StringComparison.Ordinal)))
                {
                    if (!state.FlowPools.TryGetValue(item.Key.Substring(GrantShare.Length), out var p) ||
                        !IsGrant(p) || p.Destination != region || p.Status != "settled" ||
                        item.Value <= 0 || item.Value > p.Silver)
                        throw new InvalidDataException("Invalid relief appropriation");
                    balance = checked(balance+item.Value);
                }
                foreach (var order in orders[region])
                    foreach (var part in order.Numbers.Where(p => p.Key.StartsWith(GrantShare,StringComparison.Ordinal)))
                        if (part.Value <= 0 || !ReadableGrant(state,region,part.Key.Substring(GrantShare.Length),
                                checked((int)order.N("ordered_day")),out _))
                            throw new InvalidDataException("Invalid food order authority");
                long escrow = orders[region].Sum(o => o.N("escrow"));
                if (grants[region].Sum(p => p.Silver) != checked(balance+escrow+sent[region].Sum(p => p.Silver)) ||
                    sent[region].Where(p => p.Status=="settled").Sum(p => p.Grain) != checked(a.N(AidStock)+a.N(IssuedTotal)))
                    throw new InvalidDataException("Unreconciled relief delivery");
                if (a.N(GrantBalance) != balance || a.N(AidStock) < 0 || a.N(IssuedToday) < 0 ||
                    a.N(IssuedToday) > a.N(RationUsed) || a.N(IssuedTotal) < a.N(IssuedToday))
                    throw new InvalidDataException("Invalid relief custody");
            }
        }
    }
}
