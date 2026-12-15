using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string ContractLine="contract/", ContractOrder="contract_order/";
        private const int ContractClearing=14*3600;
        private static bool IsContractPayment(string kind) =>
            kind=="rent" || kind=="repayment" || kind=="court_collection";

        internal static long ContractHouseholdReserve(Account a) =>
            Math.Max(2,a.Need/3)+Math.Max(0,a.Need-a.Grain);

        // Legal terms and balances come from the existing claim. A borrower
        // still needs its own delivered advice before earmarking any money.
        private static Observation ContractAdvice(WorldState w,CreditAccount c,int day,bool award)
        {
            string place="region:"+c.Borrower,topic=award?"justice_award":"loan_settled";
            // During the legal monthly review Known temporarily projects the
            // prior month's mail. An already read advice still binds cash.
            if(!w.Known.TryGetValue(Key(place,topic,place,c.Id),out var o))
            {
                if(award || !w.Domains[DayFrame].Rows.TryGetValue(ContractLine+"credit/"+c.Id,out var previous) ||
                   !w.SignalPools.TryGetValue(previous.S("advice"),out o))return null;
            }
            if(o.Status!="received" || !PostCurrent(o,day) || o.Topic!=topic || o.Source!=place || o.Recipient!=place ||
               o.Values.N("post_readable_day")<1 || o.Values.N("post_readable_day")>day)return null;
            var v=o.Values;
            if(v.S("claim")!=c.Id || v.S("observation_key")!=c.Id || v.S("region")!=c.Borrower ||
               v.S("creditor")!=c.Lender || v.S("debtor")!=c.Borrower || v.Refs.Count==0)return null;
            if(award)
            {
                var district=w.Jurisdictions[c.Borrower];
                return ClearedOrder(w,c,o,day) && o.SourceMonth>=district.ControllerSince && v.S("jurisdiction")==district.Controller &&
                       v.S("asset")=="silver" && v.N("limit")>0 ? o : null;
            }
            return v.N("principal")==c.Principal && v.N("due_month")==c.DueMonth && v.S("purpose")==c.Purpose &&
                v.Refs.Any(id=>w.FlowPools.TryGetValue(id,out var loan) && loan.Kind=="loan" &&
                    loan.Basis==c.Id && loan.Status=="settled" && loan.Destination==c.Borrower &&
                    loan.Origin==c.Lender && loan.Purpose==c.Purpose) ? o : null;
        }

        private static bool LocalRent(WorldState w,RentAccount rent) =>
            w.Domains["land"].Rows.TryGetValue("rent/"+rent.Id,out var entry) &&
            entry.S("region")==rent.Region && entry.S("payer")==rent.Payer && entry.S("payee")==rent.Payee &&
            entry.N("due")==rent.DueMonth && entry.N("assessed")==rent.Assessed;

        // The lending office knows the amount it released even when the loan
        // arrives before the next monthly review. Only the returning advice
        // establishes receipt and later allows the facility to reopen.
        private static void RecordContractAdvance(WorldState draft,FlowPool pool)
        {
            var book=draft.Domains["economy"].Row("credit/account/"+pool.Basis);
            book.Text["claim"]=pool.Basis;
            book.Text["creditor"]=pool.Origin;
            book.Text["debtor"]=pool.Destination;
            book.Text["purpose"]=pool.Purpose;
            book.Numbers["advanced"]=draft.FlowPools.Values.Where(p=>p.Kind=="loan" && p.Basis==pool.Basis)
                .Sum(p=>p.Silver);
        }

        // A daily remittance can leave and arrive in one archived batch.
        // The month label alone cannot establish either event or their order.
        internal static long ArchivedContractDeparture(WorldState w,FlowPool pool,Batch sent)
        {
            if(!IsContractPayment(pool.Kind) || !w.Domains.ContainsKey(DayFrame) ||
               !sent.Facts.TryGetValue("freight",out var entries))return 0;
            var matches=entries.Where(f=>f.Topic=="freight_progress" && f.Basis==pool.Id).ToArray();
            if(matches.Length!=1)return 0;
            var ticket=matches[0];
            long start=ticket.N("sent_day"),end=ticket.N("arrived_day");
            if(start<sent.CutoffExclusive-29L || start>sent.CutoffExclusive || ticket.S("kind")!=pool.Kind ||
               pool.Id!=Key("daily",Number(start),ContractOrder+pool.Kind+"/"+pool.Basis) ||
               ticket.S("origin")!=pool.Origin || ticket.S("destination")!=pool.Destination ||
               ticket.Refs.Count==0 || ticket.Refs[0]!=pool.Id)return 0;
            if(pool.Status=="settled" && pool.SettledMonth==pool.StartMonth)
                return end>start && end<=sent.CutoffExclusive && ticket.S("state")=="settled" &&
                    ticket.N("arrived_at")>CloseAt(start) && ticket.N("arrived_at")<=CloseAt(end)?start:0;
            return end==0 && ticket.S("state")!="settled"?start:0;
        }

        private static long KnownDueCash(WorldState w,DomainState frame,string id)
        {
            long held=0;
            foreach(var c in w.Credits.Values)
                if(c.Borrower==id && c.Principal>c.Repaid+c.InRepayment &&
                   frame.Rows.TryGetValue(ContractLine+"credit/"+c.Id,out var row) && row.N("due_day")<=w.Day &&
                   ContractAdvice(w,c,checked(w.Day+1),false)!=null)
                    held=checked(held+Math.Max(0,c.Principal-c.Repaid-c.InRepayment-c.WorkingBalance));
            foreach(var r in w.RentClaims.Values)
                if(r.Payer==id && r.Assessed>r.Paid+r.InPayment && 30L*r.DueMonth<=w.Day && LocalRent(w,r))
                    held=checked(held+r.Assessed-r.Paid-r.InPayment);
            return held;
        }

        private void PlanContractDay(int day,WorldState closed,DomainState plan,SortedDictionary<string,long> room)
        {
            var requests=new List<(int Rank,string Key,Record Row,long Limit,string Warrant)>();
            bool voluntary=!options.Parameters.TryGetValue("economy",out var policy) ||
                policy.N("voluntary_repayment_enabled",1)!=0;
            foreach(var pair in WithPrefix(closed.Domains[DayFrame],ContractLine))
            {
                var old=pair.Value;
                if(old.N("paid_day")>0 && closed.Day%30==0)continue;
                var row=EnvironmentRules.CloneRecord(old);
                plan.Rows.Add(pair.Key,row);
                row.Numbers["fund_today"]=0;
                row.Numbers["release_today"]=0;
                if(old.N("paid_day")>0)continue;
                string id=row.S("claim");
                if(row.S("kind")=="rent")
                {
                    if(day<=row.N("due_day") || row.N("still_due")==0)continue;
                    if(!LocalRent(closed,closed.RentClaims[id])){row.Text["state"]="await_notice";continue;}
                    requests.Add((1,pair.Key,row,row.N("still_due"),""));
                    continue;
                }
                var c=closed.Credits[id];
                ReportWorkingHold(row,c,day);
                if(WorkingHeld(c,day))continue;
                if(day>=row.N("due_day"))row.Numbers["release_today"]=c.WorkingBalance;
                if(day<=row.N("due_day") || row.N("still_due")==0)continue;
                var note=ContractAdvice(closed,c,day,false);
                if(note==null){row.Text["state"]="await_notice";continue;}
                row.Text["advice"]=note.Id;
                if(!row.Refs.Contains(note.Id))row.Refs.Add(note.Id);
                row.Numbers["readable_day"]=note.Values.N("post_readable_day");
                var award=ContractAdvice(closed,c,day,true);
                if(award!=null)
                {
                    closed.AwardDebits.TryGetValue(award.Id,out long spent);
                    long limit=award.Values.N("limit")-spent;
                    if(limit>0)requests.Add((0,pair.Key,row,limit,award.Id));
                }
                if(voluntary)requests.Add((2,pair.Key,row,row.N("still_due"),""));
                else row.Text["state"]="await_award";
            }

            // Prior commitments are fixed at P1, including those physically
            // posted after 14:00. Neither fresh wages nor receipts can augment
            // this budget before the next cut. Preserve the two cash reserves.
            var cash=new Dictionary<string,long>(StringComparer.Ordinal);
            foreach(var request in requests.OrderBy(r=>r.Rank).ThenBy(r=>r.Row.N("due_day"))
                .ThenBy(r=>r.Key,StringComparer.Ordinal))
            {
                var row=request.Row;
                long due=row.N("still_due")-row.N("fund_today");
                if(due==0)continue;
                string from=row.S("from"),to=row.S("to");
                var a=closed.Accounts[from];
                if(FrozenEstate(a)){row.Text["state"]="estate_hold";continue;}
                if(!cash.TryGetValue(from,out var free))
                {
                    free=a.Silver-a.WorkingCapital;
                    if(plan.Rows.TryGetValue("local/"+from,out var local))
                        free-=Math.Max(0,UntaggedCapital(a)-local.N("due_cash"))-local.N("available_cash");
                }
                long keep=request.Rank==0?Math.Max(1,a.Need/10):request.Rank==1?0:ContractHouseholdReserve(a);
                bool alreadyDenied=row.N("request_day")==day && row.S("state")=="no_route";
                row.Numbers["request_day"]=day;
                row.Numbers["requested"]=Math.Min(due,request.Limit);
                row.Numbers["cash_before"]=free;
                row.Numbers["protected"]=keep;
                long amount=Math.Min(row.N("requested"),Math.Max(0,free-keep));
                if(amount==0){row.Text["state"]="waiting_cash";continue;}
                var paths=new Economy.Roads(opening.Routes.Values.Where(e=>CanHireFrom(e,a.Location,room,CloseAt(day-1)+ContractClearing,1))
                    .Select(e=>(e.Id,e.Origin,e.Destination,e.TravelDays)));
                var path=paths.Find(a.Location,closed.Accounts[to].Location);
                if(path==null || SectionRoom(room,path.Edges)<1)
                {
                    // A warrant and voluntary payment can refer to one debt.
                    if(!alreadyDenied && path==null)
                        DeniedCarrier(plan,room,a.Location+">"+closed.Accounts[to].Location,CloseAt(day-1)+ContractClearing);
                    if(!alreadyDenied && path!=null && path.Edges.Length>0)
                        RecordPassage(plan,path.Edges[0],a.Location,"denied",1);
                    row.Text["state"]="no_route";
                    continue;
                }
                string kind=request.Rank==0?"court_collection":request.Rank==1?"rent":"repayment";
                var order=new Record{Text={["kind"]=kind,["contract"]=request.Key,["authorization"]=request.Warrant},
                    Numbers={["amount"]=amount,["legs"]=path.Edges.Length}};
                for(int i=0;i<path.Edges.Length;i++)
                {
                    string edge=path.Edges[i];
                    order.Text["edge/"+Number(i)]=edge;
                    if(atlas!=null && i>0)continue;
                    DebitCorridor(room,edge,1);
                    Add(plan.Row(DailyRoad+edge),"new_load",1);
                }
                plan.Rows.Add(ContractOrder+kind+"/"+row.S("claim"),order);
                cash[from]=free-amount;
                Add(row,"fund_today",amount);
                if(request.Warrant!="" && !row.Refs.Contains(request.Warrant))row.Refs.Add(request.Warrant);
                row.Text["state"]="in_transit";
            }
        }

        private void ScheduleContractDay(int day,DomainState plan,Action<int,int,string,Action> at)
        {
            var releases=WithPrefix(plan,ContractLine).Where(p=>p.Value.N("release_today")>0).ToArray();
            if(releases.Length>0)
                at(SecondsPerDay,7,"contract/release",()=>
                {
                    state.Credits=Table(state.Credits);
                    foreach(var item in releases)
                    {
                        var id=item.Value.S("claim");
                        var c=state.Credits[id]=WorldSave.Copy(state.Credits[id]);
                        if(c.WorkingBalance!=item.Value.N("release_today") || item.Value.N("due_day")>day || WorkingHeld(c,day))
                            throw new InvalidOperationException("Working capital maturity mismatch");
                        state.Accounts[c.Borrower].WorkingCapital-=c.WorkingBalance;
                        c.WorkingReleased=checked(c.WorkingReleased+c.WorkingBalance);
                        c.WorkingBalance=0;
                    }
                });
            var orders=WithPrefix(plan,ContractOrder).Select(p=>p.Value).ToArray();
            if(orders.Length==0)return;
            at(ContractClearing,5,"contract/clearing",()=>
            {
                state.Credits=Table(state.Credits);
                state.RentClaims=Table(state.RentClaims);
                state.AwardDebits=Table(state.AwardDebits);
                foreach(var order in orders)
                {
                    var row=plan.Rows[order.S("contract")];
                    string id=row.S("claim");
                    var a=state.Accounts[row.S("from")];
                    long amount=order.N("amount");
                    if(amount<1 || amount>a.Silver-a.WorkingCapital || day<=row.N("due_day"))
                        throw new InvalidOperationException("Invalid contract reservation");
                    a.Silver-=amount;
                    long used=UseCottonCash(a,amount);
                    if(EarnedLivelihood && amount>used)UseDatedIncome(a,GeneralIncome,amount-used);
                    if(order.S("kind")=="rent")state.RentClaims[id]=WorldSave.Copy(state.RentClaims[id]);
                    else state.Credits[id]=WorldSave.Copy(state.Credits[id]);
                    BookDeparture(state,null,new FlowProposal{Kind=order.S("kind"),Basis=id,
                        Authorization=order.S("authorization")},amount,0);
                }
            });
        }

        private void ContractHolds(Record total)
        {
            if(secondInDay<ContractClearing)return;
            long held=WithPrefix(reservedDay,ContractOrder).Sum(p=>p.Value.N("amount"));
            if(held==0)return;
            Add(total,"contract_custody",held);
            Add(total,"silver",held);
        }

        // Give each instalment a date-specific identity. Standard freight
        // owns movement, actual transfer, settlement evidence and month close.
        private DomainState DispatchContracts(int day,DomainState plan)
        {
            var orders=WithPrefix(plan,ContractOrder).ToArray();
            if(orders.Length==0)return plan;
            var frame=new DomainState{Rows=Table(plan.Rows)};
            state.FlowPools=Table(state.FlowPools);
            int month=BusinessMonthForDay(day);
            foreach(var entry in orders)
            {
                var order=frame.Rows[entry.Key]=EnvironmentRules.CloneRecord(entry.Value);
                var row=plan.Rows[order.S("contract")];
                var route=Enumerable.Range(0,(int)order.N("legs")).Select(i=>order.S("edge/"+Number(i))).ToList();
                var pool=new FlowPool{Id=Key("daily",Number(day),entry.Key),Kind=order.S("kind"),
                    Basis=row.S("claim"),Origin=row.S("from"),Destination=row.S("to"),Purpose=row.S("purpose"),
                    Silver=order.N("amount"),Authorization=order.S("authorization"),Route=route,Load=1,
                    BatchId=FreightBatch(month),StartMonth=month};
                var freight=DispatchFreight(pool,day);
                pool.DueMonth=BusinessMonthForDay(checked(day+(int)freight.N("remaining_days")));
                state.FlowPools.Add(pool.Id,pool);
                frame.Rows.Add(FreightLine+pool.Id,freight);
                order.Refs.Add(pool.Id);
            }
            return frame;
        }

        private static void ReportContract(Record row,int day,long assessed,long paid,long pending)
        {
            if(row.N("paid")<paid)row.Numbers["last_received"]=day;
            row.Numbers["assessed"]=assessed;
            row.Numbers["paid"]=paid;
            row.Numbers["in_payment"]=pending;
            row.Numbers["still_due"]=checked(assessed-paid-pending);
            if(row.N("fund_today")>0)row.Numbers["last_sent"]=day;
            if(assessed==paid)
            {
                if(row.N("paid_day")==0)row.Numbers["paid_day"]=day;
                row.Text["state"]="settled";
            }
            else if(pending>0 && row.N("still_due")==0)row.Text["state"]="in_transit";
            else if(day<=row.N("due_day"))row.Text["state"]=day==row.N("due_day")?"due":"active";
            long end=row.N("paid_day",day);
            row.Numbers["age_days"]=end-row.N("opened_day");
            row.Numbers["arrears_days"]=Math.Max(0,end-row.N("due_day"));
        }

        private void DeliverContracts(int day,DomainState frame)
        {
            foreach(var pair in WithPrefix(frame,FreightLine).Where(p=>p.Value.S("kind")=="loan" && p.Value.N("arrived_day")==day).ToArray())
            {
                var receipt=pair.Value;
                var loan=state.FlowPools[receipt.Refs[0]];
                var c=state.Credits[loan.Basis];
                if(frame.Rows.TryGetValue(ContractLine+"credit/"+c.Id,out var started))
                {
                    started.Refs.Add(loan.Id);
                    continue;
                }
                frame.Rows.Add(ContractLine+"credit/"+c.Id,new Record{
                    Text={["kind"]="credit",["claim"]=c.Id,["from"]=c.Borrower,["to"]=c.Lender,["purpose"]=c.Purpose},
                    Numbers={["opened_day"]=day,["due_day"]=checked(day+c.TermMonths*30L)},Refs={loan.Id}});
            }
            if(day%30==0)
                foreach(var r in state.RentClaims.Values)
                {
                    string key=ContractLine+"rent/"+r.Id;
                    if(r.Assessed==r.Paid || frame.Rows.ContainsKey(key))continue;
                    frame.Rows.Add(key,new Record{
                        Text={["kind"]="rent",["claim"]=r.Id,["from"]=r.Payer,["to"]=r.Payee,["purpose"]="land_rent"},
                        Numbers={["opened_day"]=day,["due_day"]=r.DueMonth*30L},Refs={"rent/"+r.Id}});
                }
            foreach(var pair in WithPrefix(frame,ContractOrder))
            {
                var order=pair.Value;
                var row=frame.Rows[order.S("contract")];
                row.Text["last_ticket"]=order.Refs[0];
            }
            foreach(var pair in WithPrefix(frame,ContractLine))
            {
                var row=pair.Value;
                if(row.S("kind")=="rent")
                {
                    var r=state.RentClaims[row.S("claim")];
                    ReportContract(row,day,r.Assessed,r.Paid,r.InPayment);
                }
                else
                {
                    var c=state.Credits[row.S("claim")];
                    ReportContract(row,day,c.Principal,c.Repaid,c.InRepayment);
                    ReportWorkingHold(row,c,day);
                }
            }
        }

        private void ReadContractTime(DomainState view)
        {
            foreach(var pair in WithPrefix(LatestClose.Domains[DayFrame],ContractLine))
            {
                var row=EnvironmentRules.CloneRecord(pair.Value);
                view.Rows.Add(pair.Key,row);
                long due=CloseAt(row.N("due_day"));
                row.Numbers["due_at"]=due;
                row.Numbers["remaining"]=Math.Max(0,due-ElapsedSeconds);
                row.Numbers["past_due"]=Math.Max(0,(row.N("paid_day")>0?CloseAt(row.N("paid_day")):ElapsedSeconds)-due);
                if(OpenDayPhase!=0)
                {
                    row.Numbers["fund_today"]=0;
                    if(heldClaim!=null && row.S("claim")==heldClaim && row.S("kind")=="credit")
                        ReportWorkingHold(row,LatestClose.Credits[heldClaim],OpenDayPhase);
                }
                if(secondInDay<ContractClearing || !reservedDay.Rows.TryGetValue(pair.Key,out var proposed))continue;
                if(proposed.N("request_day")==OpenDayPhase)
                {
                    foreach(var key in new[]{"request_day","requested","cash_before","protected","readable_day"})
                        if(proposed.Numbers.TryGetValue(key,out var n))row.Numbers[key]=n;
                    if(proposed.S("advice")!="")row.Text["advice"]=proposed.S("advice");
                    row.Refs=new List<string>(proposed.Refs);
                }
                long held=proposed.N("fund_today");
                if(held==0){row.Text["state"]=proposed.S("state"); continue;}
                row.Text["state"]="reserved";
                row.Numbers["fund_today"]=held;
                row.Numbers["reserved_at"]=CloseAt(Day)+ContractClearing;
                Add(row,"in_payment",held);
                Add(row,"still_due",-held);
            }
        }

        private void ValidateContracts(DomainState frame)
        {
            var outstanding=state.FlowPools.Values.Where(p=>p.Status=="in_transit" && IsContractPayment(p.Kind))
                .GroupBy(p=>ContractLine+(p.Kind=="rent"?"rent/":"credit/")+p.Basis)
                .ToDictionary(g=>g.Key,g=>g.Sum(p=>p.Silver),StringComparer.Ordinal);
            void Validate(string key,string from,string to,long amount,long paid,long sent,long due)
            {
                outstanding.TryGetValue(key,out long pending);
                if(amount<0 || paid<0 || sent<0 || paid>amount-sent || pending!=sent)
                    throw new InvalidDataException("Contract funds disagree with freight custody");
                if(!frame.Rows.TryGetValue(key,out var r))
                {
                    if(amount!=paid)throw new InvalidDataException("Missing active contract");
                    return;
                }
                if(r.S("from")!=from || r.S("to")!=to || r.N("opened_day")<1 || r.N("opened_day")>state.Day ||
                   r.N("due_day")!=due || r.N("assessed")!=amount || r.N("paid")!=paid ||
                   r.N("in_payment")!=sent || r.N("still_due")!=amount-paid-sent ||
                   (paid==amount)!=(r.N("paid_day")>0) || r.N("paid_day")>state.Day)
                    throw new InvalidDataException("Invalid contract day record");
            }
            foreach(var r in state.RentClaims.Values)
                Validate(ContractLine+"rent/"+r.Id,r.Payer,r.Payee,r.Assessed,r.Paid,r.InPayment,30L*r.DueMonth);
            foreach(var c in state.Credits.Values)
            {
                string key=ContractLine+"credit/"+c.Id;
                frame.Rows.TryGetValue(key,out var row);
                if(row!=null)
                {
                    if(row.S("claim")!=c.Id || row.S("kind")!="credit" || row.Refs.Count==0 ||
                       !state.FlowPools.TryGetValue(row.Refs[0],out var loan) || loan.Kind!="loan" ||
                       loan.Basis!=c.Id || loan.Status!="settled" || loan.SettledMonth!=c.OpenedMonth ||
                       row.N("due_day")<=state.Day && c.WorkingBalance!=0 && !WorkingHeld(c,state.Day))
                        throw new InvalidDataException("Maturity lacks a settled principal");
                    long opened=frame.Rows.TryGetValue(FreightLine+loan.Id,out var trip)?trip.N("arrived_day"):
                        state.Batches[c.OpenedMonth].Facts["freight"].Single(f=>f.Basis==loan.Id).N("arrived_day");
                    if(opened!=row.N("opened_day"))throw new InvalidDataException("Invalid credit start date");
                }
                Validate(key,c.Borrower,c.Lender,c.Principal,c.Repaid,c.InRepayment,(row?.N("opened_day")??0)+30L*c.TermMonths);
            }
            CheckWorkingCapital(state);
            CheckCommercialCustody(state);
        }
    }
}
