using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.People.LocalContact;
using MingMo.Core.People.Nature;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string ArrivalOrigin="anonymous_single_arrival_origin";
        private const string ArrivalGroup="resident_arrival_group";
        private const string ArrivalIntake="resident_arrival_intake_evidence";

        private void RecordArrivalOrigins(WorldState draft,Batch batch)
        {
            var rows=new List<Fact>();
            foreach(string receipt in batch.SettledFlows)
            {
                var origin=NativeParticipantEvidence.SingleArrival(draft,receipt);
                if(origin==null)continue;
                var row=new Fact { Topic=ArrivalOrigin,Subject=origin.Region,
                    Basis=Key("anonymous-arrival",origin.Flow) };
                row.Text["source_region"]=origin.Origin;
                row.Text["holder"]="resident_group";
                row.Text["name"]="unknown";
                row.Text["household"]="unknown";
                row.Text["reported_group"]=origin.ReportedGroup??"unknown";
                row.Numbers["day"]=origin.CommittedDay;
                row.Numbers["people"]=1;
                row.Refs.Add(origin.Flow);
                rows.Add(row);
            }
            if(rows.Count>0)batch.Facts.Add(ArrivalOrigin,rows);
            BindControlledResidentStart(draft,batch,rows);
            RecordArrivalIntake(draft,batch);
        }

        private void RecordArrivalIntake(WorldState draft,Batch batch)
        {
            var arrivals=new List<Fact>();
            foreach(string id in batch.SettledFlows)
            {
                var ticket=draft.FlowPools[id];
                if(ticket.Kind!="migration")continue;
                if(!draft.Batches.TryGetValue(ticket.StartMonth,out var departure) ||
                   departure.Id!=ticket.BatchId || !departure.PostedFlows.Contains(id))
                    throw new InvalidOperationException("Arriving group lacks its original posted migration.");
                var projection=ResidentArrivalIntake.OnSettlement(batch,ticket);
                arrivals.Add(ArrivalGroupFact(ArrivalGroup,batch,ticket,projection));
            }
            if(arrivals.Count>0)batch.Facts.Add(ArrivalGroup,arrivals);

            if(!draft.Batches.TryGetValue(batch.Month-1,out var previous) ||
               !previous.Facts.TryGetValue(ArrivalGroup,out var groupRows))return;
            var pressure=batch.Facts["environment"].Where(f=>f.Topic=="group_pressure")
                .ToLookup(f=>f.Subject,StringComparer.Ordinal);
            var intake=new List<Fact>();
            var presenceByTicket=HasPopulationPostings(batch)
                ? ResidentArrivalPresence.ReadMany(draft,groupRows.Select(f=>f.S("ticket")),batch.Month)
                : null;
            foreach(var arrived in groupRows)
            {
                var ticket=draft.FlowPools[arrived.S("ticket")];
                var review=ResidentArrivalIntake.AtNextCutoff(previous,ticket,batch.Month,
                    pressure[ticket.Destination].SingleOrDefault());
                var row=ArrivalGroupFact(ArrivalIntake,batch,ticket,review.Group);
                row.Text["assessment"]=review.EntireTicketInUnassessedIntake?"unassessed":"unknown";
                row.Text["current_individual_location"]="unknown";
                row.Text["action"]="none";
                row.Numbers["historical_review_ceiling"]=review.ReviewRequestLimit;
                row.Refs.Add(arrived.Basis);
                // The next physical cutoff has closed. Keep the historical
                // ticket separate from the bounds on the group still there.
                if(presenceByTicket!=null)
                {
                    if(!presenceByTicket.TryGetValue(ticket.Id,out var presence) || presence.Group!=arrived.Basis)
                        throw new InvalidOperationException("Arrival presence lacks its committed group.");
                    row.Numbers["verified_present_lower"]=presence.Lower;
                    row.Numbers["possible_present_upper"]=presence.Upper;
                    row.Numbers["attributed_departures"]=presence.DirectedDepartures;
                    row.Refs.Add(batch.Id);
                }
                intake.Add(row);
            }
            if(intake.Count>0)batch.Facts.Add(ArrivalIntake,intake);
        }

        private static Fact ArrivalGroupFact(string topic,Batch batch,FlowPool ticket,ResidentProjection group)
        {
            var row=new Fact {Topic=topic,Subject=group.Region,Basis=Key(topic,ticket.Id)};
            row.Text["ticket"]=ticket.Id;
            row.Text["origin"]=ticket.Origin;
            row.Text["custody"]="arrived";
            row.Numbers["day"]=batch.CutoffExclusive;
            row.Numbers["arrival_month"]=ticket.SettledMonth;
            row.Numbers["people"]=group.People;
            row.Numbers["projection_revision"]=group.Revision;
            foreach(var slice in group.Slices)
                row.Numbers.Add("qualification/"+slice.Labels["qualification"],slice.People);
            row.Refs.Add(ticket.Id);
            return row;
        }

        // Developer/audit lookup attached to the actual flow. This is not
        // a personal observation, arrival consent or a claim of current residence.
        public Fact ReadResidentArrivalOrigin(string flowId)
        {
            if(string.IsNullOrWhiteSpace(flowId) || !state.FlowPools.TryGetValue(flowId,out var flow) ||
               flow.Status!="settled" || flow.Kind!="migration" || flow.People!=1 ||
               !state.Batches.TryGetValue(flow.SettledMonth,out var batch) ||
               !batch.Facts.TryGetValue(ArrivalOrigin,out var rows))return null;
            var row=rows.SingleOrDefault(f=>f.Refs.Contains(flowId));
            return row==null?null:WorldSave.Copy(row);
        }
    }
}
