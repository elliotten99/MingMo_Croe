using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string LandingOrder="landing_order/", Recruitment="recruit/";
        private static long RoundUp(long n,long d)=>n==0?0:checked((n-1)/d+1);

        private long FreePack(string home,Record local)
        {
            var account=state.Accounts[home];
            long marked=new[]{"restricted","business","unverified"}
                .Sum(k=>account.N(StockBook+"grain/"+k+"/units"));
            return Math.Max(0,account.Grain-marked-Math.Max(local.N("need"),local.N("reserve")));
        }

        private long PackFor(Record report,string home,long start,long hands)
        {
            var p=opening.Regions[home];
            long outward=StationPassage(report,false,start,start).Remaining;
            long back=StationPassage(report,true,start,start).Remaining;
            // Pack both legs and one shift on site. An extension requires
            // actual reserves; the route planner never reads later closures.
            long days=checked(DaysRequired(outward+report.N("muster_second"))+1+DaysRequired(back));
            return RoundUp(checked(days*hands*MealPerHead(p,true)),checked(30*p.People));
        }

        private long SpareAtHome(string home,string edge,DomainState frame,Dictionary<string,long> held)
        {
            long local=held.Where(pair=>opening.Routes[pair.Key].Origin==home).Sum(x=>x.Value);
            var row=frame.Rows[CarrierClock.Prefix+home];
            long extra=state.CapacityBonus.Where(x=>opening.Routes[x.Key].Origin==home).Sum(x=>x.Value);
            long dedicated=state.CapacityBonus.Where(x=>opening.Routes[x.Key].Origin==home &&
                opening.Routes[x.Key].Corridor==opening.Routes[edge].Corridor).Sum(x=>x.Value);
            long places=row.N("places");
            return Math.Max(0,Math.Min(Math.Min(row.N("hands"),places+extra)-local,
                Math.Min(row.N("hands"),places+dedicated)-(held.TryGetValue(edge,out long used)?used:0)));
        }

        // At close the local meal, freight, harvest and returning packs have
        // posted. Count stores once, against meals from tomorrow through the
        // next harvest. The noon forecast can already be stale at this cut.
        private long LandingMealGap(int day,Account account)
        {
            if(!seasonalProvision)return 0;
            long stock=checked(account.Grain+account.N(AidStock)+account.N(GardenClock.Stock));
            var next=UntilHarvest(account.Id,account.People,checked(day+1),account.N(Remainder),stock,false);
            return Math.Max(0,next.need-stock);
        }

        // A proposal is prepared at the close. Only local evidence and
        // physically delivered messages can enter the subscriber's choice.
        private void OfferLandingWork(int day,DomainState frame)
        {
            var offers=WithPrefix(frame,AtCounter).Select(p=>(Home:p.Value.S("region"),Item:p,Remote:false))
                .Concat(WithPrefix(frame,HeardAtHome).Where(p=>p.Value.S("state")=="stranded" &&
                    p.Value.N("read_day")<=day && p.Value.N("expires_at")>=CloseAt(day))
                .Select(p=>(Home:p.Value.S("origin"),Item:p,Remote:true)))
                .GroupBy(x=>x.Home,StringComparer.Ordinal).ToArray();
            if(offers.Length==0)return;
            var held=OriginBookings(state,frame);
            var travelling=WithPrefix(frame,Outstation).Select(p=>p.Value).Where(r=>r.S("phase")!="home").ToArray();
            var across=travelling.Select(r=>r.S("origin")).ToHashSet(StringComparer.Ordinal);
            var absent=new HashSet<string>(StringComparer.Ordinal);
            foreach(var r in travelling)
                for(long i=0;i<r.N("hands");i++)absent.Add(r.S("member/"+Number(i)));
            foreach(var group in offers)
            {
                string home=group.Key;
                var local=frame.Rows["local/"+home];
                var roster=frame.Rows[CarrierClock.Prefix+home];
                long hands=roster.N("hands");
                var account=state.Accounts[home];
                long privateCash=FreePrivateCash(state,home);
                long reserved=NearObligations(frame,home,day);
                long cash=Math.Max(0,privateCash-reserved);
                var docket=frame.Row(LandingOrder+home);
                docket.Numbers["day"]=day;
                docket.Numbers["free_silver"]=cash;
                docket.Numbers["due_soon"]=reserved;
                docket.Numbers["hands"]=hands;
                if(hands<=0 || cash<=0 || FrozenEstate(account))
                {
                    docket.Text["reason"]=hands<=0?"no_residents_free":cash<=0?"no_free_cash":"estate_hold";
                    continue;
                }
                long gap=LandingMealGap(day,account);
                docket.Numbers["meal_gap"]=gap;
                var manager=Participant(frame,home,"steward",1,day);
                string subscriber=AuthorizedSteward(frame,home);
                if(subscriber==null)
                {
                    docket.Text["reason"]="no_steward";
                    continue;
                }
                var alternatives=new List<Record>();
                var offersById=new Dictionary<string,Record>(StringComparer.Ordinal);
                foreach(var item in group)
                {
                    var call=item.Item.Value;
                    string id=item.Item.Key,edge=call.S("service");
                    bool away=item.Remote;
                    if(call.N("observed_at")<=0 || call.N("observed_at")>CloseAt(day) ||
                        call.Refs.Count==0 || call.Refs[0]!=edge ||
                        id!=(away?HeardAtHome:AtCounter)+StationAddress(call) ||
                        away && (call.N("read_day")<=0 || call.N("delivered_at")<=call.N("sent_at") ||
                            call.N("delivered_at")>CloseAt(day-1) || call.N("sent_at")<call.N("observed_at")))
                    {
                        docket.Text["hold/"+id]="unverified_report";
                        continue;
                    }
                    long unpaid=call.N("waiting");
                    if(away && (across.Contains(home) || IsClosed(edge,CloseAt(day))))
                    {
                        docket.Text["hold/"+id]=across.Contains(home)?"already_away":"entry_closed";
                        continue;
                    }
                    if(!away && unpaid<=roster.N("places") && call.N("observed_at")>CloseAt(day-1))
                    {
                        docket.Text["hold/"+id]="await_routine_shift";
                        continue;
                    }
                    long slots=away?SpareAtHome(home,edge,frame,held):hands;
                    long budget=FreePack(home,local);
                    var quote=EnvironmentRules.CloneRecord(call);
                    if(away)PairManifest(frame,quote,day,slots);
                    long expected=quote.N("expected_units");
                    long value=checked(call.N("declared_stake")+quote.N("expected_silver"));
                    long workload=checked(call.N("handling_seconds")+quote.N("expected_work"));
                    long willing=Math.Min(Math.Min(unpaid+expected,hands),Math.Min(slots,cash));
                    long absentDays=away?DaysRequired(quote.N("muster_second")+
                        StationPassage(call,false,CloseAt(day),CloseAt(day)).Remaining)+
                        DaysRequired(StationPassage(call,true,CloseAt(day),CloseAt(day)).Remaining):0;
                    long pack=0,wages=0;
                    // Travel replaces opportunities priced per operating
                    // period. A prepared journey includes two distinct tasks,
                    // muster and handling. Calendar days and food always run
                    // at full resolution, including a delayed return.
                    bool periodic=away && (!options.Parameters.TryGetValue("v5/autonomy",out var mode) ||
                        mode.N("enabled",1)!=0);
                    long exposure=periodic?RoundUp(absentDays,ProductionClock.Period):absentDays;
                    long terms=periodic?checked(2+exposure):1+exposure;
                    quote.Text["pay_basis"]=periodic?"tasks_and_travel_periods":away?"daily":"local_shift";
                    quote.Numbers["billable_periods"]=exposure;
                    quote.Numbers["task_quotes"]=periodic?2:1;
                    // Quote against current opportunities. The payer can buy
                    // partial help and cannot pledge the claimant's principal.
                    long promised=0,workCovered=0;
                    // Roster hands already exclude a continuing absence. Count
                    // a vacant seat only once and retain the genuine payee.
                    long seats=Math.Min(account.People,hands+local.N("crew_away"));
                    for(long slot=1;slot<=seats && promised<willing && workCovered<workload;slot++)
                    {
                        if(terms>Math.Min(value,cash)-wages)break;
                        if(absent.Contains(Member+Key(home,"household",Number(slot))) ||
                           manager.N("refused/"+Number(slot))==day)continue;
                        long i=promised+1;
                        var worker=Participant(frame,home,"household",slot,day);
                        long shifts=RoundUp(workload,WorkLength);
                        long rate=LandingBid(worker,local,hands,shifts);
                        long price=checked(rate*terms);
                        long food=away?PackFor(quote,home,CloseAt(day),i):0;
                        if(food>budget || away && food+i+expected>slots)break;
                        if(wages+price>cash || wages+price>value)continue;
                        workCovered=checked(workCovered+HandlingCost.Effective(worker,WorkLength));
                        quote.Numbers["slot/"+Number(i)]=slot;
                        quote.Numbers["unit/"+Number(i)]=rate;
                        quote.Numbers["rate/"+Number(i)]=price;
                        wages+=price;
                        pack=food;
                        promised=i;
                    }
                    if(promised==0)
                    {
                        docket.Text["hold/"+id]=slots==0?"no_charter":away && budget==0?"no_pack":"unaffordable";
                        continue;
                    }
                    string action=away?"send_relief":"hire_here";
                    long days=Math.Max(1,DaysRequired(CloseAt(day)-call.N("observed_at")));
                    long recoverable=checked(RoundUp(value*Math.Min(workload,workCovered),workload));
                    long delayCost=Math.Min(unpaid,days);
                    long stake=checked(recoverable+delayCost);
                    long risk=away?DaysRequired(call.N("delivery_stop"))+1:0;
                    if(away && call.N("ordinary_available")>0)risk+=DaysRequired(call.N("delivered_at")-call.N("sent_at"));
                    // GrainMarket.Quote's best ordinary price is one silver
                    // per portion. This bounds purchasing power, not an offer
                    // or a guaranteed delivery. Only the extra exposed meals
                    // count against this bid. They never debit another wage.
                    long displaced=Math.Min(gap,cash)-Math.Min(gap,cash-wages);
                    docket.Numbers["quoted_wages/"+id]=wages;
                    docket.Numbers["displaced/"+id]=displaced;
                    var option=OptionFor(id,action,call.S("site"),home,stake-displaced,checked(wages+pack),risk);
                    alternatives.Add(option);
                    quote.Text["undertaking"]=action;
                    quote.Text["employer"]=home;
                    quote.Text["evidence"]=id;
                    quote.Text["manager"]=manager.S("id");
                    quote.Text["sponsor_seat"]=manager.S("seat");
                    quote.Numbers["hands"]=promised;
                    quote.Numbers["recoverable"]=recoverable;
                    quote.Numbers["delay_cost"]=delayCost;
                    quote.Numbers["work_covered"]=workCovered;
                    quote.Numbers["escrow"]=wages;
                    quote.Numbers["pack"]=pack;
                    quote.Numbers["places"]=away?promised+pack:0;
                    quote.Numbers["agreed_day"]=day;
                    quote.Numbers["journey_days"]=absentDays;
                    offersById.Add(id,quote);
                }
                if(alternatives.Count==0)
                {
                    docket.Text["reason"]="no_feasible_bid";
                    continue;
                }
                var actor=Outlook(manager,local,day,8);
                alternatives.Add(OptionFor("keep","keep_reserve",home,home,0,0));
                var chosen=LocalChoice.Select(actor,day,home,"resume_deliveries",alternatives);
                frame.Rows.Add(Judgment+home+"/carrier",chosen);
                docket.Text["reason"]=chosen.S("reason");
                if(!offersById.TryGetValue(chosen.S("choice"),out var offer))continue;
                offer.Text["decision"]=chosen.S("intent");
                // The charter can pay the addressed workers and pack food
                // from home. The consignment's principal remains untouched.
                long at=CloseAt(day);
                string evidence=offer.S("evidence");
                string basis=Key(evidence,offer.S("service"),Number(offer.N("observed_at")),offer.S("undertaking"));
                string source=offer.S("decision"),other=offer.S("site");
                var packReceipt=new Record();
                if(chosen.S("actor")!=subscriber || chosen.S("target")!=other ||
                    !SignDispatch(docket,at,source,home,subscriber,other,"landing_wage",basis,offer.N("escrow"),cash) ||
                    offer.N("pack")>0 && !SignDispatch(packReceipt,at,source,home,subscriber,other,"landing_pack",
                        basis,offer.N("pack"),FreePack(home,local)))
                    throw new InvalidOperationException("Unfunded landing charter");
                if(offer.N("pack")>0)frame.Rows.Add("landing_pack/"+home,packReceipt);
                AuthorizeReplyWindow(day,actor,offer);
                account.Silver-=offer.N("escrow");
                account.Grain-=offer.N("pack");
                frame.Rows.Add(WorkOffer+home,offer);
            }
        }
    }
}
