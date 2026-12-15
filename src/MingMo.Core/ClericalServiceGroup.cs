using System;
using System.Linq;

namespace MingMo.Core
{
    // A regional professional service group. Its eligible population is observed,
    // never held by the office. Only the existing selection budget can pay a class.
    internal static class ClericalServiceGroup
    {
        internal static void Review(MonthInput input,DomainPlan plan,string region,Record office)
        {
            if(!RegionalOfficeDuty.Enabled(input,region))return;
            var population=LocalInstitutions.Prior(input,"environment","region_social_settled",region);
            if(population==null || !population.Numbers.ContainsKey("clerical_qualified"))return;
            var account=input.Accounts[region];
            var authority=input.Jurisdictions[region].Controller;
            var prior=office.S("clerical_group");
            long clerks=Math.Min(population.N("clerical_qualified"),account.QualifiedWorkers);
            bool worked=plan.Facts.Any(f=>f.Subject==region && f.N("clerical_hours")>0 &&
                (f.Topic=="regional_register_surveyed" || f.Topic=="regional_register_certified"));
            // A paid local service and a local pool able to sustain it establish the
            // organisation. Neither this status nor the office counts new residents.
            bool established=prior=="serving" || prior=="available" || prior=="teaching" || prior=="idle";
            string status;
            if(clerks<2)status=established?"dispersed":"inactive";
            else if(worked)status="serving";
            else if(!established)status="inactive";
            else status=account.ClericalServiceWorkers>0?"available":"idle";
            office.Text["clerical_group"]=status;
            if((!established && status=="serving") || (established && status=="dispersed"))
            {
                var change=new Fact{Topic="regional_clerical_group_changed",Subject=region,Basis=population.Basis};
                change.Text["previous"]=prior;change.Text["current"]=status;
                change.Numbers["eligible_local_clerks"]=clerks;plan.Facts.Add(change);
            }
            if(prior!="serving" || status=="dispersed" || !input.Options.Parameters.TryGetValue("regional_office",out var scope) ||
                scope.N("in_service_clerical_training")!=1)return;
            var board=plan.State.Row("selection/"+region);
            if(board.S("authority")!=authority || board.N("credits")<2)return;
            var demand=input.Observations("region:"+region,"regional_assessment_return").FirstOrDefault(n=>
                n.Source==n.Recipient && n.Status=="received" && n.SourceMonth>0 && n.SourceMonth<n.ReceivedMonth && n.ReceivedMonth<input.Month &&
                n.Values.S("region")==region && n.Values.S("controller")==authority &&
                n.Values.S("collector")==input.Jurisdictions[region].Collector && n.Values.N("as_of")==n.SourceMonth &&
                n.Values.N("register_due")>0 && input.Month-n.SourceMonth<=4);
            if(demand==null)return;
            plan.ClericalHoursUsed.TryGetValue(region,out var usedClerical);
            var used=plan.OfficeHoursUsed[region];
            long mentors=Math.Max(0,account.ClericalServiceWorkers-usedClerical);
            long learners=Math.Max(0,account.QualifiedServiceWorkers-account.ClericalServiceWorkers-(used-usedClerical));
            long trained=Math.Min(Math.Min(mentors,learners),Math.Min(board.N("credits")/2,Math.Max(0,population.N("qualified")-clerks)));
            if (Game.ReadBaseline(input.Options) == Game.WorldBaseline)
                trained = Math.Min(trained, input.Environment.Rows[Continuity.TeachingClock.Prefix + region].N("clerical_pairs"));
            if(trained<=0)return;
            long sessions=checked(trained*2);
            var delivered=new Fact{Topic="clerical_training_completed",Subject=region,Basis="clerical-training/"+region+"/"+input.Month.ToString(System.Globalization.CultureInfo.InvariantCulture)};
            delivered.Text["purpose"]="clerical_training";delivered.Text["authorization_basis"]="synthetic_in_service_training_permission";
            delivered.Refs.Add(demand.Id);
            delivered.Numbers["as_of"]=input.Month;delivered.Numbers["trained"]=trained;
            delivered.Numbers["workers_used"]=sessions;delivered.Numbers["clerical_hours"]=trained;
            delivered.Numbers["paid_sessions"]=sessions;
            LocalInstitutions.BoardWork(plan,region,board,delivered,sessions);
            plan.ClericalHoursUsed[region]=checked(usedClerical+trained);
            office.Text["clerical_group"]="teaching";
        }
    }
}
