using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core;

namespace MingMo.Tests
{
    // Uses existing opening profiles only. Counterfactual removes one declared care
    // capacity; no new district, clinical rate, money, medicine or population is added.
    public static class NatureFeedbackChecks
    {
        const string R="middle_yangtze";
        public static object Evidence;
        static void Check(bool ok,string why){if(!ok)throw new InvalidOperationException("NatureFeedbackChecks: "+why);}
        static WorldOptions Options()
        {
            var o=new WorldOptions{Seed=0,StartYear=1640,HistoryEnabled=false};
            foreach(var id in new[]{"building_assets","cabinet_opportunity","repair_procurement"})
            {o.Parameters[id]=new Record();o.Parameters[id].Numbers["enabled"]=1;}
            o.Parameters["repair_procurement"].Text["mode"]="purchase";return o;
        }
        static IEnumerable<DomainRule> Rules()
        {
            yield return new DomainRule("land","tenure/1",LandTenure.Initial,LandTenure.Plan){ImplementationId=SourceIdentity.Sha256};
            yield return new DomainRule("nonfarm","textiles/2",Nonfarm.Initial,Nonfarm.Plan){ImplementationId=SourceIdentity.Sha256};
            yield return new DomainRule("environment","environment/1",EnvironmentRules.Initial,EnvironmentRules.Plan){ImplementationId=SourceIdentity.Sha256};
            yield return new DomainRule("history","history/1",History.Initial,History.Plan){ImplementationId=SourceIdentity.Sha256};
            yield return new DomainRule("polities","polities/2",Polities.Initial,Polities.Plan){ImplementationId=SourceIdentity.Sha256};
            yield return new DomainRule("economy","economy/1",Economy.Initial,Economy.Plan){ImplementationId=SourceIdentity.Sha256};
            yield return new DomainRule("public","public/1",PublicWorks.Initial,PublicWorks.Plan){ImplementationId=SourceIdentity.Sha256};
        }
        static World Open(bool cut)
        {
            var options=Options();var opening=Geography.Create(options);
            if(cut){Check(opening.Regions[R].N("care_slots")>0,"control must remove an existing positive capacity");opening.Regions[R].Numbers["care_slots"]=0;OpeningEvidence.Apply(opening);}
            return new World(opening,options,Rules());
        }
        static Fact Fact(Batch b,string topic)
        {return b.Facts["environment"].Single(f=>f.Topic==topic&&f.Subject==R);}
        static Dictionary<string,object> Frame(WorldState state,int month)
        {
            var b=state.Batches[month];var s=Fact(b,"region_social_settled");var e=Fact(b,"region_environment_settled");
            return new Dictionary<string,object>{{"month",month},{"batch",b.Id},{"care_need",s.N("care_need")},{"care_completed",s.N("care_completed")},
                {"care_workers",s.N("care_workers")},{"care_waiting",s.N("care_waiting")},{"external_care_completed",s.N("external_care_completed")},
                {"medicine_used",s.N("medicine_used")},{"public_labor_used",s.N("public_labor_used")},{"service_workers",s.N("service_workers")},
                {"productive_workers",s.N("productive_workers")},{"able_workers",e.N("able_workers")},{"production",e.N("production")},
                {"consumed",e.N("consumed")},{"need",e.N("need")},{"water_used",e.N("water_used")},{"water_need",e.N("water_need")}};
        }
        static List<Dictionary<string,object>> TaxRows(WorldState state)
        {
            return state.FlowPools.Values.Where(f=>f.Kind=="tax"&&f.Origin==R&&f.Status=="settled").Select(f=>new Dictionary<string,object>{
                {"id",f.Id},{"basis",f.Basis},{"destination",f.Destination},{"silver",f.Silver},
                {"start_month",f.StartMonth},{"due_month",f.DueMonth},{"settled_month",f.SettledMonth}}).ToList();
        }
        static Record Food(RegionSpec r,bool full)
        {var x=new Record();x.Numbers["need"]=r.NeedPerMonth;x.Numbers["consumed"]=full?r.NeedPerMonth:0;x.Numbers["production"]=r.YieldPerMonth;return x;}
        static object FoodAndEligibleCare()
        {
            var region=Geography.Create(Options()).Regions[R];var account=new Account{People=region.People};var state=PopulationPressure.Initial(account.People);
            for(int m=1;m<=6;m++)state=PopulationPressure.Advance(R,m,state,account,m==1?null:Food(region,false),null,null).State;
            long oldDebt=state.N("nutrition_debt_bp");var care=new Record();care.Numbers["care_completed"]=region.N("care_slots");
            var first=PopulationPressure.Advance(R,7,state,account,Food(region,true),care,null);
            Check(first.State.N("nutrition_debt_bp")==oldDebt,"one full period cannot erase persistent malnutrition");
            var ordinary=PopulationPressure.Advance(R,8,first.State,account,Food(region,true),care,null);
            var assisted=new Record();assisted.Numbers["care_completed"]=region.N("care_slots");assisted.Numbers["medicine_used"]=region.N("medicine_care_slots");
            var medical=PopulationPressure.Advance(R,8,first.State,account,Food(region,true),assisted,null);
            Check(ordinary.Audit.N("nutrition_recovered_bp")>0&&medical.Audit.N("frailty_recovered_bp")>=ordinary.Audit.N("frailty_recovered_bp"),"eligible prior care and food have a later measured recovery");
            if(region.N("medicine_care_slots")>0)Check(medical.Audit.N("frailty_recovered_bp")>ordinary.Audit.N("frailty_recovered_bp"),"eligible supplied medicine improves existing frailty relative to the same prior state");
            var hungry=PopulationPressure.Advance(R,8,first.State,account,Food(region,false),assisted,null);
            Check(hungry.Audit.N("nutrition_recovered_bp")==0&&hungry.Audit.N("frailty_recovered_bp")==0,"care without actual food need not restore chronic health");
            return new Dictionary<string,object>{{"old_debt",oldDebt},{"one_full_period_debt",first.State.N("nutrition_debt_bp")},
                {"ordinary_recovery",ordinary.Audit.N("frailty_recovered_bp")},{"medicine_assisted_recovery",medical.Audit.N("frailty_recovered_bp")},
                {"still_hungry_recovery",hungry.Audit.N("frailty_recovered_bp")},{"scope","pure response boundary; actual delivery and patient work are proven separately"}};
        }
        public static void Run()
        {
            var food=FoodAndEligibleCare();var baseline=Open(false);var control=Open(true);
            var left=new List<Dictionary<string,object>>();var right=new List<Dictionary<string,object>>();var positive=new List<int>();
            for(int month=1;month<=18;month++)
            {
                baseline.AdvanceTo(month*30);control.AdvanceTo(month*30);var a=baseline.State;var b=control.State;
                left.Add(Frame(a,month));right.Add(Frame(b,month));
                var x=Fact(a.Batches[month],"region_environment_settled");var y=Fact(b.Batches[month],"region_environment_settled");
                if(x.N("production")>y.N("production"))positive.Add(month);
                foreach(var st in new[]{a,b})
                {
                    var s=Fact(st.Batches[month],"region_social_settled");
                    Check(s.N("productive_workers")+s.N("care_need")+s.N("care_workers")+s.N("students")+s.N("teachers")+
                        s.N("public_labor_used")+s.N("service_workers")+s.N("qualified_service_workers")+s.N("household_formation_workers")<=s.N("working_age"),"care and production cannot reuse an actual adult worker-month");
                }
            }
            Check((long)left[0]["care_workers"]>(long)right[0]["care_workers"],"existing care really costs first-period labor");
            Check((long)left[0]["care_waiting"]<(long)right[0]["care_waiting"],"performed care reduces existing waiting");
            Check(positive.Count>0,"this effective normal opening needs a later actual harvest response");
            var endA=baseline.State;var endB=control.State;
            var taxA=endA.FlowPools.Values.Where(f=>f.Kind=="tax"&&f.Origin==R&&f.Status=="settled").Sum(f=>f.Silver);
            var taxB=endB.FlowPools.Values.Where(f=>f.Kind=="tax"&&f.Origin==R&&f.Status=="settled").Sum(f=>f.Silver);
            Evidence=new Dictionary<string,object>{{"rule_source",SourceIdentity.Sha256},{"region",R},{"months",18},{"control","only existing care_slots changed to zero in the frozen opening; all seven handlers are actual"},
                {"baseline",left},{"cut_care",right},{"positive_harvest_periods",positive},{"settled_tax_baseline",taxA},{"settled_tax_cut_care",taxB},
                {"baseline_settled_tax_pools",TaxRows(endA)},{"cut_settled_tax_pools",TaxRows(endB)},
                {"food_boundary",food},{"baseline_state_sha256",baseline.StateHash()},{"cut_state_sha256",control.StateHash()}};
            Console.WriteLine("NatureFeedbackChecks: actual care labor -> later harvest at "+string.Join(",",positive)+"; settled tax "+taxA+"/"+taxB+"; eligible food/care and hungry no-effect boundaries passed");
        }
    }
}
