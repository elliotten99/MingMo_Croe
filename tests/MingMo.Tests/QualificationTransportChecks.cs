using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core;

namespace MingMo.Tests
{
 // Domain contract tests. These detached inputs stand for CORE-verified posting;
 // they are not a migration simulator and do not claim a full World trajectory.
 public static class QualificationTransportChecks
 {
  static int checks;
  static void Check(bool b,string why){if(!b)throw new InvalidOperationException(why);++checks;}
  static void Reject(Action a,string why){try{a();}catch(ArgumentException){++checks;return;}catch(InvalidOperationException){++checks;return;}throw new InvalidOperationException(why);}
  static WorldOptions Options()=>new WorldOptions{StartYear=1644,Seed=29,HistoryEnabled=false};
  static Opening Opening(bool on,bool composition=false)
  {
   var o=Geography.Create(Options());if(on)o.Metadata.Numbers["qualification_transport_enabled"]=1;
   if(composition){o.Metadata.Numbers["population_composition_enabled"]=1;foreach(var r in o.Regions.Values)r.Numbers["initial_clerical_qualified"]=0;}
   return o;
  }
  static SortedDictionary<string,Account> Accounts()=>Game.Open(Options()).State.Accounts;
  static DomainPlan Plan(Opening o,DomainState state,SortedDictionary<string,Account> accounts,int month)
  {return EnvironmentRules.Plan(new MonthInput{Opening=o,State=state,Accounts=accounts,Options=Options(),Month=month,Day=month*30,Year=o.StartYear+(o.StartMonth-1+month-1)/12,MonthOfYear=(o.StartMonth-1+month-1)%12+1,Seed=29});}
  static void ApplyNature(SortedDictionary<string,Account> accounts,DomainPlan plan)
  {
   foreach(var p in plan.Regions){var a=accounts[p.Key];var r=p.Value;a.People+=r.Births-r.Deaths;a.Births+=r.Births;a.Deaths+=r.Deaths;a.Grain+=r.Produced-r.Consumed;a.Need=r.Need;}
  }
  public static void Run()
  {
   checks=0;var off=Opening(false);var offPlan=Plan(off,EnvironmentRules.Initial(off),Accounts(),1);
   Check(offPlan.Regions.Values.All(r=>r.ResidentGroups.Count==0),"off must retain original unclassified projection");
   Check(!offPlan.Facts.Any(f=>f.Topic=="resident_qualification_settled"),"off must not emit a new qualification census");
   var o=Opening(true);var initial=EnvironmentRules.Initial(o);var accounts=Accounts();
   long sourceQ=initial.Rows["social/shuntian"].N("qualified"),destQ=initial.Rows["social/jianghuai"].N("qualified");
   Check(sourceQ>0&&destQ>0,"qualification comes from the existing local social opening");
   // Frozen authoritative inputs after a one-person qualified departure/arrival.
   // No rule here selects or executes either population movement.
   accounts["shuntian"].People--;accounts["shuntian"].MigrationOut=1;accounts["shuntian"].Numbers["skill_out/qualified"]=1;
   accounts["jianghuai"].People++;accounts["jianghuai"].MigrationIn=1;accounts["jianghuai"].Numbers["skill_in/qualified"]=1;
   var first=Plan(o,initial,accounts,1);
   Check(first.Regions["shuntian"].QualifiedWorkers==sourceQ-1,"actual known source qualification removed exactly once");
   Check(first.Regions["jianghuai"].QualifiedWorkers==destQ+1,"actual known arrival preserves original general qualification");
   foreach(var p in first.Regions)
   {
    Check(p.Value.ResidentGroups.Count==2&&p.Value.ResidentGroups.ContainsKey("qualified")&&p.Value.ResidentGroups.ContainsKey("qualification_unknown"),"only two general qualification statuses leave NAT");
    Check(p.Value.ResidentGroups.Values.Sum()==accounts[p.Key].People+p.Value.Births-p.Value.Deaths,"no residents cloned by qualification projection");
    Check(p.Value.ClericalServiceWorkers==0,"unknown specialist capability is never granted");
    Check(p.Value.QualifiedServiceWorkers<=p.Value.QualifiedWorkers,"general service remains bounded by actual qualifications");
   }
   Check(first.Facts.Where(f=>f.Topic=="resident_qualification_settled").All(f=>!f.Numbers.Keys.Any(k=>k.Contains("clerical"))),"new exact qualification record makes no specialist assertion");
   Check(!first.Facts.Any(f=>f.Topic.Contains("appointed")||f.Topic.Contains("certified")),"qualification transport cannot grant employment or signing authority");
   ApplyNature(accounts,first);var second=Plan(o,first.State,accounts,2);
   Check(second.Facts.Single(f=>f.Topic=="region_social_settled"&&f.Subject=="shuntian").N("migration_out")==0,"same cumulative departure cannot be consumed twice");
   Check(second.Facts.Single(f=>f.Topic=="region_social_settled"&&f.Subject=="jianghuai").N("migration_in")==0,"same cumulative arrival cannot be consumed twice");
   var zero=Opening(true);zero.Regions["shuntian"].Numbers["initial_qualified_bp"]=0;var bad=Accounts();bad["shuntian"].People--;bad["shuntian"].MigrationOut=1;bad["shuntian"].Numbers["skill_out/qualified"]=1;
   Reject(()=>Plan(zero,EnvironmentRules.Initial(zero),bad,1),"a zero-qualification source cannot export a known qualification");
   var unknown=Accounts();unknown["jianghuai"].People++;unknown["jianghuai"].MigrationIn=1;unknown["jianghuai"].Numbers["skill_in/qualification_unknown"]=1;
   var received=Plan(o,EnvironmentRules.Initial(o),unknown,1);
   Check(received.Regions["jianghuai"].QualifiedWorkers==destQ,"unknown qualification is never turned into known training");
   var both=Opening(true,true);var full=Plan(both,EnvironmentRules.Initial(both),Accounts(),1);
   Check(full.Regions.Values.All(r=>r.ResidentGroups.Count==3&&r.ResidentGroups.ContainsKey("clerical")),"explicit three-bucket mode owns the result if both are enabled");
   Check(!full.Facts.Any(f=>f.Topic=="resident_qualification_settled"),"both modes cannot each publish a qualification settlement");
   Console.WriteLine("qualification transport NAT domain checks="+checks+"; no World migration or employment claim");
  }
 }
}
