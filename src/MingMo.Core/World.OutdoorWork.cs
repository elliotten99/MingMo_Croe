using System;
using System.Collections.Generic;
using System.IO;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const int CanalStart=CanalIssue+SlotLength, CanalWork=CanalEnd-CanalStart;

        // A rain delay carries the original contract, not another material
        // issue or another wage. The worker and any substitute must actually
        // be available on each new duty day.
        private static bool CoverCanalCare(WorldState closed,DomainState plan,Record order)
        {
            if(order.N("care_mask")==0)return true;
            string home=order.S("origin");
            if(closed.Accounts[home].People<3 || CrewAvailable(closed,plan,home)<2)return false;
            BookCrew(plan,home,"care");
            return true;
        }

        private void ResumeLocalCanal(int day,WorldState closed,DomainState plan,Record order,HashSet<string> occupied)
        {
            string site=order.S("site");
            if(!occupied.Add(site))throw new InvalidOperationException("Worker already assigned");
            if(order.S("authority")!=closed.Jurisdictions[site].Controller ||
                order.N("controller_since")!=closed.Jurisdictions[site].ControllerSince)
                order.Text["reason"]="authority_changed";
            else if(CrewAvailable(closed,plan,site)==0 || !CoverCanalCare(closed,plan,order))
                order.Text["reason"]="worker_unavailable";
            else
            {
                BookCrew(plan,site,"shift");
                PlanCanalShift(day,order);
            }
        }

        private void PlanCanalShift(int day,Record order)
        {
            string id=order.S("site");
            var shift=exposure.Outdoor(id,day,CanalStart,CanalEnd,CanalEnd,1,CanalWork-order.N("worked_seconds"));
            order.Numbers["attempt_day"]=day;
            Add(order,"shift_count",1);
            Add(order,"worked_seconds",shift.Worked);
            Add(order,"weather_stopped_seconds",shift.Stopped);
            if(shift.FinishedAt==0)
            {
                order.Text["reason"]="weather";
                return;
            }
            order.Numbers["finished_at"]=shift.FinishedAt;
            order.Numbers["worked_day"]=day;
            if(id==order.S("origin"))order.Numbers["pay_day"]=checked(day+1);
        }

        // Each incomplete attempt exhausted its on-site window. Only the
        // last shift may finish early, before the regular 19:00 certification.
        private static void CheckCanalWork(int day,Record order)
        {
            long count=order.N("shift_count"), worked=order.N("worked_seconds"), held=order.N("weather_stopped_seconds");
            long attempt=order.N("attempt_day"), complete=order.N("worked_day"), finish=order.N("finished_at");
            long last=complete==0 ? CanalWork : finish-CloseAt(complete-1)-CanalStart;
            long first=order.S("site")==order.S("origin") ? order.N("released_day") : order.N("arrived_day")+1;
            if(count<0 || worked<0 || held<0 || attempt>day || (count==0)!=(attempt==0) ||
                count>0 && (first<=0 || attempt-first+1<count) ||
                worked>CanalWork || (worked==CanalWork)!=(complete!=0) ||
                last<=0 || last>CanalWork || (complete==0 ? finish!=0 : complete!=attempt) ||
                checked(worked+held)!=checked((count-1)*CanalWork+last))
                throw new InvalidDataException("Invalid canal attendance at "+order.S("site"));
        }

        private void ReadCanalShift(DomainState view,string id,int day)
        {
            // Keep the last receipt visible overnight, independently of
            // whether another crew can be booked in the morning.
            if(!LatestClose.Domains[DayFrame].Rows.TryGetValue("canal/"+id,out var prior))return;
            if(prior.N("released_day")>0)
            {
                var receipt=view.Row("works/canal/"+id);
                receipt.Numbers["as_of"]=CloseAt(Day);
                receipt.Numbers["elapsed"]=prior.N("worked_seconds");
                receipt.Numbers["remaining"]=CanalWork-prior.N("worked_seconds");
                receipt.Numbers["weather_stopped_seconds"]=prior.N("weather_stopped_seconds");
                if(prior.N("finished_at")>0)receipt.Numbers["finished_at"]=prior.N("finished_at");
            }
            if(secondInDay<CanalIssue || !reservedDay.Rows.TryGetValue("canal/"+id,out var order) ||
                order.N("attempt_day")!=day)return;
            long before=prior.N("worked_seconds");
            var progress=exposure.Outdoor(id,day,CanalStart,CanalEnd,secondInDay,1,CanalWork-before);
            var shift=view.Row("shift/canal/"+id);
            shift.Text["order"]=order.S("request");
            shift.Text["site"]=id;
            shift.Numbers["travel"]=CanalSeconds((int)order.N("travel_mask"),secondInDay);
            shift.Numbers["elapsed"]=before+progress.Worked;
            shift.Numbers["remaining"]=CanalWork-shift.N("elapsed");
            shift.Numbers["weather_stopped_seconds"]=prior.N("weather_stopped_seconds")+progress.Stopped;
            if(progress.FinishedAt!=0)
            {
                shift.Numbers["finished_at"]=progress.FinishedAt;
                shift.Text["state"]=secondInDay<CanalEnd?"awaiting_verification":"verified";
                if(secondInDay>=CanalEnd)shift.Numbers["earned"]=order.N("wage");
            }
            else shift.Text["state"]=secondInDay<CanalStart?"assemble":secondInDay>=CanalEnd?"unfinished":
                exposure.Stopped(id,ElapsedSeconds,false)?"stopped":"working";
        }
    }
}
