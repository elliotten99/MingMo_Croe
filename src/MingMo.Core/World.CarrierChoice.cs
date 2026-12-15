using System;
using System.Collections.Generic;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private static string RelayJudgment(string home)=>Judgment+home+"/relay";

        // A local subscriber directs a household shift, not a second job for
        // the subscriber. The previous day's handling and refusals are the
        // only demand evidence. No route bookings, arrivals or weather plan.
        private string ChooseRelayWork(DomainState plan,string home,int day,Record relay,long free,long timber)
        {
            long unit=relay.N("wear_unit"),loss=relay.N("wear")/unit;
            long gap=CarrierClock.Shortage(relay);
            if(loss==0 && gap==0)return "";
            var local=plan.Rows["local/"+home];
            var manager=Participant(plan,home,"steward",1,day);
            var actor=Outlook(manager,local,day,0);
            long confidence=manager.N("relay_confidence");
            long waiting=Math.Min(3,relay.N("denied"));
            long duty=manager.N("public_duty");
            long reserve=1+Math.Min(2,local.N("window_gap"))+(free==1?1:0);
            var choices=new List<Record>{OptionFor("keep","retain_shift",home,home,reserve,0,duty:1)};

            // Model payoffs in units of a free shift. Repairs restore an
            // existing place with no speculative demand risk. More capacity
            // takes two shifts per team or three and one timber per cart.
            // Reassess unfinished work against today's alternatives.
            long Remaining(string task)=>RoundUp(CarrierClock.Seconds(task)-relay.N("progress/"+task),WorkLength);
            if(loss>0)choices.Add(OptionFor("maintenance","repair",home,home,
                2+loss+2*duty+waiting,Remaining("maintenance")));
            // Pooling a first crew against work already handled needs no
            // speculative orders. Unfilled requests could be repeat attempts.
            bool proven=relay.N("teams")==0 && waiting==0 && relay.N("wear")>=Math.Max(3,unit/3);
            if(gap>0)choices.Add(OptionFor("organization","organize",home,home,
                4+Math.Min(3,gap)+waiting+confidence,Remaining("organization"),proven?0:1));
            string obstacle=relay.N("teams")==0?"no_team":timber==0?"no_timber":gap<3?"insufficient_demand":"";
            if(obstacle=="")choices.Add(OptionFor("equipment","build_cart",home,home,
                11+waiting+confidence,Remaining("equipment")+1,2));

            var result=LocalChoice.Select(actor,day,home,"local_relay",choices);
            result.Text["seat"]=manager.S("seat");
            if(loss==0)result.Text["reason:maintenance"]="no_wear_loss";
            if(gap==0)result.Text["reason:organization"]="no_shortage";
            if(obstacle!="")result.Text["reason:equipment"]=obstacle;
            var n=result.Numbers;
            n["observed_day"]=relay.N("day");
            n["pressure"]=relay.N("pressure");
            n["denied"]=relay.N("denied");
            n["loss"]=loss;
            n["shortage"]=gap;
            n["free_shifts"]=free;
            n["free_timber"]=timber;
            n["duty"]=duty;
            n["risk"]=actor.N("risk");
            n["care"]=actor.N("care");
            n["confidence"]=confidence;
            n["organization_risk"]=proven?0:1;
            n["reserve_value"]=reserve;
            plan.Rows.Add(RelayJudgment(home),result);
            return result.S("choice")=="keep"?"":result.S("choice");
        }

        // Only observed local completions and full stoppages change this
        // bounded confidence. Hiring outcomes and worker training are separate.
        private static void CloseRelayJudgment(DomainState frame,string home,Record relay)
        {
            if(!frame.Rows.TryGetValue(RelayJudgment(home),out var result))return;
            var manager=frame.Rows[result.S("seat")];
            if(manager.S("id")!=result.S("actor") || manager.S("region")!=home ||
                manager.S("role")!="steward" || result.S("intent")=="" ||
                (relay.N("workers")==0?"keep":relay.S("assignment"))!=result.S("choice"))
                throw new InvalidOperationException("Unbound relay decision");
            if(relay.N("workers")==0)return;
            bool finished=relay.S("completed")!="";
            if(!finished && relay.N("worked_today")>0)return;
            Add(manager,finished?"relay_completed":"relay_stalled",1);
            manager.Numbers["relay_confidence"]=Math.Clamp(manager.N("relay_confidence")+(finished?1:-1),-2,2);
        }
    }
}
