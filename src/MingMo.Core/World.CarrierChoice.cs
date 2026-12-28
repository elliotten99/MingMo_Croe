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
        private string ChooseRelayWork(DomainState plan,WorldState closed,string home,int day,Record relay,
            long free,long timber)
        {
            long unit=relay.N("wear_unit"),loss=relay.N("wear")/unit;
            long gap=CarrierClock.Shortage(relay);
            if(loss==0 && gap==0)return "";
            var local=plan.Rows["local/"+home];
            var manager=Participant(plan,home,"steward",1,day);
            var actor=Outlook(manager,local,day,0);
            long confidence=manager.N("relay_confidence");
            // A live wait raises urgency up to the same ceiling as fresh
            // business. Its age changes the choice, never the wear ledger.
            long waiting=Math.Min(3,relay.N("denied")-relay.N("grain_repeat")+relay.N("grain_wait_days"));
            long duty=manager.N("public_duty");
            var prior=closed.Domains[DayFrame];
            var yesterday=prior.Rows["local/"+home];
            // At the margin the next household hand can cover a previously
            // observed farm target or sustain an occupied workshop.
            long competing=yesterday.N("prod_prep")+yesterday.N("prod_target")+yesterday.N("prod_industry");
            long reserve=1+Math.Min(2,local.N("window_gap"))+(free==1?1:0)+(free<=competing?1:0);
            var choices=new List<Record>{OptionFor("keep","retain_shift",home,home,reserve,0,duty:1)};

            // Compare the next usable local service with keeping the shift.
            // Damage is not a payoff. Even when repair is feasible, the first
            // usable place may take several shifts. A full operator roster can
            // also make a new cart less useful than a cheaper team.
            var offer=CarrierClock.Estimate(relay,RelayHands(local));
            long Remaining(string task)=>RoundUp(CarrierClock.Seconds(task)-relay.N("progress/"+task),WorkLength);
            if(offer.shifts>0)choices.Add(OptionFor("maintenance","repair",home,home,
                2+Math.Max(1,offer.repair)+2*duty+waiting,offer.shifts));
            // Pooling a first crew against work already handled needs no
            // speculative orders. Unfilled requests could be repeat attempts.
            bool proven=relay.N("teams")==0 && waiting==0 && relay.N("wear")>=Math.Max(3,unit/3);
            if(gap>0 && offer.team>0)choices.Add(OptionFor("organization","organize",home,home,
                4+Math.Min(3,gap)+waiting+confidence,Remaining("organization"),proven?0:1));
            string obstacle=relay.N("teams")==0?"no_team":timber==0?"no_timber":gap<3?"insufficient_demand":
                offer.cart==0?"no_added_service":"";
            long lost=0,tools=0,kit=0;
            if(obstacle=="")
            {
                var stock=closed.Accounts[home].SectorStock;
                long spare;
                (lost,tools,spare)=ProductionClock.TimberRisk(yesterday,day,timber,Units(stock,"ore"));
                // The local desk has already reviewed funding, authority and
                // stock. Its shortage is evidence only until the next review.
                // An actual tool in progress needs one timber of its own,
                // leaving one for the repair. Value the threatened kit at
                // the two shifts for review and work. Never reserve it here.
                if(spare==1 && tools>0 && Units(stock,"iron_tools")==0 &&
                    prior.Rows.TryGetValue("canal/"+home,out var order) &&
                    order.S("stage")=="Registered" && order.S("reason")=="ShortStock" &&
                    day<=order.N("pledge_through") && yesterday.N("available_cash")>=order.N("wage"))
                    kit=2;
                choices.Add(OptionFor("equipment","build_cart",home,home,
                    4*offer.cart-1+waiting+confidence,Remaining("equipment")+1+RoundUp(lost,WorkLength)+kit,2));
            }

            var result=LocalChoice.Select(actor,day,home,"local_relay",choices);
            result.Text["seat"]=manager.S("seat");
            if(loss==0)result.Text["reason:maintenance"]="no_wear_loss";
            else if(offer.shifts==0)result.Text["reason:maintenance"]="no_added_service";
            if(gap==0)result.Text["reason:organization"]="no_shortage";
            else if(offer.team==0)result.Text["reason:organization"]="no_added_service";
            if(obstacle!="")result.Text["reason:equipment"]=obstacle;
            var n=result.Numbers;
            n["observed_day"]=relay.N("day");
            n["pressure"]=relay.N("pressure");
            n["denied"]=relay.N("denied");
            n["investment_demand"]=CarrierClock.InvestmentDemand(relay);
            n["waiting_value"]=waiting;
            n["loss"]=loss;
            n["projected_places"]=offer.places;
            n["repair_gain"]=offer.repair;
            n["repair_shifts"]=offer.shifts;
            n["team_gain"]=offer.team;
            n["cart_gain"]=offer.cart;
            n["shortage"]=gap;
            n["free_shifts"]=free;
            n["free_timber"]=timber;
            n["duty"]=duty;
            n["risk"]=actor.N("risk");
            n["care"]=actor.N("care");
            n["confidence"]=confidence;
            n["organization_risk"]=proven?0:1;
            n["competing_shifts"]=competing;
            n["work_at_risk_seconds"]=lost;
            n["backed_tools"]=tools;
            n["kit_cost"]=kit;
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
