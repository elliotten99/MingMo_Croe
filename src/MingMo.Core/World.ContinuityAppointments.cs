using System;
using System.IO;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // The district's docket and recipient's addressed copy must identify
        // the same paid act. A visible title or a dated application is not mail.
        private static Observation AppointmentMail(WorldState closed,Record r,string topic,int day)
        {
            string rid=r.S("region"), address="region:"+rid, id=r.S("id");
            int month=checked((int)r.N("issue_month"));
            string key=Key("stat",Number(month),address,address,topic,id);
            if(!closed.SignalPools.TryGetValue(key,out var note) || note.Id!=key ||
                note.Status!="received" || note.Source!=address || note.Recipient!=address ||
                note.SourceMonth!=month || note.Topic!=topic || !PostCurrent(note,day) ||
                !closed.Known.TryGetValue(PostKey(note),out var filed) || filed.Id!=note.Id ||
                !closed.Batches.TryGetValue(month,out var batch) || batch.Id!=note.BatchId)return null;
            var v=note.Values;
            long arrival=v.N("post_received_day");
            if(v.N("post_sent_day")!=month*30L || arrival<=month*30L || arrival>=day ||
                v.N("post_readable_day")!=arrival+1 || v.S("observation_key")!=id ||
                v.S("instrument")!=r.S("instrument") || v.S("role")!=r.S("role") ||
                v.S("task_scope")!=r.S("task_scope") || v.S("payment")!=r.S("payment") ||
                !AppointmentBook.Current(v,closed.Jurisdictions[rid]) || v.Refs.Count!=1 || v.Refs[0]!=id ||
                !batch.Facts["public"].Any(f=>f.Basis==id && f.Topic==v.S("instrument") &&
                    f.Subject==rid && f.S("controller")==v.S("controller") && f.N("office_hours")==1 &&
                    f.Refs.Any(source=>r.S("role")=="register_session" ?
                        source==r.S("payment") && closed.Domains["public"].Rows.TryGetValue("register_sessions/"+source,out var fees) &&
                        fees.N("available")>0 && fees.S("region")==rid : closed.Domains["public"].Rows.ContainsKey("appointment_fee/"+source))))
                return null;
            return note;
        }

        private void PlanAppointmentDay(int day,WorldState closed,DomainState plan)
        {
            var ledger=closed.Domains["public"];
            foreach(var pair in WithPrefix(ledger,AppointmentBook.Prefix)
                .OrderBy(x=>x.Value.S("role")=="registrar"?0:1).ThenBy(x=>x.Value.N("opened")))
            {
                var r=EnvironmentRules.CloneRecord(pair.Value);
                plan.Rows.Add(pair.Key,r);
                string rid=r.S("region"), stage=r.S("state");
                r.Numbers["day"]=day;
                if(stage=="lapsed" || stage=="completed")continue;
                // A controlled local withdrawal can only end the named
                // commission. No official or substitute is created by it.
                if(options.Parameters.TryGetValue("v5/revoke_appointment/"+r.S("id"),out var cancel) &&
                    cancel.N("day")==day && cancel.S("region")==rid)
                {
                    r.Text["task"]="revoke";
                    continue;
                }
                if(stage=="on_duty" || stage=="passed" || stage=="accepted")continue;
                bool specialist=r.S("role")=="registrar";
                string task=r.S("role")=="register_session"?"accept":stage=="ordered"?"checkin":
                    stage=="arrived"?"report":stage=="summoned"?"exam":"review";
                var mail=AppointmentMail(closed,r,task=="exam" || task=="review"?AppointmentBook.Call:AppointmentBook.Order,day);
                var desk=plan.Rows[LevyDesk+rid];
                long needed=task=="exam"?2:1;
                string hold="";
                if(!AppointmentBook.Current(r,closed.Jurisdictions[rid]))hold="authority";
                else if(mail==null)hold="awaiting_notice";
                else if(specialist && (ledger.Rows["desk/"+rid].S("appointment_id")!=r.S("id") ||
                    options.Parameters.TryGetValue("regional_office",out var policy) &&
                    policy.N("registrar_attendance_enabled",1)<=0))hold="attendance";
                // Reporting, accepting a session and passing a review feed
                // this very cut's roster and authorization decisions.
                else if(day%30==0 && task!="exam" && task!="checkin")hold="period_close";
                else if(OfficeShift.DocketRoom(desk)<needed)hold="office_occupied";
                else if((specialist || r.N("requires_clerk")==1) && desk.N("available_clerical")<=
                    desk.N("clerical_today")+desk.N("extra_clerical_today"))hold="no_clerk";
                else if(!TakeDesk(day,closed,plan,rid,task,r.S("id"),day-r.N("opened"),needed))hold="period_close";
                else
                {
                    long before=desk.N("selection_clerical_today");
                    // A sitting needs both a qualified applicant on release
                    // and an independent examination desk. Review is later.
                    if(!OfficeShift.Reserve(desk,"selection",specialist || r.N("requires_clerk")==1))hold="no_clerk";
                    else
                    {
                        if(needed==2 && !OfficeShift.Reserve(desk,"selection"))
                            throw new InvalidOperationException("Missing examination seat");
                        r.Text["task"]=task;
                        r.Text["notice"]=mail.Id;
                        r.Numbers["shifts"]=needed;
                        r.Numbers["clerks"]=desk.N("selection_clerical_today")-before;
                    }
                }
                if(mail!=null)r.Numbers["notice_received_day"]=mail.Values.N("post_received_day");
                if(hold.Length!=0)r.Text["waiting_for"]=hold;
            }
        }

        private void ScheduleAppointments(int day,DomainState plan,Action<int,int,string,Action> at)
        {
            var tasks=WithPrefix(plan,AppointmentBook.Prefix).Where(p=>p.Value.S("task")!="").ToArray();
            if(tasks.Length==0)return;
            at(WorkClose,5,"appointments/receipt",()=>
            {
                var book=state.Domains["public"]=WorldSave.Copy(state.Domains["public"]);
                state.AdminBonus=Table(state.AdminBonus);
                foreach(var pair in tasks)
                {
                    var work=pair.Value;
                    var r=book.Rows[pair.Key];
                    string task=work.S("task"), rid=r.S("region"), id=r.S("id");
                    var board=book.Rows["selection/"+rid];
                    if(r.S("state")!=work.S("state") || !AppointmentBook.Current(r,state.Jurisdictions[rid]))
                        throw new InvalidOperationException("Appointment changed during the shift");
                    if(task=="revoke")
                    {
                        var local=book.Rows[rid];
                        long waiting=local.N("backlog"),active=local.N("slots");
                        AppointmentBook.Lapse(book,r,day,"revoked",ref waiting,ref active);
                        local.Numbers["backlog"]=waiting;
                        local.Numbers["slots"]=state.AdminBonus[rid]=state.Accounts[rid].CivilCapacityBonus=active;
                        continue;
                    }
                    r.Text[task+"_notice"]=work.S("notice");
                    r.Numbers[task+"_day"]=day;
                    r.Numbers[task+"_shifts"]=work.N("shifts");
                    r.Numbers[task+"_clerks"]=work.N("clerks");
                    r.Numbers[task+"_seconds"]=checked(work.N("shifts")*WorkLength);
                    r.Numbers["worked_seconds"]=checked(r.N("worked_seconds")+r.N(task+"_seconds"));
                    if(task=="exam")
                    {
                        r.Text["state"]="examined";
                        board.Numbers["examined"]=checked(board.N("examined")+1);
                        board.Text["examination"]=id;board.Numbers["exam_month"]=BusinessMonthForDay(day);
                    }
                    else if(task=="review")
                    {
                        if(r.N("exam_day")<=0 || r.N("exam_day")>=day || r.S("exam_notice")!=work.S("notice"))
                            throw new InvalidOperationException("Missing earlier witnessed examination");
                        LocalInstitutions.Store(book,rid,"exam/"+r.S("controller"),1,new Fact{Basis=id},BusinessMonthForDay(day));
                        board.Numbers["reviewed"]=checked(board.N("reviewed")+1);
                        board.Numbers["passed"]=checked(board.N("passed")+1);
                        r.Text["state"]="passed";
                    }
                    else if(task=="accept")r.Text["state"]="accepted";
                    else if(task=="checkin")r.Text["state"]="arrived";
                    else if(task!="report" || r.N("checkin_day")<=0 || r.N("checkin_day")>=day ||
                        r.S("checkin_notice")!=work.S("notice"))throw new InvalidOperationException("Missing local check-in before handover");
                    else if(r.S("role")=="registrar")
                    {
                        var desk=book.Rows["desk/"+rid];
                        if(work.N("clerks")!=1 || desk.S("appointment_id")!=id || desk.S("on_duty_appointment")!="")
                            throw new InvalidOperationException("Missing register duty or specialty");
                        desk.Text["on_duty_appointment"]=id;
                        desk.Numbers["on_duty_since"]=BusinessMonthForDay(day);
                        desk.Numbers["on_duty_day"]=day;
                        r.Text["state"]="on_duty";
                    }
                    else
                    {
                        var office=book.Rows[rid];
                        if(office.N("backlog")<=office.N("registrar_backlog") || office.N("slots")>=4 ||
                            r.N("review_day")<=r.N("exam_day") || r.N("review_day")>=day)
                            throw new InvalidOperationException("No vacant commission");
                        office.Numbers["backlog"]--;
                        office.Numbers["appointments_reviewed"]=checked(office.N("appointments_reviewed")+1);
                        board.Numbers["appointed"]=checked(board.N("appointed")+1);
                        long slots=office.Numbers["slots"]=office.N("slots")+1;
                        state.AdminBonus[rid]=state.Accounts[rid].CivilCapacityBonus=slots;
                        r.Text["state"]="on_duty";
                    }
                }
            });
        }

        private void CloseAppointments(int day,DomainState frame)
        {
            if(day%30==0)
            {
                FinishDocket(day,frame);
                foreach(var pair in WithPrefix(frame,AppointmentBook.Prefix).ToArray())
                    if(pair.Value.N("shifts")==0 || !state.Domains["public"].Rows.ContainsKey(pair.Key))frame.Rows.Remove(pair.Key);
            }
            foreach(var pair in WithPrefix(state.Domains["public"],AppointmentBook.Prefix))
            {
                var row=frame.Row(pair.Key);
                foreach(var n in pair.Value.Numbers)row.Numbers[n.Key]=n.Value;
                foreach(var s in pair.Value.Text)row.Text[s.Key]=s.Value;
                row.Refs.Clear();row.Refs.AddRange(pair.Value.Refs);
                row.Numbers["day"]=day;
                if(row.N("shifts")>0)
                {
                    row.Numbers["elapsed"]=WorkLength;
                    row.Numbers["finished_at"]=CloseAt(day-1)+WorkClose;
                }
            }
            foreach(var pair in WithPrefix(frame,LevyDesk))
            {
                if(!OfficeShift.Covered(pair.Value))throw new InvalidOperationException("Overspent office shift");
                if(pair.Value.N("extra_today")>0)
                    pair.Value.Numbers["extra_person_seconds"]=checked(pair.Value.N("extra_today")*WorkLength);
            }
        }

        private void ValidateAppointments(DomainState frame)
        {
            if(state.Day==0)return;
            var cases=WithPrefix(frame,AppointmentBook.Prefix).ToLookup(x=>x.Value.S("region"),x=>x.Value);
            foreach(var rid in opening.Regions.Keys)
            {
                var office=frame.Rows[LevyDesk+rid];
                if(state.Day%30==0)CheckDocket(state.Day,frame,rid,office);
                if(!OfficeShift.Covered(office) || office.N("extra_person_seconds")!=checked(office.N("extra_today")*WorkLength) ||
                    cases[rid].Sum(r=>r.N("shifts"))!=office.N("selection_today") ||
                    cases[rid].Sum(r=>r.N("clerks"))!=office.N("selection_clerical_today"))
                    throw new InvalidDataException("Daily appointment lost its office");
                foreach(var r in cases[rid])
                    if(r.N("day")!=state.Day || !state.Domains["public"].Rows.TryGetValue(AppointmentBook.Prefix+r.S("id"),out var legal) ||
                        legal.S("state")!=r.S("state") || r.N("shifts")>0 &&
                        (r.N("elapsed")!=WorkLength || r.N(r.S("task")+"_day")!=state.Day ||
                         r.N("finished_at")!=CloseAt(state.Day-1)+WorkClose))
                        throw new InvalidDataException("Invalid appointment receipt");
            }
        }

        private void ReadAppointments(DomainState view)
        {
            bool open=secondInDay>=Morning;
            if(open)
                foreach(var office in WithPrefix(view,LevyDesk).Select(p=>p.Value).Where(r=>r.N("extra_today")>0))
                    office.Numbers["extra_person_seconds"]=checked(office.N("extra_today")*ProductiveSeconds(secondInDay));
            foreach(var pair in WithPrefix(open?reservedDay:LatestClose.Domains[DayFrame],AppointmentBook.Prefix))
            {
                var row=view.Rows[pair.Key]=EnvironmentRules.CloneRecord(pair.Value);
                if(!open || row.S("task")=="")continue;
                if(row.S("task")=="revoke")
                {
                    if(secondInDay>=WorkClose)view.Rows[pair.Key]=EnvironmentRules.CloneRecord(state.Domains["public"].Rows[pair.Key]);
                    else row.Text.Remove("task");
                    continue;
                }
                long elapsed=ProductiveSeconds(secondInDay);
                row.Numbers["elapsed"]=elapsed;
                row.Numbers["remaining"]=WorkLength-elapsed;
                if(secondInDay>=WorkClose)
                {
                    var posted=state.Domains["public"].Rows[pair.Key];
                    foreach(var n in posted.Numbers)row.Numbers[n.Key]=n.Value;
                    foreach(var s in posted.Text)row.Text[s.Key]=s.Value;
                    row.Numbers["finished_at"]=CloseAt(Day)+WorkClose;
                }
                else row.Text["progress"]=secondInDay>=Noon && secondInDay<Afternoon?"recess":"working";
            }
        }

        // Limit old claims immediately. The economic review never inherits
        // either a newly proposed slot or an expired registrar's signature.
        private static void LimitCivilAuthority(WorldState draft,DomainPlan publicPlan,MonthInput market)
        {
            foreach(var pair in publicPlan.AdminBonus)
            {
                var a=market.Accounts[pair.Key];
                a.CivilCapacityBonus=Math.Min(a.CivilCapacityBonus,pair.Value);
                draft.Accounts[pair.Key].CivilCapacityBonus=a.CivilCapacityBonus;
            }
            foreach(var pair in market.Known.Where(x=>x.Value.Topic=="regional_office_return").ToArray())
            {
                var v=pair.Value.Values;
                string rid=v.S("region"), id=v.S("appointment_id");
                if(!draft.Jurisdictions.TryGetValue(rid,out var j) ||
                    v.N("return_month")<Math.Max(j.ControllerSince,j.CollectorSince))
                {
                    market.Known.Remove(pair.Key);
                    continue;
                }
                if(!RegionalOfficeDuty.Enabled(market,rid))continue;
                if(id.Length==0 || !publicPlan.State.Rows.TryGetValue("desk/"+rid,out var desk) ||
                    desk.S("on_duty_appointment")!=id || desk.N("on_duty_month")!=market.Month ||
                    desk.N("on_duty_since")>=pair.Value.SourceMonth ||
                    !publicPlan.State.Rows.TryGetValue(AppointmentBook.Prefix+id,out var r) ||
                    r.S("state")!="on_duty" || !AppointmentBook.Current(r,draft.Jurisdictions[rid]))
                    market.Known.Remove(pair.Key);
            }
        }
    }
}
