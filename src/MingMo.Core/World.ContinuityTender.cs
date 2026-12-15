using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.Continuity;
using static MingMo.Core.Continuity.TenderTerms;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private bool tenderEnabled;

        private void OpenTender(DomainState frame)
        {
            foreach (var p in options.Parameters.Where(x=>x.Key.StartsWith(TenderTerms.Input,StringComparison.Ordinal)))
            {
                tenderEnabled=true;
                var r=p.Value;
                string key=p.Key.Substring(3);
                if (key.StartsWith(TenderTerms.Lot,StringComparison.Ordinal) && key.Length>TenderTerms.Lot.Length &&
                    LotValid(r) && opening.Regions.ContainsKey(r.S("owner")))
                {
                    // Private capital, wages and repair escrow have already
                    // been carved out. Split only the remaining own silver.
                    var a=state.Accounts[r.S("owner")];
                    if (r.N("face")>UntaggedCapital(a)-DueCash(state,a.Id,1))
                        throw new ArgumentException("Unfunded tender lot "+p.Key);
                    a.Silver-=r.N("face");
                    a.Numbers.Add(key,r.N("units"));
                    var lot=frame.Rows[key]=EnvironmentRules.CloneRecord(r);
                    lot.Text["holder"]=a.Id;
                    lot.Text["state"]="held";
                    lot.Refs.Add(p.Key);
                }
                else if (key.StartsWith(Counter,StringComparison.Ordinal) && CounterValid(r) &&
                    PortMerchant(r.S("merchant")) && Counter+state.Accounts[r.S("merchant")].Location==key)
                {
                    var counter=frame.Rows[key]=EnvironmentRules.CloneRecord(r);
                    counter.Text["state"]="authorized";
                    counter.Text["region"]=key.Substring(Counter.Length);
                    counter.Refs.Add(p.Key);
                }
                else throw new ArgumentException("Invalid tender declaration "+p.Key);
            }
        }

        private long DealerCash(WorldState w,string merchant)
        {
            var a=w.Accounts[merchant];
            string policy=opening.Regions[a.Location].S("port_merchant_policy","turnover");
            long reserve=Economy.PortReserve(opening.PrivateHolders[merchant],policy);
            long available=Math.Max(0,UntaggedCapital(a)-DueCash(w,merchant,w.Month+1));
            return Math.Max(0,available-reserve);
        }

        // A permission to post a local tariff is not a promise of payment.
        // The merchant alone reads its balance. No other region can use the
        // notice, even with an established long-distance market contact.
        private Record PlanCounter(int day,WorldState w,Record prior)
        {
            var counter=EnvironmentRules.CloneRecord(prior);
            string site=counter.S("region");
            var j=w.Jurisdictions[site];
            if (day>counter.N("until")) counter.Text["state"]="expired";
            else if (day>=counter.N("from"))
            {
                bool publicMarket=DailyGrainMarket && GrainRule("port_markets_enabled") &&
                    w.Domains["polities"].Rows["cabinet/"+j.Controller].N("active")==1;
                if (!publicMarket || counter.N("posted_day")>0 &&
                    (counter.S("controller")!=j.Controller || counter.N("tenure")!=j.ControllerSince))
                    counter.Text["state"]="suspended";
                else if (counter.N("posted_day")==0)
                {
                    if (counter.N("fee")==0) counter.Text["state"]="declined";
                    else if (DealerCash(w,counter.S("merchant"))==0) counter.Text["state"]="no_cash";
                    else
                    {
                        counter.Text["state"]="posted";
                        counter.Text["controller"]=j.Controller;
                        counter.Numbers["tenure"]=j.ControllerSince;
                        counter.Numbers["posted_day"]=day;
                        counter.Numbers["posted_at"]=CloseAt(day-1);
                        counter.Numbers["received_at"]=CloseAt(day);
                        counter.Numbers["readable_day"]=day+(long)LocalHandoverDays;
                    }
                }
            }
            return counter;
        }

        private void PlanTenderDay(int day,WorldState w,DomainState plan)
        {
            if (!tenderEnabled) return;
            var prior=w.Domains[DayFrame];
            foreach (var p in WithPrefix(prior,Counter)) plan.Rows[p.Key]=PlanCounter(day,w,p.Value);
            // At most one pending presentation per counter. A second lot
            // may be considered only after the actual shortfall is updated.
            var busy=new HashSet<string>(StringComparer.Ordinal);
            foreach (var p in WithPrefix(prior,TenderTerms.Lot).OrderBy(x=>x.Value.S("state")=="held"?1:0))
            {
                var row=plan.Rows[p.Key]=EnvironmentRules.CloneRecord(p.Value);
                string site=row.S("owner");
                var n=row.Numbers;
                n["workers"]=n["worked_today"]=n["stopped_today"]=0;
                if (row.S("state")!="held" && row.S("state")!="presented" && row.S("state")!="quoted") continue;
                if (!plan.Rows.TryGetValue(Counter+site,out var tariff) || busy.Contains(site)) continue;
                if (tariff.S("state")!="posted" || tariff.N("readable_day")>day)
                {
                    if (row.S("state")!="held") row.Text["state"]=tariff.S("state");
                    continue;
                }
                // The holder sees its own funded instalments. Neither the
                // dealer nor the end creditor can inspect other obligations.
                var due=WithPrefix(plan,DebtLine).Where(x=>x.Value.S("from")==site && x.Value.S("state")=="short_funds")
                    .OrderBy(x=>x.Value.N("due_day")).FirstOrDefault();
                if (due.Value==null || row.S("claim").Length>0 && row.S("claim")!=due.Key)
                {
                    if (row.S("state")!="held") row.Text["state"]="withdrawn";
                    continue;
                }
                if (tariff.S("medium")!=row.S("medium")) { row.Text["state"]="not_accepted"; continue; }
                busy.Add(site);
                if (row.S("state")=="held")
                {
                    row.Text["claim"]=due.Key;
                    row.Text["merchant"]=tariff.S("merchant");
                    row.Text["state"]="presented";
                    n["presented_day"]=day;
                    n["presented_at"]=CloseAt(day);
                    n["short_at_request"]=due.Value.N("silver")-due.Value.N("funded");
                    row.Refs.Add(Counter+site);
                    row.Refs.Add(due.Key);
                }
                else if (row.S("state")=="presented")
                    InspectTender(day,w,plan.Rows["local/"+site],row,tariff);
                else if (row.N("net")<row.N("minimum")) row.Text["state"]="holder_declined";
                else if (day%30!=0)
                {
                    n["available_at_payment"]=DealerCash(w,row.S("merchant"));
                    if (row.N("net")>n["available_at_payment"]) row.Text["state"]="dealer_short";
                    else
                    {
                        row.Text["state"]="exchanged";
                        row.Text["holder"]=row.S("merchant");
                        n["paid_day"]=day;
                        n["paid_at"]=CloseAt(day-1)+WorkClose;
                        n["paid_silver"]=n["net"];
                        n["fee_retained"]=n["quoted_fee"];
                    }
                }
            }
        }

        private void InspectTender(int day,WorldState w,Record local,Record row,Record tariff)
        {
            long spare=Continuity.HouseholdShifts.Left(local);
            if (spare<=0) return;
            var n=row.Numbers;
            n["workers"]=local.Numbers["tender_workers"]=1;
            // One private shift per sealed lot. Reserved effort excludes
            // other production. A hold leaves the assay unfinished.
            long available=WorkLength-local.N("weather_industry_lost");
            n["stopped_today"]=WorkLength-available;
            n["worked_today"]=Math.Min(available,WorkLength-row.N("worked"));
            Add(row,"worked",n["worked_today"]);
            if (n["worked"]==WorkLength)
            {
                n["assayed_at"]=CloseAt(day-1)+WorkClose;
                n["dealer_available"]=DealerCash(w,row.S("merchant"));
                Assay(row,tariff,day,n["dealer_available"]);
            }
        }
    }
}
