using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // A seller's quotation, a borrower's request and a treasury's permission
        // have different issuers. A proposed flow alone is none of the three.
        private static Fact SingleDecision(DomainPlan plan,string topic,string subject,string basis,
            Func<Fact,bool> matches)
        {
            Fact found=null;
            foreach(var f in plan.Facts)
            {
                if(f.Topic!=topic || f.Subject!=subject || f.Basis!=basis || !matches(f))continue;
                if(found!=null)return null;
                found=f;
            }
            return found;
        }

        private static bool TermsCurrent(Observation terms,int day) => terms!=null &&
            terms.Status=="received" && PostCurrent(terms,day) &&
            (!IsPost(terms) || terms.Values.N("post_received_day")>=terms.Values.N("post_sent_day") &&
                terms.Values.N("post_readable_day")>terms.Values.N("post_received_day") &&
                terms.Values.N("post_readable_day")<=day);

        private bool BindCommitment(WorldState draft,Batch batch,DomainPlan plan,Claim claim,
            Dictionary<string,long> limits)
        {
            if(!UsesWorldDay)return true;
            var p=claim.Order;
            string account=claim.Payer,other=account==p.Destination?p.Origin:p.Destination;
            string source,actor;
            long ceiling;
            int day=batch.CutoffExclusive;
            if(p.Kind=="relief" || p.Kind=="investment")
            {
                string polity=account.Substring("treasury:".Length);
                actor="polity:"+polity;
                if(p.Kind=="relief")
                {
                    // The policy authorizes this recipient, not every route out
                    // of a treasury. Copies do not multiply the appropriation.
                    ceiling=batch.Policies.Where(x=>x.Kind==p.Kind && x.Region==other &&
                        x.Polity==polity && x.Purpose==p.Purpose && x.Basis==p.Basis &&
                        x.StartMonth<=batch.Month && batch.Month<=x.EndMonth)
                        .Select(x=>x.Limit).DefaultIfEmpty().Max();
                }
                else
                {
                    var proposal=SingleDecision(plan,"public_appropriation_proposed",other,p.Basis,
                        f=>f.S("polity")==polity && f.S("purpose")==p.Purpose);
                    ceiling=proposal?.N("amount")??0;
                }
                source=p.Basis;
            }
            else if(p.Kind=="trade" || p.Kind=="fiber_trade" || p.Kind=="loan")
            {
                bool merchant=opening.PrivateHolders.ContainsKey(account);
                actor=merchant ? account : ResidentSigner(reservedDay,account);
                if(actor=="")return false;
                if(p.Kind=="loan")
                {
                    var offer=draft.Domains["economy"].Rows["credit/offer/"+p.Basis];
                    source=offer.Refs[0];
                    if(!state.SignalPools.TryGetValue(source,out var request) || !TermsCurrent(request,day))return false;
                    var approval=SingleDecision(plan,"private_finance_authorized",other,source,
                        f=>f.S("claim")==p.Basis && f.S("purpose")==p.Purpose && f.S("lender")==account);
                    ceiling=Math.Min(approval?.N("limit")??0,Math.Min(offer.N("limit"),request.Values.N("limit")));
                    if(!CreditMandateOpen(batch,request,account,other,p.Purpose,claim.Silver))return false;
                }
                else
                {
                    source=p.Authorization;
                    if(!state.SignalPools.TryGetValue(source,out var quote) || !TermsCurrent(quote,day) ||
                       p.Purpose!="port_reinvestment" && p.Basis!=quote.BatchId)return false;
                    if(p.Kind=="fiber_trade")
                    {
                        var order=SingleDecision(plan,"fiber_purchase_requested",account,p.Basis,
                            f=>f.S("seller")==other && f.S("quote")==source && p.Purpose=="textile_input");
                        ceiling=order?.N("silver")??0;
                    }
                    else if(merchant)
                    {
                        var order=SingleDecision(plan,"merchant_procurement_authorized",account,source,
                            f=>f.S("supplier")==other && f.S("purpose")==p.Purpose);
                        ceiling=order==null?0:checked(order.N("price")*order.N("grain"));
                    }
                    else
                    {
                        var order=SingleDecision(plan,"aggregate_market_choice",account,p.Basis,
                            f=>f.S("partner")==other && f.S("quote")==source && f.S("mechanism")==p.Purpose);
                        ceiling=order==null?0:checked(order.N("unit_price")*order.N("requested_grain"));
                    }
                }
                // All new commitments draw on the same remaining account in
                // TakeLot. Known unpaid obligations survive a competing bid.
                claim.ProtectedCash=DueCash(draft,account,batch.Month);
            }
            else return true;

            long at=CloseAt(day);
            var authority=new Commitment(source,account,actor,other,p.Kind+"/"+p.Purpose,
                p.Basis,ceiling,at,at,at+1);
            if(!authority.Allows(at,claim.Payer,actor,other,p.Kind+"/"+p.Purpose,
                p.Basis,claim.Silver,ceiling))return false;
            // Different routes and copies of a decision share one allowance.
            Limit(claim,limits,Key("consent",account,other,p.Kind,p.Purpose,source),ceiling);
            claim.Consent=authority;
            return true;
        }

        private static void RecordConsent(Batch batch,Claim claim,long amount)
        {
            if(!claim.Consent.HasValue)return;
            var authority=claim.Consent.Value;
            var posted=new Fact {Topic="commitment_used",Subject=claim.Payer,Basis=claim.Identity};
            authority.Stamp(posted,CloseAt(batch.CutoffExclusive),amount);
            Journal(batch,posted);
        }
    }
}
