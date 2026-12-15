using System;
using System.Linq;

namespace MingMo.Core.Continuity
{
    // Anonymous district intake is still possible. A named commission,
    // once spent, cannot become an anonymous proxy for its own old cases.
    internal static class CaseCustody
    {
        internal const string Mail="civil_dossier", Dispatch="civil_dossier_dispatched";

        private static readonly string[] CaseDatesAndAmounts={"claimed","accepted_day","answer_day","objection",
            "review_day","hearing_day","awarded","authorized_month","executed","known_repaid"};
        private static readonly string[] Documents={"petition_id","served_notice","loan_observation",
            "payment_ticket","execution_receipt","verified_order","handover_receipt"};

        internal static bool Matches(Record v,Record c,Record officer) =>
            officer!=null && officer.S("id")==v.S("successor") && officer.N("report_day")==v.N("report_day") &&
            v.Refs.Contains(officer.S("report_notice")) && CaseDatesAndAmounts.All(key=>v.N(key,-1)==c.N(key)) &&
            Documents.All(key=>c.S(key)=="" || v.Refs.Contains(c.S(key)));

        internal static void Validate(WorldOptions options, Opening opening)
        {
            if (!options.Parameters.TryGetValue("justice",out var policy)) return;
            const string prefix="custody/";
            foreach (var pair in policy.Numbers)
            {
                bool regional=pair.Key.StartsWith(prefix,StringComparison.Ordinal);
                if (!regional && pair.Key!="custody") continue;
                if (pair.Value<0 || pair.Value>1 ||
                    (regional && !opening.Regions.ContainsKey(pair.Key.Substring(prefix.Length))))
                    throw new ArgumentException("Invalid custody policy for "+pair.Key);
            }
        }

        internal static bool Required(WorldOptions options,DomainState book,Record c,Jurisdiction j) =>
            c.S("commission")!="" && options.Parameters.TryGetValue("justice",out var policy) &&
            policy.N("custody/"+j.Region,policy.N("custody"))==1 && (!JusticeBook.Current(c,j) || !JusticeBook.Present(book,c,j));

        internal static Record Successor(DomainState book,Jurisdiction j,int day,DomainState plan=null) =>
            AppointmentBook.Cases(book,j.Region).Where(r=>r.S("role")=="general" && r.S("state")=="on_duty" &&
                AppointmentBook.Current(r,j) && r.N("checkin_day")>0 && r.N("checkin_day")<r.N("report_day") &&
                r.N("report_day")<day && r.S("report_notice")!="" && r.S("report_notice")==r.S("checkin_notice") &&
                (plan==null || plan.Rows[AppointmentBook.Prefix+r.S("id")].S("task")!="revoke"))
                .OrderBy(r=>r.N("report_day")).ThenBy(r=>r.S("id"),StringComparer.Ordinal).FirstOrDefault();

        // As with a summons, the archive mails the existing file at the
        // district cut. Receipt buys neither a seat nor a hearing.
        internal static long Forward(MonthInput i,DomainPlan p,Record c,Jurisdiction j)
        {
            var successor=Successor(p.State,j,i.Day);
            string id=c.S("claim"),stage=c.S("stage"),rid=j.Region;
            if(successor!=null && successor.S("id")!=c.S("dossier_to"))
            {
                var v=new Record();
                JusticeBook.Bind(v,j);
                v.Text["region"]=rid;
                v.Text["observation_key"]=v.Text["claim"]=id;
                v.Text["former"]=c.S("commission");
                v.Text["former_court"]=c.S("court");
                v.Numbers["former_since"]=c.N("court_since");
                v.Text["successor"]=c.Text["dossier_to"]=successor.S("id");
                v.Numbers["report_day"]=successor.N("report_day");
                v.Numbers["dossier_month"]=c.Numbers["dossier_month"]=i.Month;
                v.Text["stage"]=stage;
                foreach(string key in CaseDatesAndAmounts)
                    v.Numbers[key]=c.N(key);
                v.Refs.Add(successor.S("report_notice"));
                foreach(string key in Documents)
                    if(c.S(key)!="")v.Refs.Add(c.S(key));
                var f=new Fact{Topic=Dispatch,Subject=rid,Basis=id};
                f.Text["former"]=v.S("former");
                f.Text["successor"]=v.S("successor");
                f.Numbers["day"]=i.Day;
                f.Refs.AddRange(v.Refs);
                p.Facts.Add(f);
                p.Signals.Add(new Signal{Sender="region:"+rid,Recipient="region:"+rid,Topic=Mail,Lag=1,Values=v});
            }
            if(stage=="accepted" || stage=="answered" || stage=="opposed")return 2;
            return stage=="decided" || !JusticeBook.Current(c,j)?1:0;
        }

        internal static void Receive(DomainState book,Record c,Record work,Record log,Jurisdiction j,int month)
        {
            string next=work.S("assigned");
            if(next=="" || next!=c.S("dossier_to") || next==c.S("commission") ||
                !book.Rows.TryGetValue(AppointmentBook.Prefix+next,out var officer) || !AppointmentBook.Current(officer,j) ||
                officer.S("state")!="on_duty" || officer.S("role")!="general" || officer.S("report_notice")!=work.S("successor_order") ||
                officer.N("report_day")>=work.N("day") || work.N("dossier_received_day")>=work.N("day"))
                throw new InvalidOperationException("No current officer for the delivered civil dossier");
            log.Text["former"]=c.S("commission");
            log.Text["former_court"]=c.S("court");
            log.Numbers["former_since"]=c.N("court_since");
            log.Text["court"]=j.Controller;
            log.Numbers["court_since"]=j.ControllerSince;
            log.Numbers["received_day"]=work.N("dossier_received_day");
            log.Numbers["report_day"]=work.N("successor_report_day");
            log.Refs.Add(work.S("successor_order"));
            c.Text["handover_receipt"]=work.S("notice");
            c.Text.Remove("dossier_to");
            c.Numbers.Remove("dossier_month");
            if(JusticeBook.Current(c,j))return;

            // Keep the completed record. Pending service and executable
            // authority must be issued again under the new court's own seal.
            c.Numbers["referred_month"]=month;
            if(c.S("stage")=="accepted")c.Numbers.Remove("notice_month");
            if(c.S("stage")=="authorized" || c.S("stage")=="partially_executed")
            {
                log.Numbers["former_authorized_month"]=c.N("authorized_month");
                log.Numbers["former_enforceable"]=c.N("enforceable");
                c.Text["stage"]="decided";
                c.Numbers["enforceable"]=0;
            }
            JusticeBook.Bind(c,j);
        }
    }
}
