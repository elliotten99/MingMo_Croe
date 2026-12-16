using System;
using System.IO;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string GrainChoice="grain_choice/", GrainMemory="grain_memory/";
        private bool PersonalPurchases => atlas!=null && DailyGrainMarket &&
            (!options.Parameters.TryGetValue("v5/autonomy",out var sw) || sw.N("enabled",1)!=0);

        // The buyer keeps the last locally verifiable result per service.
        // No inspection of an order at the other end or of the seller's stock.
        private void CarryPurchases(DomainState prior,DomainState plan)
        {
            if(!PersonalPurchases)return;
            foreach(var p in WithPrefix(prior,GrainMemory))
                plan.Rows.Add(p.Key,EnvironmentRules.CloneRecord(p.Value));
        }

        private bool ChooseGrainOrder(int day,DomainState plan,Record order,Record book,long quantity)
        {
            if(!PersonalPurchases || ReliefOrder(order) || IndirectGrain(order))return true;
            string home=order.S("buyer"),edge=order.S("out");
            var prior=state.Domains[DayFrame].Rows["local/"+home];
            if(state.Accounts[home].People==0 || prior.N("house_light_fit",1)==0)
            {
                book.Text["stage"]="no_signer";
                return false;
            }
            var person=Participant(plan,home,"factor",1,day);
            var actor=Outlook(person,prior,day,0);
            var food=plan.Rows["local/"+home];
            long cash=book.N("budget");
            long outlay=checked(quantity*order.N("unit_price"));
            if(outlay<=0 || cash<outlay)throw new InvalidOperationException("Unfunded grain choice");
            bool blind=GrainMandate(order);
            long trip=checked(GrainDays(order,true)+1L+GrainDays(order,false));
            long cover=blind ? order.N("covered_days") : food.N("emergency_days");
            var last=plan.Rows.TryGetValue(GrainMemory+edge,out var r) && r.S("actor")==person.S("id")?r:null;
            long learned=last?.N("learned")??0;
            if(learned>=day)throw new InvalidDataException("Premature market feedback");
            // A fresh quote supersedes a previous refusal, but cannot reopen
            // our own postal service. Confidence recovers over an observed
            // turnaround, never on a particular date or in a named province.
            long age=day-learned;
            bool fresh=last!=null && age<=Math.Max(trip,last.N("turnaround")) &&
                       (order.N("heard_day")<=learned || last.S("outcome")=="unsent");
            long unfilled=fresh?last.N("asked")-last.N("received"):0;
            long exposure=blind?1:0;
            if(unfilled>0)exposure+=RoundUp(checked(unfilled*Math.Min(4,quantity)),last.N("asked"));
            long need=cover<trip?2:cover<2*trip?1:0;
            long value=Math.Min(4,quantity)+need+1;
            long cost=outlay>cash-outlay?1:0;
            var go=OptionFor("sign","entrust_purchase",edge,home,value,cost,exposure);
            var hold=OptionFor("wait","keep_silver",home,home,1,0,duty:1);
            // A recent failed purchase can justify spending a real courier
            // place to ask for terms before putting the money at risk again.
            var options=blind && unfilled>0
                ?new[]{go,hold,OptionFor("ask","seek_terms",edge,home,1+Math.Min(4,unfilled),need)}
                :new[]{go,hold};
            var ballot=LocalChoice.Select(actor,day,home,"obtain_grain",options);
            ballot.Text["seat"]=person.S("seat");
            ballot.Text["out"]=edge;
            ballot.Text["basis"]=order.S("quote");
            ballot.Text["prior"]=last?.S("cause")??"";
            var n=ballot.Numbers;
            n["heard"]=order.N("heard_day");
            n["learned"]=learned;
            n["risk"]=actor.N("risk");
            n["care"]=actor.N("care");
            n["budget"]=cash;
            n["charge"]=outlay;
            n["requested"]=quantity;
            n["days"]=trip;
            n["cover"]=cover;
            n["blind"]=blind?1:0;
            n["exposure"]=exposure;
            n["unfilled"]=unfilled;
            plan.Rows.Add(GrainChoice+edge,ballot);
            if(ballot.S("choice")!="sign")return false;
            order.Text["subscriber"]=person.S("id");
            order.Text["purchase_seat"]=person.S("seat");
            order.Text["purchase_intent"]=ballot.S("intent");
            return true;
        }

        // The morning decision has no power over the evening departure.
        // Dispatch only if the household still needs grain and a local
        // courier can actually take the inquiry after other bookings.
        private void AskGrainAgain(int day,WorldState closed,DomainState plan,
            System.Collections.Generic.SortedDictionary<string,long> room)
        {
            if(!PersonalPurchases)return;
            foreach(var p in WithPrefix(plan,GrainChoice).Where(p=>p.Value.S("choice")=="ask").ToArray())
            {
                var vote=p.Value;
                string edge=vote.S("out");
                var route=opening.Routes[edge];
                var book=plan.Rows[Pantry+route.Destination];
                if(book.N("seek")<=0 || book.N("budget")<=0 || plan.Rows.ContainsKey(GrainOrder+edge))
                {
                    vote.Text["inquiry_result"]="withdrawn";
                    continue;
                }
                var inquiry=GrainContact(route);
                bool sent=inquiry!=null && RequestGrain(day,closed,plan,room,route,inquiry,book);
                vote.Text["inquiry_result"]=sent?"posted":"no_service";
                if(sent)inquiry.Text["inquiry_intent"]=vote.S("intent");
            }
        }

        // The return of a refused letter and a local expiry have different
        // meanings. A partial load may include a refund, still one observation.
        private static void RememberPurchase(int day,DomainState frame,Record order)
        {
            string actor=order.S("subscriber");
            if(actor=="")return;
            long asked=order.N("requested");
            bool arrived=order.N("delivered_day")==day;
            long received=arrived?order.N("grain"):0;
            bool unsent=order.N("unsent_expired_day")==day;
            string cause=arrived?order.S("goods"):order.S("quote");
            var person=frame.Rows[order.S("purchase_seat")];
            if(asked<=0 || received<0 || received>asked || person.S("id")!=actor ||
                order.N("ordered_day")>=day || cause=="" || order.S("purchase_intent")=="")
                throw new InvalidDataException("Unverified buying receipt");
            var trace=frame.Row(GrainMemory+order.S("out"));
            if(trace.N("learned")>=day)throw new InvalidDataException("Repeated grain feedback");
            trace.Text["actor"]=actor;
            trace.Text["cause"]=cause;
            trace.Text["intent"]=order.S("purchase_intent");
            trace.Text["outcome"]=arrived?(asked==received?"fulfilled":"partial"):unsent?"unsent":"declined";
            trace.Numbers["asked"]=asked;
            trace.Numbers["received"]=received;
            trace.Numbers["learned"]=day;
            trace.Numbers["turnaround"]=day-order.N("ordered_day");
            Add(person,"letters_resolved",1);
            Add(person,"grain_requested",asked);
            Add(person,"grain_received",received);
            if(unsent)Add(person,"unsent",1);
        }
    }
}
