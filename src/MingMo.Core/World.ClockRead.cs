using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // Omniscient research projection, never a participant decision input.
        // Active duration excludes holds. Unknown finishing dates are not
        // asserted as future facts. Subject views retain their delivery gates.
        public DomainState ReadWorldTime()
        {
            RequireWorldClock();
            var view=new DomainState();
            var clock=view.Row("clock");
            view.Rows["calendar"]=Continuity.HistoricalCalendar.ReadRecord(opening,ElapsedSeconds);
            view.Rows["season"]=Continuity.SeasonalWindow.At(opening,state.Month+1).Reading(state.Month+1);
            clock.Numbers["now"]=ElapsedSeconds;
            clock.Numbers["second_in_day"]=secondInDay;
            clock.Numbers["closed_day"]=Day;
            clock.Numbers["open_day"]=OpenDayPhase;
            clock.Numbers["closed_month"]=state.Month;
            clock.Numbers["next_day"]=((long)Day+1)*SecondsPerDay;
            clock.Numbers["next_review"]=CloseAt(reviews.Local(Day).Next);
            clock.Numbers["next_month"]=CloseAt(reviews.General(Day).Next);
            clock.Numbers["next_accounting_close"]=CloseAt(((long)state.Month+1)*30);
            clock.Text["reviews"]=reviews.Basis(Day);
            foreach(string prefix in new[]{"review/","agenda/"})
                foreach(var pair in WithPrefix(LatestClose.Domains[DayFrame],prefix))
                    view.Rows[pair.Key]=WorldSave.Copy(pair.Value);
            clock.Text["calendar"]="elapsed-seconds/1";
            clock.Text["mode"]=OpenDayPhase==0?"closed":secondInDay==0?"reserved":"executing";
            clock.Text["last_close"]=LatestClose.Domains[DayFrame].Rows["clock"].S("chain");
            if(secondInDay!=0)
                foreach(var x in changes.Where(c=>c.At<=secondInDay))
                    view.Row("posted/"+x.Key).Numbers["at"]=(long)Day*SecondsPerDay+x.At;
            ReadObligationTime(view);
            ReadRegionalTime(view);
            ReadStandingWorld(view);
            Continuity.PriorGrain.Read(opening,view);
            ReadNaturalTime(view);
            ReadExposureTime(view);
            ReadCommunityTime(view);
            ReadAdministrationTime(view);
            ReadCompactTime(view);
            ReadIntroductions(view);
            ReadAppointments(view);
            ReadJusticeTime(view);
            ReadDutyTime(view);
            ReadTreatmentTime(view);
            ReadHealthTime(view);
            ReadTeachingTime(view);
            ReadKinTime(view);
            ReadMutualTime(view);
            ReadDietTime(view);
            ReadTenderTime(view);
            ReadSettlementTime(view);
            ReadWarningTime(view);
            ReadWorkTime(view);
            ReadCarrierTime(view);
            ReadCharters(view);
            ReadOutstations(view);
            ReadGardenTime(view);
            ReadSowingTime(view);
            ReadWearTime(view);
            ReadSoilTime(view);
            ReadResourceTime(view);
            ReadLiabilityTime(view);
            ReadContractTime(view);
            ReadEstates(view);
            ReadExchangeTime(view);
            ReadGranaryTime(view);
            ReadProvisionTime(view);
            ReadReliefTime(view);
            ReadNetworkTime(view);
            return view;
        }

        private void ReadObligationTime(DomainState view)
        {
            var prior=LatestClose.Domains[DayFrame];
            foreach(var p in WithPrefix(prior,DebtLine))
            {
                var r=p.Value;
                long sent=r.N("sent_day");
                if(secondInDay!=0 && sent==0 && secondInDay>=DispatchTime(r))sent=reservedDay.Rows[p.Key].N("sent_day");
                if(sent==0)continue;
                var leg=view.Row("journey/"+p.Key);
                var pos=Position(r.S("route"),CloseAt(sent-1)+DispatchTime(r),ElapsedSeconds,ClockTicket(r));
                DescribePassage(leg,pos);
                leg.Numbers["spendable"]=r.N("paid_day")!=0?1:0;
                leg.Text["route"]=r.S("route");
            }
        }

        private void ReadRegionalTime(DomainState view)
        {
            var closed=LatestClose.Domains[DayFrame];
            foreach(var id in opening.Regions.Keys)
            {
                var local=closed.Rows["local/"+id];
                var row=view.Row("region/"+id);
                var actual=state.Accounts[id];
                row.Numbers["people"]=actual.People;
                row.Numbers["grain"]=actual.Grain;
                row.Numbers["silver"]=actual.Silver;
                row.Numbers["meal_day"]=actual.N(RationDay);
                DescribePacing(actual.Numbers,row);
                row.Numbers["last_review"]=local.N("review_day")*SecondsPerDay;
                row.Numbers["last_general"]=local.N("general_day")*SecondsPerDay;
                var water=secondInDay>=FieldClose?reservedDay.Rows["local/"+id]:local;
                row.Numbers["field_day"]=water.N("day");
                foreach(string name in new[]{"water_need","water_arrived","water_used","water_shortfall",
                    "soil_water","frozen_water","basin_water","canal_capacity",
                    "flood_exposure_water","flood_hold","canal_after_flood"})
                    if(water.Numbers.ContainsKey(name)) row.Numbers[name]=water.N(name);
                row.Text["choice"]=local.S("house_choice");
                row.Text["response"]=local.S("response");
                row.Text["jurisdiction"]=state.Jurisdictions[id].Controller;
            }
        }
    }
}
