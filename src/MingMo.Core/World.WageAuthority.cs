using System;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // A posting recruits applicants. The first restriction on the shop's
        // money is the escrow, before selection, work, payment or release.
        private bool ApproveWageDeposit(WageReservation job,Account shop,int day,long free)
        {
            var offer=job.Offer;
            if(day!=job.Month*30L || shop.Id!=job.Region || !CanSignToday(reservedDay,shop.Id))return false;
            foreach(var part in job.Funds)
            {
                if(part.Key=="capital/"+offer.Basis)continue; // already bounded by UntaggedCapital
                var receipt=state.SignalPools[part.Key];
                var terms=receipt.Values;
                if(receipt.Id!=part.Key || receipt.SourceMonth<1 || receipt.ReceivedMonth<=receipt.SourceMonth ||
                   IsPost(receipt) && (terms.N("post_readable_day")<=0 || terms.N("post_readable_day")>day) ||
                   part.Value>checked(shop.N(CottonIncome+part.Key)+shop.N(GeneralIncome+part.Key)))return false;
                // Several payments can share one advice. Do not substitute
                // another buyer's payment or count a duplicated reference.
                long backing=0;
                foreach(string id in terms.Refs.Distinct(StringComparer.Ordinal))
                    if(state.FlowPools.TryGetValue(id,out var payment) && payment.Id==id &&
                       payment.Kind=="payment" && payment.Status=="settled" && payment.Destination==shop.Id &&
                       payment.Origin==terms.S("destination") && payment.Silver>0 &&
                       (receipt.Topic=="fiber_paid"?payment.UnderlyingFiber:payment.UnderlyingGrain)>0)
                        backing=checked(backing+payment.Silver);
                if(backing<terms.N("silver"))return false;
            }
            Participant(reservedDay,shop.Id,"steward",1,day);
            string steward=AuthorizedSteward(reservedDay,shop.Id);
            long at=CloseAt(day);
            var authority=new Commitment(offer.Basis,shop.Id,steward,offer.S("group"),offer.S("task"),
                offer.Basis,job.ReservedSilver,at,at,at+1);
            if(!authority.Allows(at,job.Region,steward,WageGroup,WageTask,offer.Basis,job.ReservedSilver,free))
                return false;
            job.Deposit=authority;
            return true;
        }

        private Commitment? GroupPurchase(Batch batch,DomainPlan natural,Fact bid,Fact offer,Observation quote,
            Fact pay,Account seller,Account wallet,Account prior,long amount)
        {
            string site=seller.Id,holder=WageHolder(site);
            int day=batch.CutoffExclusive,month=batch.Month;
            var terms=quote.Values;
            const string purpose="synthetic_precautionary_reserve_not_claimed_group_hunger";
            if(wallet.Id!=holder || wallet.Location!=site || prior.Id!=holder || prior.Location!=site ||
               bid.S("purpose")!=purpose || bid.Subject!=site || offer.Subject!=site ||
               offer.S("buyer")!=holder || bid.N("wage_month")!=pay.N("as_of") ||
               pay.S("employer")!=site || pay.S("worker_group")!=WageGroup || pay.S("task")!=WageTask ||
               !WageGroupCustody.FoodQuote(quote,site,holder,WorkerFoodInbox(site),month) ||
               !TermsCurrent(quote,day) || bid.N("max_unit_price")!=terms.N("unit_price") ||
               !state.Known.TryGetValue(PostKey(quote),out var known) || WorldSave.Digest(known)!=WorldSave.Digest(quote) ||
               !state.Batches.TryGetValue(quote.SourceMonth,out var source) || source.Id!=quote.BatchId ||
               !source.Facts.TryGetValue("economy",out var offers) || terms.Refs.Count!=1 ||
               !offers.Any(f=>f.Topic==quote.Topic && f.Subject==site && f.Basis==terms.Refs[0] &&
                    f.S("buyer")==holder && f.S("seller")==site && f.N("unit_price")==terms.N("unit_price") &&
                    f.N("grain")==terms.N("grain") && f.N("valid_until")==terms.N("valid_until")))return null;

            // The regional envelope grants access to this buyer only. In
            // direct delivery mode the holder must also have selected the bid.
            var choice=SingleDecision(natural,"worker_food_choice",site,"worker-food-choice/"+site+"/"+Number(month),
                f=>f.S("buyer")==holder && f.S("worker_group")==WageGroup && f.N("as_of")==month &&
                    f.S("choice")=="limited_next_period_reserve" && f.S("wage_basis")==pay.Basis &&
                    f.N("risk_month")==bid.N("risk_month") && f.Refs.Contains(quote.Id) && f.Refs.Contains(pay.Basis));
            if(choice==null || bid.Basis!="worker-food-bid/"+site+"/"+Number(month) ||
               bid.N("grain")!=1 || choice.N("requested_grain")!=1)return null;
            string mandate=choice.Basis;
            if(WorkerGroupDelivery)
            {
                var decision=SingleDecision(natural,"wage_group_food_decision",site,
                    Key("wage-group-decision",holder,Number(month)),f=>f.S("holder")==holder &&
                    f.S("action")=="request_wage_group_food" && f.S("approach")=="own_wage_holder" &&
                    f.S("intent")==bid.S("group_intent") && f.N("units_requested")==1 &&
                    f.N("settlement_day")==day && f.Refs.Contains(quote.Id) && f.Refs.Contains(pay.Basis));
                if(decision==null || bid.S("business_key")!=bid.Basis ||
                   !state.Batches.TryGetValue(state.Month,out var closed) ||
                   decision.N("read_day")!=(UsesDailyWagePayment?state.Day:closed.CutoffExclusive) ||
                   decision.S("read_commit")!=(UsesDailyWagePayment?ClosedDayReference():closed.Id) ||
                   UsesDailyWagePayment && !decision.Refs.Contains(WagePaymentMailId(pay)))return null;
                mandate=decision.S("intent");
            }
            var holding=WageGroupCustody.ReadHolding(site,month,seller,prior,true);
            long available=Math.Min(holding.SpendableSilver,wallet.Silver-wallet.WorkingCapital);
            long remaining=wallet.N(WageGroupCustody.Unspent);
            if(wallet.S("last_wage_basis")==pay.Basis)available=Math.Min(available,remaining);
            else available=Math.Min(available,wallet.Silver-remaining); // protect today's new payroll
            long at=CloseAt(day);
            var authority=new Commitment(mandate,holder,holder,site,purpose,bid.Basis,
                terms.N("unit_price"),at,at,at+1);
            if(!authority.Allows(at,wallet.Id,choice.S("buyer"),offer.S("seller"),bid.S("purpose"),bid.Basis,
                amount,available))return null;
            return authority;
        }

        // Only the paid share can spend. Neither an invitation, the aggregate
        // migration ticket nor a copied quote in another wallet is a receipt.
        private bool ApproveTrialPurchase(Account wallet,Account seller,Record order,int day)
        {
            long work=wallet.N("day");
            if(work<=0 || work>=day || !state.Batches.TryGetValue((int)(work/30),out var original) ||
               original.CutoffExclusive!=work || !original.Facts.TryGetValue("employment_agreement",out var grants) ||
               !original.Facts.TryGetValue("settlement",out var wages) ||
               !state.Batches.TryGetValue((day-1)/30,out var last) || last.CutoffExclusive!=day-1 ||
               !last.Facts.TryGetValue("settlement",out var sales))return false;
            var grant=grants.SingleOrDefault(f=>f.Basis==wallet.S("agreement"));
            if(grant==null || !ValidGrant(state,grant) || !MatchesGrant(wallet,grant,BeneficiaryId(grant)) ||
               grant.S("recipient")!=wallet.Id)return false;
            var paid=wages.SingleOrDefault(f=>f.Topic=="employment_installment" && f.Basis==wallet.S("received_in_person"));
            var quote=sales.SingleOrDefault(f=>f.Topic=="employment_food_quote" && f.Basis==wallet.S("food_quote"));
            if(paid==null || paid.S("knowledge")!="received_in_person" || paid.S("recipient")!=wallet.Id ||
               paid.N("day")!=work || paid.S("employer")!=grant.Subject || paid.S("ticket")!=grant.S("ticket") ||
               paid.S("business_key")!=grant.Basis || !paid.Refs.Contains(grant.Basis) ||
               quote==null || quote.Subject!=seller.Id || quote.S("recipient")!=wallet.Id ||
               quote.N("day")!=day-1 || quote.N("through_day")!=day || quote.N("grain")!=1 ||
               !quote.Refs.Contains(grant.Basis) || !quote.Refs.Contains(paid.Basis))return false;
            if(wallet.S("custody_status")!="")
            {
                if(wallet.S("custody_key")!=IdentityOf(state,wallet) ||
                   !sales.Any(f=>f.Topic==CustodyTopic && f.Subject==seller.Id && f.Basis==wallet.S("custody_receipt") &&
                       f.S("outcome")=="resident" && f.S("recipient")==wallet.Id && f.N("day")==day-1 &&
                       f.S("anchor")==wallet.S("custody_key") && f.Refs.Contains(paid.Basis)))return false;
            }
            else if(wallet.Location!=seller.Id || work!=day-1)return false;
            long at=CloseAt(day-1),amount=order.N("silver_spent");
            long available=Math.Min(paid.N("received_silver"),wallet.Silver-wallet.WorkingCapital);
            var authority=new Commitment(paid.Basis,wallet.Id,grant.S("share_key"),seller.Id,"trial_food",
                quote.Basis,quote.N("unit_price"),at,at,at+1);
            if(amount!=quote.N("unit_price") || !authority.Allows(at,order.S("recipient"),wallet.S("share_key"),
                order.S("site"),"trial_food",wallet.S("food_quote"),amount,available))return false;
            authority.Stamp(order,at,amount);
            return true;
        }
    }
}
