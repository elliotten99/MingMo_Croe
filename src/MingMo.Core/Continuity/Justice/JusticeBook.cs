using System;
using System.Linq;

namespace MingMo.Core.Continuity
{
    // The existing civil docket owns the petition and disposition. A judicial
    // session pays for intake, hearing or signature. Reply intake and local
    // verification also require actual desk time, without a second fee.
    internal static class JusticeBook
    {
        internal const string Notice="credit_mediation";
        internal static bool Enabled(WorldOptions options,string key) =>
            !options.Parameters.TryGetValue("justice",out var controls) || controls.N(key,1)>0;

        internal static bool Current(Record r,Jurisdiction j) =>
            r.S("region")==j.Region && r.S("court")==j.Controller &&
            r.N("court_since",-1)==j.ControllerSince && r.S("civil_law")==j.LegalPolity;

        internal static void Bind(Record r,Jurisdiction j)
        {
            r.Text["court"]=j.Controller;
            r.Numbers["court_since"]=j.ControllerSince;
            r.Text["civil_law"]=j.LegalPolity;
        }

        internal static string Officer(DomainState book,DomainState plan,Jurisdiction j) =>
            AppointmentBook.Cases(book,j.Region).Where(c=>c.S("role")=="general" && c.S("state")=="on_duty" &&
                AppointmentBook.Current(c,j) && plan.Rows[AppointmentBook.Prefix+c.S("id")].S("task")!="revoke")
                .OrderBy(c=>c.N("report_day")).ThenBy(c=>c.S("id"),StringComparer.Ordinal)
                .FirstOrDefault()?.S("id")??"";

        internal static bool Present(DomainState book,Record c,Jurisdiction j) =>
            c.S("commission")=="" || book.Rows.TryGetValue(AppointmentBook.Prefix+c.S("commission"),out var r) &&
                AppointmentBook.Current(r,j) && r.S("role")=="general" && r.S("state")=="on_duty";

        internal static void Open(MonthInput i,DomainState state,Record office,string rid)
        {
            var j=i.Jurisdictions[rid];
            if(office.S("justice_controller")!="" &&
                (office.S("justice_controller")!=j.Controller || office.N("justice_since")!=j.ControllerSince))
            {
                long remaining=office.N("justice_credits");
                LocalInstitutions.Consume(state,rid,"justice",remaining,null);
                office.Numbers["justice_expired"]=checked(office.N("justice_expired")+remaining);
                office.Numbers["justice_credits"]=0;
            }
            office.Text["justice_controller"]=j.Controller;
            office.Numbers["justice_since"]=j.ControllerSince;
        }

        internal static bool Fund(MonthInput i,DomainState state,string rid,Observation payment)
        {
            if(payment.Status!="received" || payment.SourceMonth<i.Jurisdictions[rid].ControllerSince ||
               payment.Values.N("post_readable_day")<=0 || payment.Values.N("post_readable_day")>i.Day ||
               payment.Values.Refs.Count==0)return false;
            LocalInstitutions.Store(state,rid,"justice",payment.Values.N("amount"),new Fact{Basis=payment.Id},i.Month);
            return true;
        }

        internal static void Archive(DomainPlan plan,string rid,int month)
        {
            foreach(var entry in plan.State.Rows.Where(x=>x.Key.StartsWith("justice_work/",StringComparison.Ordinal) &&
                x.Value.S("region")==rid).ToArray())
            {
                var log=entry.Value;
                string task=log.S("task"),stage=log.S("stage");
                string topic=task=="file" || task=="accept" || task=="hearing"?"civil_case_"+stage:"civil_credit_"+task;
                var f=new Fact{Topic=topic,Subject=rid,Basis=log.S("claim")};
                foreach(var n in log.Numbers)f.Numbers[n.Key]=n.Value;
                foreach(var t in log.Text)f.Text[t.Key]=t.Value;
                f.Numbers["month"]=month;f.Text["kind"]="debt";f.Refs.AddRange(log.Refs);
                plan.Facts.Add(f);plan.State.Rows.Remove(entry.Key);
            }
        }

        internal static void Reset(Record c,Jurisdiction j,int month)
        {
            c.Text["stage"]="filed";c.Numbers["referred_month"]=month;
            c.Text["commission"]="";
            foreach(string name in new[]{"notice_month","accepted_day","hearing_day","answer_day",
                "review_day","verified_day","authorized_month","decided_month","objection","awarded","enforceable"})
                c.Numbers.Remove(name);
            c.Text.Remove("verified_order");
            Bind(c,j);
        }

        // A call and a warrant are published at the ordinary district review.
        // The three paid sessions belong to the existing public budget. The
        // signature still consumes its own month-close seat alongside other cases.
        internal static long Review(MonthInput i,DomainPlan p,string key,Record c,long staff,
            ref long credits,ref long used)
        {
            string rid=c.S("region"),stage=c.S("stage");
            var j=i.Jurisdictions[rid];
            if(CaseCustody.Required(i.Options,p.State,c,j))return CaseCustody.Forward(i,p,c,j);
            if(!Current(c,j))
            {
                var prior=CivilJustice.Evidence("civil_warrant_returned",key,c,i.Month);
                prior.Text["reason"]="jurisdiction_changed";
                prior.Text["former"]=c.S("court");prior.Text["successor"]=j.Controller;
                prior.Numbers["former_award"]=c.N("awarded");prior.Numbers["authorized_month"]=c.N("authorized_month");
                p.Facts.Add(prior);Reset(c,j,i.Month);
                return 3;
            }
            bool backed=CivilJustice.CheckDebt(i,"region:"+rid,key,c);
            if(backed && c.N("known_repaid")>=c.N("confirmed_principal") && c.S("stage")!="executed")
            {
                c.Text["stage"]="satisfied_with_other_payments";c.Numbers["satisfied_month"]=i.Month;
                p.Facts.Add(CivilJustice.Evidence("civil_debt_satisfied",key,c,i.Month));
                return 0;
            }
            if(stage=="filed")return 3;
            if(stage=="accepted" && c.N("accepted_day")<i.Day && c.N("notice_month")==0 && Present(p.State,c,j))
            {
                var v=new Record();
                Bind(v,j);
                v.Text["region"]=rid;v.Text["observation_key"]=v.Text["claim"]=key;
                v.Text["creditor"]=c.S("claimant");v.Text["debtor"]=rid;
                v.Numbers["claimed"]=c.N("claimed");v.Numbers["accepted_day"]=c.N("accepted_day");
                v.Refs.Add(c.S("petition_id"));
                p.Signals.Add(new Signal{Topic=Notice,Sender="region:"+rid,Recipient="region:"+rid,Values=v,Lag=1});
                c.Numbers["notice_month"]=i.Month;
            }
            if(stage=="authorized" || stage=="partially_executed")return 0;
            if(stage!="decided")return 2;
            if(credits<=0 || staff<=used || !backed || !Enabled(i.Options,"execution_enabled") ||
                !Present(p.State,c,j) || c.N("hearing_day")>=i.Day || c.N("hearing_day")<=c.N("answer_day"))return 1;
            if(c.S("commission")!="" && p.Facts.Any(f=>f.S("commission")==c.S("commission") &&
                (f.Topic=="civil_case_authorized" || f.N("day")==i.Day && f.N("daily_office_shifts")>0)))return 1;
            CivilJustice.Authorize(i,p,rid,key,c);
            var order=p.Signals[p.Signals.Count-1].Values;
            Bind(order,j);
            order.Text["commission"]=c.S("commission");
            order.Numbers["hearing_day"]=c.N("hearing_day");
            order.Refs.Add(c.S("served_notice"));
            used++;credits--;
            c.Numbers["last_action"]=i.Month;
            var signed=CivilJustice.Evidence("civil_case_authorized",key,c,i.Month);
            signed.Numbers["office_hours"]=1;signed.Numbers["limit"]=order.N("limit");
            signed.Text["commission"]=c.S("commission");
            signed.Refs.Add(c.S("served_notice"));
            LocalInstitutions.Consume(p.State,rid,"justice",1,signed);
            p.Facts.Add(signed);
            return 0;
        }
    }
}
