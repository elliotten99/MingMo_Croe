using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core;

namespace MingMo.Tests
{
    public static class PopulationCompositionChecks
    {
        static void Check(bool ok,string why){if(!ok)throw new InvalidOperationException("PopulationCompositionChecks: "+why);}
        static RegionEnvironmentDefinition Profile(long clerks)
        {
            var r=Geography.Create(new WorldOptions{StartYear=1627,Seed=29}).Regions["central_plains"];
            return new RegionEnvironmentDefinition{ReferencePeople=r.People,NeedPerMonth=r.NeedPerMonth,Society=new SocietyProfile{
                CompositionEnabled=true,InitialClericalQualified=clerks,DependentShareBp=(int)r.N("dependent_share_bp"),MaturityMonths=(int)r.N("maturity_months",216),
                CareNeedBp=(int)r.N("care_need_bp"),CareSlots=r.N("care_slots"),MedicineCareSlots=r.N("medicine_care_slots"),CareLaborPerSlot=(int)r.N("care_labor_per_slot"),
                TrainingSlots=r.N("training_slots"),TrainingMonths=(int)r.N("training_months"),StudentsPerTeacher=(int)r.N("students_per_teacher"),InitialQualifiedBp=(int)r.N("initial_qualified_bp"),
                QualifiedYieldBonusBp=(int)r.N("qualified_yield_bonus_bp"),QualifiedServiceSlots=r.N("qualified_service_slots"),CustomPriority=r.S("custom_priority")}};
        }
        static PopulationSnapshot Account(SocietyState state)
        {return new PopulationSnapshot{People=state.ObservedPeople,Births=state.SeenBirths,Deaths=state.SeenDeaths,MigrationIn=state.SeenMigrationIn,MigrationOut=state.SeenMigrationOut};}
        static Dictionary<string,long> Groups(SocietyState s)
        {return new Dictionary<string,long>{{"clerical",s.ClericalQualified},{"other_qualified",s.Qualified-s.ClericalQualified},{"other_residents",s.ObservedPeople-s.Qualified}};}
        static void SamePopulationDifferentSkills()
        {
            var low=Profile(1);var high=Profile(4);long people=low.ReferencePeople;
            var a=SocietyRules.InitialState(people,low.Society);var b=SocietyRules.InitialState(people,high.Society);
            var x=SocietyRules.PlanMonth("central_plains",1,low,a,Account(a),people);var y=SocietyRules.PlanMonth("central_plains",1,high,b,Account(b),people);
            Check(x.QualifiedWorkers==y.QualifiedWorkers&&x.ProductiveWorkers==y.ProductiveWorkers&&x.ProductiveUnits==y.ProductiveUnits,"occupational split cannot create people, general qualifications or extra ordinary labor");
            Check(y.ClericalServiceWorkers>x.ClericalServiceWorkers,"same residents with actual different clerical skills must expose a different staffed subset");
            var ga=SocietyRules.CloseComposition(x,Account(a),1,1,low);var gb=SocietyRules.CloseComposition(y,Account(b),1,1,high);
            Check(ga.Values.Sum()==people&&gb.Values.Sum()==people,"birth/death closure preserves the one resident census");
            Console.WriteLine("composition same people="+people+" general-qualified="+x.QualifiedWorkers+" clerical staffed="+x.ClericalServiceWorkers+"/"+y.ClericalServiceWorkers);
        }
        static void TrueDepartureAndArrival()
        {
            var cfg=Profile(4);var s=SocietyRules.InitialState(cfg.ReferencePeople,cfg.Society);var a=Account(s);a.People-=1;a.MigrationOut=1;a.GroupOut["clerical"]=1;
            var departed=SocietyRules.PlanMonth("source",1,cfg,s,a,a.People,trainingAllowed:false);
            Check(departed.State.ClericalQualified==3&&departed.QualifiedWorkers==s.Qualified-1&&departed.Audit.ClericalMigrationOut==1&&departed.Audit.LostQualifications==1,"one true clerical departure must be removed exactly once");
            var closed=SocietyRules.CloseComposition(departed,a,0,0,cfg);Check(closed.Values.Sum()==a.People,"source population not cloned");
            var destCfg=Profile(1);var dest=SocietyRules.InitialState(destCfg.ReferencePeople,destCfg.Society);var incoming=Account(dest);incoming.People++;incoming.MigrationIn=1;incoming.GroupIn["clerical"]=1;
            var arrived=SocietyRules.PlanMonth("destination",1,destCfg,dest,incoming,incoming.People,trainingAllowed:false);
            Check(arrived.State.ClericalQualified==2&&arrived.QualifiedWorkers==dest.Qualified+1&&arrived.Audit.ClericalMigrationIn==1,"only actual classified arrival adds its exact existing skill");
            var next=Account(departed.State);next.GroupOut["clerical"]=1;var repeat=SocietyRules.PlanMonth("source",2,cfg,departed.State,next,next.People,trainingAllowed:false);
            Check(repeat.Audit.ClericalMigrationOut==0&&repeat.State.ClericalQualified==3,"same cumulative real departure cannot be removed twice");
            var ordinary=SocietyRules.InitialState(cfg.ReferencePeople,cfg.Society);var untyped=Account(ordinary);untyped.People++;untyped.MigrationIn=1;untyped.GroupIn["other_residents"]=1;
            var unknown=SocietyRules.PlanMonth("destination",1,cfg,ordinary,untyped,untyped.People,trainingAllowed:false);
            Check(unknown.QualifiedWorkers==ordinary.Qualified&&unknown.State.ClericalQualified==ordinary.ClericalQualified,"an unclassified arrival must not acquire invented qualifications");
        }
        static void CompletedTrainingOnly()
        {
            var cfg=Profile(1);var s=SocietyRules.InitialState(cfg.ReferencePeople,cfg.Society);var first=SocietyRules.PlanMonth("central_plains",1,cfg,s,Account(s),s.ObservedPeople,trainingAllowed:false);
            SocietyRules.CloseComposition(first,Account(s),0,0,cfg);var a=Account(first.State);var proof=new Record();proof.Text["proof_id"]="aggregate-class/central_plains/1";proof.Numbers["as_of"]=1;proof.Numbers["trained"]=1;proof.Numbers["workers_used"]=2;
            var baseline=SocietyRules.PlanMonth("central_plains",2,cfg,first.State,a,a.People,trainingAllowed:false);
            var actual=SocietyRules.PlanMonth("central_plains",2,cfg,first.State,a,a.People,trainingAllowed:false,clericalTraining:proof);
            Check(actual.State.ClericalQualified==baseline.State.ClericalQualified+1&&actual.QualifiedWorkers==baseline.QualifiedWorkers&&actual.State.ObservedPeople==baseline.State.ObservedPeople,"actual completed class only reclassifies an existing qualified resident");
            Check(actual.Audit.ClericalTrained==1&&baseline.Audit.ClericalTrained==0,"an intent without completed prior service has no training effect");
            SocietyRules.CloseComposition(actual,a,0,0,cfg);proof.Numbers["as_of"]=2;
            var repeated=SocietyRules.PlanMonth("central_plains",3,cfg,actual.State,Account(actual.State),a.People,trainingAllowed:false,clericalTraining:proof);
            Check(repeated.Audit.ClericalTrained==0,"the latest completed class cannot be applied twice");
        }
        static void RejectsUnbackedAndRepeatedClosure()
        {
            var cfg=Profile(4);var s=SocietyRules.InitialState(cfg.ReferencePeople,cfg.Society);var a=Account(s);a.People++;a.MigrationIn=1;bool denied=false;
            try{SocietyRules.PlanMonth("central_plains",1,cfg,s,a,a.People);}catch(ArgumentException){denied=true;}Check(denied,"population movement without exact skill groups must be rejected");
            a=Account(s);var p=SocietyRules.PlanMonth("central_plains",1,cfg,s,a,a.People);SocietyRules.CloseComposition(p,a,1,1,cfg);denied=false;
            try{SocietyRules.CloseComposition(p,a,1,1,cfg);}catch(ArgumentException){denied=true;}Check(denied,"same month's births/deaths cannot close twice");
        }
        public static void Run(){RejectsUnbackedAndRepeatedClosure();SamePopulationDifferentSkills();TrueDepartureAndArrival();CompletedTrainingOnly();Console.WriteLine("PopulationCompositionChecks: three aggregate skill/labor/demographic contracts passed");}
    }
}
