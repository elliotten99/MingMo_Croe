using System;
using System.Collections.Generic;
using MingMo.Core.People.Nature;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // Current beneficiary coverage. These are the people of the same
        // agreement, never a second census or a general right to read mail.
        public PopulationFrame ReadBeneficiaryPopulation(string recipient)
        {
            if(string.IsNullOrWhiteSpace(recipient) || !state.Accounts.TryGetValue(recipient,out var w) ||
                !IsBeneficiary(w))return null;
            return BeneficiaryCoverage(w,state.Accounts[TrialSite(w)],state.Day);
        }

        private static PopulationFrame BeneficiaryCoverage(Account w,Account site,int asOf)
        {
            string agreement=w.S("agreement",w.Id),payment=w.S("received_in_person");
            long size=w.N("beneficiary_count");
            string status=w.S("custody_status"),basis=w.S("custody_receipt");
            bool tracked=status!="";
            long gone=site.MigrationOut-w.N(tracked?"custody_out":"paid_migration_out");
            long died=site.Deaths-w.N(tracked?"custody_dead":"paid_deaths");
            if(size<=0 || gone<0 || died<0 || site.People<0 || w.Grain<0 || w.Silver<0 ||
                w.N("day")>asOf)throw new InvalidOperationException("Invalid dated employment coverage");
            bool valid=TrialSite(w)==site.Id && (!tracked ||
                (status=="resident" && basis!="" && w.N("custody_day")==asOf/30*30));
            long upper=valid?Math.Min(site.People,size):0;
            long lower=valid?Math.Min(site.People,Math.Max(0,Math.Max(0,size-gone)-died)):0;
            var cells=new List<PopulationCell>();
            void Cell(PopulationAxis axis,string label,long lo,long hi,string proof)=>
                cells.Add(new PopulationCell(axis,label,lo,hi,string.IsNullOrEmpty(proof)?agreement:proof,asOf));
            void Known(PopulationAxis axis,string label,string proof,bool recorded)
            {
                long count=recorded?size:0;
                Cell(axis,label,count,count,proof);
                Cell(axis,PopulationFrame.Unknown,size-count,size-count,agreement);
            }
            Cell(PopulationAxis.Residence,"local",lower,upper,basis);
            long elsewhere=status=="transit" || status=="estate"?size:0;
            Cell(PopulationAxis.Residence,"in_transit",status=="transit"?size:0,status=="transit"?size:0,basis);
            Cell(PopulationAxis.Residence,"deceased",status=="estate"?size:0,status=="estate"?size:0,basis);
            Cell(PopulationAxis.Residence,PopulationFrame.Unknown,size-upper-elsewhere,size-lower-elsewhere,basis);
            Known(PopulationAxis.Household,"adult_at_work",basis,tracked && w.S("custody_key")!="");
            Known(PopulationAxis.Livelihood,"spinning_trial_performed",agreement,payment!="");
            Known(PopulationAxis.Property,"wage_share",agreement,w.S("agreement")!="");
            Known(PopulationAxis.Affiliation,"contracted_with_producer",agreement,w.S("payer")!="");
            // A group sale is not evidence that every member ate. Current
            // worker-day coverage is exact only for an identified single share.
            string food=w.N("meal/grain_eaten")>0?"own_grain_eaten":
                w.Grain>0?"grain_owned":w.Silver>0 && w.N("food_price")>0 &&
                w.N("food_quote_day")==asOf && w.N("food_offered")>0 &&
                w.Silver>=w.N("food_price")?"can_afford_quote":"unclassified";
            Known(PopulationAxis.Wellbeing,food,w.S("food_quote",payment),
                size==1 && food!="unclassified");
            Known(PopulationAxis.Knowledge,"pay_received_in_person",payment,payment!="");
            return new PopulationFrame(w.Id,asOf,size,cells);
        }
    }
}
