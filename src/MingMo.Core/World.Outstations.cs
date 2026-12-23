using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string Outstation="outstation/", CrewCarry="returning_meal_fraction";

        // Ordinary meals are removed from the home numerator while away.
        // Active work or travel incurs a supplement. Keep the same numerator
        // scale as the area's ordinary household issue, even on a short trip.
        private static long MealPerHead(RegionSpec home,bool active)=>
            checked(home.NeedPerMonth+(active?RoundUp(home.NeedPerMonth,2):0));

        private void ContinueRelief(int day,DomainState plan,string key,Record last)
        {
            var r=EnvironmentRules.CloneRecord(last);
            plan.Rows.Add(key,r);
            string origin=r.S("origin"),phase=last.S("phase");
            var profile=opening.Regions[origin];
            long start=CloseAt(day-1),now=CloseAt(day);
            long people=r.N("hands");
            bool active=phase=="on_site";
            if(!active)
            {
                bool back=phase=="returning";
                long departed=back?last.N("left_at"):last.N("departure_at",last.N("started_at"));
                if(!back)MatchCompanions(day,plan,r);
                active=departed<start+HouseholdMeal &&
                    StationPassage(last,back,departed,start+HouseholdMeal).Elapsed>last.N("leg_elapsed");
                var progress=StationPassage(last,back,departed,now);
                r.Numbers["leg_elapsed"]=progress.Elapsed;
                r.Numbers["leg_stopped"]=progress.Lost;
                if(progress.Remaining==0)
                {
                    r.Text["phase"]=back?"home":"on_site";
                    r.Numbers[back?"home_at":"arrived_at"]=progress.Arrival;
                }
            }
            long scale=checked(30*profile.People);
            long ordinary=checked(people*profile.NeedPerMonth);
            long need=checked(people*MealPerHead(profile,active));
            long available=checked(r.N("stock")*scale-r.N("fraction"));
            if(available<0)throw new InvalidOperationException("Overdrawn travel pack");
            long taken=Math.Min(need,available);
            long total=checked(taken+r.N("fraction"));
            long whole=total/scale;
            Add(r,"stock",-whole);
            Add(r,"used",whole);
            Add(r,"eaten_parts",taken);
            Add(r,"extra_parts",Math.Max(0,taken-ordinary));
            Add(r,"missed_parts",need-taken);
            r.Numbers["fraction"]=total%scale;
            r.Numbers["day"]=day;
            r.Numbers["scale"]=scale;
            r.Numbers["need_parts_today"]=need;
            r.Numbers["served_parts_today"]=taken;
            r.Numbers["used_today"]=whole;
            r.Numbers["seconds_per_worker"]=0;
            r.Numbers["helped_today"]=0;
            r.Numbers["handled_today"]=r.Numbers["handling_work_today"]=0;
            if(phase=="on_site")
            {
                long outdoors=WorkLength-FarmLost(last.S("region"),day,WorkClose);
                // Only a party which was actually present when work was
                // offered can take the shift. Unfed workers cannot unload.
                r.Numbers["seconds_per_worker"]=taken<ordinary?0:outdoors;
            }
        }

        private void PostTravellingMeals(DomainState plan)
        {
            foreach(var p in WithPrefix(plan,Outstation))
            {
                var r=p.Value;
                var home=state.Accounts[r.S("origin")];
                home.Consumed=checked(home.Consumed+r.N("used_today"));
                Add(home,"escort_grain_eaten",r.N("used_today"));
            }
        }

        private void CloseRelief(int day,DomainState old,DomainState frame)
        {
            foreach(var p in WithPrefix(frame,Outstation).ToArray())
            {
                var r=p.Value;
                var previous=old.Rows[p.Key];
                long hands=r.N("hands");
                string home=r.S("origin");
                if(previous.S("phase")=="on_site")
                {
                    long duration=r.N("seconds_per_worker");
                    // Once on postal standby the charter stays occupied,
                    // but this is neither a second job nor handling practice.
                    bool standby=previous.N("desk_opened")>0;
                    if(standby)Add(r,"desk_days",1);
                    for(int i=0;!standby && i<hands;i++)
                    {
                        var member=frame.Rows[r.S("member/"+Number(i))];
                        long help=ServeQueue(frame,day,r,HandlingCost.Effective(member,duration),"assisted");
                        Add(r,"served/"+Number(i),help);
                        Worked(member,day,0,duration,help);
                        Add(r,"helped_today",help);
                    }
                    Add(r,"helped",r.N("helped_today"));
                    bool needed=!standby && WaitingHere(frame,r,CloseAt(day)).Any();
                    string goods=r.S("desk_goods");
                    if(goods!="" && frame.Rows.TryGetValue(FreightLine+goods,out var delivery) &&
                        delivery.N("arrived_day")==day)r.Numbers["desk_received"]=day;
                    long returnDays=DaysRequired(StationPassage(r,true,CloseAt(day),CloseAt(day)).Remaining);
                    long left=checked(r.N("stock")*r.N("scale")-r.N("fraction"));
                    long reserve=checked(returnDays*hands*MealPerHead(opening.Regions[home],true));
                    if(!needed && AwaitReply(day,frame,r,returnDays,left-reserve))continue;
                    if(!needed || left<=reserve || duration==0 && r.N("served_parts_today")==0)
                    {
                        r.Text["reason_home"]=!needed?"released":"protect_return_food";
                        r.Text["phase"]="returning";
                        r.Numbers["left_at"]=CloseAt(day);
                        r.Numbers["leg_elapsed"]=r.Numbers["leg_stopped"]=0;
                        CollectReturnPost(day,frame,r);
                    }
                }
                if(r.S("phase")!="home")continue;
                for(int i=0;i<hands;i++)
                {
                    var person=frame.Rows[r.S("member/"+Number(i))];
                    long pay=r.N("wage/"+Number(i));
                    Add(person,"earned",pay);
                    Add(person,"savings",pay);
                    Add(r,"held",-pay);
                    Add(r,"paid",pay);
                    Add(person,"journeys",1);
                    person.Numbers["last_return"]=day;
                }
                DeliverReturnPost(day,frame,r);
                ReceiveService(frame,r,r.N("home_at"),true);
                if(r.N("held")!=0)throw new InvalidOperationException("Outstanding traveller wage");
                var holder=state.Accounts[home];
                holder.Grain=checked(holder.Grain+r.N("stock"));
                // Return the loose remainder to the resident ration clock;
                // rounding every trip down separately would make food free.
                Add(holder,CrewCarry,r.N("fraction"));
                r.Numbers["returned_grain"]=r.N("stock");
                r.Numbers["returned_fraction"]=r.N("fraction");
                r.Numbers["stock"]=r.Numbers["fraction"]=0;
            }
        }

        private void CloseOutstations(int day,WorldState closed,DomainState frame)
        {
            if(atlas==null)return;
            var old=closed.Domains[DayFrame];
            AuthorizeReturnPost(day,frame);
            CloseRelief(day,old,frame);
            CloseLandingWork(day,frame);
            foreach(var p in WithPrefix(frame,Outstation))
            {
                var r=p.Value;
                if(r.S("phase")!="home")Add(frame.Rows["local/"+r.S("origin")],"crew_away",r.N("hands"));
            }
            CloseLandingMail(day,old,frame);
            OfferLandingWork(day,frame);
            foreach(string id in opening.Regions.Keys)
            {
                var local=frame.Rows[CarrierClock.Prefix+id];
                local.Numbers["committed_away"]=0;
                local.Numbers["teams_away"]=0;
                local.Numbers["hosted"]=0;
            }
        }

        private void LandingCustody(Record total)
        {
            if(atlas==null)return;
            var frame=state.Domains[DayFrame];
            long wallets=WithPrefix(frame,Member).Sum(p=>p.Value.N("savings"));
            long pay=WithPrefix(frame,WorkOffer).Sum(p=>p.Value.N("escrow"))+
                WithPrefix(frame,Outstation).Sum(p=>checked(p.Value.N("held")+p.Value.N("post_held")));
            long stock=WithPrefix(frame,WorkOffer).Sum(p=>p.Value.N("pack"))+
                WithPrefix(frame,Outstation).Sum(p=>p.Value.N("stock"));
            if(secondInDay>=HouseholdMeal)stock-=WithPrefix(reservedDay,Outstation).Sum(p=>p.Value.N("used_today"));
            if(stock<0 || pay<0 || wallets<0)throw new InvalidOperationException("Negative personal custody");
            Add(total,"silver",checked(pay+wallets));
            Add(total,"grain",stock);
            total.Numbers["service_wages_held"]=pay;
            total.Numbers["service_savings"]=wallets;
            total.Numbers["service_grain_held"]=stock;
        }

        private void ReadOutstations(DomainState view)
        {
            if(atlas==null)return;
            ReadStationMail(view);
            var prior=LatestClose.Domains[DayFrame];
            foreach(string prefix in new[]{Member,WorkOffer,Judgment,LandingOrder,Recruitment,WorkShift,Kitchen,"field_choice/"})
                foreach(var p in WithPrefix(prior,prefix))view.Rows.Add(p.Key,EnvironmentRules.CloneRecord(p.Value));
            if(secondInDay>=Morning)
            {
                foreach(var p in WithPrefix(reservedDay,Recruitment))
                    view.Rows[p.Key]=EnvironmentRules.CloneRecord(p.Value);
                foreach(var p in WithPrefix(reservedDay,WorkShift))
                {
                    var job=p.Value;
                    string region=job.S("employer");
                    var live=new Record {Text={["employer"]=region,["site"]=job.S("site"),
                            ["undertaking"]=job.S("undertaking"),["state"]="reserved"},
                        Numbers={["day"]=Day+1,["hands"]=job.N("hands"),["committed"]=job.N("committed")}};
                    live.Numbers["work_seconds"]=job.N("hands")*(ProductiveSeconds(secondInDay)-FarmLost(region,Day+1,secondInDay));
                    if(secondInDay>=WorkClose)live.Text["state"]=job.S("result");
                    view.Rows[p.Key]=live;
                }
            }
            foreach(var pair in WithPrefix(prior,Outstation))
            {
                var r=EnvironmentRules.CloneRecord(pair.Value);
                string phase=r.S("phase");
                if(phase!="home" && secondInDay>=HouseholdMeal)
                {
                    var current=reservedDay.Rows[pair.Key];
                    foreach(string name in new[]{"fraction","stock","eaten_parts","extra_parts","missed_parts",
                        "used_today","used","need_parts_today","served_parts_today","scale"})
                        r.Numbers[name]=current.N(name);
                }
                if(phase=="outbound" || phase=="returning")
                {
                    bool returning=phase=="returning";
                    long start=returning?r.N("left_at"):r.N("departure_at",r.N("started_at"));
                    if(start>ElapsedSeconds)
                    {
                        r.Text["state"]="mustered";
                        r.Numbers["time_to_departure"]=start-ElapsedSeconds;
                    }
                    else
                    {
                        if(!returning && secondInDay>0 && start>CloseAt(Day))
                        {
                            var today=reservedDay.Rows[pair.Key];
                            r.Numbers["joined_units"]=today.N("joined_units");
                            for(long i=0;i<today.N("joined_units");i++)
                                r.Text["joined/"+Number(i)]=today.S("joined/"+Number(i));
                        }
                        var pos=StationPassage(r,returning,start,ElapsedSeconds);
                        DescribePassage(r,pos);
                        if(returning && r.S("post_order")!="")
                        {
                            var order=prior.Rows[r.S("post_order")];
                            var mail=view.Row("route/granary/"+order.S("out"));
                            DescribePassage(mail,pos);
                            mail.Text["stage"]=order.S("stage");
                            mail.Text["buyer"]=order.S("buyer");
                            mail.Text["seller"]=order.S("seller");
                            mail.Text["courier"]=r.S("post_courier");
                            mail.Numbers["escrow"]=order.N("escrow");
                        }
                        if(pos.Remaining==0)r.Text["state"]=returning?"await_check_in":"await_local_shift";
                    }
                }
                if(phase=="on_site" && secondInDay>=Morning)
                {
                    var dawn=pair.Value;
                    var home=opening.Regions[r.S("origin")];
                    long parts=checked(dawn.N("stock")*30*home.People-dawn.N("fraction"));
                    long work=parts<dawn.N("hands")*home.NeedPerMonth?0:
                        ProductiveSeconds(secondInDay)-FarmLost(r.S("region"),Day+1,secondInDay);
                    r.Numbers["onsite_seconds"]=r.N("hands")*work;
                }
                view.Rows.Add(pair.Key,r);
            }
        }

        private void ValidateOutstations(DomainState frame)
        {
            if(atlas==null)return;
            var people=new HashSet<string>(StringComparer.Ordinal);
            foreach(var p in WithPrefix(frame,Member))
            {
                var m=p.Value;
                if(m.S("seat")!=p.Key || !people.Add(m.S("id")) || m.N("earned")!=m.N("savings")+m.N("spent") ||
                   m.N("savings")<0 || m.N("worked_day")>state.Day || m.N("last_receipt_at")>CloseAt(state.Day) ||
                   m.S("role")=="household" && (m.N("certified_shifts")!=m.N("completed_seconds")/WorkLength ||
                       m.N("served")<m.N("helped") || m.N("served")<0 || m.N("preparation_seconds")<0))
                    throw new InvalidDataException("Invalid local participant");
            }
            var away=new Dictionary<string,long>(StringComparer.Ordinal);
            foreach(var p in WithPrefix(frame,Outstation))
            {
                var r=p.Value;
                string region=r.S("origin");
                if(!opening.Regions.ContainsKey(region) || r.N("started_at")>CloseAt(state.Day) ||
                   r.N("hands")<=0 || r.N("stock")<0 || r.N("held")<0 || r.N("places")!=r.N("hands")+r.N("packed") ||
                   r.N("stock")+r.N("used")+r.N("returned_grain")!=r.N("packed") ||
                   r.N("eaten_parts")!=r.N("used")*r.N("scale")+r.N("fraction")+r.N("returned_fraction"))
                    throw new InvalidDataException("Invalid journey stock");
                if(p.Key!=Outstation+r.S("service") || r.Refs.Count==0 || r.Refs[0]!=r.S("service") ||
                   r.N("started_at")!=CloseAt(r.N("agreed_day")+1) || r.N("started_at")<=0 ||
                   !(new[]{"outbound","on_site","returning","home"}).Contains(r.S("phase")) ||
                   !frame.Rows.TryGetValue(r.S("sponsor_seat"),out var sponsor) ||
                   sponsor.S("role")!="steward" || sponsor.S("region")!=region || r.S("manager")!=sponsor.S("id"))
                    throw new InvalidDataException("Invalid journey authority");
                bool active=r.S("phase")!="home";
                CheckCompanions(frame,r,CloseAt(state.Day));
                CheckReturnPost(frame,r);
                CheckReplyWindow(r);
                if(active)away.Add(region,r.N("hands"));
                var crew=new HashSet<string>(StringComparer.Ordinal);
                long wages=0,services=0;
                for(int i=0;i<r.N("hands");i++)
                {
                    var member=frame.Rows[r.S("member/"+Number(i))];
                    if(member.S("region")!=region || member.S("role")!="household" ||
                       !crew.Add(member.S("id")) || active && !people.Remove(member.S("id")))
                        throw new InvalidDataException("A traveller was hired twice");
                    wages=checked(wages+r.N("wage/"+Number(i)));
                    services=checked(services+r.N("served/"+Number(i)));
                }
                if(wages!=r.N("committed") || wages!=r.N(active?"held":"paid") ||
                   r.N(active?"paid":"held")!=0 || services!=r.N("helped"))
                    throw new InvalidDataException("Invalid journey payroll or service");
            }
            foreach(var home in opening.Regions.Keys)
                if(frame.Rows["local/"+home].N("crew_away")!=(away.TryGetValue(home,out long n)?n:0))
                    throw new InvalidDataException("Missing worker absence");
            foreach(var p in WithPrefix(frame,WaitingLine))
            {
                var r=p.Value;
                if(r.N("units")!=r.N("waiting")+r.N("ordinary")+r.N("hired")+r.N("assisted") ||
                   r.N("waiting")<0 || r.N("observed_at")>CloseAt(state.Day) ||
                   !frame.Rows.TryGetValue(r.S("ticket"),out var t) ||
                   t.N(PauseKey(r.N("started_at"),r.N("offset")))!=-1)
                    throw new InvalidDataException("Invalid waiting manifest");
            }
        }
    }
}
