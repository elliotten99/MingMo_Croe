using System;
using System.Linq;

namespace MingMo.Core
{
    // A district register commission is one aggregate office, independent of the
    // count of qualified residents. Monetary sessions remain in their original books.
    internal static class RegionalOfficeDuty
    {
        internal static bool Enabled(MonthInput i,string rid) =>
            i.Options.Parameters.TryGetValue("population_composition",out var mode) && mode.N("enabled")==1 &&
            i.Opening.Regions[rid].N("dues_register_enabled")==1;

        static bool Allow(MonthInput i,string key) =>
            !i.Options.Parameters.TryGetValue("regional_office",out var limits) || limits.N(key,1)>0;
        static Record Desk(DomainPlan p,string rid)=>p.State.Row("desk/"+rid);
        static long Recorded(DomainPlan p,string rid)=>p.ClericalHoursUsed.TryGetValue(rid,out var hours)?hours:0;
        static long Available(MonthInput i,DomainPlan p,string rid)
        {
            var a=i.Accounts[rid];
            p.OfficeHoursUsed.TryGetValue(rid,out var used);
            return Math.Max(0,Math.Min(a.QualifiedServiceWorkers-used,a.ClericalServiceWorkers-Recorded(p,rid)));
        }
        static void UseSpecialty(DomainPlan p,string rid)=>p.ClericalHoursUsed[rid]=checked(Recorded(p,rid)+1);

        internal static void Open(MonthInput i,DomainPlan p,string rid)
        {
            if(!Enabled(i,rid))return;
            var desk=Desk(p,rid);string holder=i.Jurisdictions[rid].Controller;
            if(Continuity.AppointmentBook.TenureChanged(i,rid,desk) || desk.S("authority")!=holder)
            {
                if(desk.S("authority").Length>0)
                {
                    var stop=new Fact{Topic="register_commission_lapsed",Subject=rid,Basis=desk.S("appointment_id")};
                    stop.Text["former"]=desk.S("authority");stop.Text["controller"]=holder;p.Facts.Add(stop);
                }
                desk.Text.Clear();desk.Numbers.Clear();desk.Refs.Clear();desk.Text["authority"]=holder;
                Continuity.AppointmentBook.TenureChanged(i,rid,desk);
            }
            // An outward move is observed for a group, not for an identifiable
            // officeholder. Suspend its attendance proof until local recheck.
            long departed=i.Accounts[rid].N("skill_out/clerical");
            if(departed>desk.N("departures_seen") && desk.S("on_duty_appointment").Length>0)
            {
                var check=new Fact{Topic="registrar_attendance_unconfirmed",Subject=rid,Basis=desk.S("appointment_id")};
                check.Text["reason"]="outward_clerical_cohort_unresolved";p.Facts.Add(check);
                desk.Text.Remove("on_duty_appointment");desk.Numbers["recheck_after"]=i.Month;
                if(Continuity.AppointmentBook.Timed(i))
                    p.State.Rows[Continuity.AppointmentBook.Prefix+desk.S("appointment_id")].Text["state"]="ordered";
            }
            desk.Numbers["departures_seen"]=departed;desk.Numbers["on_duty_month"]=0;
            if(desk.S("on_duty_appointment").Length>0 && Available(i,p,rid)>0 &&
                Allow(i,"registrar_attendance_enabled") && (!Continuity.AppointmentBook.Timed(i) ||
                desk.N("on_duty_since")<i.Month))desk.Numbers["on_duty_month"]=i.Month;
        }

        internal static bool CanWork(MonthInput i,DomainPlan p,string rid,Record register,bool certify)
        {
            if(!Enabled(i,rid))return true;
            var desk=Desk(p,rid);
            bool principal=desk.N("on_duty_month")==i.Month && desk.S("on_duty_appointment").Length>0;
            if(Available(i,p,rid)<=0 || (!principal && (certify || !Allow(i,"register_delegation_enabled"))))
            {
                desk.Text["waiting_for"]=Available(i,p,rid)<=0?"local_clerical_shift":certify?"registrar_in_office":"survey_delegation";
                return false;
            }
            // The settled register commission permits a clerk to survey locally.
            // Only its present officeholder can issue the later tax-facing return.
            return register.N("credits")>0 && register.S("authority")==desk.S("authority");
        }

        internal static void RecordWork(MonthInput i,DomainPlan p,string rid,Fact work,Record certificate=null)
        {
            if(!Enabled(i,rid))return;
            var desk=Desk(p,rid);
            string role=desk.N("on_duty_month")==i.Month?"registrar":"commissioned_survey_clerks";
            UseSpecialty(p,rid);
            work.Text["signer_role"]=role;work.Numbers["clerical_hours"]=1;
            if(role=="registrar")
            {
                string id=desk.S("on_duty_appointment");
                work.Text["appointment_id"]=id;work.Numbers["signer_on_duty_month"]=i.Month;work.Refs.Add(id);
                if(certificate!=null) {
                    certificate.Text["signer_role"]=role;certificate.Text["appointment_id"]=id;
                    certificate.Numbers["clerical_hours"]=1;certificate.Numbers["signer_on_duty_month"]=i.Month;certificate.Refs.Add(id);
                }
            }
            else
            {
                if(certificate!=null)throw new InvalidOperationException("A temporary surveying mandate cannot certify a register");
                desk.Text["witnessed_survey"]=work.Basis;
                desk.Numbers["witness_month"]=i.Month;
            }
        }

        internal static long Staff(MonthInput i,DomainPlan p,string rid)
        {
            if(!Enabled(i,rid) || !p.State.Rows.TryGetValue("register/"+rid,out var register))return 0;
            var desk=Desk(p,rid);
            if(Continuity.AppointmentBook.Timed(i) && !RegionalDues.Selected(i,i.Opening.Regions[rid]))return 0;
            string appointed=desk.S("appointment_id");
            if(appointed.Length>0)
            {
                if(Continuity.AppointmentBook.Timed(i))return 0;
                if(desk.S("on_duty_appointment").Length==0 && desk.N("appointed_month")<i.Month && desk.N("recheck_after")<i.Month &&
                    Available(i,p,rid)>0 && Allow(i,"registrar_attendance_enabled"))
                {
                    p.OfficeHoursUsed[rid]++;UseSpecialty(p,rid);
                    desk.Text["on_duty_appointment"]=appointed;desk.Numbers["on_duty_since"]=i.Month;
                    desk.Numbers["on_duty_month"]=i.Month;
                    var arrival=new Fact{Topic="register_officer_reported_for_duty",Subject=rid,Basis=appointed};
                    arrival.Numbers["office_hours"]=1;arrival.Numbers["clerical_hours"]=1;
                    arrival.Text["controller"]=desk.S("authority");arrival.Refs.Add(appointed);p.Facts.Add(arrival);
                }
                return 0;
            }
            if(register.S("phase")!="surveyed" || register.S("authority")!=desk.S("authority"))return 0;
            // Public reports this specific vacancy separately from general appointments.
            var board=p.State.Row("selection/"+rid);
            if(desk.N("witness_month")<=0 || desk.N("witness_month")>=i.Month || board.N("credits")<=0 ||
                board.S("authority")!=desk.S("authority") || Available(i,p,rid)<=0)return 1;
            string id="register-appointment/"+i.Month.ToString(System.Globalization.CultureInfo.InvariantCulture)+"/"+rid;
            var job=new Fact{Topic="register_officer_appointed",Subject=rid,Basis=id};
            job.Text["selection_basis"]="verified_local_survey";job.Text["role"]="registrar";
            job.Refs.Add(desk.S("witnessed_survey"));job.Numbers["clerical_hours"]=1;
            // Appointment review spends a commission_review session, separately
            // from the previously settled register survey and any later attendance.
            LocalInstitutions.BoardWork(p,rid,board,job,1);UseSpecialty(p,rid);
            desk.Text["appointment_id"]=id;desk.Numbers["appointed_month"]=i.Month;
            desk.Text.Remove("witnessed_survey");desk.Numbers.Remove("witness_month");
            Continuity.AppointmentBook.Registrar(i,p,job);
            return 0;
        }
    }
}
