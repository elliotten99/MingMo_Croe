using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private bool ProductionAttributionEnabled => options.Parameters.TryGetValue("earned_livelihood",out var policy)
            && policy.N("production_attribution_enabled")==1;

        private static readonly string[] FiberAcquisitionClasses={"restricted","unverified","business"};

        // At most two shipment references and a price range per nonempty acquisition
        // class. The units and their carrying cost remain in the original stock book.
        private static void NoteFiberPurchase(Account holder,string prefix,FlowPool goods,long units,long cost)
        {
            if(units<=0||cost<=0||cost%units!=0)throw new InvalidOperationException("Invalid priced cotton receipt");
            long unitPrice=cost/units;
            if(holder.N(prefix+"units")==0)
            {
                holder.Text[prefix+"first_receipt"]=goods.Id;
                holder.Numbers[prefix+"lowest_price"]=unitPrice;
                holder.Numbers[prefix+"highest_price"]=unitPrice;
                holder.Numbers[prefix+"complete_cost"]=1;
            }
            else
            {
                holder.Numbers[prefix+"lowest_price"]=Math.Min(unitPrice,holder.N(prefix+"lowest_price"));
                holder.Numbers[prefix+"highest_price"]=Math.Max(unitPrice,holder.N(prefix+"highest_price"));
            }
            holder.Text[prefix+"last_receipt"]=goods.Id;
        }

        private static void WithdrawFiberEvidence(Account holder,string prefix,string bucket,long take,long count,Fact draw)
        {
            if(!holder.Text.TryGetValue(prefix+"first_receipt",out var first))return;
            long low=holder.N(prefix+"lowest_price"),high=holder.N(prefix+"highest_price");
            if(draw!=null)
            {
                draw.Numbers[bucket+"_min_price"]=low;
                draw.Numbers[bucket+"_max_price"]=high;
                draw.Numbers[bucket+"_exact_draw_cost"]=low==high||take==count&&holder.N(prefix+"complete_cost")==1?1:0;
                foreach(string id in new[]{first,holder.S(prefix+"last_receipt")})
                    if(!draw.Refs.Contains(id))draw.Refs.Add(id);
            }
            if(take==count)
            {
                holder.Text.Remove(prefix+"first_receipt");holder.Text.Remove(prefix+"last_receipt");
                holder.Numbers.Remove(prefix+"lowest_price");holder.Numbers.Remove(prefix+"highest_price");
                holder.Numbers.Remove(prefix+"complete_cost");
            }
            else if(low!=high)
            {
                // A pooled withdrawal at average book cost does not identify which
                // invoice was used. Future holdings retain prices but lose exact cost.
                holder.Numbers[prefix+"complete_cost"]=0;
            }
        }

        private static void AttributeSpinning(string rid,IndustrySettlement work,Fact draw,List<Fact> journal)
        {
            var wage=journal.SingleOrDefault(f=>f.Topic=="private_wage_settled"&&f.Subject==rid);
            if(wage==null)return;
            long paidUnits=wage.N("output_units"),all=work.FiberUsed,spent=wage.N("paid_silver");
            if(paidUnits<1||paidUnits>all||paidUnits>work.YarnProduced||wage.N("worked_hours")!=paidUnits||
                wage.N("fiber_used")!=paidUnits||wage.S("employer")!=rid||wage.S("recipient")!=WageHolder(rid))
                throw new InvalidOperationException("Paid output differs from the settled owner, labour or material account");
            var fact=new Fact{Topic="production_attributed",Subject=rid,Basis=Key("production",wage.Basis)};
            fact.Text["operator"]=rid;fact.Text["input_holder"]=rid;fact.Text["output_holder"]=rid;
            fact.Text["worker_holder"]=wage.S("recipient");fact.Text["input"]="fiber";fact.Text["output"]="yarn";
            fact.Text["rights"]="regional_operating_account";fact.Text["output_sale"]="unobserved";
            fact.Numbers["as_of"]=wage.N("as_of");fact.Numbers["input_units"]=paidUnits;
            fact.Numbers["output_units"]=paidUnits;fact.Numbers["paid_silver"]=spent;
            fact.Numbers["worked_hours"]=wage.N("worked_hours");fact.Numbers["batch_cotton_used"]=all;
            fact.Refs.Add(wage.Basis);
            fact.Refs.AddRange(draw.Refs);
            long priced=0,totalCost=0,low=long.MaxValue,high=0;
            bool exactWhole=true;
            foreach(string bucket in FiberAcquisitionClasses)
            {
                long units=draw.N(bucket+"_units");
                // One regional warehouse holds both paid and household work. Never
                // single out a particular invoice for a shift in a mixed draw.
                fact.Numbers[bucket+"_units_min"]=Math.Max(0,paidUnits-(all-units));
                fact.Numbers[bucket+"_units_max"]=Math.Min(paidUnits,units);
                if(units==0)continue;
                priced=checked(priced+units);
                totalCost=checked(totalCost+draw.N(bucket+"_cost"));
                low=Math.Min(low,draw.N(bucket+"_min_price"));
                high=Math.Max(high,draw.N(bucket+"_max_price"));
                exactWhole&=draw.N(bucket+"_exact_draw_cost")==1;
            }
            if(priced+draw.N("unpriced_units")!=all)throw new InvalidOperationException("Inconsistent cotton acquisition coverage");
            fact.Numbers["priced_input_min"]=Math.Max(0,paidUnits-(all-priced));
            fact.Numbers["priced_input_max"]=Math.Min(paidUnits,priced);
            bool uniform=low>0&&low==high;
            bool known=priced==all&&(uniform||paidUnits==all&&exactWhole);
            fact.Numbers["material_cost_known"]=known?1:0;
            if(known)
            {
                long material=uniform?checked(paidUnits*low):totalCost;
                fact.Numbers["material_cost_silver"]=material;
                fact.Numbers["verified_material_and_wage"]=checked(material+spent);
            }
            journal.Add(fact);
        }
    }
}
