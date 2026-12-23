using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    // Social closure is pre-transfer. Carry its exact withdrawals with the
    // journeys. The next social plan consumes only physically settled rows.
    internal static class MigrationProgress
    {
        private const string Topic="migration_progress";
        internal const string Staged="incoming_progress/";

        private static SocietyState Source(DomainState environment,string region)
        {
            var source=EnvironmentRules.ReadScalars<SocietyState>(environment.Rows["social/"+region]);
            foreach(var pair in environment.Rows)
            {
                if(pair.Value.S("region")!=region)continue;
                if(pair.Key.StartsWith("social_age/",StringComparison.Ordinal))
                    source.DependentCohorts.Add(EnvironmentRules.ReadScalars<DependentCohort>(pair.Value));
                else if(pair.Key.StartsWith("social_training/",StringComparison.Ordinal))
                    source.Training.Add(EnvironmentRules.ReadScalars<TrainingCohort>(pair.Value));
                else if(pair.Key.StartsWith("social_pending/",StringComparison.Ordinal))
                    source.PendingQualifications.Add(EnvironmentRules.ReadScalars<PendingQualification>(pair.Value));
            }
            SocietyRules.ValidateState(source);
            return source;
        }

        internal static void Record(WorldState draft,Batch batch,bool general)
        {
            var environment=draft.Domains["environment"];
            string bucket=general?"qualification_unknown":"other_residents";
            long Count(FlowPool flow)=>flow.PeopleGroups.TryGetValue(bucket,out long n)?n:0;
            var records=new List<Fact>();
            var formation=new List<Fact>();
            // Use the same local journey order as the parent census for both
            // the manifest split and the overlapping pending-adult shares.
            var trips=batch.PostedFlows.Select(id=>draft.FlowPools[id]).Where(t=>t.Kind=="migration" && t.People>0)
                .Select(t=>(Pool:t,LocalKey:World.LocalDepartureSamplingIdentity(draft,t)))
                .OrderBy(t=>t.LocalKey,StringComparer.Ordinal);
            foreach(var group in trips.GroupBy(t=>t.Pool.Origin))
            {
                var source=Source(environment,group.Key);
                var remaining=SocietyRules.MigrationLosses(source,group.Sum(t=>Count(t.Pool)));
                var adults=group.ToDictionary(t=>t.LocalKey,t=>t.Pool.People,StringComparer.Ordinal);
                var cohorts=new Dictionary<string,Record>(StringComparer.Ordinal) { ["other"]=new Record() };
                foreach(var c in source.DependentCohorts)cohorts.Add("dependent/"+c.LocalOrder,EnvironmentRules.Scalars(c));
                foreach(var c in source.Training)cohorts.Add("training/"+c.Id,EnvironmentRules.Scalars(c));
                foreach(var c in source.PendingQualifications)cohorts.Add("pending/"+c.Id,EnvironmentRules.Scalars(c));
                foreach(var (trip,localKey) in group)
                {
                    foreach(var part in Economy.Apportion(remaining,Count(trip),batch.Month)
                        .Where(p=>p.Value>0).OrderBy(p=>p.Key,StringComparer.Ordinal))
                    {
                        var data=EnvironmentRules.CloneRecord(cohorts[part.Key]);
                        // Only the physical source Id belongs in the transfer receipt.
                        string sourceKey=part.Key.StartsWith("dependent/",StringComparison.Ordinal)
                            ? "dependent/"+data.S("id") : part.Key;
                        string id=WorldSave.Digest(trip.Id,sourceKey);
                        data.Numbers["count"]=part.Value;
                        data.Text["kind"]=part.Key.Split('/')[0];
                        data.Text["destination"]=trip.Destination;
                        data.Text["ticket"]=trip.Id;
                        data.Text["transfer"]=id;
                        records.Add(new Fact { Topic=Topic,Subject=trip.Origin,Basis=id,Numbers=data.Numbers,
                            Text=data.Text,Refs={trip.Id} });
                        if(data.S("kind")=="dependent")adults[localKey]-=part.Value;
                        remaining[part.Key]-=part.Value;
                    }
                }
                if(remaining.Values.Any(n=>n!=0))throw new InvalidOperationException("Missing migration progress.");
                long sourceAdults=source.ObservedPeople-source.Dependents;
                long leaving=SocietyRules.PendingWithdrawal(source.PendingAdults,sourceAdults,adults.Values.Sum());
                var shares=Economy.Apportion(adults,leaving,batch.Month);
                foreach(var (trip,localKey) in group)
                {
                    if(adults[localKey]<=0)continue;
                    shares.TryGetValue(localKey,out long pending);
                    string basis=WorldSave.Digest(trip.Id,"adult_progress");
                    formation.Add(new Fact {Topic="migration_pending_adults",Subject=trip.Origin,Basis=basis,
                        Text={["kind"]="adult_progress",["ticket"]=trip.Id,["destination"]=trip.Destination,
                            ["transfer"]=basis,["basis"]="aggregate_proportional_adults"},
                        Numbers={["adults"]=adults[localKey],["pending_adults"]=pending,
                            ["source_pending"]=source.PendingAdults,["source_adults"]=sourceAdults},
                        Refs={trip.Id}});
                }
            }
            if(formation.Count>0)batch.Facts.Add("migration_pending_adults",formation);
            if(records.Count>0)batch.Facts.Add(Topic,records);
            foreach(string id in batch.SettledFlows)
            {
                var trip=draft.FlowPools[id];
                if(trip.Kind!="migration" || trip.People==0)continue;
                var facts=draft.Batches[trip.StartMonth].Facts;
                var rows=new[]{Topic,"migration_pending_adults"}.Where(facts.ContainsKey).SelectMany(key=>facts[key])
                    .Where(r=>r.S("ticket")==id).ToArray();
                long adults=trip.People-rows.Where(r=>r.S("kind")=="dependent").Sum(r=>r.N("count"));
                if(trip.Status!="settled" || trip.SettledMonth!=batch.Month ||
                   rows.Where(r=>r.S("kind")=="adult_progress").Sum(r=>r.N("adults"))!=adults ||
                   rows.Sum(r=>r.N("count"))!=Count(trip))
                    throw new InvalidOperationException("Ticket lost its migration progress.");
                foreach(var row in rows)
                {
                    if(row.Subject!=trip.Origin || row.S("destination")!=trip.Destination ||
                       !row.Refs.Contains(id) || row.Basis!=row.S("transfer"))
                        throw new InvalidOperationException("Migration custody mismatch.");
                    var arrived=EnvironmentRules.CloneRecord(row);
                    if(row.S("kind")=="dependent")
                    {
                        string prior=row.S(DependentCohort.OrderField,row.S("id"));
                        arrived.Text[DependentCohort.OrderField]="arrival/"+WorldSave.Digest(
                            World.LocalDepartureSamplingIdentity(draft,trip),prior);
                    }
                    environment.Rows.Add(Staged+row.Basis,arrived);
                }
            }
        }

        internal static void Receive(SocietyState state,List<Record> rows,long expected,int month,long incoming)
        {
            if(rows.Sum(r=>r.N("count"))!=expected)throw new InvalidOperationException("Missing migrant cohorts.");
            var formation=rows.Where(r=>r.S("kind")=="adult_progress").ToArray();
            if(formation.Sum(r=>r.N("adults"))!=incoming-rows.Where(r=>r.S("kind")=="dependent").Sum(r=>r.N("count")) ||
               formation.Select(r=>r.S("ticket")).Distinct(StringComparer.Ordinal).Count()!=formation.Length)
                throw new InvalidOperationException("Adult progress differs from arrived population.");
            var seen=new HashSet<string>(StringComparer.Ordinal);
            foreach(var row in rows)
            {
                string id="arrival/"+row.S("transfer");
                if(!seen.Add(id))throw new InvalidOperationException("Duplicate migrant share.");
                if(row.S("kind")=="adult_progress")
                {
                    long pending=row.N("pending_adults",-1);
                    if(row.N("adults")<=0 || pending<0 || pending>row.N("adults") || row.N("count")!=0 ||
                       row.S("ticket")=="" || row.S("transfer")!=WorldSave.Digest(row.S("ticket"),"adult_progress"))
                        throw new InvalidOperationException("Invalid migration adult progress");
                    state.PendingAdults=checked(state.PendingAdults+pending);
                    continue;
                }
                if(row.N("count")<=0)throw new InvalidOperationException("Invalid migrant share.");
                switch(row.S("kind"))
                {
                    case "dependent":
                        var age=EnvironmentRules.ReadScalars<DependentCohort>(row);
                        age.Id=id;
                        state.DependentCohorts.Add(age);
                        break;
                    case "training":
                        var student=EnvironmentRules.ReadScalars<TrainingCohort>(row);
                        student.Id=id;
                        state.Training.Add(student);
                        break;
                    case "pending":
                        var pending=EnvironmentRules.ReadScalars<PendingQualification>(row);
                        pending.Id=id;
                        state.PendingQualifications.Add(pending);
                        break;
                    case "other": break;
                    default: throw new InvalidOperationException("Unknown migration cohort.");
                }
            }
        }
    }
}
