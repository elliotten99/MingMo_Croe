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

        // The household pool already excludes escorts and prior service.
        // At this decision only the care offer and canal roster are booked.
        // A factor may consider multiple purchases together. Each still
        // competes for money and carriage, with no per-letter shift charge.
        private static bool GrainBuyerAvailable(Record local) =>
            Math.Min(HouseholdClock.LightHere(local),local.N("house_care_pool")) >
                checked(local.N("house_care_hold")+local.N("canal_today"));

        // The buyer keeps the last locally verifiable result per service.
        // No inspection of an order at the other end or of the seller's stock.
        private void CarryPurchases(DomainState prior,DomainState plan)
        {
            if(!PersonalPurchases)return;
            foreach(var p in WithPrefix(prior,GrainMemory))
                plan.Rows.Add(p.Key,EnvironmentRules.CloneRecord(p.Value));
        }

        private const string GrainSignature="grain_signed/";
        private static string GrainOrderBasis(Record order) => Key(order.S("out"),order.S("quote"));

        // Keep this morning's authority at the buyer's desk. Only the original
        // order travels or survives to authorize a later debit from escrow.
        private bool ApproveGrainOrder(int day,DomainState plan,Record order,Record book,long quantity,Record fund)
        {
            var receipt=new Record();
            long charge=checked(quantity*order.N("unit_price"));
            if(!ApproveLocal(plan,day,GrainSigning,order.S("buyer"),order.S("seller"),
                ReliefOrder(order)?"relief_order":"grain_order",GrainOrderBasis(order),charge,fund?.N("available")??book.N("budget"),receipt,fund))
            {
                book.Text["refused/"+order.S("out")]=book.Text["stage"]=fund==null?"no_signer":"no_grant";
                return false;
            }
            plan.Rows.Add(GrainSignature+order.S("out"),receipt);
            return true;
        }

        private bool ChooseGrainOrder(int day,DomainState plan,Record order,Record book,long quantity,Record fund=null)
        {
            // A broker may introduce a seller. Spending the buyer's own
            // silver still requires a local signature on the received terms.
            // Relief alone carries a separate grant and spending authority.
            if(!PersonalPurchases || ReliefOrder(order))
                return ApproveGrainOrder(day,plan,order,book,quantity,fund);
            string home=order.S("buyer"),edge=order.S("out");
            var prior=state.Domains[DayFrame].Rows["local/"+home];
            if(!CanSignToday(plan,home))
            {
                book.Text["refused/"+order.S("out")]=book.Text["stage"]="no_signer";
                return false;
            }
            var person=Participant(plan,home,"factor",1,day);
            var actor=Outlook(person,prior,day,0);
            var food=plan.Rows["local/"+home];
            long cash=book.N("budget");
            long outlay=checked(quantity*order.N("unit_price"));
            if(outlay<=0 || cash<outlay)throw new InvalidOperationException("Unfunded grain choice");
            bool blind=GrainMandate(order);
            long trip=PurchaseForecast(day,plan,order).lead;
            long cover=blind ? order.N("covered_days") :
                seasonalProvision ? MandateCover(day,plan,home,state.Accounts[home].People,food) : 0;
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
            if(order.S("alternative_to")!="")ballot.Text["alternative_to"]=order.S("alternative_to");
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
            n["first_meal_day"]=checked(day+trip+1);
            n["bridge_need"]=book.N("bridge_need");
            n["pending"]=book.N("pending");
            n["cover"]=cover;
            n["blind"]=blind?1:0;
            n["exposure"]=exposure;
            n["unfilled"]=unfilled;
            if(ballot.S("choice")=="sign" && !ApproveGrainOrder(day,plan,order,book,quantity,null))return false;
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
                if(GrainMarket.Demand(book,2*vote.N("days")+1)<=0 || book.N("budget")<=0 || plan.Rows.ContainsKey(GrainOrder+edge))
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

        // A negative answer gives no right to stock. Only a delivered,
        // non-urgent direct inquiry can be replaced by a new emergency request.
        private static bool ReplaceableReply(int day, Record r) =>
            r.S("stage")=="unavailable" && r.N("inquiry_day")>0 &&
            r.N("heard_day")>0 && r.N("heard_day")<day && r.N("offered")==0 &&
            r.N("remaining")==0 && r.N("ordered_day")==0 && r.N("held_silver")==0 &&
            !IndirectGrain(r) && !CompactOrder(r) && !GrainMandate(r) && !GrainMarket.Emergency(r);

        private void ReconsiderGrain(int day,WorldState closed,DomainState plan,
            System.Collections.Generic.SortedDictionary<string,long> room)
        {
            if(!PersonalPurchases)return;
            var prior=closed.Domains[DayFrame];
            foreach(var group in Orders(plan).Where(r=>ReplaceableReply(day,r)).GroupBy(r=>r.S("buyer")))
            {
                string home=group.Key;
                var book=plan.Rows[Pantry+home];
                var account=closed.Accounts[home];
                var local=prior.Rows["local/"+home];
                long need=book.N("seek");
                if(account.People==0 || !GrainBuyerAvailable(plan.Rows["local/"+home]) ||
                    !GrainMarket.Emergency(need,account.Need,book.N("budget")))continue;

                // Use only the turnaround observed at home. A new request
                // spends a courier place even if the seller still has no offer.
                var old=group.OrderBy(r=>r.N("heard_day")-r.N("inquiry_day"))
                    .ThenBy(r=>r.S("out"),StringComparer.Ordinal).First();
                string edge=old.S("out");
                var route=opening.Routes[edge];
                var next=GrainContact(route);
                if(next==null || !route.Listed)continue;
                long wait=old.N("heard_day")-old.N("inquiry_day");
                long cover=plan.Rows["local/"+home].N("emergency_days");
                var vote=InquiryChoice(day,plan,local,next,need,cover,wait);
                vote.Text["basis"]=old.S("quote");
                vote.Numbers["heard"]=old.N("heard_day");
                plan.Rows.Add("grain_reconsider/"+edge,vote);
                if(vote.S("choice")!="ask")continue;
                bool sent=RequestGrain(day,closed,plan,room,route,next,book,old);
                vote.Text["result"]=sent?"posted":"no_service";
                if(!sent)continue;
                next.Text["inquiry_intent"]=vote.S("intent");
                next.Text["previous_reply"]=old.S("quote");
            }
        }

        private Record InquiryChoice(int day,DomainState plan,Record local,Record contact,
            long need,long cover,long wait)
        {
            string home=contact.S("buyer"),edge=contact.S("out");
            var factor=Participant(plan,home,"factor",1,day);
            var vote=LocalChoice.Select(Outlook(factor,local,day,0),day,home,"obtain_grain",new[]{
                OptionFor("ask","seek_terms",edge,home,Math.Min(4,need)+(cover<wait?1:0),0,risk:1),
                OptionFor("wait","keep_silver",home,home,1,0,duty:1)});
            vote.Numbers["need"]=need;
            vote.Numbers["cover"]=cover;
            vote.Numbers["turnaround"]=wait;
            return vote;
        }

        // A buyer knows when its own letter left and the published service
        // to the first market. A referral beyond that desk is private.
        private bool AwaitGrainReply(DomainState plan,Record order,int day,long nextReview,long cover)
        {
            long sent=order.N("inquiry_day");
            if(sent==0 || Introduction(order))return false;
            long heard=order.N("heard_day");
            if(heard>0)return heard==day;
            if(sent==day)return true;
            string outward=ReliefOrder(order)?order.S("local_leg"):order.S("out");
            long trip=opening.Routes[order.S("back")].TravelDays+1L+opening.Routes[outward].TravelDays;
            long due=sent+trip;
            // Include tonight. A reply at the next review can still be
            // signed the following morning, with cargo due after a meal.
            long cargo=ReliefOrder(order)?trip:PurchaseForecast(day,plan,order).lead;
            return day<=due && due<=nextReview && due+1+cargo<=day+cover;
        }

        // After the first market reports, use the local review to decide
        // whether waiting for another review would lose a timely purchase.
        private void SeekLocalGrain(int day,WorldState closed,DomainState plan,
            System.Collections.Generic.SortedDictionary<string,long> room)
        {
            if(!PersonalPurchases || !seasonalProvision || closed.Month==0)return;
            var review=reviews.Local(closed.Day);
            if(review.Last!=closed.Day)return;
            var prior=closed.Domains[DayFrame];
            foreach(string home in opening.Regions.Keys)
            {
                var local=prior.Rows["local/"+home];
                var meal=plan.Rows["local/"+home];
                var book=plan.Rows[Pantry+home];
                var account=closed.Accounts[home];
                long need=GrainMarket.Demand(book,0);
                if(account.People==0 || !GrainBuyerAvailable(meal) || need==0 || book.N("budget")==0 ||
                    meal.N("harvest_gap")<=book.N("pending"))continue;

                // An overdue reply can justify asking another market. Its
                // ticket still occupies the original route until resolved.
                long cover=MandateCover(day,prior,home,account.People,meal);
                if(WithPrefix(plan,GrainChoice).Any(p=>p.Value.S("place")==home) ||
                    WithPrefix(plan,"grain_reconsider/").Any(p=>p.Value.S("place")==home) ||
                    Orders(plan).Any(o=>o.S("buyer")==home &&
                        (o.N("ordered_day")==day || o.S("stage")=="visible" ||
                         AwaitGrainReply(plan,o,day,review.Next,cover))))continue;

                var nearest=(from route in opening.Routes.Values
                             where route.Listed && route.Destination==home &&
                                 !plan.Rows.ContainsKey(GrainOrder+route.Id) &&
                                 !Orders(plan).Any(o=>ReliefOrder(o) && o.S("local_leg")==route.Id &&
                                     o.N("heard_day")==0)
                             let contact=GrainContact(route)
                             where contact!=null
                             let trip=GrainDays(contact,true)+1L+route.TravelDays
                             where trip+1<=30
                             orderby trip
                             select (route,contact,trip)).FirstOrDefault();
                if(nearest.contact==null)continue;
                long ordinary=2*nearest.trip+1; // Inquiry, reply, next-day signature, order and cargo.
                if(cover<ordinary || cover>=ordinary+review.Next-closed.Day)continue;

                var vote=InquiryChoice(day,plan,local,nearest.contact,need,cover,nearest.trip);
                vote.Text["basis"]="review/"+home;
                vote.Numbers["ordinary_days"]=ordinary;
                vote.Numbers["next_decision"]=review.Next+1;
                plan.Rows.Add("grain_outreach/"+nearest.route.Id,vote);
                if(vote.S("choice")!="ask")continue;
                bool sent=RequestGrain(day,closed,plan,room,nearest.route,nearest.contact,book);
                vote.Text["result"]=sent?"posted":"no_service";
                if(sent)nearest.contact.Text["inquiry_intent"]=vote.S("intent");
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
            trace.Text["outcome"]=arrived?(asked==received?"fulfilled":"partial"):unsent?"unsent":
                order.N("unpresented_day")>0?"unpresented":"declined";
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
