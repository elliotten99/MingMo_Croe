using System;
using System.Linq;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // Time budgets are synthetic local working hours. Eligibility for
        // spending, certification and receipt is a separate event.
        private const int Morning=8*3600, Noon=12*3600, Afternoon=13*3600, WorkClose=17*3600;
        private const int WorkLength=Noon-Morning+WorkClose-Afternoon;
        private const int SlotLength=3*3600;
        private const int CanalEnd=CanalIssue+4*SlotLength;

        private static int Earned(int t,int start,int end)=>Math.Max(0,Math.Min(t,end)-start);
        public static int ProductiveSeconds(int secondOfDay)
        {
            if(secondOfDay<0 || secondOfDay>SecondsPerDay)throw new ArgumentOutOfRangeException(nameof(secondOfDay));
            return Earned(secondOfDay,Morning,Noon)+Earned(secondOfDay,Afternoon,WorkClose);
        }

        private static int CanalSeconds(int mask,int through)
        {
            int total=0;
            for(int k=0;k<4;k++)
                if((mask&(1<<k))!=0)total+=Earned(through,CanalIssue+k*SlotLength,CanalIssue+(k+1)*SlotLength);
            return total;
        }

        private static long DailyDifference(int day,Record before,Record item,string key) =>
            item.N(key)-(day%30==1?0:before.N(key));

        // Durations are evidence for work in progress. A receipt for a finished
        // harvest, a tool or a wage remains subject to the actual close.
        private void ReadWorkTime(DomainState view)
        {
            int day=Day+1;
            long elapsed=ProductiveSeconds(secondInDay);
            foreach(string id in opening.Regions.Keys)
            {
                var work=view.Row("labour/"+id);
                work.Numbers["day"]=day;
                work.Numbers["elapsed"]=elapsed;
                work.Numbers["remaining"]=WorkLength-elapsed;
                work.Text["state"]=secondInDay<Morning?"before":secondInDay>=WorkClose?"finished":
                    secondInDay>=Noon && secondInDay<Afternoon?"recess":"working";
                if(secondInDay>=Morning)
                {
                    var row=reservedDay.Rows["local/"+id];
                    var old=LatestClose.Domains[DayFrame].Rows["local/"+id];
                    long Added(string key)=>DailyDifference(day,old,row,key);
                    long reserved=Added("prod_public_days")+row.N("canal_today");
                    long prep=row.N("prod_prep");
                    long farm=row.N("prod_farm"),industry=row.N("prod_industry");
                    long capacity=row.N("house_work_cap");
                    long diet=row.N("diet_workers"), tender=row.N("tender_workers");
                    work.Numbers["capacity"]=capacity;
                    work.Numbers["reserved"]=reserved;
                    work.Numbers["field_prep"]=prep;
                    work.Numbers["farm"]=farm;
                    work.Numbers["crop_required_seconds"]=row.N("prod_crop_required_seconds");
                    work.Numbers["target_seconds"]=row.N("prod_target_seconds");
                    work.Numbers["industry"]=industry;
                    work.Numbers["diet_workers"]=diet;
                    work.Numbers["diet_seconds"]=view.Rows[Diet+id].N("worked_seconds");
                    work.Numbers["unused"]=Continuity.HouseholdShifts.Left(row);
                    long warning=row.N("warning_today");
                    if(warning>0)
                    {
                        var task=view.Rows[Continuity.WarningClock.Work+id];
                        work.Numbers["warning_workers"]=warning;
                        work.Numbers["warning_seconds"]=task.N("worked");
                        work.Numbers["warning_stopped"]=task.N("stopped");
                    }
                    long moving=row.N("moving_today");
                    if (moving>0)
                    {
                        var task=view.Rows[Continuity.SettlementClock.Prefix+id];
                        work.Numbers["moving_workers"]=moving;
                        work.Numbers["moving_seconds"]=task.N("worked_today");
                        work.Numbers["moving_stopped"]=task.N("stopped_today");
                        work.Numbers["moving_idle"]=checked(moving*elapsed-task.N("worked_today")-task.N("stopped_today"));
                    }
                    if(tender>0)
                    {
                        work.Numbers["tender_workers"]=tender;
                        work.Numbers["tender_seconds"]=WithPrefix(view,Continuity.TenderTerms.Lot)
                            .Where(p=>p.Value.S("owner")==id).Sum(p=>p.Value.N("worked_today"));
                    }
                    long outdoor=elapsed-FarmLost(id,day,secondInDay);
                    long workshop=elapsed-IndustryLost(id,day,secondInDay);
                    long initiative=row.N("initiative_workers");
                    if(initiative>0)
                    {
                        work.Numbers["initiative_workers"]=initiative;
                        work.Numbers["initiative_seconds"]=checked(initiative*outdoor);
                        work.Numbers["initiative_stopped"]=checked(initiative*(elapsed-outdoor));
                    }
                    long carrier=row.N("carrier_workers");
                    if(carrier>0)
                    {
                        work.Numbers["carrier_workers"]=carrier;
                        work.Numbers["carrier_seconds"]=checked(carrier*outdoor);
                        work.Numbers["carrier_stopped"]=checked(carrier*(elapsed-outdoor));
                    }
                    work.Numbers["field_prep_seconds"]=checked(prep*outdoor);
                    work.Numbers["farm_seconds"]=checked(farm*outdoor);
                    work.Numbers["industry_seconds"]=checked(industry*workshop);
                    work.Numbers["weather_idle_seconds"]=checked((farm+prep+carrier+initiative)*(elapsed-outdoor)+(industry+diet+tender)*(elapsed-workshop)+work.N("moving_stopped")+work.N("warning_stopped"));
                    work.Numbers["diet_idle_seconds"]=checked(diet*workshop-work.N("diet_seconds"));
                    if(tender>0)work.Numbers["tender_idle_seconds"]=checked(tender*workshop-work.N("tender_seconds"));
                    bool onDuty=work.S("state")=="working";
                    if(onDuty && exposure.Stopped(id,ElapsedSeconds,false))work.Text["farm_state"]="stopped";
                    if(onDuty && exposure.Stopped(id,ElapsedSeconds,true))work.Text["industry_state"]="stopped";
                    if(work.N("moving_idle")<0 || reserved!=Continuity.HouseholdShifts.Public(row) ||
                        reserved+prep+farm+industry+diet+tender+moving+warning+carrier+initiative+row.N("garden_workers")+work.N("unused")!=capacity)
                        throw new InvalidOperationException("Inconsistent open labour window for "+id);
                }
                ReadCanalShift(view,id,day);
            }
        }
    }
}
