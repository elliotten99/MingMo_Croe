using System;
using System.IO;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // A sponsor with a delivered report of a closed counter can offer
        // unused time inside the paid charter, never another travel period.
        private void AuthorizeReplyWindow(int day,Record actor,Record offer)
        {
            if(!PersonalPurchases || offer.S("pay_basis")!="tasks_and_travel_periods" ||
                offer.Refs.Count!=1 || offer.N("ordinary_available")!=0 ||
                offer.N("step")+1!=atlas.Routes[offer.S("service")].Steps.Length ||
                GrainContact(opening.Routes[offer.S("service")])==null)return;
            long paidDays=checked(offer.N("billable_periods")*ProductionClock.Period);
            if(paidDays<=offer.N("journey_days"))return;
            string home=offer.S("origin");
            var vote=LocalChoice.Select(actor,day,home,"return_service",new[]{
                OptionFor("allow","await_reply",offer.S("evidence"),home,offer.N("recoverable"),0,risk:1),
                OptionFor("leave","release_crew",home,home,1,0,duty:1)});
            offer.Text["desk_choice"]=vote.S("choice");
            if(vote.S("choice")!="allow")return;
            offer.Text["desk_authority"]=vote.S("intent");
            // One preparation day and one handling day were quoted separately.
            offer.Numbers["desk_home_by"]=checked(day+offer.N("task_quotes")+paidDays);
        }

        // The crew must itself finish unloading grain for this terminal.
        // A cargo in transit to a different buyer is not local evidence.
        private void ObserveGrainRelease(int day,DomainState frame,Record crew,Record visit)
        {
            string ticket=visit.S("ticket");
            if(crew.S("desk_authority")=="" || crew.S("desk_goods")!="" ||
                visit.S("kind")!="trade" || visit.S("service")!=crew.S("service") ||
                frame.Rows[StationBook+crew.S("region")].N("opening")!=0 ||
                !ticket.StartsWith(FreightLine,StringComparison.Ordinal))return;
            var goods=state.FlowPools[frame.Rows[ticket].Refs[0]];
            if(goods.Grain<=0 || goods.Destination!=crew.S("region") || goods.Route.Count!=1)return;
            crew.Text["desk_goods"]=goods.Id;
            crew.Numbers["desk_released"]=day;
        }

        // Receipt, opportunity for a meal, then the first signing cut after
        // that meal. No inspection of household health, funds or future bids.
        private bool AwaitReply(int day,DomainState frame,Record crew,long returnDays,long spare)
        {
            string goods=crew.S("desk_goods");
            if(goods=="")return false;
            bool Stop(string reason)
            {
                crew.Text["desk_result"]=reason;
                return false;
            }
            string home=crew.S("origin"),edge=crew.S("service");
            if(frame.Rows.TryGetValue(GrainOrder+edge,out var order) &&
                order.S("stage")=="await_letter" && AuthorizedReturnPost(frame,order))
                return Stop("letter_ready");
            if(crew.N("desk_received")>0)
            {
                long meal=CloseAt(crew.N("desk_received"))+HouseholdMeal;
                if(CloseAt(day-1)+GrainSigning>meal)return Stop("window_closed");
            }
            if(day+1L+returnDays>crew.N("desk_home_by"))return Stop("paid_time");
            if(spare<checked(crew.N("hands")*MealPerHead(opening.Regions[home],true)))return Stop("return_food");
            if(crew.N("desk_opened")==0)
            {
                // The charter cannot split. Even one carer may veto a wait.
                for(int i=0;i<crew.N("hands");i++)
                {
                    var person=frame.Rows[crew.S("member/"+Number(i))];
                    var actor=new Record { Text={["id"]=person.S("id")},
                        Numbers={["risk"]=person.N("risk_basis"),["care"]=person.N("care_basis")} };
                    var choice=LocalChoice.Select(actor,day,home,"return_service",new[]{
                        OptionFor("attend","await_reply",goods,crew.S("region"),2,0,risk:1),
                        OptionFor("leave","return_home",edge,home,0,0,duty:1)});
                    if(choice.S("choice")!="attend")
                    {
                        crew.Text["desk_refusal"]=person.S("seat");
                        return Stop("declined");
                    }
                    crew.Text["desk_assent/"+Number(i)]=choice.S("intent");
                }
                crew.Numbers["desk_opened"]=day;
            }
            crew.Text["desk_result"]=crew.N("desk_received")>0?"await_signature":"await_receipt";
            return true;
        }

        private void CheckReplyWindow(Record crew)
        {
            long opened=crew.N("desk_opened"),released=crew.N("desk_released"),received=crew.N("desk_received");
            if(opened==0 && released==0 && received==0 && crew.N("desk_days")==0)return;
            if(crew.S("desk_choice")!="allow" || crew.S("desk_authority")=="" ||
                crew.S("pay_basis")!="tasks_and_travel_periods" || crew.Refs.Count!=1 ||
                crew.N("desk_home_by")!=crew.N("agreed_day")+2+crew.N("billable_periods")*ProductionClock.Period ||
                !state.FlowPools.TryGetValue(crew.S("desk_goods"),out var goods) ||
                goods.Grain<=0 || goods.Kind!="trade" || goods.Destination!=crew.S("region") ||
                goods.Route.Count!=1 || goods.Route[0]!=crew.S("service") ||
                released<=0 || released>state.Day || crew.N("arrived_at")>CloseAt(released-1) ||
                received!=0 && (received<=released || received>state.Day || goods.Status!="settled"))
                throw new InvalidDataException("Unverified standby authority or local handover");
            long through=crew.N("left_at")==0?state.Day:crew.N("left_at")/SecondsPerDay;
            if(opened==0 && crew.N("desk_days")!=0 || opened>0 &&
                (opened<released || opened>through || through>crew.N("desk_home_by") ||
                through-opened!=crew.N("desk_days") || received>0 && through>received+2))
                throw new InvalidDataException("Invalid reply window");
            for(int i=0;opened>0 && i<crew.N("hands");i++)
                if(crew.S("desk_assent/"+Number(i))=="")throw new InvalidDataException("Missing standby consent");
        }
    }
}
