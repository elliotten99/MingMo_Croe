using System;
using System.Linq;
using System.Collections.Generic;
using MingMo.Core;

namespace MingMo.Tests
{
    internal static class RegionalClericalGroupChecks
    {
        const string Region="songjiang";
        static void Need(bool value,string why){if(!value)throw new InvalidOperationException("Clerical group: "+why);}

        static (MonthInput Input,DomainPlan Last) Service(bool authorized,long professionals=2)
        {
            var input=RegionalOfficeDutyChecks.Open();var account=input.Accounts[Region];
            account.QualifiedWorkers=6;account.QualifiedServiceWorkers=4;account.ClericalServiceWorkers=2;
            input.Options.Parameters["regional_office"].Numbers["in_service_clerical_training"]=authorized?1:0;
            RegionalOfficeDutyChecks.Step(input,1,professionals);
            RegionalOfficeDutyChecks.Observe(input,"regional_assessment_return","region:"+Region,1);
            RegionalOfficeDutyChecks.Observe(input,"investment_settled","treasury:ming",1,"register_review",2);
            var survey=RegionalOfficeDutyChecks.Step(input,3,professionals);
            Need(survey.Facts.Any(f=>f.Topic=="regional_register_surveyed" && f.Subject==Region && f.N("clerical_hours")==1),
                "survey did not debit a real professional shift");
            Need(survey.State.Rows[Region].S("clerical_group")==(professionals>=2?"serving":"inactive"),"eligible cohort alone became an institution");
            RegionalOfficeDutyChecks.Observe(input,"investment_settled","treasury:ming",2,"commission_review",3);
            RegionalOfficeDutyChecks.Observe(input,"regional_assessment_return","region:"+Region,2);
            return (input,RegionalOfficeDutyChecks.Step(input,4,professionals));
        }

        static DomainPlan NextNaturalCutoff(MonthInput input, DomainPlan actualPublic)
        {
            var clock=Game.Open(input.Options);clock.AdvanceTo(4*30);
            var prior=clock.State;
            var i=new MonthInput{Opening=input.Opening,Options=input.Options,Accounts=prior.Accounts,State=prior.Domains["environment"],
                Month=5,Year=1640,MonthOfYear=5,Day=150};
            i.PreviousFacts["public"]=actualPublic.Facts;
            return EnvironmentRules.Plan(i);
        }
        public static void Run()
        {
            var yes=Service(true);var no=Service(false);var sparse=Service(true,1);
            var course=yes.Last.Facts.Single(f=>f.Topic=="clerical_training_completed" && f.Subject==Region);
            var funded=yes.Input.State.Rows["selection/"+Region];var reserved=no.Input.State.Rows["selection/"+Region];
            Need(funded.N("financed")==3 && reserved.N("financed")==3 &&
                funded.N("spent")==3 && reserved.N("spent")==1 && course.N("trained")==1 && course.N("office_hours")==2 &&
                course.N("clerical_hours")==1 && course.N("paid_sessions")==2,"same board or same hour paid twice");
            Need(!no.Last.Facts.Any(f=>f.Topic=="clerical_training_completed") &&
                !sparse.Last.Facts.Any(f=>f.Topic=="clerical_training_completed"),"missing authorization or professional base produced a class");
            var withClass=NextNaturalCutoff(yes.Input,yes.Last).Regions[Region];
            var withoutClass=NextNaturalCutoff(no.Input,no.Last).Regions[Region];
            Need(withClass.ResidentGroups["clerical"]==withoutClass.ResidentGroups["clerical"]+1 &&
                withClass.ResidentGroups["other_qualified"]==withoutClass.ResidentGroups["other_qualified"]-1 &&
                withClass.ResidentGroups.Values.Sum()==withoutClass.ResidentGroups.Values.Sum() &&
                withClass.QualifiedWorkers==withoutClass.QualifiedWorkers,"real prior service did not transfer one existing qualification");
            Need(RegionalOfficeDutyChecks.Step(yes.Input,5,1).State.Rows[Region].S("clerical_group")=="dispersed",
                "organisation survived loss of its local skill base");
            Console.WriteLine("RegionalClericalGroupChecks: actual survey, scoped paid training 1/0, next-period occupational transfer and dispersal passed");
        }
    }
}
