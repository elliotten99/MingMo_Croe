using System;
using System.Linq;
using MingMo.Core;
namespace MingMo.Tests
{
public static class EnvironmentDynamicsChecks
{
 // Numerical examples below are synthetic boundary checks, not historical magnitudes.
 static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
 static Record Food(long consumed){var r=new Record();r.Numbers["need"]=10;r.Numbers["consumed"]=consumed;r.Numbers["production"]=10;return r;}
 static EnvironmentDefinition Nature(long opening=20,long storage=100,long release=20,long recharge=20)
 {
  var d=new EnvironmentDefinition();d.Policy=new NaturePolicy{BirthRateBp=0,BaseDeathRateBp=0,HungerDeathRateBp=0,WeatherVariationBp=0};
  d.Basins.Add("b",new BasinDefinition{OpeningWater=opening,StorageCapacity=storage,ReleaseCapacity=release,RechargeByMonth=System.Linq.Enumerable.Repeat(recharge,12).ToArray()});
  d.Regions.Add("r",new RegionEnvironmentDefinition{ReferencePeople=100,Basin="b",InfrastructureAssetUnits=10,YieldPerHarvest=100,NeedPerMonth=20,WaterNeed=10,SoilCapacity=10,OpeningSoilWater=10,GrowingMonths=System.Linq.Enumerable.Range(1,12).ToArray(),HarvestMonths=System.Linq.Enumerable.Range(1,12).ToArray(),YieldByMonthBp=System.Linq.Enumerable.Repeat(10000,12).ToArray()});return d;
 }
 static EnvironmentPlan Step(EnvironmentDefinition d,EnvironmentState state,int month,System.Collections.Generic.List<EnvironmentalModifier> mods=null,System.Collections.Generic.Dictionary<string,Record> recovery=null)
 {return EnvironmentRules.PlanMonth(d,state,new System.Collections.Generic.Dictionary<string,PopulationSnapshot>{{"r",new PopulationSnapshot{People=100,Grain=1000,Need=20}}},mods??new System.Collections.Generic.List<EnvironmentalModifier>(),month,month*30,1640+(month-1)/12,(month-1)%12+1,0,recovery:recovery);}
 static void Water(EnvironmentState s)
 {
  foreach(var b in s.Ledger.Values)
  {
   Check(b.OpeningWater+b.Recharge==b.ClosingWater+b.Evaporation+b.PressureLoss+b.CropUse+b.ProcessingUse+b.Spill,"global real water");
   foreach(var r in b.Regions.Values)Check(r.OpeningSoil+r.OpeningFrozen+r.Irrigation==r.ClosingSoil+r.ClosingFrozen+r.Evaporation+r.PressureLoss+r.CropUse+r.Runoff,"liquid and frozen soil water");
  }
 }
 static void NaturalDynamics()
 {
  var d=Nature();var cold=new System.Collections.Generic.List<EnvironmentalModifier>{new EnvironmentalModifier{Source="synthetic/cold",Target="r",Channel="freeze_water_bp",Value=10000,StartMonth=1,EndMonth=1}};
  var p=Step(d,EnvironmentRules.InitialState(d),1,cold);Check(p.State.Regions["r"].FrozenWater==10&&p.Regions["r"].Produced==0,"frozen real water blocks crop roots");Water(p.State);
  p=Step(d,p.State,2);Check(p.State.Regions["r"].FrozenWater==7&&p.Regions["r"].Produced>0&&p.Regions["r"].Produced<100,"finite thaw after cold ends");Water(p.State);
  d=Nature(0,0,10,20);var flood=new System.Collections.Generic.List<EnvironmentalModifier>{new EnvironmentalModifier{Source="synthetic/wet",Target="b",Channel="recharge_gain_bp",Value=10000,StartMonth=1,EndMonth=1}};
  var exposed=Step(d,EnvironmentRules.InitialState(d),1,flood);Check(exposed.State.Regions["r"].InfrastructureDamage>0&&exposed.State.Regions["r"].FloodExposureWater>0,"only actual additional runoff overflow creates damage");
  var untouched=Step(d,EnvironmentRules.InitialState(d),1);Check(untouched.State.Regions["r"].InfrastructureDamage==0,"routine drainage alone is not a flood disaster");
  var repaired=exposed.State;var damaged=exposed.State;long fixedGrain=0,damagedGrain=0;
  for(int m=2;m<=6;m++)
  {
   var service=new Record();service.Numbers["reconstruction_units"]=100;var repair=m==2?new System.Collections.Generic.Dictionary<string,Record>{{"r",service}}:null;
   var good=Step(d,repaired,m,recovery:repair);var bad=Step(d,damaged,m);repaired=good.State;damaged=bad.State;fixedGrain+=good.Regions["r"].Produced;damagedGrain+=bad.Regions["r"].Produced;Water(repaired);Water(damaged);
  }
  Check(repaired.Regions["r"].InfrastructureDamage==0&&damaged.Regions["r"].InfrastructureDamage>0&&fixedGrain>damagedGrain,"bounded existing damage repair restores later real irrigation and grain");
  d=Nature(100,100,0,20);d.Regions["r"].WaterNeed=0;d.Regions["r"].InfrastructureAssetUnits=0;d.Regions["r"].SoilCapacity=0;d.Regions["r"].OpeningSoilWater=0;
  var dry=new System.Collections.Generic.List<EnvironmentalModifier>{new EnvironmentalModifier{Source="synthetic/dry",Target="b",Channel="recharge_loss_bp",Value=10000,StartMonth=1,EndMonth=1}};
  var loss=Step(d,EnvironmentRules.InitialState(d),1,dry);Check(loss.State.Basins["b"].Water==100&&loss.State.Ledger["1"].Recharge==0,"rain loss cannot delete the old reservoir");
  loss=Step(d,loss.State,2);Check(loss.State.Ledger["2"].Recharge==20,"finite risk window restores baseline new supply");Water(loss.State);
  bool rejected=false;try{Step(d,EnvironmentRules.InitialState(d),1,new System.Collections.Generic.List<EnvironmentalModifier>{new EnvironmentalModifier{Source="same_effect",Target="r",Channel="water_loss_bp",Value=1000,StartMonth=1,EndMonth=1},new EnvironmentalModifier{Source="same_effect",Target="b",Channel="recharge_loss_bp",Value=1000,StartMonth=1,EndMonth=1}});}catch(ArgumentException){rejected=true;}
  Check(rejected,"the same physical source cannot debit a region and its basin through different channels");
  d=Nature();var quake=new System.Collections.Generic.List<EnvironmentalModifier>{new EnvironmentalModifier{Source="synthetic/local_quake",Target="r",Channel="infrastructure_shock_bp",Value=2000,StartMonth=1,EndMonth=3}};
  var shaken=Step(d,EnvironmentRules.InitialState(d),1,quake);Check(shaken.State.Regions["r"].InfrastructureDamage==2&&shaken.State.ShockEvents.Count==1,"single local exposure damages only declared remaining assets");
  shaken=Step(d,shaken.State,2,quake);Check(shaken.State.Regions["r"].InfrastructureDamage==2&&shaken.State.ShockEvents.Count==1,"same event cannot damage again in its coarse window");
  var proof=new Record();proof.Numbers["reconstruction_units"]=1;shaken=Step(d,shaken.State,3,quake,new System.Collections.Generic.Dictionary<string,Record>{{"r",proof}});
  Check(shaken.State.Regions["r"].InfrastructureDamage==1&&shaken.State.Regions["r"].InfrastructureRepaired==1,"real prior repair works without replaying the earthquake");
  var noExposure=Step(d,EnvironmentRules.InitialState(d),1);Check(noExposure.State.Regions["r"].InfrastructureDamage==0&&noExposure.State.ShockEvents.Count==0,"no proposed historical exposure gives no earthquake damage");
  d.Regions["r"].InfrastructureAssetUnits=0;var noAssets=Step(d,EnvironmentRules.InitialState(d),1,quake);Check(noAssets.State.Regions["r"].InfrastructureDamage==0&&noAssets.State.ShockEvents.Count==1,"receiving an earthquake with no modelled assets cannot manufacture a loss");
  Console.WriteLine("NaturalDynamics: actual cold/thaw, flood damage, delayed repair and recharge-only risk passed");
 }
 public static void Run()
 {
  CareHealthChecks.Run();
  var a=new Account{People=100};var state=PopulationPressure.Initial(100);PopulationPressurePlan p=null;
  for(int m=1;m<=6;m++){p=PopulationPressure.Advance("r",m,state,a,m==1?null:Food(0),null,null);state=p.State;Check(p.Audit.N("infirm")+p.Audit.N("strained")+p.Audit.N("recovering")+p.Audit.N("stable_people")==100,"group partition");}
  Check(p.FrailtyBp>0&&p.MigrationPressure>0&&p.NutritionWorkLossBp>0,"actual persistent distress");long debt=state.N("nutrition_debt_bp");
  var care=new Record();care.Numbers["care_completed"]=5;var recovery=new Record();recovery.Numbers["reconstruction_units"]=2;recovery.Numbers["care_units"]=5;
  p=PopulationPressure.Advance("r",7,state,a,Food(10),care,recovery);Check(p.State.N("nutrition_debt_bp")==debt,"one full meal does not instantly heal");
  var recovering=p.State;
  p=PopulationPressure.Advance("r",8,recovering,a,Food(10),care,recovery);Check(p.State.N("nutrition_debt_bp")<debt&&p.Audit.N("livelihood_repaired")>0,"actual sustained food/care/repair restore");
  var assisted=new Record();assisted.Numbers["care_completed"]=5;assisted.Numbers["medicine_used"]=2;
  var medicineRecovery=PopulationPressure.Advance("r",8,recovering,a,Food(10),assisted,recovery);
  Check(medicineRecovery.Audit.N("frailty_recovered_bp")>p.Audit.N("frailty_recovered_bp"),"actual medicine-assisted care changes an existing health risk after sustained food");
  var snapshot=new PopulationSnapshot{People=20,Grain=100,CareMedicine=3};var cfg=new RegionEnvironmentDefinition{ReferencePeople=20,NeedPerMonth=20,Society=new SocietyProfile{DependentShareBp=0,CareNeedBp=5000,CareSlots=4,MedicineCareSlots=2,InitialQualifiedBp=10000,TrainingSlots=0}};
  var soc=SocietyRules.PlanMonth("r",1,cfg,SocietyRules.InitialState(20,cfg.Society),snapshot,20);
  Check(soc.MedicineUsed==2&&soc.Audit.MedicineCareWorkers==2,"real qualified care consumes finite stored medicine");snapshot.CareMedicine=0;
  Check(SocietyRules.PlanMonth("r",1,cfg,SocietyRules.InitialState(20,cfg.Society),snapshot,20).MedicineUsed==0,"no medicine from a promise");
  var serviceCfg=new RegionEnvironmentDefinition{ReferencePeople=20,NeedPerMonth=20,Society=new SocietyProfile{CareSlots=0,TrainingSlots=0}};
  var serviceAccount=new PopulationSnapshot{People=20,Grain=100,ServiceLaborDue=5,PublicLaborDue=3};
  var shift=SocietyRules.PlanMonth("s",1,serviceCfg,SocietyRules.InitialState(20,serviceCfg.Society),serviceAccount,20);
  Check(shift.ServiceWorkers==5&&shift.Audit.PublicLaborUsed==3&&shift.ProductiveWorkers==12,"paid shift and routine work use one healthy pool");
  serviceAccount.ServiceLaborDue=100;serviceAccount.PublicLaborDue=100;shift=SocietyRules.PlanMonth("s",1,serviceCfg,SocietyRules.InitialState(20,serviceCfg.Society),serviceAccount,20);
  Check(shift.ServiceWorkers==20&&shift.Audit.PublicLaborUsed==0&&shift.ProductiveWorkers==0,"paid shifts capped by real people before other public work");
  NaturalDynamics();
  Console.WriteLine("EnvironmentDynamicsChecks: pressure, recovery, finite shifts, medicine and physical weather passed");
 }
}

}
