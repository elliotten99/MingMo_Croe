using System;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public static partial class LandTenure
    {
        private static bool VoluntaryTerms(MonthInput input) =>
            Game.ReadBaseline(input.Options)==Game.WorldBaseline && input.Opening.Metadata.S("atlas")==Spatial.Atlas.Model &&
            (!input.Options.Parameters.TryGetValue("v5/autonomy",out var mode) || mode.N("enabled",1)==1);

        private static bool LocalHolder(MonthInput input,string region,string id,string role) =>
            input.Opening.PrivateHolders.TryGetValue(id,out var h) && h.Id==id && h.Region==region && h.Role==role &&
            input.Accounts.TryGetValue(id,out var a) && a.Id==id && a.Location==region && !World.FrozenEstate(a);

        // The old obligation stays with the registered pair even after succession.
        // An overdue line must agree with the local register and the closed claim.
        private static bool Registered(MonthInput input,Record parcel,RentAccount c,string tier) =>
            c.Region==parcel.S("region") && c.DueMonth>0 && c.DueMonth<input.Month &&
            input.State.Rows.TryGetValue("rent/"+c.Id,out var r) && r.S("tier")==tier &&
            r.S("parcel_id")==parcel.S("parcel_id") && r.S("region")==c.Region &&
            r.S("payer")==c.Payer && r.S("payee")==c.Payee && r.N("due")==c.DueMonth &&
            r.N("assessed")==c.Assessed && c.Paid>=0 && c.InPayment>=0 && c.InPayment<=c.Assessed-c.Paid;

        // Payment status alone cannot inform the payee. Only its own earlier
        // readable statement supplies a sample of realised subrent.
        private static Observation LastCollection(MonthInput input,Record parcel,string id)
        {
            string region=parcel.S("region"),address="region:"+region;
            return input.Observations(address,"rent_settled").Where(o=>
            {
                var v=o.Values;
                return o.Status=="received" && o.Source==address && o.Id!="" && o.SourceMonth>0 &&
                    o.ReceivedMonth>o.SourceMonth && o.ReceivedMonth<input.Month &&
                    v.N("post_readable_day")>0 && v.N("post_readable_day")<=(input.Month-1)*30L &&
                    v.S("region")==region && v.S("payee")==id && v.S("payer")==region && v.Refs.Count>0 &&
                    input.RentClaims.TryGetValue(v.S("obligation_id"),out var claim) &&
                    claim.Id==v.S("obligation_id") && claim.Payee==id && claim.Payer==region &&
                    Registered(input,parcel,claim,"1") && claim.DueMonth<o.SourceMonth &&
                    v.N("amount")>0 && v.N("amount")<=v.N("paid") && v.N("paid")<=claim.Paid;
            }).OrderByDescending(o=>o.SourceMonth).ThenByDescending(o=>o.ReceivedMonth)
                .ThenBy(o=>o.Id,StringComparer.Ordinal).FirstOrDefault();
        }

        private static Record TermChoice(MonthInput input,DomainPlan plan,RegionSpec cfg,Record parcel,
            string id,string action)
        {
            var unpaid=input.RentClaims.Where(p=>p.Key==p.Value.Id && p.Value.Payer==id &&
                Registered(input,parcel,p.Value,"2") && p.Value.Assessed-p.Value.Paid>p.Value.InPayment).ToList();
            long due=unpaid.Sum(p=>p.Value.Assessed-p.Value.Paid-p.Value.InPayment);
            var purse=input.Accounts[id];
            long available=Math.Max(0,Math.Max(0,purse.Silver-purse.WorkingCapital)-due);
            long income=cfg.N("rent_silver_per_harvest"),cost=cfg.N("head_rent_silver_per_harvest");
            var prior=LastCollection(input,parcel,id);
            // Synthetic risk in silver per harvest. A first collection has one
            // unit of uncertainty. Less than two rents free doubles caution.
            // Prior receipts change perceived risk, never available cash.
            long risk=prior==null?Math.Min(1,income):Math.Max(0,income-prior.Values.N("paid"));
            long caution=available/2<cost?2:1;
            string region=parcel.S("region"),target=parcel.S("parcel_id");
            var actor=new Record {Text={["id"]=id},Numbers={["risk"]=caution}};
            var offer=new Record{Text={["id"]=action,["action"]=action,["target"]=target,["place"]=region},
                Numbers={["benefit"]=income,["cost"]=cost,["risk"]=risk}};
            int day=input.Day>0?input.Day:checked(input.Month*30);
            var choice=LocalChoice.Select(actor,day,region,"operating_term",new[]{offer});
            choice.Text["offer"]=action;
            choice.Text["owner"]=parcel.S("title_owner");
            choice.Numbers["right_version"]=parcel.N("right_version");
            choice.Numbers["operating_version"]=parcel.N("operating_version");
            choice.Numbers["previous_expiry"]=parcel.N("operating_expires");
            choice.Numbers["term_months"]=cfg.N("operating_term_months");
            choice.Numbers["due"]=due;
            choice.Numbers["available"]=available;
            choice.Numbers["subrent"]=income;
            choice.Numbers["head_rent"]=cost;
            choice.Numbers["risk"]=risk;
            choice.Numbers["caution"]=caution;
            choice.Refs.AddRange(unpaid.Select(p=>p.Key));
            if(prior!=null)choice.Refs.Add(prior.Id);
            Emit(plan,"operating_term_choice",target,"lease_expiry/"+Num(input.Month),choice);
            return choice;
        }

        private static void ReviewTerm(MonthInput input,DomainPlan plan,string region,RegionSpec cfg,Record parcel)
        {
            string owner=parcel.S("title_owner"),old=parcel.S("operating_holder");
            string next=Holder(region,"land_head_next");
            if(!LocalHolder(input,region,owner,"land_title") && !LocalHolder(input,region,owner,"land_heir"))return;
            if(!LocalHolder(input,region,old,"land_head") && !LocalHolder(input,region,old,"land_head_next"))return;
            var incumbent=TermChoice(input,plan,cfg,parcel,old,"renew_term");
            long through=checked(input.Month+cfg.N("operating_term_months")-1);
            if(incumbent.S("action")=="renew_term")
            {
                parcel.Numbers["operating_expires"]=through;
                return;
            }

            // A refusal grants no power to evict. Until a valid replacement
            // accepts, leave registration and expiry untouched for review.
            long cost=cfg.N("head_rent_silver_per_harvest");
            if(old==next || parcel.N("operating_transferable")!=1 || !Enabled(input,"operating_transfers_enabled") ||
                incumbent.N("due")==0 || input.Accounts[old].Silver>=cost ||
                !LocalHolder(input,region,next,"land_head_next"))return;
            var successor=input.Accounts[next];
            if(successor.Silver-successor.WorkingCapital<cost)return;
            var bid=TermChoice(input,plan,cfg,parcel,next,"take_term");
            if(bid.S("action")!="take_term" || bid.N("available")<cost)return;
            parcel.Text["operating_holder"]=next;
            parcel.Numbers["operating_version"]++;
            parcel.Numbers["operating_expires"]=through;
            var moved=CopyRow(parcel);
            moved.Text["from"]=old;
            moved.Text["to"]=next;
            moved.Text["consent_basis"]="renewal_declined_and_new_term_accepted";
            moved.Refs.Add(bid.S("intent"));
            Emit(plan,"operating_right_transferred",parcel.S("parcel_id"),"lease_expiry/"+Num(input.Month),moved);
        }
    }
}
