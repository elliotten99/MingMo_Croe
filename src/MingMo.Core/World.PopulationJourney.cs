using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.People.Nature;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // A historical support is exactly the share on one posted trip. Never
        // add these frames across trips or to the resident census. Departure
        // characteristics stay dated, even after the original group disperses.
        public PopulationFrame ReadJourneyPopulation(string ticketId,int month)
        {
            if(string.IsNullOrWhiteSpace(ticketId) || month<=0 || month>state.Month ||
                !state.FlowPools.TryGetValue(ticketId,out var ticket) || ticket.Id!=ticketId ||
                ticket.Kind!="migration" || ticket.People<=0 || ticket.StartMonth>month ||
                !state.Batches.TryGetValue(ticket.StartMonth,out var posted) || posted.Id!=ticket.BatchId ||
                posted.PostedFlows.Count(id=>id==ticketId)!=1 ||
                !state.Batches.TryGetValue(month,out var cut))return null;

            long size=ticket.People;
            int day=cut.CutoffExclusive;
            var cells=new List<PopulationCell>();
            void Add(PopulationAxis axis,string name,long lo,long hi,string basis)=>
                cells.Add(new PopulationCell(axis,name,lo,hi,basis,day));
            void Count(PopulationAxis axis,string name,long count,string basis)=>
                Add(axis,name,count,count,basis);
            void Binary(PopulationAxis axis,string name,long lo,long hi,string basis)
            {
                Add(axis,name,lo,hi,basis);
                Add(axis,PopulationFrame.Unknown,size-hi,size-lo,basis);
            }
            IEnumerable<Fact> Facts(Batch b,string key)=>b.Facts.TryGetValue(key,out var rows)
                ? (IEnumerable<Fact>)rows : Array.Empty<Fact>();

            // The mutable pool may already be settled when querying an earlier cut.
            bool arrived=ticket.SettledMonth>0 && ticket.SettledMonth<=month;
            var presence=arrived?ResidentArrivalPresence.Read(state,ticketId,month):null;
            if(arrived && presence==null)return null;
            Count(PopulationAxis.Residence,"in_transit",arrived?0:size,ticketId);
            long lower=presence?.Lower??0,upper=presence?.Upper??0;
            Add(PopulationAxis.Residence,"at_destination",lower,upper,presence?.Cutoff??ticketId);
            Add(PopulationAxis.Residence,PopulationFrame.Unknown,arrived?size-upper:0,
                arrived?size-lower:0,cut.Id);

            // Only the age, formation and training claims actually carried by
            // this ticket are observable. Other adults are not proved married.
            bool OnTrip(Fact f)=>f.S("ticket")==ticketId && f.Subject==ticket.Origin &&
                f.S("destination")==ticket.Destination && f.Refs.Contains(ticketId);
            var progress=Facts(posted,"migration_progress").Where(OnTrip).ToArray();
            var adults=Facts(posted,"migration_pending_adults").SingleOrDefault(OnTrip);
            long Carried(string kind)=>progress.Where(f=>f.S("kind")==kind).Sum(f=>f.N("count"));
            long dependent=Carried("dependent"),adult=adults?.N("adults")??0,pending=adults?.N("pending_adults")??0;
            long apprentice=Carried("training"),qualifying=Carried("pending");
            long qualified=ticket.PeopleGroups.Where(x=>x.Key=="qualified" || x.Key=="clerical" ||
                x.Key=="other_qualified").Sum(x=>x.Value);
            if(adult>size-dependent || pending>adult || qualified>size-dependent ||
                apprentice>size-dependent-qualified || qualifying>size-dependent-qualified-apprentice)
                throw new InvalidOperationException("Journey progress exceeds the departure population.");
            Count(PopulationAxis.Household,"departure_dependent",dependent,posted.Id);
            Count(PopulationAxis.Household,"departure_pending_formation",pending,adults?.Basis??posted.Id);
            Count(PopulationAxis.Household,"departure_other_adult",adult-pending,adults?.Basis??posted.Id);
            Count(PopulationAxis.Household,PopulationFrame.Unknown,size-dependent-adult,posted.Id);
            Count(PopulationAxis.Livelihood,"departure_qualified",qualified,ticketId);
            Count(PopulationAxis.Livelihood,"departure_apprentice",apprentice,posted.Id);
            Count(PopulationAxis.Livelihood,"departure_pending_qualification",qualifying,posted.Id);
            Count(PopulationAxis.Livelihood,PopulationFrame.Unknown,size-qualified-apprentice-qualifying,posted.Id);

            // An application proves neither work nor payment. Different contracts
            // can cover the same people. Bound their union by the largest single
            // share and the capped sum, without reading today's wallet balances.
            long workerMin=0,workerMax=0,paidMin=0,paidMax=0;
            var parties=new HashSet<string>(StringComparer.Ordinal);
            var deaths=new HashSet<string>(StringComparer.Ordinal);
            var workRefs=new List<string>();
            var payRefs=new List<string>();
            var deathRefs=new List<string>();
            if(arrived)for(int i=ticket.SettledMonth;i<=month;i++)
            {
                var b=state.Batches[i];
                var journal=Facts(b,"settlement");
                foreach(var job in Facts(b,"employment_agreement").Where(f=>f.S("ticket")==ticketId &&
                    f.Subject==ticket.Destination && f.N("day")==b.CutoffExclusive && f.Refs.Contains(ticketId)))
                {
                    long n=job.N("people");
                    if(n<=0 || n>size || job.S("recipient")!=BeneficiaryId(job) ||
                        !journal.Any(f=>f.Topic=="employment_earned" && f.Basis==job.Basis &&
                            f.S("recipient")==job.S("recipient") && f.N("worked_hours")>0))continue;
                    workRefs.Add(job.Basis);
                    parties.Add(job.S("recipient"));
                    workerMin=Math.Max(workerMin,n);
                    workerMax+=Math.Min(n,size-workerMax);
                    var payment=journal.FirstOrDefault(f=>f.Topic=="employment_installment" &&
                        f.S("business_key")==job.Basis && f.S("recipient")==job.S("recipient") &&
                        f.Refs.Contains(job.Basis) && f.N("received_silver")>0 &&
                        f.N("received_silver")==f.N("paid_silver") && f.N("day")==b.CutoffExclusive);
                    if(payment==null)continue;
                    payRefs.Add(payment.Basis);
                    paidMin=Math.Max(paidMin,n);
                    paidMax+=Math.Min(n,size-paidMax);
                }
                foreach(var f in journal.Where(f=>f.Topic=="beneficiary_residence" && f.S("ticket")==ticketId &&
                    f.S("outcome")=="estate" && f.N("day")==b.CutoffExclusive && parties.Contains(f.S("recipient"))))
                    if(f.S("anchor")!="" && deaths.Add(f.S("anchor")))deathRefs.Add(f.Basis);
            }
            string Evidence(List<string> ids)=>ids.Count==0?cut.Id:string.Join("\n",ids);
            Binary(PopulationAxis.Affiliation,"trial_worker",workerMin,workerMax,Evidence(workRefs));
            Binary(PopulationAxis.Property,"trial_wage_recipient",paidMin,paidMax,Evidence(payRefs));
            Binary(PopulationAxis.Wellbeing,"confirmed_deceased",deaths.Count,deaths.Count,Evidence(deathRefs));

            // Delivery to the original group mailbox only. Nobody's personal
            // understanding is inferred from receipt, including for a singleton.
            string address=ArrivalAddress(ticketId);
            var received=state.SignalPools.Values.Where(o=>arrived && o.Recipient==address &&
                o.Status=="received" && o.ReceivedMonth>=ticket.SettledMonth && o.ReceivedMonth<=month &&
                o.Values.N("received_day",o.ReceivedMonth*30L)<=day && VisibleArrivalMail(address,o))
                .Select(o=>o.Id).OrderBy(id=>id,StringComparer.Ordinal).ToList();
            Binary(PopulationAxis.Knowledge,"group_receipt",0,received.Count==0?0:size,Evidence(received));
            return new PopulationFrame(ticketId,day,size,cells);
        }
    }
}
