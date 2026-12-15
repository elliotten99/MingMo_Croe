using System;
using System.Linq;
using System.Globalization;
using MingMo.Core.People.Livelihood;
using MingMo.Core.People.Nature;

namespace MingMo.Core.People.LocalContact
{
    // Read-only check at the committed cut. A regional offer, food quote, or
    // arrival report is never an offer addressed to this ticket's holder.
    public static class ArrivalWorkContact
    {
        // The result is an option only. World still needs the matching free
        // shift intersection, consent and actual employer inputs before debit.
        public static (AddressedWorkOffer Offer,string Reason) Read(WorldState closed,
            string ticketId,string business,string qualification) =>
            ReadTerms(closed,ticketId,business,qualification,out _,out _,out _);

        // Prior delivered terms are an hours ceiling. A next-day application
        // additionally needs the same addressee's present, unoccupied subset.
        // Neither a monthly total nor a group inbox proves individual availability.
        public static (AddressedWorkOffer Offer,string Reason,long ApplicationLimit) Read(WorldState closed,
            string ticketId,string business,string qualification,ResidentProjection currentShift)
        {
            var terms=ReadTerms(closed,ticketId,business,qualification,out var presence,out var right,out var source);
            if(terms.Offer==null)return (null,terms.Reason,0);
            var offer=terms.Offer;
            int day=checked(closed.Day+1);
            var notice=offer.Notice;
            long hours=source.N("hours_per_applicant");
            if(hours<=0 || notice.Values.N("hours_per_applicant")!=hours ||
               source.N("work_day")!=day || notice.Values.N("work_day")!=day)
                return (offer,"no_daily_terms",0);
            string basis=right.S("shift_basis");
            if(currentShift==null || right.N("shift_day")!=day ||
               string.IsNullOrWhiteSpace(basis) || !right.Refs.Contains(basis) ||
               right.S("offer")!=offer.OfferId || !right.Refs.Contains(offer.OfferId))
                return (offer,"no_daily_standing",0);

            // The monthly anchor identifies the population projection. Only
            // a separately reconciled closed day may extend it to a later read.
            if(presence.CutoffDay!=closed.Day)
                presence=ResidentArrivalPresence.ReadClosedDay(closed,ticketId,closed.Day,presence.Cutoff);
            if(presence==null || presence.VerifiedDay!=closed.Day || presence.Lower<=0)
                return (offer,"no_closed_day_presence",0);

            // Mask unproven shift links only in this read. Keep the original
            // population denominator so NAT discounts possible exits ONCE
            // over the joint subset, not once per label or per proof.
            bool SameEvidence(ResidentSlice slice)
            {
                string Label(string key)=>slice.Labels.TryGetValue(key,out var v)?v:"";
                return Label("qualification_basis")==right.S("qualification_basis") &&
                    Label("shift_basis")==basis && Label("standing_basis")==right.Basis &&
                    Label("shift_seen")==business && Label("shift_notice")==notice.Id &&
                    long.TryParse(Label("shift_hours"),NumberStyles.None,CultureInfo.InvariantCulture,out var free) &&
                    free>=hours;
            }
            var filtered=new ResidentProjection(currentShift.Region,currentShift.Destination,
                currentShift.CensusOrFlow,currentShift.People,currentShift.Slices.Select(slice=>
                    SameEvidence(slice)?slice:new ResidentSlice(slice.People,
                        slice.Labels.Where(k=>k.Key!="shift_basis").ToDictionary(k=>k.Key,k=>k.Value,StringComparer.Ordinal))),
                currentShift.Revision);
            long freePeople=ArrivalShiftCapacity.Read(presence,filtered,business,day,qualification).Available;
            long limit=Math.Min(freePeople,offer.AvailableHours/hours);
            return (offer,limit>0?"":freePeople==0?"no_proven_free_subset":"incomplete_shift_funding",limit);
        }

        private static (AddressedWorkOffer Offer,string Reason) ReadTerms(WorldState closed,
            string ticketId,string business,string qualification,out ResidentArrivalPresence presence,
            out Fact right,out Fact source)
        {
            presence=null; right=null; source=null;
            if(TransferContact.Read(closed,ticketId)?.Arrival==null)
                return (null,"not_arrived");
            presence=ResidentArrivalPresence.Read(closed,ticketId,closed.Month);
            if(presence==null || presence.Lower<=0)return (null,"no_confirmed_presence");
            string holder="arrival/"+Uri.EscapeDataString(ticketId);
            string address="group:"+holder;
            bool bound=closed.Accounts.TryGetValue(holder,out var payee) && payee.Id==holder && payee.Location==presence.Region;
            if(!bound && string.IsNullOrWhiteSpace(business))return (null,"no_bound_payee");
            if(string.IsNullOrWhiteSpace(business))return (null,"no_work_matter");

            // Read only information still current for this addressee. A
            // historical copy in SignalPools alone cannot revive old terms.
            var copies=closed.Known.Values.Where(n=>n.Recipient==address && n.Topic==AddressedWorkOffer.Topic &&
                n.Values.S("business_key")==business).Take(2).ToArray();
            if(copies.Length!=1)return (null,bound?"no_unique_addressed_terms":"no_bound_payee");
            var copy=copies[0];
            string region=presence.Region;
            if(!closed.SignalPools.TryGetValue(copy.Id,out var notice))return (null,"unconfirmed_delivery");
            if(CommittedDelivery.Dated(notice.Values))
            {
                source=CommittedDelivery.ReadOffer(closed,copy,ticketId,closed.Day);
                if(source==null)return (null,"unconfirmed_delivery");
            }
            else
            {
                if(!bound)return (null,"no_bound_payee");
                if(notice.Id!=copy.Id ||
                   notice.Status!="received" || notice.Recipient!=address || notice.Topic!=AddressedWorkOffer.Topic ||
                   notice.Values.S("business_key")!=business || notice.SourceMonth<=closed.FlowPools[ticketId].SettledMonth ||
                   notice.DueMonth<=notice.SourceMonth || notice.ReceivedMonth<notice.DueMonth ||
                   notice.ReceivedMonth>closed.Month || !closed.Batches.TryGetValue(notice.SourceMonth,out var sent) ||
                   sent.Id!=notice.BatchId || !closed.Batches.TryGetValue(notice.ReceivedMonth,out var received) ||
                   received.CutoffExclusive>closed.Day || received.ReachedStatistics.Count(id=>id==notice.Id)!=1 ||
                   WorldSave.Digest(copy)!=WorldSave.Digest(notice))return (null,"unconfirmed_delivery");

                var offers=sent.Facts.Values.SelectMany(rows=>rows).Where(row=>row.Topic==AddressedWorkOffer.Topic &&
                    row.Subject==region && row.Basis==notice.Values.S("offer")).Take(2).ToArray();
                if(offers.Length!=1)
                    return (null,"unconfirmed_employer_offer");
                source=offers[0];
            }
            if(!closed.Accounts.TryGetValue(notice.Source,out var payer))return (null,"unconfirmed_employer_offer");
            var rights=closed.Batches[closed.Month].Facts.Values.SelectMany(rows=>rows)
                .Where(row=>row.Topic==AddressedWorkOffer.StandingTopic && row.Subject==region &&
                    row.S("ticket")==ticketId && row.S("business_key")==business).Take(2).ToArray();
            if(rights.Length!=1)return (null,"no_unique_standing");
            right=rights[0];
            if(string.IsNullOrWhiteSpace(qualification) || qualification=="qualification_unknown" ||
               source.S("required_qualification")!=qualification || notice.Values.S("required_qualification")!=qualification ||
               right.S("current_qualification")!=qualification || string.IsNullOrWhiteSpace(right.S("qualification_basis")) ||
               !right.Refs.Contains(right.S("qualification_basis")))
                return (null,"no_current_recognition");
            var offer=AddressedWorkOffer.ReadArrival(notice,source,right,payer,payee,closed,ticketId,checked(closed.Month+1));
            return offer==null ? (null,"terms_or_capacity_unproven") : (offer,"");
        }
    }
}
