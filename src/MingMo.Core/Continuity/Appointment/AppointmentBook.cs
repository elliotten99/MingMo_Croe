using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MingMo.Core.Continuity
{
    // A seat names a commission, not a natural person. A general applicant
    // comes from the district's qualified cohort; the registrar additionally
    // requires the existing paid survey and a specialist on the civic roster.
    internal static class AppointmentBook
    {
        internal const string Prefix="appointment_case/";
        internal const string Call="local_exam_call", Order="local_duty_order";
        internal static bool Timed(MonthInput i)=>SeasonalWindow.Enabled(i);
        internal static bool Current(Record r,Jurisdiction j)=>
            r.S("region")==j.Region && r.S("controller")==j.Controller && r.S("collector")==j.Collector &&
            r.S("legal_polity")==j.LegalPolity && r.N("controller_since",-1)==j.ControllerSince &&
            r.N("collector_since",-1)==j.CollectorSince;

        static void Bind(Record r,Jurisdiction j)
        {
            r.Text["region"]=j.Region;
            r.Text["controller"]=j.Controller;
            r.Text["collector"]=j.Collector;
            r.Text["legal_polity"]=j.LegalPolity;
            r.Numbers["controller_since"]=j.ControllerSince;
            r.Numbers["collector_since"]=j.CollectorSince;
        }

        // Returning to the same name does not restore a previous tenure.
        internal static bool TenureChanged(MonthInput i,string rid,Record dossier)
        {
            if(!Timed(i))return false;
            var j=i.Jurisdictions[rid];
            bool changed=dossier.Numbers.ContainsKey("controller_since") && !Current(dossier,j);
            Bind(dossier,j);
            return changed;
        }

        internal static IEnumerable<Record> Cases(DomainState state,string rid)
        {
            if(state.Rows.TryGetValue("appointments/"+rid,out var list))
                foreach(var id in list.Refs)yield return state.Rows[Prefix+id];
        }

        static Record Start(MonthInput i,DomainPlan p,Fact source,string role)
        {
            string id=source.Basis, rid=source.Subject;
            var r=new Record();
            Bind(r,i.Jurisdictions[rid]);
            r.Text["role"]=role;
            r.Text["identity"]="aggregate_commission";
            r.Text["id"]=id;
            r.Numbers["opened"]=i.Day;
            // V5 register orders lapse with the mandate or tenure in Review.
            // The opening catalogue's final year sets no term on an order.
            p.State.Rows.Add(Prefix+id,r);
            p.State.Row("appointments/"+rid).Refs.Add(id);
            return r;
        }

        static void Issue(MonthInput i,DomainPlan p,Record r,Fact source,string topic)
        {
            string rid=r.S("region"),address="region:"+rid;
            r.Text["state"]=topic==Call?"summoned":"ordered";
            r.Text["instrument"]=source.Topic;
            r.Numbers["issue_month"]=i.Month;
            foreach(var item in source.Refs)if(!r.Refs.Contains(item))r.Refs.Add(item);
            var v=new Record();
            Bind(v,i.Jurisdictions[rid]);
            v.Text["observation_key"]=r.S("id");
            v.Text["role"]=r.S("role");
            v.Text["instrument"]=source.Topic;
            if(r.N("valid_until")>0)v.Numbers["valid_until"]=r.N("valid_until");
            if(r.S("role")=="register_session")
            {
                v.Text["task_scope"]=r.S("task_scope");
                v.Text["payment"]=r.S("payment");
            }
            v.Refs.Add(r.S("id"));
            p.Signals.Add(new Signal{Topic=topic,Sender=address,Recipient=address,Lag=1,Values=v});
        }

        internal static void Registrar(MonthInput i,DomainPlan p,Fact authority)
        {
            if(Timed(i))Issue(i,p,Start(i,p,authority,"registrar"),authority,Order);
        }

        // A paid scope is a single survey or reconciliation, tied to its
        // original register payment. The published commission reserves the
        // existing monthly signature. Its receipt requires a later local shift.
        internal static bool NeedsSession(MonthInput i,DomainPlan plan,string rid,bool certify)
        {
            if(!Timed(i))return false;
            if(!RegionalOfficeDuty.Enabled(i,rid))return true;
            return !certify && plan.State.Rows["desk/"+rid].N("on_duty_month")!=i.Month;
        }

        internal static bool SessionReady(DomainPlan p,Record book)
        {
            string id=book.S("session");
            return id!="" && p.State.Rows.TryGetValue(Prefix+id,out var r) && r.S("state")=="accepted" &&
                r.S("payment")==book.Refs.FirstOrDefault() &&
                r.S("task_scope")==(book.S("phase")=="surveyed"?"certify":"survey");
        }

        internal static void IssueSession(MonthInput i,DomainPlan p,string rid,Record book,Observation observed)
        {
            string id="register-session/"+i.Month.ToString(CultureInfo.InvariantCulture)+"/"+rid;
            var request=new Fact{Topic="register_session_commissioned",Subject=rid,Basis=id};
            request.Text["controller"]=i.Jurisdictions[rid].Controller;
            request.Numbers["office_hours"]=1;
            request.Refs.Add(book.Refs[0]);
            request.Refs.Add(observed.Id);
            p.OfficeHoursUsed[rid]++;
            p.Facts.Add(request);
            var r=Start(i,p,request,"register_session");
            r.Text["payment"]=book.Refs[0];
            r.Text["task_scope"]=book.S("phase")=="surveyed"?"certify":"survey";
            r.Numbers["requires_clerk"]=RegionalOfficeDuty.Enabled(i,rid)?1:0;
            book.Text["session"]=id;
            Issue(i,p,r,request,Order);
        }

        internal static string UseSession(DomainPlan p,Record book)
        {
            if(!SessionReady(p,book))throw new InvalidOperationException("Wrong or absent register mandate");
            var r=p.State.Rows[Prefix+book.S("session")];
            book.Text.Remove("session");
            r.Text["state"]="completed";
            return r.S("id");
        }

        // Only charge the board for the actual docket it handled this month.
        // A registration buys an exam call. A later signed order consumes that
        // specific reviewed paper. Neither changes the office's capacity.
        internal static void Select(MonthInput i,DomainPlan p,string rid,Record office,long backlog,long slots)
        {
            var board=p.State.Rows["selection/"+rid];
            long available=Math.Min(i.Accounts[rid].QualifiedServiceWorkers-p.OfficeHoursUsed[rid],board.N("credits"));
            if(available<=0)return;
            long room=Math.Min(Math.Max(0,4-slots),backlog);
            var queue=Cases(p.State,rid).Where(r=>r.S("role")=="general" && r.S("state")!="lapsed").ToArray();
            foreach(var r in queue.Where(x=>x.S("state")=="passed"))
            {
                if(available==0)break;
                string id=r.S("id");
                var job=new Fact{Topic="local_officer_designated",Subject=rid,Basis=id};
                LocalInstitutions.Consume(p.State,rid,"exam/"+board.S("authority"),1,job,name=>name==id);
                LocalInstitutions.BoardWork(p,rid,board,job,1);
                board.Numbers["passed"]--;
                board.Numbers["designated"]=checked(board.N("designated")+1);
                Issue(i,p,r,job,Order);
                --available;
            }
            room-=queue.Count(r=>r.S("state")!="on_duty");
            long candidates=Math.Min(office.N("eligible_candidates"),i.Accounts[rid].QualifiedWorkers-queue.Length);
            long admissions=Math.Min(room,Math.Min(candidates,available));
            var prior=LocalInstitutions.Prior(i,"environment","region_social_settled",rid);
            if(prior==null)return;
            for(int n=0;n<admissions;n++)
            {
                string id="selection/"+rid+"/"+i.Month.ToString(CultureInfo.InvariantCulture)+"/"+n.ToString(CultureInfo.InvariantCulture);
                var call=new Fact{Topic="local_exam_registered",Subject=rid,Basis=id};
                call.Refs.Add(prior.Basis.Length!=0?prior.Basis:prior.Topic+"/"+rid+"/"+(i.Month-1).ToString(CultureInfo.InvariantCulture));
                LocalInstitutions.BoardWork(p,rid,board,call,1);
                office.Numbers["eligible_candidates"]--;
                board.Numbers["registered"]=checked(board.N("registered")+1);
                Issue(i,p,Start(i,p,call,"general"),call,Call);
            }
        }

        // Daily attendance is archived with a separate unit from the month-end
        // office allocation; charging clerical_hours here would spend it twice.
        static void Archive(MonthInput i,DomainPlan p,Record r,string task,string topic)
        {
            long day=r.N(task+"_day");
            if(day<=i.Day-30 || day>i.Day)return;
            var done=new Fact{Topic=topic,Subject=r.S("region"),Basis=r.S("id")};
            done.Text["controller"]=r.S("controller");
            done.Text["role"]=r.S("role");
            done.Numbers["day"]=day;
            done.Numbers["daily_office_shifts"]=r.N(task+"_shifts");
            done.Numbers["daily_clerical_shifts"]=r.N(task+"_clerks");
            done.Numbers["person_seconds"]=r.N(task+"_seconds");
            done.Refs.Add(r.S("id"));
            done.Refs.Add(r.S(task+"_notice"));
            p.Facts.Add(done);
        }

        internal static void Lapse(DomainState state,Record r,int day,string reason,ref long backlog,ref long slots)
        {
            string stage=r.S("state"),rid=r.S("region"),id=r.S("id");
            if(stage=="lapsed" || stage=="completed")throw new InvalidOperationException("Spent authority");
            r.Text["state"]="lapsed";r.Text["reason"]=reason;r.Numbers["lapsed_day"]=day;
            if(r.S("role")=="register_session")
            {
                var book=state.Rows["register/"+rid];
                if(book.S("session")==id)book.Text.Remove("session");
                return;
            }
            if(r.S("role")=="registrar")
            {
                var desk=state.Rows["desk/"+rid];
                if(desk.S("appointment_id")!=id)throw new InvalidOperationException("Register commission changed identity");
                desk.Text.Clear();desk.Numbers.Clear();desk.Refs.Clear();
                var book=state.Rows["register/"+rid];
                book.Text["phase"]="awaiting_return";book.Numbers["capacity"]=book.Numbers["valid_until"]=0;
                book.Text.Remove("survey_role_intent");
                return;
            }
            var board=state.Rows["selection/"+rid];
            if(stage=="on_duty")
            {
                slots--;backlog++;
                board.Numbers["departed"]=checked(board.N("departed")+1);
            }
            else
            {
                if(stage=="passed")
                {
                    LocalInstitutions.Consume(state,rid,"exam/"+r.S("controller"),1,null,key=>key==id);
                    board.Numbers["passed"]--;
                }
                board.Numbers["withdrawn"]=checked(board.N("withdrawn")+1);
            }
        }

        // Turnover is the same fourth-month loss already charged by PublicWorks.
        // In V5 the oldest serving general commission actually loses its seal.
        internal static void Review(MonthInput i,DomainPlan p,string rid,ref long backlog,ref long slots)
        {
            var all=Cases(p.State,rid).ToArray();
            var j=i.Jurisdictions[rid];
            bool turnover=i.Month%4==0 && slots>0;
            long qualified=i.Accounts[rid].QualifiedWorkers;
            long vacancies=Math.Max(0,Math.Min(4-slots,backlog));
            foreach(var r in all.OrderBy(x=>x.S("state")=="on_duty"?0:1).ThenBy(x=>x.N("report_day")))
            {
                string id=r.S("id"),stage=r.S("state"), role=r.S("role");
                if(stage=="completed" || stage=="lapsed" && r.N("lapsed_day")<=i.Day-30)
                {
                    p.State.Rows.Remove(Prefix+id);
                    p.State.Rows["appointments/"+rid].Refs.Remove(id);
                    continue;
                }
                Archive(i,p,r,"exam","local_qualification_examined");
                Archive(i,p,r,"review","local_qualification_reviewed");
                Archive(i,p,r,"checkin","local_officer_arrived");
                Archive(i,p,r,"accept","register_session_accepted");
                Archive(i,p,r,"report",role=="registrar"?"register_officer_reported_for_duty":"local_officers_appointed");
                bool serving=stage=="on_duty";
                string reason=!Current(r,j)?"jurisdiction":
                    i.Month>r.N("valid_until",long.MaxValue)?"expired":"";
                if(stage!="lapsed" && role=="register_session")
                {
                    var book=p.State.Rows["register/"+rid];
                    if(reason=="" && (book.S("session")!=id || book.Refs.FirstOrDefault()!=r.S("payment")))
                        reason="mandate_closed";
                }
                if(stage!="lapsed" && role=="general")
                {
                    if(turnover && serving)
                    {
                        turnover=false;
                        if(reason=="")reason="turnover";
                    }
                    if(reason=="" && qualified<=0)reason="qualification_unavailable";
                    if(reason=="" && !serving && vacancies<=0)reason="vacancy_closed";
                    if(reason==""){qualified--;if(!serving)vacancies--;}
                }
                if(stage!="lapsed" && reason!="")Lapse(p.State,r,i.Day,reason,ref backlog,ref slots);
                if(r.S("state")!="lapsed")continue;
                var lapse=new Fact{Topic=role=="register_session"?"register_session_lapsed":
                    role=="registrar"?"register_commission_lapsed":"local_commission_lapsed",Subject=rid,Basis=id};
                lapse.Text["reason"]=r.S("reason");lapse.Text["former"]=r.S("controller");
                lapse.Text["controller"]=j.Controller;lapse.Numbers["day"]=r.N("lapsed_day");
                p.Facts.Add(lapse);
            }
            if(slots!=Cases(p.State,rid).Count(r=>r.S("role")=="general" && r.S("state")=="on_duty"))
                throw new InvalidOperationException("Civil capacity has no current commission");
        }
    }
}
