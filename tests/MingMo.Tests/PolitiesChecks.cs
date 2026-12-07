using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core;

namespace MingMo.Tests
{
    public static class PolitiesChecks
    {
        private static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("Polities: " + message);
        }

        private static Opening Opening()
        {
            var result = new Opening();
            result.Polities["ming"] = new PolitySpec {Id="ming",Seat="capital",Active=true};
            result.Polities["northwest"] = new PolitySpec {Id="northwest",Seat="foothills",Active=true};
            result.Polities["southern_court"] = new PolitySpec {Id="southern_court",Seat="harbour",Active=false,Predecessor="ming"};
            result.Polities["ming"].Text["priority"] = "hold_districts";
            result.Polities["ming"].Numbers["partners"] = 1;
            result.Regions["capital"] = new RegionSpec {Id="capital",LegalPolity="ming",Controller="ming",
                                                        Claimants=new List<string>{"ming","northwest"}};
            result.Regions["harbour"] = new RegionSpec {Id="harbour",LegalPolity="ming",Controller="ming",
                                                        Claimants=new List<string>{"ming","southern_court"}};
            result.Regions["foothills"] = new RegionSpec {Id="foothills",LegalPolity="northwest",Controller="northwest",
                                                         Claimants=new List<string>{"northwest","ming"}};
            return result;
        }

        private static Observation Stat(string source, string recipient, string topic, int period)
        {
            return new Observation {Source=source, Recipient=recipient, Topic=topic, SourceMonth=period,
                                    ReceivedMonth=period+1, BatchId="month/"+period};
        }

        private static Observation Report(string pid, string region, int period, long need)
        {
            var o=Stat("region:"+region,"polity:"+pid,"regional_return",period);
            o.Values.Text["region"]=region;
            o.Values.Numbers["available_silver"]=5;
            o.Values.Numbers["food_need"]=need;
            return o;
        }

        private static Observation Cash(string pid, int period, long balance)
        {
            var o=Stat("treasury:"+pid,"polity:"+pid,"treasury_statement",period);
            o.Values.Text["polity"]=pid;
            o.Values.Numbers["available_silver"]=balance;
            return o;
        }

        private static Observation Amount(string pid, string region, int period, long amount, bool tax, string pool)
        {
            var o= tax ? Stat("region:"+region,"polity:"+pid,"tax_arrived",period)
                       : Stat("treasury:"+pid,"region:"+region,"relief_arrived",period);
            o.Values.Text["polity"]=pid;
            o.Values.Text["region"]=region;
            o.Values.Numbers["amount"]=amount;
            o.Values.Refs.Add(pool);
            return o;
        }

        private static Observation Deliver(Signal s, int period)
        {
            var o=Stat(s.Sender,s.Recipient,s.Topic,period);
            o.Values=s.Values;
            return o;
        }

        private static DomainPlan Step(Opening opening, DomainState state, int month, params Observation[] readings)
        {
            var input=new MonthInput {Opening=opening, State=state, Month=month, Day=month*30, Year=1640};
            foreach (var o in readings) input.Known[o.Recipient+"|"+o.Topic+"|"+o.Source]=o;
            // Budgets and decisions must remain feasible with no private world accounts in the planner.
            return Polities.Plan(input);
        }

        private static void MonthlySupportAndExecution()
        {
            var o=Opening();
            var fresh=Polities.Initial(o);
            var first=Step(o,fresh,2,Cash("ming",1,15),Cash("northwest",1,15),
                Report("ming","capital",1,8),Report("ming","harbour",1,3),Report("northwest","capital",1,8));
            Check(!fresh.Rows.ContainsKey("period"),"a proposal changed the previous committed world");
            Check(first.Policies.Single(p=>p.Kind=="relief" && p.Polity=="ming").Region=="capital","first district selection");
            Check(first.Policies.Single(p=>p.Kind=="relief" && p.Polity=="northwest").Limit==5,"challenger's feasible allocation");
            var second=Step(o,first.State,3,Amount("ming","capital",2,2,false,"flow/a"),
                Amount("northwest","capital",2,5,false,"flow/b"),Cash("ming",2,15),
                Report("ming","capital",2,8),Report("ming","harbour",2,3));
            var local=second.Jurisdictions["capital"];
            Check(local.Collector=="northwest" && local.Controller=="ming" && local.LegalPolity=="ming",
                  "fiscal commission prematurely replaced law or administration");
            var switched=second.Facts.Single(f=>f.Topic=="aggregate_collector_changed");
            Check(switched.Refs.Contains("flow/a") && switched.Refs.Contains("flow/b"),"real aid pools not retained");
            Check(second.Policies.Any(p=>p.Kind=="relief" && p.Polity=="ming" && p.Region=="capital"),
                  "former cabinet learned the local decision too soon");
            var localNews=second.Signals.Where(s=>s.Topic=="civil_alignment" && s.Sender=="region:capital").ToList();
            var localSurvey=Report("ming","capital",3,8);
            localSurvey.Values.Text["collector"]="northwest";
            localSurvey.Values.Text["controller"]="ming";
            var surveyOnly=Step(o,second.State,4,Cash("ming",3,15),localSurvey,Report("ming","harbour",3,3));
            Check(surveyOnly.Facts.Single(f=>f.Topic=="aggregate_cabinet_plan" && f.Subject=="ming").S("stance")=="change_partners",
                  "a reached district survey was ignored while a separate political summary was missing");
            var revised=Step(o,second.State,4,Deliver(localNews.Single(s=>s.Recipient=="polity:ming"),3),
                Deliver(localNews.Single(s=>s.Recipient=="polity:northwest"),3),Cash("ming",3,15),
                Cash("northwest",3,14),Report("ming","capital",3,8),Report("ming","harbour",3,3),
                Report("northwest","capital",3,8));
            Check(revised.Policies.Single(p=>p.Kind=="tax" && p.Region=="capital").Polity=="northwest",
                  "new monthly fiscal authority failed to act");
            var cabinet=revised.Facts.Single(f=>f.Topic=="aggregate_cabinet_plan" && f.Subject=="ming");
            Check(cabinet.S("stance")=="change_partners" && cabinet.S("displaced/capital")=="local_changed_collector"
                  && cabinet.N("grant/harbour")>0,"the losing polity did not reroute its own aid");
            var tax=Step(o,revised.State,5,Amount("northwest","capital",4,3,true,"flow/c"));
            Check(tax.Jurisdictions["capital"].Controller=="ming","a remote treasury changed local administration immediately");
            var totals=tax.Signals.Single(s=>s.Topic=="fiscal_capacity");
            var done=Step(o,tax.State,6,Deliver(totals,5));
            var handover=done.Facts.Single(f=>f.Topic=="aggregate_administration_changed");
            Check(handover.Basis==switched.Basis && handover.Refs.Contains("flow/b") && handover.Refs.Contains("flow/c")
                  && handover.N("tax_received")==3,"administration missing its actual local service and fiscal evidence");
            Check(done.Jurisdictions["capital"].Controller=="northwest" && done.Jurisdictions["capital"].LegalPolity=="ming",
                  "wrong civil/constitutional outcome");
        }

        private static void NoPaymentNoRemoteKnowledge()
        {
            var o=Opening();
            var empty=Polities.Initial(o);
            var one=Amount("northwest","capital",2,1,false,"one-pool");
            var early=Step(o,empty,2,one);
            Check(early.Jurisdictions["capital"].Collector=="ming","future aggregate used");
            var state=early.State;
            for (int month=3;month<=5;month++)
            {
                var step=Step(o,state,month,one);
                Check(step.Jurisdictions["capital"].Collector=="ming","a retained monthly total was counted twice");
                state=step.State;
            }
            var dry=Step(o,state,6,Cash("northwest",5,0),Report("northwest","capital",5,12));
            Check(!dry.Policies.Any(p=>p.Polity=="northwest" && p.Kind=="relief"),"spent unavailable funds");
            var blind=Step(o,state,6,Report("northwest","capital",5,12),Cash("ming",5,999));
            Check(!blind.Policies.Any(p=>p.Polity=="northwest" && p.Kind=="relief"),"used a rival's cash report");
            var dormant=Step(o,state,40,Cash("southern_court",39,5),Report("southern_court","harbour",39,5));
            Check(dormant.State.Rows["cabinet/southern_court"].N("active")==0,"new dynasty created from date or money alone");
        }

        private static void DifferentPrioritiesAndInertia()
        {
            var o=Opening();
            var p=o.Polities["ming"];
            p.Numbers["reserve"]=7;
            p.Numbers["partners"]=1;
            p.Numbers["persistence"]=2;
            var input=new[]{Cash("ming",1,10),Report("ming","capital",1,8),Report("ming","foothills",1,8)};
            var home=Step(o,Polities.Initial(o),2,input);
            Check(home.Policies.Single(x=>x.Kind=="relief").Region=="capital","home strategy did not protect its own district");
            p.Text["priority"]="seek_commissions";
            var abroad=Step(o,Polities.Initial(o),2,input);
            var grant=abroad.Policies.Single(x=>x.Kind=="relief");
            Check(grant.Region=="foothills" && grant.Limit==3,"competing strategy violated reserve or target");
            var later=Step(o,abroad.State,3,Cash("ming",2,12),Report("ming","foothills",2,5),Report("ming","capital",2,20));
            Check(later.Policies.Single(x=>x.Kind=="relief").Region=="foothills"
                  && later.Facts.Single(f=>f.Subject=="ming").S("decision/foothills")=="continue_service","no visible plan continuity");
        }

        private static void ReportedConditionsInformFeasibleBudgets()
        {
            var o=Opening();
            var start=Polities.Initial(o);
            var notice=Stat("region:harbour","polity:ming","historical_condition_report",2);
            notice.Id="stat/harbour/2";
            notice.Values.Text["region"]="harbour";
            notice.Values.Text["proposal"]="civil_supply_review";
            notice.Values.Numbers["source_month"]=2;
            notice.Values.Numbers["last_month"]=1;
            notice.Values.Numbers["hunger_shortfall"]=2;
            var peers=new[]{Cash("ming",2,15),Report("ming","capital",2,8),Report("ming","harbour",2,8)};
            DomainPlan Budget(params Observation[] reports) { return Step(o,start,3,reports); }
            var old=Budget(peers);
            Check(old.Policies.Single(p=>p.Kind=="relief").Region=="capital","unreported shortage influenced a candidate");
            var reviewed=Budget(peers.Concat(new[]{notice}).ToArray());
            Check(reviewed.Policies.Single(p=>p.Kind=="relief").Region=="harbour" &&
                reviewed.State.Rows["known/ming/harbour"].N("condition_received_month")==3 &&
                reviewed.Facts.Single(f=>f.Subject=="ming").S("civil_observation/harbour")==notice.Id,
                "a district observation was not used or its provenance was lost");
            var noBudget=Budget(notice,peers[1],peers[2]);
            var noLocalNeed=Budget(notice,peers[0],Report("ming","harbour",2,0));
            Check(!noBudget.Policies.Any(p=>p.Kind=="relief") && !noLocalNeed.Policies.Any(p=>p.Kind=="relief"),
                  "a historical observation overrode ordinary funding or demand");
            notice.ReceivedMonth=4;
            Check(Budget(peers.Concat(new[]{notice}).ToArray()).Policies.Single(p=>p.Kind=="relief").Region=="capital",
                  "a future observation directed a current budget");
        }

        public static void Run()
        {
            MonthlySupportAndExecution();
            NoPaymentNoRemoteKnowledge();
            DifferentPrioritiesAndInertia();
            ReportedConditionsInformFeasibleBudgets();
        }
    }
}
