using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    // The register authorizes a bounded amount of future processing. The tax
    // office keeps assessments and the World settles actual remittances.
    public static class RegionalOffice
    {
        internal const string Purpose = "register_review";
        private const string Petition = "regional_register_petition";
        private const string Return = "regional_office_return";
        private static readonly string[] Population = {"people","births","deaths","migration_in","migration_out"};

        private static bool Enabled(MonthInput i,string control)
        { return !i.Options.Parameters.TryGetValue("regional_office",out var row) || row.N(control,1)>0; }

        private static bool Reached(MonthInput i,Observation o)
        { return o.Status=="received" && o.Id.Length>0 && o.SourceMonth>0 && o.SourceMonth<o.ReceivedMonth && o.ReceivedMonth<=i.Month; }

        private static Observation Survey(MonthInput i,string rid,Jurisdiction j)
        {
            string address="region:"+rid;
            return i.Observations(address,"regional_assessment_return")
                .Where(o=>o.Source==address && Reached(i,o) && (!RegionalOfficeDuty.Enabled(i,rid) || o.ReceivedMonth<i.Month) && o.Values.S("region")==rid &&
                    o.Values.S("controller")==j.Controller && o.Values.S("collector")==j.Collector &&
                    o.Values.N("as_of")==o.SourceMonth && i.Month-o.SourceMonth<=4 &&
                    Population.All(k=>o.Values.Numbers.ContainsKey(k)&&o.Values.N(k)>=0))
                .OrderByDescending(o=>o.SourceMonth).ThenBy(o=>o.Id,StringComparer.Ordinal).FirstOrDefault();
        }

        private static void AuthorizeOffice(MonthInput input,DomainState state,Record row,Jurisdiction j,string rid)
        {
            bool changed=Continuity.AppointmentBook.TenureChanged(input,rid,row);
            if(!changed && row.S("authority")==j.Controller && row.S("collector")==j.Collector && row.S("legal_polity")==j.LegalPolity)return;
            row.Numbers["expired"]=checked(row.N("expired")+row.N("credits"));row.Numbers["credits"]=0;
            row.Numbers["valid_until"]=0;row.Numbers["capacity"]=0;row.Numbers["survey_month"]=0;
            row.Numbers["authority_since"]=input.Month;
            row.Text.Remove("survey_role_intent");
            row.Text["phase"]="awaiting_return";row.Text["authority"]=j.Controller;
            row.Text["collector"]=j.Collector;row.Text["legal_polity"]=j.LegalPolity;
            foreach(string id in row.Refs)
            {
                var receipt=state.Rows["register_sessions/"+id];
                receipt.Numbers["voided"]=receipt.N("available");receipt.Numbers["available"]=0;
            }
            row.Refs.Clear();
            row.Text["scope_basis"]=OpeningEvidence.RegisterBasis(input.Opening,rid,j.Controller,j.LegalPolity);
            row.Text["quantities_basis"]="synthetic_service_cost_capacity_and_validity";
        }

        private static void PaySessions(MonthInput i,DomainState state,Record r,Jurisdiction j,string rid)
        {
            foreach(var n in i.Observations("region:"+rid,"investment_settled").Where(o=>
                o.Values.S("purpose")==Purpose && o.Values.S("region")==rid && Reached(i,o) &&
                (!RegionalOfficeDuty.Enabled(i,rid) || o.ReceivedMonth<i.Month) &&
                o.Source=="treasury:"+o.Values.S("polity") && o.Values.N("amount")>0))
            {
                var receipt=state.Row("register_sessions/"+n.Id);
                if(receipt.N("bought")>0)continue;
                long bought=n.Values.N("amount");
                receipt.Numbers["bought"]=bought;receipt.Text["region"]=rid;receipt.Refs.AddRange(n.Values.Refs);
                r.Numbers["financed"]=checked(r.N("financed")+bought);
                // Money paid to the district remains in its account. A former
                // administration's appointment cannot hire the present registrar.
                if(n.Values.S("polity")!=j.Controller || n.SourceMonth<r.N("authority_since"))
                { r.Numbers["expired"]=checked(r.N("expired")+bought);continue; }
                receipt.Numbers["available"]=bought;r.Refs.Add(n.Id);
                r.Numbers["credits"]=checked(r.N("credits")+bought);
            }
        }

        private static string UseSession(Record r,DomainState state)
        {
            string id=r.Refs[0];
            var receipt=state.Rows["register_sessions/"+id];
            long left=receipt.N("available")-1;
            if(left<0)throw new InvalidOperationException("A bought office session was reused");
            receipt.Numbers["available"]=left;if(left==0)r.Refs.RemoveAt(0);
            r.Numbers["credits"]--;r.Numbers["spent"]=checked(r.N("spent")+1);
            return id;
        }

        private static bool Reconciled(Record r,string prefix,Record now)
        {
            long from=r.N(prefix+"people");
            foreach(string key in Population.Skip(1))
            {
                long diff=now.N(key)-r.N(prefix+key);
                if(diff<0)return false;
                from=checked(from+(key=="births"||key=="migration_in"?diff:-diff));
            }
            return from==now.N("people");
        }

        internal static long Prepare(MonthInput i,DomainPlan plan,string rid)
        {
            // A custom legacy opening may have no catalogue or fiscal register.
            var region=i.Opening.Regions[rid];
            if(i.Opening.Evidence.Count==0 || !RegionalDues.Selected(i,region))return 0;
            var j=i.Jurisdictions[rid];var r=plan.State.Row("register/"+rid);
            AuthorizeOffice(i,plan.State,r,j,rid);
            if(r.N("valid_until")<i.Month)
            {
                r.Numbers["capacity"]=0;
                if(r.S("phase")=="certified")r.Text["phase"]="expired";
            }
            if(r.S("scope_basis")!="ming_huidian_registers")return 0;
            PaySessions(i,plan.State,r,j,rid);
            var observation=Survey(i,rid,j);r.Numbers["hours_this_month"]=0;
            if(observation==null)return 0;
            var values=observation.Values;
            r.Text["latest_return"]=observation.Id;r.Numbers["last_return_month"]=observation.SourceMonth;
            r.Numbers["last_register_due"]=values.N("register_due");
            bool open=r.S("phase")=="surveyed";
            bool reviewDue=r.N("valid_until")<=i.Month+2;
            if(!open && (!reviewDue || values.N("register_due")<=0))return 0;
            long required=open?1:2;
            if(r.N("credits")<required)
            {
                var s=new Signal{Sender="region:"+rid,Recipient="polity:"+j.Controller,Topic=Petition,Lag=1};
                s.Values.Text["region"]=rid;s.Values.Text["controller"]=j.Controller;s.Values.Text["collector"]=j.Collector;
                s.Values.Numbers["as_of"]=i.Month;s.Values.Numbers["units"]=required-r.N("credits");
                s.Values.Numbers["register_due"]=open?r.N("survey_due"):values.N("register_due");s.Values.Refs.Add(observation.Id);
                plan.Signals.Add(s);
            }
            if(r.N("credits")==0 || i.Accounts[rid].QualifiedServiceWorkers<1)return 0;
            if(open && (!Enabled(i,"certification_enabled") || i.Month<=r.N("survey_month") || observation.SourceMonth<=r.N("survey_source_month")))return 0;
            bool allowed=RegionalOfficeDuty.CanWork(i,plan,rid,r,open);
            if(allowed && Continuity.AppointmentBook.NeedsSession(i,plan,rid,open) &&
                !Continuity.AppointmentBook.SessionReady(plan,r))
                return r.S("session")==""?1:0;
            if (!People.LocalContact.RegisterCaseContact.Ready(i,plan,rid,r,observation,allowed)) return 0;
            return People.LocalContact.LocalRegisterParticipation.Choose(i,plan,rid,observation,r,open,allowed)?1:0;
        }

        internal static void Work(MonthInput i,DomainPlan plan,string rid,long reserved)
        {
            if(reserved==0)return;
            var j=i.Jurisdictions[rid];var r=plan.State.Rows["register/"+rid];
            var observed=Survey(i,rid,j);
            if(observed==null || plan.OfficeHoursUsed[rid]>=i.Accounts[rid].QualifiedServiceWorkers)
                throw new InvalidOperationException("Register lost its funded certified session");
            string session="";
            if(Continuity.AppointmentBook.NeedsSession(i,plan,rid,r.S("phase")=="surveyed"))
            {
                if(r.S("session")=="")
                {
                    Continuity.AppointmentBook.IssueSession(i,plan,rid,r,observed);
                    return;
                }
                session=Continuity.AppointmentBook.UseSession(plan,r);
            }
            string fee=UseSession(r,plan.State);plan.OfficeHoursUsed[rid]++;
            r.Numbers["hours_this_month"]=1;
            if(r.S("phase")!="surveyed")
            {
                r.Text["phase"]="surveyed";r.Text["survey_return"]=observed.Id;r.Text["survey_fee"]=fee;
                r.Numbers["survey_month"]=i.Month;r.Numbers["survey_source_month"]=observed.SourceMonth;
                r.Numbers["survey_due"]=observed.Values.N("register_due");
                foreach(string k in Population)r.Numbers["survey_"+k]=observed.Values.N(k);
                var fact=new Fact{Topic="regional_register_surveyed",Subject=rid,Basis=observed.Id};
                if(session!="")fact.Refs.Add(session);
                fact.Numbers["held_service_hours"]=1;fact.Refs.Add(fee);RegionalOfficeDuty.RecordWork(i,plan,rid,fact);
                People.LocalContact.LocalRegisterParticipation.LinkOutcome(plan,rid,fact);
                if (People.LocalContact.RegisterCaseContact.Enabled(i)) r.Text["case_survey_role"]=fact.S("signer_role");
                plan.Facts.Add(fact);return;
            }
            var sampled=new Record();foreach(string k in Population)sampled.Numbers[k]=r.N("survey_"+k);
            if((r.N("prior_return_month")>0 && !Reconciled(r,"prior_",sampled)) || !Reconciled(r,"survey_",observed.Values))
            {
                r.Text["phase"]="awaiting_return";r.Numbers["unreconciled_month"]=i.Month;
                var rejected=new Fact{Topic="regional_register_unreconciled",Subject=rid,Basis=r.S("survey_return")};
                if(session!="")rejected.Refs.Add(session);
                rejected.Refs.Add(fee);RegionalOfficeDuty.RecordWork(i,plan,rid,rejected);
                People.LocalContact.LocalRegisterParticipation.LinkOutcome(plan,rid,rejected);plan.Facts.Add(rejected);return;
            }
            long capacity=Math.Min(3,Math.Max(1,r.N("survey_due")));
            string basis="register/"+rid+"/"+i.Month.ToString(System.Globalization.CultureInfo.InvariantCulture);
            r.Text["phase"]="certified";r.Text["certification_basis"]=basis;r.Text["confirmation_return"]=observed.Id;
            r.Numbers["certified_month"]=i.Month;
            long term=i.Month+6L;
            r.Numbers["valid_until"]=Continuity.SeasonalWindow.Enabled(i) ? term :
                Math.Min(term,Continuity.SeasonalWindow.ThroughYear(i,i.Opening.Regions[rid].N("dues_register_last_year")));
            r.Numbers["capacity"]=capacity;
            r.Numbers["prior_return_month"]=r.N("survey_source_month");
            foreach(string k in Population)r.Numbers["prior_"+k]=sampled.N(k);
            var opinion=new Record();
            if(session!="")opinion.Refs.Add(session);
            opinion.Text["region"]=rid;opinion.Text["controller"]=j.Controller;opinion.Text["collector"]=j.Collector;
            opinion.Text["basis"]=basis;opinion.Numbers["as_of"]=i.Month;opinion.Numbers["valid_until"]=r.N("valid_until");
            opinion.Numbers["capacity"]=capacity;opinion.Numbers["registered_people"]=sampled.N("people");
            opinion.Numbers["return_month"]=r.N("survey_source_month");opinion.Numbers["confirmation_month"]=observed.SourceMonth;
            foreach(string id in new[]{r.S("survey_return"),observed.Id,r.S("survey_fee"),fee}.Distinct(StringComparer.Ordinal))opinion.Refs.Add(id);
            foreach(string payment in new[]{r.S("survey_fee"),fee}.Distinct(StringComparer.Ordinal))
                foreach(string pool in plan.State.Rows["register_sessions/"+payment].Refs)
                    if(!opinion.Refs.Contains(pool))opinion.Refs.Add(pool);
            var fact2=new Fact{Topic="regional_register_certified",Subject=rid,Basis=basis};
            foreach(var n in opinion.Numbers)fact2.Numbers[n.Key]=n.Value;
            fact2.Text["scope_basis"]=r.S("scope_basis");fact2.Text["controller"]=j.Controller;
            fact2.Text["collector"]=j.Collector;fact2.Refs.AddRange(opinion.Refs);RegionalOfficeDuty.RecordWork(i,plan,rid,fact2,opinion);
            People.LocalContact.LocalRegisterParticipation.LinkOutcome(plan,rid,fact2);plan.Facts.Add(fact2);
            foreach(string recipient in new[]{"region:"+rid,"polity:"+j.Controller})
                plan.Signals.Add(new Signal{Sender="region:"+rid,Recipient=recipient,Topic=Return,Values=opinion,Lag=1});
        }

        // The cabinet can extend a completed register commission to a different
        // applicant only after both its paid investment and completion are known.
        internal static Observation CompletedCommission(MonthInput i, Record budget, string polity)
        {
            string place=budget.S("last_register_place");
            if(place.Length==0 || !Enabled(i,"funding_enabled"))return null;
            string local="region:"+place, cabinet="polity:"+polity;
            var money=i.Observations(cabinet,"investment_settled").Where(n=>n.Source==local && Reached(i,n) &&
                n.Values.S("purpose")==Purpose && n.Values.S("polity")==polity && n.Values.N("amount")>0 &&
                n.SourceMonth>=budget.N("register_allocation/"+place));
            return i.Observations(cabinet,Return).Where(n=>n.Source==local && Reached(i,n) &&
                n.Values.S("region")==place && n.Values.S("controller")==polity && n.Values.N("valid_until")>=i.Month &&
                n.SourceMonth>budget.N("completed_commission_used") && money.Any(payment=>payment.Values.Refs.Intersect(n.Values.Refs).Any()))
                .OrderByDescending(n=>n.SourceMonth).FirstOrDefault();
        }

        internal static Observation Application(MonthInput i,Record budget,string polity,string rid)
        {
            if(!Enabled(i,"funding_enabled") || i.Month-budget.N("register_allocation/"+rid,-9)<6)return null;
            string local="region:"+rid,remote="polity:"+polity;
            var n=i.Observations(remote,Petition).Where(o=>o.Source==local && Reached(i,o) &&
                o.Values.S("region")==rid && o.Values.S("controller")==polity && o.Values.N("units")>0 &&
                o.Values.Refs.Count>0 && i.Month-o.SourceMonth<=4)
                .OrderByDescending(o=>o.SourceMonth).FirstOrDefault();
            if(n==null)return null;
            var last=i.Observations(remote,Return).Where(o=>o.Source==local && Reached(i,o) &&
                o.Values.S("controller")==polity && o.Values.S("collector")==n.Values.S("collector"))
                .OrderByDescending(o=>o.SourceMonth).FirstOrDefault();
            return last!=null && last.SourceMonth>=n.SourceMonth && last.Values.N("valid_until")>i.Month+2?null:n;
        }
    }
}
