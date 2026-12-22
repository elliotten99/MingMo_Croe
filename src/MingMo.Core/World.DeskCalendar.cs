using System;
using System.IO;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private bool LocalDocket => atlas!=null &&
            (!options.Parameters.TryGetValue("v5/autonomy",out var mode) || mode.N("enabled",1)!=0);

        // The final shift precedes the change of seal. The previous close
        // witnesses the incumbent, attendance and already occupied seats.
        // The monthly rules cannot be run speculatively to discover a vacancy.
        private bool TakeDesk(int day,WorldState closed,DomainState plan,string rid,string task,
            string target,long waiting,long shifts=1)
        {
            if(day%30!=0)return true;
            var desk=plan.Rows[LevyDesk+rid];
            if(!LocalDocket || OfficeShift.DocketRoom(desk)<shifts)return false;
            string tenure=FacultyTenure(closed,rid);
            if(tenure=="")return false;

            // Clerk 1 is also eligible to teach on ordinary days. Clerk 2
            // handles the separate recovery call at review. Never use its
            // identity, or expand beyond the qualified local roster.
            long roster=Math.Min(desk.N("present"),desk.N("free")+1);
            for(long index=1;index<=roster;index++)
            {
                string key=Judgment+rid+"/desk/"+Number(index);
                if(index==2 || plan.Rows.ContainsKey(key))continue;
                var worker=Participant(plan,rid,"clerk",index,day,tenure);
                var actor=Outlook(worker,closed.Domains[DayFrame].Rows["local/"+rid],day,8);
                string permit=Key(LevyDesk+rid,tenure,target,Number(day));
                actor.Text["permit"]=permit;
                actor.Text["permit_action"]=task;
                actor.Text["permit_target"]=target;
                actor.Numbers["permit_from"]=actor.Numbers["permit_through"]=day;

                long benefit=(2+Math.Min(6,waiting))*worker.N("public_duty");
                var work=OptionFor(task,task,target,"office/"+rid,benefit,1,1,8,permit:permit);
                var stay=OptionFor("retain","retain",rid,rid,1,0,duty:1);
                var vote=LocalChoice.Select(actor,day,rid,"district_docket",new[]{work,stay});
                vote.Text["seat"]=worker.S("seat");
                vote.Text["tenure"]=tenure;
                vote.Text["permit"]=permit;
                vote.Text["docket"]=target;
                vote.Text["offer"]=task;
                vote.Numbers["known_day"]=closed.Day;
                vote.Numbers["waiting"]=waiting;
                vote.Numbers["shifts"]=vote.S("choice")==task?shifts:0;
                plan.Rows.Add(key,vote);
                if(vote.N("shifts")==0)continue;
                if(task=="service")desk.Text["service_actor/"+Number(index)]=worker.S("id");
                else
                {
                    string prefix=task=="exam" || task=="checkin"?AppointmentBook.Prefix:CivilLine;
                    plan.Rows[prefix+target].Text["desk_actor"]=worker.S("id");
                }
                desk.Numbers["docket_shifts"]=checked(desk.N("docket_shifts")+shifts);
                return true;
            }
            return false;
        }

        // The attendance charge is made once against each independent
        // projection. Never change the underlying census or carry it forward.
        private long ClosingOfficeCapacity(WorldState draft,string rid,long qualified)
        {
            long seats=OfficeCapacity(draft,rid,qualified);
            if(!UsesWorldDay)return seats;
            var desk=reservedDay.Rows[LevyDesk+rid];
            // Attendance and canal duty constrain the office even on a day
            // with no docket. A zero docket releases only the docket charge.
            // Released workers and seats can change at review. Count new
            // staff only here, after the earlier shift has already ended.
            long added=Math.Max(0,qualified-state.Accounts[rid].QualifiedServiceWorkers);
            return Math.Max(0,Math.Min(seats,desk.N("present")+added)-desk.N("canal")-desk.N("docket_shifts"));
        }

        private void ExcludeDeskShifts(WorldState draft,MonthInput input)
        {
            foreach(var rid in opening.Regions.Keys)
            {
                var desk=reservedDay.Rows[LevyDesk+rid];
                var roster=input.Accounts[rid];
                roster.QualifiedServiceWorkers=ClosingOfficeCapacity(draft,rid,draft.Accounts[rid].QualifiedServiceWorkers);
                long clerks=desk.N("clerical_today")+desk.N("extra_clerical_today");
                roster.ClericalServiceWorkers=Math.Min(roster.QualifiedServiceWorkers,
                    Math.Max(0,roster.ClericalServiceWorkers-clerks));
            }
        }

        private static void FinishDocket(int day,DomainState frame)
        {
            foreach(var pair in WithPrefix(frame,Judgment))
            {
                var vote=pair.Value;
                if(vote.S("goal")!="district_docket" || vote.N("shifts")==0)continue;
                var member=frame.Rows[vote.S("seat")];
                Worked(member,day,0,WorkLength,1);
                vote.Numbers["finished_at"]=CloseAt(day-1)+WorkClose;
            }
        }

        private static void CheckDocket(int day,DomainState frame,string rid,Record desk)
        {
            long total=0;
            foreach(var pair in WithPrefix(frame,Judgment+rid+"/desk/"))
            {
                var vote=pair.Value;
                if(!frame.Rows.TryGetValue(vote.S("seat"),out var m) || m.S("role")!="clerk" ||
                    m.S("region")!=rid || m.N("index")==2 || m.N("index")>desk.N("present") ||
                    pair.Key!=Judgment+rid+"/desk/"+Number(m.N("index")) || m.S("id")!=vote.S("actor") ||
                    m.S("tenure")!=vote.S("tenure") || vote.N("known_day")!=day-1 || vote.N("day")!=day ||
                    (vote.N("shifts")>0)!=(m.N("worked_day")==day) ||
                    vote.N("shifts")>0 && (vote.S("choice")!=vote.S("offer") || !vote.Refs.Contains(vote.S("permit")) ||
                    vote.N("finished_at")!=CloseAt(day-1)+WorkClose || vote.S("target")!=vote.S("docket")))
                    throw new InvalidDataException("Invalid district attendance");
                string task=vote.S("offer"),target=vote.S("docket");
                if(vote.N("shifts")==0)continue;
                if(task=="service")
                {
                    if(target!=desk.S("order") || desk.S("service_actor/"+Number(m.N("index")))!=m.S("id"))
                        throw new InvalidDataException("Missing levy service assignment");
                }
                else
                {
                    string prefix=task=="exam" || task=="checkin"?AppointmentBook.Prefix:CivilLine;
                    if(!frame.Rows.TryGetValue(prefix+target,out var r) || r.S("task")!=task ||
                        r.S("desk_actor")!=m.S("id") || r.N("shifts")!=vote.N("shifts"))
                        throw new InvalidDataException("Missing docket assignment");
                }
                total=checked(total+vote.N("shifts"));
            }
            if(total!=desk.N("docket_shifts"))throw new InvalidDataException("Unassigned district shift");
        }
    }
}
