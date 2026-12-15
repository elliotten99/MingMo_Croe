using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string CivilLine="justice/";
        private static bool CivilDelivery(Observation o,int day) =>
            o.Status=="received" && o.Values.N("post_received_day")>0 &&
            o.Values.N("post_readable_day")==o.Values.N("post_received_day")+1 &&
            day>=o.Values.N("post_readable_day") && PostCurrent(o,day);

        // Receive only the petition addressed to this district. The original
        // lender had to possess a real advance receipt when filing. Its copy
        // does not make the borrower's own, separately addressed copy visible.
        private Record CreditPetition(WorldState closed,CreditAccount debt,int day)
        {
            string rid=debt.Borrower, source="region:"+closed.Accounts[debt.Lender].Location;
            if(!closed.Known.TryGetValue(Key("region:"+rid,"credit_dispute",source,debt.Id),out var o) ||
                !CivilDelivery(o,day) || o.SourceMonth<=debt.DueMonth || o.Values.N("due_month")!=debt.DueMonth ||
                o.Values.N("principal")!=debt.Principal || o.Values.S("creditor")!=debt.Lender ||
                !o.Values.Refs.Contains(debt.Id) || !o.Values.Refs.Any(id=>closed.SignalPools.TryGetValue(id,out var note) &&
                    note.Topic=="loan_settled" && note.Recipient==source && note.Source=="region:"+rid &&
                    note.Values.S("claim")==debt.Id && note.Values.S("creditor")==debt.Lender &&
                    CivilDelivery(note,30*o.SourceMonth)))return null;
            var local=new MonthInput{Month=BusinessMonthForDay(day),Day=day,Options=options,Opening=opening,
                Accounts=closed.Accounts,Jurisdictions=closed.Jurisdictions};
            var p=new DomainPlan();
            CivilJustice.File(local,p,rid,o);
            if(!p.State.Rows.TryGetValue("case/"+debt.Id,out var c))return null;
            c.Numbers["filed_day"]=day;
            c.Text["claim"]=debt.Id;
            JusticeBook.Bind(c,closed.Jurisdictions[rid]);
            return c;
        }

        private static Observation CourtMail(WorldState closed,Record c,string topic,int day)
        {
            string rid=c.S("region"),address="region:"+rid, claim=c.S("claim");
            long month=c.N(topic==JusticeBook.Notice?"notice_month":"authorized_month");
            if(month==0 || !closed.Known.TryGetValue(Key(address,topic,address,claim),out var o) ||
                o.Id!=Key("stat",Number(month),address,address,topic,claim) || o.SourceMonth!=month ||
                !closed.Batches.TryGetValue(o.SourceMonth,out var b) || o.BatchId!=b.Id ||
                !CivilDelivery(o,day) || !JusticeBook.Current(o.Values,closed.Jurisdictions[rid]) ||
                o.Values.S("claim")!=claim || o.Values.S("creditor")!=c.S("claimant") ||
                o.Values.S("debtor")!=rid || !o.Values.Refs.Contains(c.S("petition_id")))return null;
            if(topic==JusticeBook.Notice)return o.Values.N("accepted_day")==c.N("accepted_day") &&
                o.Values.N("claimed")==c.N("claimed")?o:null;
            return o.Values.N("limit")==c.N("enforceable") && o.Values.N("hearing_day")==c.N("hearing_day") &&
                o.Values.Refs.Contains(c.S("served_notice"))?o:null;
        }

        // An old order cannot cover a new remittance merely because the first
        // instalment left a balance. Each clearance binds the debit total at
        // verification, and existing in-flight money remains on the credit.
        private static bool ClearedOrder(WorldState closed,CreditAccount debt,Observation o,int day)
        {
            var book=closed.Domains["public"];
            closed.AwardDebits.TryGetValue(o.Id,out long debited);
            return book.Rows.TryGetValue("case/"+debt.Id,out var c) &&
                (c.S("stage")=="authorized" || c.S("stage")=="partially_executed") &&
                c.S("verified_order")==o.Id && c.N("verified_day")>0 && c.N("verified_day")<day &&
                c.N("verified_debits")==debited && JusticeBook.Current(c,closed.Jurisdictions[debt.Borrower]) &&
                JusticeBook.Present(book,c,closed.Jurisdictions[debt.Borrower]) &&
                CourtMail(closed,c,"justice_award",day)?.Id==o.Id;
        }

        private void CheckMediation(WorldState draft,Batch batch,string domain,Signal signal)
        {
            var v=signal.Values;
            string rid=v.S("region"),id=v.S("claim"),key="case/"+id;
            if(domain!="public" || signal.Sender!="region:"+rid || signal.Recipient!=signal.Sender ||
                !draft.Jurisdictions.TryGetValue(rid,out var j) || !JusticeBook.Current(v,j) ||
                !state.Domains["public"].Rows.TryGetValue(key,out var c) || c.S("kind")!="debt" ||
                c.S("stage")!="accepted" || c.S("claim")!=id || c.S("claimant")!=v.S("creditor") ||
                c.N("accepted_day")<=c.N("filed_day") || c.N("accepted_day")>=batch.CutoffExclusive ||
                c.N("accepted_day")!=v.N("accepted_day") || c.N("claimed")!=v.N("claimed") ||
                c.N("notice_month")!=0 || !v.Refs.Contains(c.S("petition_id")) || v.S("debtor")!=rid ||
                !JusticeBook.Current(c,j) || !JusticeBook.Present(draft.Domains["public"],c,draft.Jurisdictions[rid]) ||
                !draft.Domains["public"].Rows.TryGetValue(key,out var next) || next.N("notice_month")!=batch.Month)
                throw new InvalidOperationException("A debt call requires prior paid acceptance and the current court");
        }

        private void CheckAdjudication(WorldState draft,Batch batch,Signal signal,Observation petition)
        {
            var v=signal.Values;
            string rid=v.S("region"),id=v.S("claim"),key="case/"+id;
            var prior=state.Domains["public"];
            if(!prior.Rows.TryGetValue(key,out var c) || c.S("kind")!="debt" || c.S("stage")!="decided" ||
                c.S("petition_id")!=petition.Id || c.S("region")!=rid || c.S("claimant")!=v.S("creditor") ||
                !JusticeBook.Current(c,draft.Jurisdictions[rid]) || !JusticeBook.Current(v,draft.Jurisdictions[rid]) ||
                !JusticeBook.Present(draft.Domains["public"],c,draft.Jurisdictions[rid]) || c.S("commission")!=v.S("commission") ||
                c.N("accepted_day")<=c.N("filed_day") || c.N("answer_day")<=c.N("accepted_day") ||
                c.N("hearing_day")<=c.N("answer_day") || c.N("hearing_day")>=batch.CutoffExclusive ||
                c.N("hearing_day")!=v.N("hearing_day") || v.N("limit")>c.N("awarded")-c.N("executed") ||
                !v.Refs.Contains(c.S("loan_observation")) || !v.Refs.Contains(c.S("served_notice")) ||
                !draft.Domains["public"].Rows.TryGetValue(key,out var next) || next.S("stage")!="authorized" ||
                next.N("authorized_month")!=batch.Month || next.N("enforceable")!=v.N("limit") ||
                !batch.Facts["public"].Any(f=>f.Topic=="civil_case_authorized" && f.Basis==id &&
                    f.Subject==rid && f.N("office_hours")==1 && f.N("limit")==v.N("limit")))
                throw new InvalidOperationException("Missing paid credit adjudication or current mandate");
        }

        private void PlanJusticeDay(int day,WorldState closed,DomainState plan)
        {
            var book=closed.Domains["public"];
            var queue=new List<Record>();
            foreach(var d in closed.Credits.Values)
            {
                if(d.Principal==0 || d.DueMonth>closed.Month)continue;
                if(!book.Rows.TryGetValue("case/"+d.Id,out var row))
                {
                    if(day%30==0 && !LocalDocket)continue;
                    var request=CreditPetition(closed,d,day);
                    if(request==null)continue;
                    row=request;
                }
                else if(row.S("kind")!="debt" || row.S("claim")!=d.Id ||
                    row.S("stage")=="executed" || row.S("stage")=="satisfied_with_other_payments" ||
                    row.S("stage")=="dismissed")continue;
                queue.Add(row);
            }
            var balance=new Dictionary<string,long>(StringComparer.Ordinal);
            var busy=new HashSet<string>(StringComparer.Ordinal);
            // Leave a commissioned signer with a pending decision available
            // for the general court. A later appointment is not a substitute.
            if(day%30==0 && LocalDocket && JusticeBook.Enabled(options,"execution_enabled"))
                foreach(var c in queue)
                    if(c.S("stage")=="decided" && c.S("commission")!="" &&
                        JusticeBook.Current(c,closed.Jurisdictions[c.S("region")]))busy.Add(c.S("commission"));
            foreach(var c in queue.OrderBy(c=>c.N("filed_day")).ThenBy(c=>c.S("claim"),StringComparer.Ordinal))
            {
                string id=c.S("claim"),rid=c.S("region"),stage=c.S("stage");
                var r=plan.Row(CivilLine+id);
                r.Numbers["day"]=day;r.Text["claim"]=id;r.Text["region"]=rid;
                if(c.N("filed_day")==day){r.Text["task"]="file";continue;}
                if(day%30==0 && (!LocalDocket || OfficeShift.DocketRoom(plan.Rows[LevyDesk+rid])==0))
                {r.Text["waiting_for"]="review_cut";continue;}
                bool transfer=CaseCustody.Required(options,book,c,closed.Jurisdictions[rid]);
                if(!transfer && !JusticeBook.Current(c,closed.Jurisdictions[rid])){r.Text["waiting_for"]="jurisdiction";continue;}
                var d=closed.Credits[id];
                string task="";
                if(c.S("commission")!="" && plan.Rows.TryGetValue(AppointmentBook.Prefix+c.S("commission"),out var active) &&
                    active.S("task")=="revoke"){r.Text["waiting_for"]="custody";continue;}
                if(transfer)
                {
                    if(!PrepareHandover(closed,plan,c,r,day))continue;
                    task="handover";
                }
                else if(!JusticeBook.Present(book,c,closed.Jurisdictions[rid]))task="handover";
                else if(stage=="decided"){r.Text["waiting_for"]="authorization";continue;}
                else if(stage=="filed")task="accept";
                else if(stage=="accepted")
                {
                    var notice=CourtMail(closed,c,JusticeBook.Notice,day);
                    if(notice==null){r.Text["waiting_for"]="notice";continue;}
                    r.Text["notice"]=notice.Id;task="answer";
                }
                else if(stage=="opposed" || stage=="answered")
                {
                    if(c.N("disputed_paid")>c.N("known_repaid")){r.Text["waiting_for"]="payment_receipt";continue;}
                    task=stage=="opposed"?"review":"hearing";
                }
                else if(stage=="authorized" || stage=="partially_executed")
                {
                    var warrant=CourtMail(closed,c,"justice_award",day);
                    if(warrant==null){r.Text["waiting_for"]="warrant";continue;}
                    closed.AwardDebits.TryGetValue(warrant.Id,out long spent);
                    if(spent>=c.N("enforceable") || spent>c.N("executed")-c.N("executed_before_warrant") ||
                        d.Repaid+d.InRepayment==d.Principal)
                    {r.Text["waiting_for"]="execution_receipt";continue;}
                    if(ClearedOrder(closed,d,warrant,day)){r.Text["waiting_for"]="remittance";continue;}
                    r.Text["notice"]=warrant.Id;r.Numbers["debits"]=spent;task="verify";
                }
                else continue;
                // The closing court owns any transfer of custody. A
                // receiving clerk may not sign as the outgoing officer.
                if(day%30==0 && task=="handover"){r.Text["waiting_for"]="custody";continue;}
                if(!JusticeBook.Enabled(options,task=="verify"?"execution_enabled":"hearing_enabled"))
                {r.Text["waiting_for"]="permission";continue;}
                var advice=ContractAdvice(closed,d,day,false);
                if(task!="accept" && task!="handover" && advice==null)
                {r.Text["waiting_for"]="loan_advice";continue;}
                if(advice!=null)r.Text["advice"]=advice.Id;
                bool paid=task=="accept" || task=="hearing";
                if(!balance.TryGetValue(rid,out long free))free=book.Rows[rid].N("justice_credits");
                if(paid && free==0){r.Text["waiting_for"]="funding";continue;}
                string assignee=transfer ? c.S("dossier_to") : task=="accept" || task=="handover" ?
                    JusticeBook.Officer(book,plan,closed.Jurisdictions[rid]) : c.S("commission");
                if(busy.Contains(assignee)){r.Text["waiting_for"]="commission";continue;}
                var desk=plan.Rows[LevyDesk+rid];
                long prior=desk.N("justice_clerical_today");
                if(!TakeDesk(day,closed,plan,rid,task,id,day-c.N("filed_day")))
                {r.Text["waiting_for"]="office_shift";continue;}
                if(!OfficeShift.Reserve(desk,"justice")){r.Text["waiting_for"]="office_shift";continue;}
                balance[rid]=free-(paid?1:0);
                r.Text["task"]=task;
                r.Numbers["shifts"]=1;
                r.Numbers["clerks"]=desk.N("justice_clerical_today")-prior;
                r.Numbers["fee"]=paid?1:0;
                if(assignee!="")busy.Add(assignee);
                if(task=="accept" || task=="handover")r.Text["assigned"]=assignee;
                if(task=="answer" || task=="hearing")
                {
                    // The respondent can exhibit its own dispatch, not a
                    // distant acceptance. Await a matching cumulative return.
                    long sent=checked(d.Repaid+d.InRepayment);
                    if(sent>c.N("known_repaid"))
                    {
                        var ticket=closed.FlowPools.Values.Last(f=>f.Basis==id && f.Origin==rid &&
                            (f.Kind=="repayment" || f.Kind=="court_collection"));
                        r.Numbers["disputed"]=sent;r.Text["proof"]=ticket.Id;
                    }
                    if(task=="answer" && options.Parameters.TryGetValue("justice",out var control) &&
                        control.N("review_request/"+id)==1)r.Numbers["motion"]=1;
                }
            }
        }

        private void ScheduleJustice(int day,WorldState closed,DomainState plan,Action<int,int,string,Action> at)
        {
            var shifts=WithPrefix(plan,CivilLine).Select(p=>p.Value).Where(r=>r.S("task")!="")
                .OrderBy(r=>r.S("claim"),StringComparer.Ordinal).ToArray();
            if(shifts.Length==0)return;
            at(WorkClose,6,"justice/office",()=>
            {
                var book=state.Domains["public"]=WorldSave.Copy(state.Domains["public"]);
                foreach(var r in shifts)
                {
                    string id=r.S("claim"),rid=r.S("region"),task=r.S("task");
                    var d=closed.Credits[id];
                    if(task=="file")book.Rows.Add("case/"+id,CreditPetition(closed,d,day) ??
                        throw new InvalidOperationException("Missing received petition"));
                    var c=book.Rows["case/"+id];
                    var log=book.Row("justice_work/"+Number(day)+"/"+id);
                    if(r.S("desk_actor")!="")log.Text["desk_actor"]=r.S("desk_actor");
                    log.Text["claim"]=id;log.Text["region"]=rid;log.Text["task"]=task;
                    log.Numbers["day"]=day;log.Numbers["daily_office_shifts"]=r.N("shifts");
                    log.Numbers["daily_clerical_shifts"]=r.N("clerks");
                    log.Numbers["person_seconds"]=r.N("shifts")*WorkLength;
                    log.Numbers["fee"]=r.N("fee");log.Refs.Add(c.S("petition_id"));
                    if(r.N("fee")>0)
                    {
                        var desk=book.Rows[rid];
                        if(desk.N("justice_credits")<=0)throw new InvalidOperationException("Unfunded hearing");
                        var receipt=new Fact();
                        LocalInstitutions.Consume(book,rid,"justice",1,receipt);
                        log.Refs.AddRange(receipt.Refs);
                        foreach(var lot in receipt.Numbers)log.Numbers[lot.Key]=lot.Value;
                        desk.Numbers["justice_credits"]--;
                        desk.Numbers["justice_spent"]=checked(desk.N("justice_spent")+1);
                    }
                    if(r.S("notice")!="")log.Refs.Add(r.S("notice"));
                    if(task=="accept" || task=="handover")
                    {
                        if(task=="accept"){c.Text["stage"]="accepted";c.Numbers["accepted_day"]=day;c.Numbers["accepted_month"]=BusinessMonthForDay(day);}
                        else
                        {
                            if(r.S("successor_order")!="")CaseCustody.Receive(book,c,r,log,state.Jurisdictions[rid],BusinessMonthForDay(day));
                            c.Numbers["handover_day"]=day;c.Numbers["verified_day"]=0;
                        }
                        c.Text["commission"]=r.S("assigned");
                    }
                    else if(task=="verify")
                    {
                        c.Text["verified_order"]=r.S("notice");c.Numbers["verified_day"]=day;
                        c.Numbers["verified_debits"]=r.N("debits");
                    }
                    else if(task=="answer" || task=="hearing" || task=="review")
                    {
                        c.Text["loan_observation"]=r.S("advice");
                        c.Numbers["confirmed_principal"]=d.Principal;
                        log.Refs.Add(r.S("advice"));
                        if(task=="answer")
                        {
                            c.Numbers["answer_day"]=day;
                            c.Text["served_notice"]=r.S("notice");
                        }
                        if(r.N("disputed")>0 || r.N("motion")>0)
                        {
                            c.Text["stage"]="opposed";c.Numbers["objection"]=day;
                            c.Numbers["disputed_paid"]=r.N("disputed");
                            if(r.S("proof")!=""){c.Text["payment_ticket"]=r.S("proof");log.Refs.Add(r.S("proof"));}
                        }
                        else if(task=="hearing")
                        {
                            long amount=Math.Min(c.N("claimed"),checked(c.N("executed")+Math.Max(0,d.Principal-c.N("known_repaid"))));
                            c.Text["stage"]=amount>0?"decided":"dismissed";
                            c.Text["decided_controller"]=c.S("court");
                            c.Text["decision_procedure_source"]=OpeningEvidence.JusticeBasis(opening,rid,c.S("court"),c.S("civil_law"));
                            c.Numbers["awarded"]=amount;
                            c.Numbers["hearing_day"]=day;c.Numbers["decided_month"]=BusinessMonthForDay(day);
                        }
                        else
                        {
                            if(task=="review")c.Numbers["review_day"]=day;
                            c.Text["stage"]="answered";
                        }
                    }
                    c.Numbers["last_action"]=BusinessMonthForDay(day);
                    c.Numbers["worked_seconds"]=checked(c.N("worked_seconds")+log.N("person_seconds"));
                    c.Numbers["last_day"]=day;
                    log.Text["stage"]=c.S("stage");log.Text["commission"]=c.S("commission");
                }
            });
        }

        private static void ProjectCivil(Record row,Record c)
        {
            foreach(var t in c.Text)row.Text[t.Key]=t.Value;
            foreach(var n in c.Numbers)row.Numbers[n.Key]=n.Value;
            row.Refs.Clear();row.Refs.AddRange(c.Refs);
        }

        private void CloseJustice(int day,DomainState frame)
        {
            foreach(var pair in WithPrefix(frame,CivilLine))
            {
                var row=pair.Value;
                var c=state.Domains["public"].Rows["case/"+row.S("claim")];
                ProjectCivil(row,c);
                if(row.S("task")!="")row.Numbers["posted_at"]=CloseAt(day-1)+WorkClose;
                row.Numbers["elapsed"]=row.N("shifts")*WorkLength;
                var debt=state.Credits[row.S("claim")];
                // Research-only physical balances. The office receives payment
                // knowledge separately via its ordinary archived return.
                row.Numbers["real_paid"]=debt.Repaid;
                row.Numbers["real_in_transit"]=debt.InRepayment;
                row.Numbers["real_remaining"]=debt.Principal-debt.Repaid;
            }
        }

        private void ReadJusticeTime(DomainState view)
        {
            bool open=secondInDay>=Morning;
            foreach(var pair in WithPrefix(open?reservedDay:LatestClose.Domains[DayFrame],CivilLine))
            {
                var r=EnvironmentRules.CloneRecord(pair.Value);
                if(open)
                {
                    if(state.Domains["public"].Rows.TryGetValue("case/"+r.S("claim"),out var c))ProjectCivil(r,c);
                    else if(r.S("task")=="file")r.Text["stage"]="incoming";
                    if(r.N("shifts")>0)
                    {
                        r.Numbers["elapsed"]=ProductiveSeconds(secondInDay);
                        r.Numbers["remaining"]=WorkLength-r.N("elapsed");
                        if(secondInDay>=Noon && secondInDay<Afternoon)r.Text["progress"]="recess";
                    }
                    if(secondInDay>=WorkClose && r.S("task")!="")r.Numbers["posted_at"]=CloseAt(Day)+WorkClose;
                    var debt=state.Credits[r.S("claim")];
                    r.Numbers["real_paid"]=debt.Repaid;r.Numbers["real_in_transit"]=debt.InRepayment;
                    r.Numbers["real_remaining"]=debt.Principal-debt.Repaid;
                }
                view.Rows.Add(pair.Key,r);
            }
        }

        private void ValidateJustice(DomainState frame)
        {
            if(state.Day==0)return;
            var queue=WithPrefix(frame,CivilLine).ToLookup(p=>p.Value.S("region"),p=>p.Value);
            foreach(string rid in opening.Regions.Keys)
            {
                var office=frame.Rows[LevyDesk+rid];
                if(queue[rid].Sum(r=>r.N("shifts"))!=office.N("justice_today") ||
                    queue[rid].Sum(r=>r.N("clerks"))!=office.N("justice_clerical_today"))
                    throw new InvalidDataException("Unbacked judicial seat");
                foreach(var r in queue[rid])
                    if(r.N("day")!=state.Day || r.N("elapsed")!=r.N("shifts")*WorkLength ||
                        !state.Domains["public"].Rows.TryGetValue("case/"+r.S("claim"),out var c) ||
                        c.S("stage")!=r.S("stage") || r.N("executed")>r.N("claimed") ||
                        r.N("real_paid")!=state.Credits[r.S("claim")].Repaid ||
                        r.N("real_in_transit")!=state.Credits[r.S("claim")].InRepayment)
                        throw new InvalidDataException("Invalid civil docket receipt");
            }
        }
    }
}
