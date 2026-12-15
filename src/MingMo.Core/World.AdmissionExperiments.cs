using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string PassageCut="new_migration_passage", HousingReserve="new_housing_reservation";

        public void SuspendMigrationPassageForExperiment(string corridor,int throughMonth,string key)
        {
            ApplyAdmissionExperiment(new AdmissionExperiment{Kind=PassageCut,Target=corridor,ThroughMonth=throughMonth,Key=key});
        }

        public void ReserveHousingRoomForExperiment(string region,long places,int throughMonth,string key)
        {
            ApplyAdmissionExperiment(new AdmissionExperiment{Kind=HousingReserve,Target=region,Places=places,ThroughMonth=throughMonth,Key=key});
        }

        private void ApplyAdmissionExperiment(AdmissionExperiment input)
        {
            RequireClosedDay();
            if(string.IsNullOrWhiteSpace(input.Key) || string.IsNullOrWhiteSpace(input.Target))
                throw new ArgumentException("An admission experiment requires a stable key and physical target");
            var prior=state.Interventions.Find(x=>x.Key==input.Key);
            if(prior!=null)
            {
                if(prior is AdmissionExperiment old && old.Kind==input.Kind && old.Target==input.Target &&
                    old.Places==input.Places && old.ThroughMonth==input.ThroughMonth)return;
                throw new InvalidOperationException("Conflicting intervention key");
            }
            if(input.ThroughMonth<=state.Month || input.ThroughMonth>int.MaxValue/30)
                throw new ArgumentOutOfRangeException(nameof(input.ThroughMonth),"Choose an unclosed month");
            if(input.Kind==PassageCut)
            {
                if(input.Places!=0 || !opening.Routes.Any(edge=>Corridor(edge.Key)==input.Target))
                    throw new ArgumentException("Unknown physical migration corridor or invalid passage count");
            }
            else if(input.Kind!=HousingReserve || input.Places<=0 ||
                    !state.Assets.ContainsKey(input.Target+"/housing"))
                throw new ArgumentException("A housing reservation requires a measured regional stock and positive count");
            input.Day=state.Day;
            state.Interventions.Add(input);
        }

        private string Corridor(string edge)
        {
            string corridor=opening.Routes[edge].Corridor;
            return string.IsNullOrEmpty(corridor)?edge:corridor;
        }

        private bool MigrationPassageSuspended(Batch batch,FlowProposal move)
        {
            foreach(var input in state.Interventions.OfType<AdmissionExperiment>())
                if(input.Kind==PassageCut && batch.Month<=input.ThroughMonth && move.Route.Any(edge=>Corridor(edge)==input.Target))
                {
                    RecordAdmissionEffect(batch,input,move,move.People,0);
                    return true;
                }
            return false;
        }

        private long ExperimentalHousingRoom(Batch batch,FlowProposal move,long remaining)
        {
            foreach(var input in state.Interventions.OfType<AdmissionExperiment>())
                if(input.Kind==HousingReserve && batch.Month<=input.ThroughMonth && input.Target==move.Destination)
                {
                    long allowed=remaining-Math.Min(remaining,input.Places);
                    if(allowed!=remaining)RecordAdmissionEffect(batch,input,move,remaining,allowed);
                    remaining=allowed;
                }
            return remaining;
        }

        // Engineering evidence of the limiting condition. No signal is sent to participants.
        private static void RecordAdmissionEffect(Batch batch,AdmissionExperiment input,FlowProposal p,long before,long after)
        {
            const string domain="admission_experiments";
            if(!batch.Facts.TryGetValue(domain,out var facts))batch.Facts.Add(domain,facts=new List<Fact>());
            var f=new Fact{Topic=input.Kind,Subject=input.Target,Basis=input.Key};
            f.Text["origin"]=p.Origin;f.Text["destination"]=p.Destination;f.Text["purpose"]=p.Purpose;
            f.Numbers["requested_people"]=p.People;f.Numbers["before"]=before;f.Numbers["after"]=after;
            if(p.Basis.Length!=0)f.Refs.Add(p.Basis);
            if(p.Authorization.Length!=0)f.Refs.Add(p.Authorization);
            facts.Add(f);
        }
    }
}
