using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.People.Nature;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private bool CompositionEnabled => options.Parameters.TryGetValue("population_composition",out var p) && p.N("enabled")==1;

        private bool QualificationTransportEnabled => !CompositionEnabled &&
            options.Parameters.TryGetValue("qualification_transport",out var p) && p.N("enabled")==1;

        private string[] ResidentCensusNames =>
            CompositionEnabled?ResidentGroupSampling.GroupNames:ResidentGroupSampling.QualificationGroups;

        private void CheckCensus(Account a, RegionSettlement r)
        {
            var g=r.ResidentGroups;
            if(QualificationTransportEnabled)
            {
                if(g==null || g.Count!=2 || !g.TryGetValue("qualified",out var known) ||
                   !g.TryGetValue("qualification_unknown",out var unknown) || known<0 || unknown<0 ||
                   known!=r.QualifiedWorkers || checked(known+unknown)!=a.People || r.ClericalServiceWorkers!=0 ||
                   r.QualifiedServiceWorkers<0 || r.QualifiedServiceWorkers>known)
                    throw new InvalidOperationException("Invalid closed regional qualification census");
                return;
            }
            if(!CompositionEnabled)return;
            if(g==null || g.Count!=ResidentGroupSampling.GroupNames.Length || ResidentGroupSampling.GroupNames.Any(k=>!g.ContainsKey(k) || g[k]<0) ||
               g.Values.Sum()!=a.People || checked(g["other_qualified"]+g["clerical"])!=r.QualifiedWorkers ||
               r.ClericalServiceWorkers<0 || r.ClericalServiceWorkers>Math.Min(r.QualifiedServiceWorkers,g["clerical"]))
                throw new InvalidOperationException("The regional skill census or clerical shift exceeds its resident population");
            a.ClericalServiceWorkers=r.ClericalServiceWorkers;
        }

        internal static string LocalDepartureSamplingIdentity(WorldState world,FlowPool pool)
        {
            // The pool keeps its actual causal receipt. Normalize a raw batch
            // reference only to the prior cutoff it names for local sampling.
            string basis=pool.Basis;
            if(basis.StartsWith("batch/",StringComparison.Ordinal))
            {
                var prior=world.Batches.Values.FirstOrDefault(b=>b.Id==basis);
                if(prior!=null)basis=Key("source-month",Number(prior.Month));
            }
            return Key(pool.Origin,pool.Destination,pool.Purpose,Number(pool.StartMonth),Number(pool.DueMonth),
                Key(pool.Route.ToArray()),basis,pool.Authorization);
        }

        // Allocate the month's admitted migrants from the one regional census. The
        // regional totals are apportioned first so splitting a proposal into several
        // destinations cannot change the origin's total composition.
        private void RecordEmigrants(WorldState d,Batch b)
        {
            if(!CompositionEnabled && !QualificationTransportEnabled)return;
            var groups=ResidentCensusNames;
            bool sample=QualificationTransportEnabled || options.Parameters["population_composition"].N("systematic_migration_sampling")==1;
            foreach(var g in b.PostedFlows.Select(id=>d.FlowPools[id]).Where(p=>p.Kind=="migration").GroupBy(p=>p.Origin))
            {
                var regional=b.Regions[g.Key].ResidentGroups;
                var available=regional.ToDictionary(k=>k.Key,k=>k.Value,StringComparer.Ordinal);
                long emigrants=g.Sum(p=>p.People);
                if(emigrants>available.Values.Sum())throw new InvalidOperationException("Insufficient resident population for migration");
                var outbound=sample
                    ? ResidentGroupSampling.Draw(available,emigrants,options.Seed,g.Key,b.Month,"",groups)
                    : Economy.Apportion(available,emigrants,b.Month);
                var journeys=g.Select(pool=>(Pool:pool,LocalKey:LocalDepartureSamplingIdentity(d,pool)))
                    .OrderBy(row=>row.LocalKey,StringComparer.Ordinal).ToArray();
                if(journeys.Select(row=>row.LocalKey).Distinct(StringComparer.Ordinal).Count()!=journeys.Length)
                    throw new InvalidOperationException("Distinct migration postings lack distinct local authority");
                foreach(var journey in journeys)
                {
                    var pool=journey.Pool;
                    var units=sample
                        ? ResidentGroupSampling.Draw(outbound,pool.People,options.Seed,g.Key,b.Month,journey.LocalKey,groups)
                        : Economy.Apportion(outbound,pool.People,b.Month);
                    if(units.Values.Sum()!=pool.People || pool.PeopleGroups.Count!=0)
                        throw new InvalidOperationException("Invalid or repeated migration composition");
                    foreach(var part in units.Where(v=>v.Value>0))
                    {
                        pool.PeopleGroups.Add(part.Key,part.Value);
                        outbound[part.Key]-=part.Value;
                        Add(d.Accounts[pool.Origin],"skill_out/"+part.Key,part.Value);
                    }
                }
                if(outbound.Values.Any(v=>v!=0))throw new InvalidOperationException("An emigrating group lost its destination");
            }
        }

        private void RecordImmigrants(Account destination,FlowPool transit)
        {
            if(!CompositionEnabled && !QualificationTransportEnabled)return;
            var groups=ResidentCensusNames;
            if(transit.Destination!=destination.Id || transit.PeopleGroups.Count==0 ||
               transit.PeopleGroups.Any(v=>v.Value<=0 || !groups.Contains(v.Key)))
                throw new InvalidOperationException("A migration arrived without its original resident composition");

            // The previously committed transit pool is our only source. Story,
            // qualification labels and official appointments keep separate authority.
            var arrival=PeopleNatureGroups.FromTransit(transit);
            foreach(var group in arrival.Slices)
                Add(destination,"skill_in/"+group.Labels["qualification"],group.People);
        }

        private void CheckClericalUse(string domain,Dictionary<string,long> allocated,DomainPlan plan)
        {
            if(plan.ClericalHoursUsed.Count!=0 && (!CompositionEnabled || domain!="public" && domain!="economy"))
                throw new InvalidOperationException("Only a staffed local office or market may charge clerical time");
            foreach(var use in plan.ClericalHoursUsed)
                if(!opening.Regions.ContainsKey(use.Key) || !plan.OfficeHoursUsed.TryGetValue(use.Key,out var total) ||
                    use.Value<0 || use.Value>Math.Min(total,allocated[use.Key]))
                    throw new InvalidOperationException("Clerical work exceeds the assigned shared shift");
            foreach(var f in plan.Facts.Where(f=>f.Topic=="clerical_training_completed"))
                if(!CompositionEnabled || domain!="public")
                    throw new InvalidOperationException("Only the local office may settle clerical training");
        }

        private void CheckClericalTraining(WorldState d,Batch b)
        {
            if(!CompositionEnabled)return;
            foreach(var region in b.Facts["public"].Where(f=>f.Topic=="regional_register_surveyed" ||
                         f.Topic=="regional_register_certified" || f.Topic=="regional_register_unreconciled" ||
                         f.Topic=="register_officer_appointed" || f.Topic=="register_officer_reported_for_duty" ||
                         f.Topic=="clerical_training_completed").GroupBy(f=>f.Subject))
            {
                b.ClericalHoursUsed.TryGetValue(region.Key,out var charged);
                if(region.Any(f=>f.N("clerical_hours")<0) || region.Sum(f=>f.N("clerical_hours"))>charged)
                    throw new InvalidOperationException("One clerical shift cannot settle multiple office tasks");
            }
            var training=b.Facts["public"].Where(f=>f.Topic=="clerical_training_completed").ToList();
            if(training.Count==0)return;
            if(!options.Parameters.TryGetValue("regional_office",out var office) || office.N("in_service_clerical_training")!=1)
                throw new InvalidOperationException("In-service training requires explicit district training authorization");
            // The original district selection board owns the actual paid sessions.
            // Compare its existing monthly balance with all work charged this period.
            var offices=new HashSet<string>(StringComparer.Ordinal);
            foreach(var f in training)
            {
                long trainees=f.N("trained"),price=checked(2*trainees);
                if(!opening.Regions.ContainsKey(f.Subject) || !offices.Add(f.Subject) || trainees<=0 || f.N("as_of")!=b.Month ||
                   f.S("purpose")!="clerical_training" || f.S("controller")!=d.Jurisdictions[f.Subject].Controller ||
                   f.N("clerical_hours")!=trainees || f.N("office_hours")!=price || f.N("workers_used")!=price ||
                   f.N("paid_sessions")!=price || !b.OfficeHoursUsed.TryGetValue(f.Subject,out var hours) || hours<price)
                    throw new InvalidOperationException("Invalid district training settlement for this period");
                string desk="selection/"+f.Subject;
                state.Domains["public"].Rows.TryGetValue(desk,out var old);
                d.Domains["public"].Rows.TryGetValue(desk,out var now);
                long other=b.Facts["public"].Where(v=>v.Subject==f.Subject && v.Topic!="clerical_training_completed" &&
                        v.S("procedure")=="synthetic_local_selection").Sum(v=>v.N("office_hours"));
                if(now==null || price>now.N("spent")-(old?.N("spent")??0)-other)
                    throw new InvalidOperationException("Training exceeds settled board sessions");
            }
        }

        private void CheckRegisterSigner(WorldState d,Batch b,Signal report)
        {
            if(!CompositionEnabled)return;
            var v=report.Values;string rid=v.S("region"),id=v.S("appointment_id");
            if(id.Length==0 || !v.Refs.Contains(id) || v.S("signer_role")!="registrar" ||
               v.N("clerical_hours")!=1 || v.N("signer_on_duty_month")!=b.Month ||
               !b.ClericalHoursUsed.TryGetValue(rid,out var h) || h<1 ||
               !d.Domains["public"].Rows.TryGetValue("desk/"+rid,out var desk) ||
               desk.S("authority")!=d.Jurisdictions[rid].Controller || desk.S("on_duty_appointment")!=id ||
               desk.S("appointment_id")!=id || desk.N("appointed_month",-1)<0 || desk.N("appointed_month")>=b.Month ||
               desk.N("on_duty_month")!=b.Month || desk.N("on_duty_since",-1)<=desk.N("appointed_month") ||
               desk.N("on_duty_since")>=b.Month ||
               !state.Domains["public"].Rows.TryGetValue("desk/"+rid,out var prior) || prior.S("appointment_id")!=id ||
               prior.S("authority")!=desk.S("authority") || prior.S("on_duty_appointment")!=id ||
               !b.Facts["public"].Any(f=>f.Topic=="regional_register_certified" && f.Subject==rid && f.S("appointment_id")==id &&
                   f.S("signer_role")=="registrar" && f.N("signer_on_duty_month")==b.Month && f.Refs.Contains(id)))
                throw new InvalidOperationException("Certification requires the appointed local registrar on duty");
        }
    }
}
