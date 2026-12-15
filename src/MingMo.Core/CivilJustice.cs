using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.People.LocalContact;

namespace MingMo.Core
{
    // The district buys hearing sessions from settled public appropriations.
    // Only the asset's own ledger can report satisfaction of a judgment.
    public static class CivilJustice
    {
        private static bool Enabled(MonthInput input, string setting)
        {
            return !input.Options.Parameters.TryGetValue("justice",out var controls) || controls.N(setting,1)>0;
        }

        private static string Address(MonthInput input,string lender) =>
            Game.IsEmploymentBaseline(input.Options) ? PrivateCredit.Place(input,lender) : lender;

        private static bool Received(MonthInput input, Observation note)
        {
            return note.Id.Length>0 && note.SourceMonth>0 && note.SourceMonth<input.Month &&
                   note.ReceivedMonth>note.SourceMonth && note.ReceivedMonth<=input.Month;
        }

        internal static Fact Evidence(string topic, string key, Record docket, int month)
        {
            var fact=new Fact {Topic=topic, Subject=docket.S("region"), Basis=key};
            fact.Text["stage"]=docket.S("stage");
            fact.Text["kind"]=docket.S("kind");
            fact.Text["authority"]=docket.S("executed_controller",docket.S("authorized_controller",docket.S("decided_controller",docket.S("opened_controller"))));
            fact.Numbers["month"]=month;
            fact.Numbers["amount"]=docket.N("executed");
            fact.Refs.Add(docket.S("petition_id"));
            return fact;
        }

        internal static void File(MonthInput input, DomainPlan output, string rid, Observation note)
        {
            if (!Received(input,note)) return;
            var data=note.Values;
            bool debt=note.Topic=="credit_dispute";
            if (!debt && data.S("operation") == TitleFilingAuthority.Review)
            {
                var filing = TitleFilingAuthority.Read(input, rid, note);
                if (filing == null || output.State.Rows.ContainsKey("case/" + filing.S("case_id"))) return;
                filing.Text["kind"] = "title_review";
                filing.Text["stage"] = "filed";
                filing.Text["opened_controller"] = input.Jurisdictions[rid].Controller;
                filing.Text["petition_id"] = note.Id;
                filing.Numbers["filed_month"] = filing.Numbers["last_action"] = input.Month;
                output.State.Rows.Add("case/" + filing.S("case_id"), filing);
                output.Facts.Add(Evidence("civil_case_filed", filing.S("case_id"), filing, input.Month));
                return;
            }
            if (!debt && !TitleFilingAuthority.LegacyPetition(input, rid, note)) return;
            string key=data.S(debt?"claim":"case_id"), creditor=data.S(debt?"creditor":"to"), debtor=data.S(debt?"debtor":"from");
            long quantity=debt?Math.Min(data.N("principal"),data.N("arrears")):data.N("area");
            if (key.Length==0 || quantity<=0 || creditor.Length==0 || debtor.Length==0 || creditor==debtor ||
                data.S("region")!=rid || note.Source!=(debt?"region:"+Address(input,creditor):"region:"+rid) ||
                key!=data.S("observation_key") || data.N("as_of",-1)<0 || data.N("as_of")>note.SourceMonth) return;
            if (debt && (data.S("asset")!="silver" || debtor!=rid || data.N("due_month")<=0 ||
                         data.N("due_month")>note.SourceMonth || !input.Opening.Regions.ContainsKey(Address(input,creditor)))) return;
            if (!debt && (data.S("right_kind")!="title" || data.S("parcel_id").Length==0 ||
                          !data.Numbers.ContainsKey("expected_version") || data.N("expected_version")<0)) return;
            var row=output.State.Row("case/"+key);
            if (row.Text.ContainsKey("stage")) return;
            var j=input.Jurisdictions[rid];
            row.Text["stage"]="filed"; row.Text["kind"]=debt?"debt":"inheritance";
            row.Text["region"]=rid; row.Text["claimant"]=creditor; row.Text["respondent"]=debtor;
            row.Text["opened_legal_polity"]=j.LegalPolity; row.Text["opened_controller"]=j.Controller;
            row.Text["petition_id"]=note.Id; row.Text["parcel_id"]=data.S("parcel_id");
            row.Numbers["expected_version"]=data.N("expected_version"); row.Numbers["claimed"]=quantity;
            row.Text["opening_procedure_source"]=OpeningEvidence.JusticeBasis(input.Opening,rid,j.Controller,j.LegalPolity);
            row.Numbers["filed_month"]=input.Month; row.Numbers["last_action"]=input.Month;
            row.Refs.AddRange(data.Refs);
            output.Facts.Add(Evidence("civil_case_filed",key,row,input.Month));
        }

        private static void ReadWageClaim(MonthInput input,DomainPlan plan,string rid,Observation note)
        {
            var v=note.Values;
            string key="wage/"+v.S("work");
            if(!Received(input,note) || note.Status!="received" || note.Source!="region:"+rid ||
                v.S("region")!=rid || v.S("observation_key")!=key || v.N("as_of")!=note.SourceMonth ||
                v.S("asset")!="silver" || v.N("due")<=0 || v.N("settled")<0 || v.N("remaining")<0 ||
                v.N("due")-v.N("settled")!=v.N("remaining") || !World.BindsWageClaim(input,v))return;
            if(!plan.State.Rows.TryGetValue("case/"+key,out var row))
            {
                if(v.N("remaining")==0)return;
                row=plan.State.Row("case/"+key);
                row.Text["kind"]="wage";
                row.Text["region"]=rid;
                row.Text["stage"]="filed";
                row.Text["claimant"]=v.S("claimant");
                row.Text["respondent"]=v.S("debtor");
                row.Text["work"]=v.S("work");
                row.Text["opened_controller"]=input.Jurisdictions[rid].Controller;
                row.Text["petition_id"]=note.Id;
                row.Numbers["due"]=v.N("due");
                row.Numbers["work_month"]=v.N("work_month");
                row.Numbers["reserved_silver"]=v.N("reserved_silver");
                row.Numbers["filed_month"]=row.Numbers["last_action"]=input.Month;
                row.Numbers["claimed"]=v.N("remaining");
                row.Refs.AddRange(v.Refs);
                plan.Facts.Add(Evidence("civil_case_filed",key,row,input.Month));
            }
            if(row.S("kind")!="wage" || row.S("claimant")!=v.S("claimant") ||
                row.S("respondent")!=v.S("debtor") || row.N("due")!=v.N("due") ||
                row.N("last_installment")>=v.N("installment") || v.N("settled")<row.N("known_paid"))return;
            row.Numbers["last_installment"]=v.N("installment");
            row.Numbers["known_paid"]=v.N("settled");
            row.Numbers["remaining"]=v.N("remaining");
            if(v.N("remaining")>0)return;
            row.Text["stage"]="satisfied_by_payroll";
            row.Numbers["satisfied_month"]=input.Month;
            var fact=Evidence("civil_wage_satisfied",key,row,input.Month);
            fact.Numbers["paid"]=v.N("settled");
            fact.Refs.Add(note.Id);
            plan.Facts.Add(fact);
        }

        private static void TakeReceipt(MonthInput input, DomainPlan output, string rid, Observation note)
        {
            if (!Received(input,note)) return;
            var v=note.Values;
            bool debt=note.Topic=="court_collection_settled";
            string key=v.S(debt?"claim":"case_id");
            if (!output.State.Rows.TryGetValue("case/"+key,out var row) || row.S("region")!=rid ||
                row.S("kind")!=(debt?"debt":"inheritance") || row.N("authorized_month")==0 ||
                note.SourceMonth<row.N("authorized_month") || note.SourceMonth<=row.N("last_receipt_month")) return;
            string stage=row.S("stage");
            // A title may have passed before the controller changed, while the
            // signed land return was still travelling to the local court.
            bool lateTitle=!debt && Game.IsEmploymentBaseline(input.Options) && v.S("result")=="applied" &&
                row.N("referred_month")>0 && (stage=="accepted" || stage=="decided") &&
                v.N("executed_month")==note.SourceMonth && v.N("area")==row.N("claimed") &&
                v.N("expected_version",-1)==row.N("expected_version");
            if (!lateTitle && stage!="authorized" && stage!="partially_executed" && stage!="satisfied_with_other_payments") return;
            string warrant=v.S("authorization");
            if (warrant.Length==0 && !debt) warrant=note.Values.Refs.FirstOrDefault()??"";
            if (warrant.Length==0 || !input.Known.Values.Any(o=>o.Id==warrant && o.Recipient=="region:"+rid &&
                o.Topic==(debt?"justice_award":"inheritance_warrant") && o.Values.S(debt?"claim":"case_id")==key &&
                (!Game.IsEmploymentBaseline(input.Options) || o.SourceMonth==row.N("authorized_month")) &&
                o.Values.S("jurisdiction")==row.S("authorized_controller") && o.Values.Refs.Contains(row.S("petition_id")))) return;
            if (debt && (v.S("creditor")!=row.S("claimant") || v.S("debtor")!=rid || note.Source!="region:"+Address(input,row.S("claimant")))) return;
            if (!debt && note.Source!="region:"+rid) return;
            if (!debt && (v.S("parcel_id")!=row.S("parcel_id") || v.S("from")!=row.S("respondent") || v.S("to")!=row.S("claimant"))) return;
            long amount=v.N(debt?"amount":"area");
            if (!debt && v.S("result")=="refused")
            {
                row.Text["refusal"]=v.S("reason","right_unavailable");
                if(!Game.IsEmploymentBaseline(input.Options) || row.S("refusal")=="right_unavailable")
                    row.Text["stage"]="refused";
            }
            else
            {
                if (amount<=0 || (!debt && v.S("result")!="applied")) return;
                if(debt)
                {
                    if(!v.Numbers.ContainsKey("cumulative_collected"))return;
                    // Court receipts are cumulative per warrant, not per petition.
                    amount=v.N("cumulative_collected")-row.N("executed")+row.N("executed_before_warrant");
                    if(amount<=0)return;
                    if(Continuity.SeasonalWindow.Enabled(input))
                        row.Numbers["known_repaid"]=Math.Max(row.N("known_repaid"),v.N("cumulative_repaid"));
                }
                long due=(lateTitle?row.N("claimed"):row.N("awarded"))-row.N("executed");
                if(amount>due) throw new InvalidOperationException("Execution exceeded its adjudicated quantity");
                row.Numbers["executed"]=checked(row.N("executed")+amount);
                row.Text["executed_controller"]=row.S("authorized_controller");
                row.Text["stage"]=amount==due?"executed":"partially_executed";
                if(debt && amount!=due && v.N("cumulative_repaid")>=v.N("principal",long.MaxValue))
                    row.Text["stage"]="satisfied_with_other_payments";
            }
            row.Numbers["last_receipt_month"]=note.SourceMonth;row.Numbers["executed_month"]=input.Month;
            row.Text["execution_receipt"]=note.Id;row.Text["warrant_id"]=warrant;
            var fact=Evidence("civil_execution_returned",key,row,input.Month);fact.Refs.Add(note.Id);
            fact.Refs.AddRange(v.Refs);output.Facts.Add(fact);
        }

        internal static void Authorize(MonthInput input, DomainPlan output, string rid, string key, Record row)
        {
            bool debt=row.S("kind")=="debt";long limit=row.N("awarded");
            if(row.S("kind")=="wage")
            {
                row.Text["stage"]="authorized";
                row.Text["authorized_controller"]=input.Jurisdictions[rid].Controller;
                row.Numbers["authorized_month"]=input.Month;
                row.Numbers["paid_at_order"]=row.N("known_paid");
                row.Numbers["enforceable"]=Math.Min(limit,row.N("remaining"));
                return;
            }
            if(debt)
            {
                if(Game.IsEmploymentBaseline(input.Options))
                {
                    row.Numbers["executed_before_warrant"]=row.N("executed");
                    limit-=row.N("executed");
                }
                limit=Math.Min(limit,Math.Max(0,row.N("confirmed_principal")-row.N("known_repaid")));
            }
            string authority=input.Jurisdictions[rid].Controller;
            var s=new Signal {Sender="region:"+rid,Recipient="region:"+rid,Topic=debt?"justice_award":"inheritance_warrant",Lag=1};
            var v=s.Values;v.Text["observation_key"]=key;v.Text["region"]=rid;v.Text["jurisdiction"]=authority;
            if(debt)
            {
                v.Text["contract"]=v.Text["claim"]=key;v.Text["creditor"]=v.Text["lender"]=row.S("claimant");
                v.Text["debtor"]=v.Text["borrower"]=rid;v.Text["asset"]="silver";
            }
            else
            {
                v.Text["case_id"]=key;v.Text["from"]=row.S("respondent");v.Text["to"]=row.S("claimant");
                v.Text["parcel_id"]=row.S("parcel_id");v.Text["right_kind"]="title";
                v.Numbers["expected_version"]=row.N("expected_version");v.Numbers["area"]=row.N("awarded");
            }
            row.Numbers["enforceable"]=limit;v.Numbers["limit"]=limit;v.Numbers["as_of"]=input.Month;
            v.Numbers["decided_month"]=row.N("decided_month");v.Refs.Add(row.S("petition_id"));
            if(debt)v.Refs.Add(row.S("loan_observation"));
            output.Signals.Add(s);row.Text["stage"]="authorized";row.Text["authorized_controller"]=authority;
            row.Numbers["authorized_month"]=input.Month;
        }

        internal static bool CheckDebt(MonthInput input, string address, string key, Record docket)
        {
            if(docket.S("kind")!="debt")return true;
            foreach(string topic in new[]{"loan_settled","repayment_settled","court_collection_settled"})
                foreach(var note in input.Observations(address,topic))
                {
                    var v=note.Values;
                    if(!Received(input,note) || v.S("claim")!=key || v.S("creditor")!=docket.S("claimant") ||
                        v.S("debtor")!=docket.S("region") || v.N("principal")<=0 || v.Refs.Count==0)continue;
                    string expectedSource=topic=="loan_settled"?docket.S("region"):Address(input,docket.S("claimant"));
                    if(note.Source!="region:"+expectedSource)continue;
                    if(topic=="loan_settled")
                    {
                        docket.Numbers["confirmed_principal"]=v.N("principal");
                        docket.Text["loan_observation"]=note.Id;
                    }
                    docket.Numbers["known_repaid"]=Math.Max(docket.N("known_repaid"),v.N("cumulative_repaid"));
                }
            return docket.N("confirmed_principal")>0;
        }

        internal static void Process(MonthInput input, DomainPlan output, string rid, Record office, long reservedRegisterHours=0)
        {
            string address="region:"+rid;
            if(Game.IsEmploymentBaseline(input.Options))
                foreach(var wage in input.Observations(address,"wage_dispute")) ReadWageClaim(input,output,rid,wage);
            bool timed=Continuity.SeasonalWindow.Enabled(input);
            if(timed)Continuity.JusticeBook.Archive(output,rid,input.Month);
            foreach (string topic in timed?new[]{"inheritance_petition"}:new[]{"credit_dispute","inheritance_petition"})
                foreach(var o in input.Observations(address,topic)) File(input,output,rid,o);
            foreach (string topic in new[]{"court_collection_settled","inheritance_execution_receipt"})
                foreach(var o in input.Observations(address,topic)) TakeReceipt(input,output,rid,o);
            long credits=office.N("justice_credits"), used=0, demand=0;
            long staff=Math.Max(0,input.Accounts[rid].QualifiedServiceWorkers-reservedRegisterHours);
            var docket=output.State.Rows.Where(p=>p.Key.StartsWith("case/",StringComparison.Ordinal) && p.Value.S("region")==rid)
                .OrderBy(p=>p.Value.N("filed_month")).ThenBy(p=>p.Key,StringComparer.Ordinal);
            foreach(var entry in docket)
            {
                var c=entry.Value;
                string key=entry.Key.Substring(5), stage=c.S("stage");
                bool waiting=stage=="authorized" || stage=="partially_executed";
                if(timed && c.S("kind")=="debt" && c.S("claim")==key)
                {
                    if(!waiting && stage!="filed" && stage!="accepted" && stage!="answered" && stage!="opposed" && stage!="decided")continue;
                    demand+=Continuity.JusticeBook.Review(input,output,key,c,staff,ref credits,ref used);
                    continue;
                }
                if(!waiting && stage!="filed" && stage!="accepted" && stage!="decided")continue;
                bool titleReview = c.S("kind") == "title_review";
                if (titleReview && (stage != "filed" || input.Jurisdictions[rid].Controller != c.S("opened_controller") ||
                    !TitleFilingAuthority.Holds(input, c))) continue;
                bool backed=CheckDebt(input,address,key,c);
                if((waiting || stage=="decided" || stage=="accepted" && c.N("referred_month")>0 && Game.IsEmploymentBaseline(input.Options)) && c.S("kind")=="debt" && backed &&
                    c.N("known_repaid")>=c.N("confirmed_principal"))
                {
                    c.Text["stage"]="satisfied_with_other_payments";c.Numbers["satisfied_month"]=input.Month;
                    output.Facts.Add(Evidence("civil_debt_satisfied",key,c,input.Month));
                    continue;
                }
                var court=input.Jurisdictions[rid];
                if(waiting && Game.IsEmploymentBaseline(input.Options) &&
                    (c.S("authorized_controller")!=court.Controller || c.N("authorized_month")<court.ControllerSince))
                {
                    var referral=Evidence("civil_warrant_returned",key,c,input.Month);
                    referral.Text["reason"]="jurisdiction_changed";
                    referral.Text["former"]=c.S("authorized_controller");
                    referral.Text["successor"]=court.Controller;
                    referral.Numbers["former_award"]=c.N("awarded");
                    referral.Numbers["authorized_month"]=c.N("authorized_month");
                    if(c.S("execution_receipt").Length>0)referral.Refs.Add(c.S("execution_receipt"));
                    output.Facts.Add(referral);
                    c.Text["stage"]=stage="accepted";
                    c.Numbers["referred_month"]=input.Month;
                    c.Numbers["last_action"]=input.Month;
                    waiting=false;
                }
                if(waiting)continue;
                bool permission=stage=="decided"?Enabled(input,"execution_enabled"):Enabled(input,"hearing_enabled");
                if(stage=="accepted" && !backed) permission=false;
                if(credits>0 && used<staff && c.N("last_action")<input.Month && permission)
                {
                    string governing=input.Jurisdictions[rid].Controller;
                    if(stage=="filed") {c.Text["stage"]="accepted";c.Numbers["accepted_month"]=input.Month;}
                    else if(stage=="accepted")
                    {
                        long amount=c.S("kind")=="wage"?c.N("remaining"):c.N("claimed");
                        if(c.S("kind")=="debt")
                        {
                            long prior=Game.IsEmploymentBaseline(input.Options)?c.N("executed"):0;
                            amount=Math.Min(amount,checked(prior+Math.Max(0,c.N("confirmed_principal")-c.N("known_repaid"))));
                        }
                        c.Text["stage"]=amount>0?"decided":"dismissed";c.Text["decided_controller"]=governing;
                        if(amount==0)c.Text["refusal"]="already_repaid";
                        c.Text["decision_procedure_source"]=OpeningEvidence.JusticeBasis(input.Opening,rid,governing,input.Jurisdictions[rid].LegalPolity);
                        c.Numbers["awarded"]=amount;c.Numbers["decided_month"]=input.Month;
                    }
                    else if(c.S("decided_controller")!=governing ||
                        Game.IsEmploymentBaseline(input.Options) && c.N("decided_month")<court.ControllerSince)
                    {
                        c.Text["stage"]="accepted";c.Numbers["referred_month"]=input.Month;c.Numbers["awarded"]=0;
                    }
                    else Authorize(input,output,rid,key,c);
                    used++;credits--;c.Numbers["last_action"]=input.Month;
                    var hearing=Evidence("civil_case_"+c.S("stage"),key,c,input.Month);
                    if(timed)LocalInstitutions.Consume(output.State,rid,"justice",1,hearing);
                    output.Facts.Add(hearing);
                }
                // Filing authority buys at most the existing intake hearing. It establishes no heir or disposition.
                if (titleReview) { if (c.S("stage") == "filed") demand++; continue; }
                switch(c.S("stage")) {case "filed":demand+=3;break;case "accepted":demand+=2;break;case "decided":demand++;break;}
            }
            office.Numbers["justice_hours"]=used;office.Numbers["justice_credits"]=credits;
            office.Numbers["justice_spent"]=checked(office.N("justice_spent")+used);
            office.Numbers["court_work_needed"]=Math.Max(0,demand-credits);
            output.OfficeHoursUsed[rid]=used;
            if(demand>credits)
            {
                var s=new Signal{Sender=address,Recipient="polity:"+input.Jurisdictions[rid].Controller,Topic="justice_service_demand"};
                s.Values.Text["region"]=rid;s.Values.Text["controller"]=input.Jurisdictions[rid].Controller;
                s.Values.Numbers["units"]=demand-credits;s.Values.Numbers["as_of"]=input.Month;
                output.Signals.Add(s);
            }
        }

        internal static long FundingDemand(MonthInput input, string pid, string rid)
        {
            if(!Enabled(input,"funding_enabled")) return 0;
            var o=input.Observations("polity:"+pid,"justice_service_demand")
                .FirstOrDefault(n=>n.Source=="region:"+rid && n.Values.S("region")==rid && n.Values.S("controller")==pid &&
                    Received(input,n) && input.Month-n.SourceMonth<=4);
            return o==null?0:Math.Max(0,o.Values.N("units"));
        }
    }
}
