using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // Calendar seconds are integers, independent of renderer frames, host
        // speed, pauses and query frequency. Day N closes at N*86400. There is
        // no extrapolation of an account from the next closed day.
        public const int SecondsPerDay=86400;
        private const string CursorRow="world_clock_resume";
        private WorldState dayOpening;
        private int secondInDay;
        private Change[] changes;
        public bool ContinuousClock => UsesWorldDay;
        public long ElapsedSeconds => (long)state.Day*SecondsPerDay+secondInDay;
        private WorldState LatestClose => dayOpening??state;

        private sealed class Change
        {
            public int At,Order;
            public string Key;
            public Action Execute;
        }

        private void RequireWorldClock()
        {
            if(!UsesWorldDay)throw new InvalidOperationException("A continuous clock requires daily-world-v5.");
        }

        // A research read of receipts already closed. During execution the
        // State account view is current, and this view stays at the last close.
        public DomainState ReadWorldDay()
        {
            RequireWorldClock();
            return WorldSave.Copy(LatestClose.Domains[DayFrame]);
        }

        public void AdvanceToSecond(long target) => MoveToSecond(target,null);

        private void MoveToSecond(long target,List<Record> journal)
        {
            RequireWorldClock();
            if(target<ElapsedSeconds || target>(long)int.MaxValue*SecondsPerDay)
                throw new ArgumentOutOfRangeException(nameof(target));
            if(target==ElapsedSeconds)return;
            if (town == null) MoveClock(target, journal);
            else
            {
                while (ElapsedSeconds < target)
                {
                    var cut = town.Prepare(ElapsedSeconds, target);
                    MoveClock(cut, journal);
                    town.Publish(cut);
                }
            }
        }

        private void MoveClock(long target, List<Record> journal)
        {
            int last=(int)(target/SecondsPerDay);
            if(last>Day)AdvanceDays(last,journal);
            int stop=(int)(target%SecondsPerDay);
            if(stop==0)return;
            if(OpenDayPhase==0)CommitDayPhase(checked(Day+1),"P1",DayPhaseToken());
            RunUntil(stop);
        }

        // The opening is immutable. Replaying the already-executed prefix from
        // that opening is sufficient to restore an interrupted P2. The save
        // digest verifies *live* accounts, events and cursor after recovery.
        private WorldState CheckpointOpening()
        {
            if(secondInDay==0) return state;
            var cut=dayOpening.ForDay();
            cut.Domains.Add(CursorRow,new DomainState());
            cut.Domains[CursorRow].Row("cursor").Numbers["second"]=secondInDay;
            return cut;
        }

        private void RestoreClockDay(DayCheckpoint checkpoint,SortedDictionary<string,Record> choices)
        {
            int second=0;
            var domains=checkpoint?.Completed?.Domains;
            if(domains!=null && domains.TryGetValue(CursorRow,out var resume))
            {
                if(!UsesWorldDay || resume?.Rows==null || resume.Rows.Count!=1 ||
                   !resume.Rows.TryGetValue("cursor",out var row) || row==null ||
                   row.Text.Count!=0 || row.Numbers.Count!=1 || row.Refs.Count!=0 ||
                   row.N("second")<1 || row.N("second")>=SecondsPerDay ||
                   checkpoint.Progress?.PendingRations==null)
                    throw new InvalidDataException("Invalid interrupted execution cursor");
                second=(int)row.N("second");
                domains.Remove(CursorRow);
            }
            RestoreDayCheckpoint(checkpoint,choices);
            if(second!=0)RunUntil(second);
        }

        // Daily planning reads the same frozen cut for every task. An action
        // consumes only its own prior reservation. Events tied on time share
        // the same reservation cut and use an explicit stable posting order.
        // Local operating windows are synthetic and versioned in the receipt.
        private Record ScheduleDay(int day,WorldState closed,DomainState plan,DomainState environment)
        {
            var list=new List<Change>();
            void At(int second,int order,string key,Action apply)
            {
                if(second<=0 || second>SecondsPerDay)throw new InvalidOperationException("Outside the operating day");
                list.Add(new Change{At=second,Order=order,Key=key,Execute=apply});
            }
            foreach(var p in WithPrefix(plan,DebtLine))
            {
                var r=p.Value;
                if(r.N("fund_today")!=0)
                    At(DispatchTime(r),0,"fund/"+p.Key,()=>ApplyObligation(r));
                if(r.N("deliver_today")>0)
                    At(checked((int)(r.N("arrived_at")-CloseAt(day-1))),5,"receive/"+p.Key,()=>AcknowledgeDelivery(r));
            }
            if(atlas!=null && WithPrefix(plan,Outstation).Any())
                At(HouseholdMeal,20,"service/meals",()=>PostTravellingMeals(plan));
            ScheduleExposureDay(day,At);
            ScheduleDietDay(day,plan,At);
            ScheduleGarden(plan,At);
            ScheduleSowing(plan,At);
            ScheduleTenderDay(day,plan,At);
            At(CanalIssue,1,"public/issue",()=>ApplyCanals(day,closed,plan));
            ScheduleProjects(day,plan,At);
            ScheduleAdministration(plan,At);
            ScheduleAppointments(day,plan,At);
            ScheduleJustice(day,closed,plan,At);
            ScheduleDutyDay(day,plan,At);
            ScheduleGranary(day,plan,At);
            ScheduleContractDay(day,plan,At);
            At(MarketIssue,2,"market/escrow",()=>ApplyTradeDay(day,closed,plan));
            if(foreignEnabled)At(MarketIssue,2,"market/foreign",()=>ApplyForeign(day,plan));
            At(CanalEnd,1,"public/verify",()=>VerifyCanalShifts(day,plan));
            At(HouseholdMeal,3,"households/rations",()=>ApplyHouseholdRations(state.Accounts,dayProgress.PendingRations));
            if (WithPrefix(plan,FreightLine).Any(p=>p.Value.N("passage_day")==day))
                At(HouseholdMeal,4,"passage/rations",()=>ApplyPassageFood(day,closed,plan));
            At(Continuity.TreatmentClock.Start,5,"care/issue",()=>ApplyTreatmentDay(day,closed,plan));
            if(atlas!=null)At(WorkClose,4,"transport/equipment",()=>IssueCarrierMaterial(plan));
            At(FieldClose,4,"nature/field",()=>state.Domains["environment"]=environment);
            changes=list.OrderBy(x=>x.At).ThenBy(x=>x.Order).ThenBy(x=>x.Key,StringComparer.Ordinal).ToArray();
            var stamp=new Record();
            foreach(var x in changes)stamp.Numbers.Add(x.Key,x.At);
            return stamp;
        }

        private const int CanalIssue=7*3600,MarketIssue=9*3600,HouseholdMeal=12*3600,FieldClose=21*3600;
        private static int DispatchTime(Record r)=>(int)r.N("start_second",8*3600);

        private void RunChanges(int fromExclusive,int through)
        {
            foreach(var x in changes)
                if(fromExclusive<x.At && x.At<=through)x.Execute();
        }

        private void RunUntil(int through)
        {
            if(through<=secondInDay || through>=SecondsPerDay || OpenDayPhase==0 || changes==null)
                throw new InvalidOperationException("No such reserved time interval");
            var saved=state;
            var dawn=LatestClose;
            try
            {
                if(changes.Any(c=>c.At>secondInDay && c.At<=through))
                {
                    state=state.ForDay();
                    RunChanges(secondInDay,through);
                }
                dayOpening=dawn;
                secondInDay=through;
            }
            catch
            {
                state=saved;
                throw;
            }
        }

        private void ClearClock()
        {
            secondInDay=0;
            dayOpening=null;
            changes=null;
        }

        // Only a published debit may join custody. At day close these holds
        // move to the permanent domain rows, including the actual handovers.
        private void OperatingHolds(Record total)
        {
            if(secondInDay==0)return;
            ContractHolds(total);
            foreach(var p in WithPrefix(reservedDay,DebtLine))
                if(secondInDay>=DispatchTime(p.Value))
                {
                    Add(total,"silver",p.Value.N("fund_today"));
                    Add(total,"old_debt_custody",p.Value.N("fund_today"));
                }
            if(secondInDay>=CanalIssue)
                foreach(var p in WithPrefix(reservedDay,"canal/"))
                {
                    var order=p.Value;
                    if(order.N("released_day")!=OpenDayPhase)continue;
                    Add(total,"silver",order.N("wage_held"));
                    Add(total,"canal/wages_held",order.N("wage_held"));
                    Add(total,"canal/kits_held",1);
                    if(order.S("supply")=="pledge")
                    {
                        Add(total,"sector/timber",1);
                        Add(total,"sector/iron_tools",1);
                    }
                }
            if(secondInDay>=MarketIssue)
            {
                foreach(var offer in TradeRows(reservedDay,TradeOffer).Where(x=>x.N("quoted_day")==OpenDayPhase))
                {
                    Add(total,"cloth",1);
                    Add(total,"silver",Continuity.ClothDemand.Bond);
                }
                foreach(var post in TradeRows(reservedDay,TradePost).Where(x=>x.N("ordered_day")==OpenDayPhase))
                    Add(total,"silver",post.N("escrow"));
            }
        }
    }
}
