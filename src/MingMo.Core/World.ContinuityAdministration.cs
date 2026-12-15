using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string LevyDesk="administration/";
        private const string LevyPulse="office_shift_receipts";

        // V5 retains the monthly cabinet and its actual information cut.
        // The vote can commission only the following period. The issuing
        // packet follows ordinary post, including a local handover.
        private void IssueLevyOrders(DomainPlan civil,int month)
        {
            var requests=civil.Policies.Where(p=>p.Kind=="tax" && p.Purpose=="civil_levy").ToArray();
            foreach(var p in requests)civil.Policies.Remove(p);
            foreach(var group in requests.GroupBy(p=>(p.Region,p.Polity)))
            {
                var p=group.OrderByDescending(x=>x.Limit).ThenBy(x=>x.Basis,StringComparer.Ordinal).First();
                if(p.StartMonth!=month || p.EndMonth!=month || p.Limit<=0 ||
                   !state.Jurisdictions.TryGetValue(p.Region,out var j) || j.Collector!=p.Polity)continue;
                string sender="polity:"+p.Polity,recipient="region:"+p.Region;
                if(!state.Known.TryGetValue(Key(sender,"regional_return",recipient,""),out var report) ||
                   report.Status!="received" || report.ReceivedMonth>=month || report.SourceMonth>=month ||
                   report.SourceMonth<Math.Max(j.ControllerSince,j.CollectorSince) ||
                   report.Values.S("region")!=p.Region || report.Values.S("collector")!=p.Polity ||
                   report.Values.S("controller")!=j.Controller || report.Values.N("available_silver")<p.Limit ||
                   p.Basis!="regional-return/"+p.Region+"/"+Number(report.SourceMonth))continue;
                p.StartMonth=p.EndMonth=checked(month+1);
                civil.Policies.Add(p);
                var v=new Record();
                v.Text["region"]=p.Region;
                v.Text["collector"]=j.Collector;
                v.Text["controller"]=j.Controller;
                v.Text["purpose"]=p.Purpose;
                v.Text["basis"]=p.Basis;
                v.Numbers["collector_since"]=j.CollectorSince;
                v.Numbers["controller_since"]=j.ControllerSince;
                v.Numbers["limit"]=p.Limit;
                v.Numbers["effective_from"]=p.StartMonth;
                v.Numbers["valid_until"]=p.EndMonth;
                v.Refs.Add(report.Id);
                civil.Signals.Add(new Signal{Topic=LevyOffice.Topic,Sender=sender,Recipient=recipient,Values=v,Lag=1});
            }
        }

        private static Observation LocalMail(WorldState closed,string region,string from,string topic,int day)
        {
            string key=Key("stat",Number(closed.Month),from,"region:"+region,topic,"");
            if(closed.Month==0 || !closed.SignalPools.TryGetValue(key,out var note) ||
               note.Id!=key || note.BatchId!=closed.Batches[closed.Month].Id || !LevyOffice.Delivered(note,day))
                return null;
            return note;
        }

        private void PlanAdministrationDay(int day,WorldState closed,DomainState plan)
        {
            int month=BusinessMonthForDay(day);
            var prior=closed.Domains[DayFrame];
            var batch=closed.Month==0?null:closed.Batches[closed.Month];
            var held=ReadArrivalOfficeBookings(closed).Where(b=>b.DueMonth==month)
                .Select(b=>b.Request.Region).Concat(ReadDailyArrivalOfficeQueue(closed,month)
                    .Select(c=>c.Record.S("region"))).ToLookup(id=>id,StringComparer.Ordinal);
            bool specialists=CompositionEnabled && (!options.Parameters.TryGetValue("economy",out var economy) ||
                economy.N("clerical_collection_enabled",1)!=0);
            foreach(string id in opening.Regions.Keys)
            {
                var j=closed.Jurisdictions[id];
                var account=closed.Accounts[id];
                var desk=plan.Row(LevyDesk+id);
                var local=plan.Rows["local/"+id];
                var n=desk.Numbers;
                n["day"]=day;
                n["period"]=month;
                n["debited_before"]=account.TaxRemitted;
                long Used(SortedDictionary<string,long> hours) => hours!=null && hours.TryGetValue(id,out var x)?x:0;
                LevyOffice.Staff(desk,local,account,OfficeCapacity(closed,id,account.QualifiedServiceWorkers),
                    Used(batch?.OfficeHoursUsed),Used(batch?.EconomyOfficeHoursUsed),
                    Used(batch?.ClericalHoursUsed)+Used(batch?.EconomyClericalHoursUsed),held[id].Count(),specialists);
                var order=LocalMail(closed,id,"polity:"+j.Collector,LevyOffice.Topic,day);
                var report=LocalMail(closed,id,"region:"+id,"regional_return",day);
                if(order==null){desk.Text["status"]="awaiting_order";continue;}
                desk.Text["order"]=order.Id;
                n["limit"]=order.Values.N("limit");
                n["received_day"]=order.Values.N("post_received_day");
                if(!LevyOffice.Authorized(order,j,day) || !closed.Policies.Any(p=>p.Region==id &&
                    p.Kind=="tax" && p.Purpose=="civil_levy" && p.StartMonth==month && p.EndMonth==month &&
                    p.Polity==j.Collector && p.Limit==n["limit"] && p.Basis==order.Values.S("basis")))
                {desk.Text["status"]="authority_lapsed";continue;}
                if(report==null || !LevyOffice.Filed(report,order)){desk.Text["status"]="awaiting_return";continue;}
                long assessed=checked(report.Values.N("arrears")+report.Values.N("tax_remitted"));
                if(!closed.Domains["economy"].Rows.TryGetValue("tax/"+id,out var register) ||
                   register.N("assessed")!=assessed || register.N("remitted")!=report.Values.N("tax_remitted"))
                {desk.Text["status"]="disputed_return";continue;}
                desk.Text["return"]=report.Id;
                n["opening_due"]=Math.Max(0,assessed-account.TaxRemitted);
                n["target"]=Math.Min(n["limit"],n["opening_due"]);
                prior.Rows.TryGetValue(LevyDesk+id,out var old);
                bool same=old?.S("order")==order.Id && old.S("return")==report.Id;
                foreach(string key in new[]{"verified","served","worked_seconds","review_day","service_day"})
                    n[key]=same?old.N(key):0;
                // A review cannot be served after the mandate expires.
                // Only yesterday's unserved verifications can still be used.
                if(day%30!=0){LevyOffice.Schedule(desk,day,WorkLength);continue;}
                long pending=n["verified"]-n["served"], offered=Math.Min(pending,n["general"]+n["clerical"]);
                long accepted=0,age=day-n["review_day"];
                while(accepted<offered && TakeDesk(day,closed,plan,id,"service",order.Id,pending-accepted+age))
                    accepted++;
                if(accepted==0){desk.Text["status"]="period_close";continue;}
                LevyOffice.Schedule(desk,day,WorkLength,accepted);
            }
        }

        private static long LevyShifts(Record desk) => desk.N("review_today")+desk.N("service_today");

        // Publish only completed sessions. The detached prefix is replayed
        // on a partial-day restore and folded into the day frame at P2.
        private void ScheduleAdministration(DomainState plan,Action<int,int,string,Action> at)
        {
            var signed=new DomainState();
            foreach(var p in WithPrefix(plan,LevyDesk))
                if(LevyShifts(p.Value)>0)
                {
                    var receipt=EnvironmentRules.CloneRecord(p.Value);
                    receipt.Text["status"]="signed";
                    receipt.Numbers["signed_at"]=CloseAt(receipt.N("day")-1)+WorkClose;
                    signed.Rows.Add(p.Key,receipt);
                }
            if(signed.Rows.Count>0)
                at(WorkClose,5,"administration/receipt",()=>state.Domains.Add(LevyPulse,signed));
        }

        private void ReadAdministrationTime(DomainState view)
        {
            var prior=LatestClose.Domains[DayFrame];
            foreach(string id in opening.Regions.Keys)
            {
                string key=LevyDesk+id;
                if(secondInDay<Morning)
                {
                    if(prior.Rows.TryGetValue(key,out var last))view.Rows[key]=EnvironmentRules.CloneRecord(last);
                    continue;
                }
                var task=reservedDay.Rows[key];
                bool finished=secondInDay>=WorkClose;
                var desk=view.Rows[key]=EnvironmentRules.CloneRecord(finished && LevyShifts(task)>0?
                    state.Domains[LevyPulse].Rows[key]:task);
                if(LevyShifts(task)==0)continue;
                var n=desk.Numbers;
                long elapsed=ProductiveSeconds(secondInDay);
                n["elapsed"]=elapsed;
                n["remaining"]=WorkLength-elapsed;
                n["person_seconds_today"]=checked(LevyShifts(task)*elapsed);
                if(finished)continue;
                foreach(string field in new[]{"review","service","clerical"})
                {
                    n["reserved_"+field]=task.N(field+"_today");
                    n[field+"_today"]=0;
                }
                var old=prior.Rows[key];
                foreach(string field in new[]{"verified","served","worked_seconds","review_day","service_day"})
                    n[field]=old.S("order")==task.S("order")?old.N(field):0;
                if(secondInDay>=Noon && secondInDay<Afternoon)desk.Text["status"]="recess";
            }
        }

        // Constrain both Economy.Fiscal and World's independent clearing
        // limit. The original authorization stays intact in the post archive.
        private List<Policy> EffectiveLevyOrders(List<Policy> current,WorldState draft,int month)
        {
            var valid=new List<Policy>();
            foreach(var policy in current)
            {
                if(policy.Kind!="tax"){valid.Add(policy);continue;}
                var desk=reservedDay.Rows[LevyDesk+policy.Region];
                if(policy.Purpose!="civil_levy" || desk.N("served")==0 ||
                   !state.SignalPools.TryGetValue(desk.S("order"),out var order) ||
                   !LevyOffice.Authorized(order,draft.Jurisdictions[policy.Region],checked(month*30)) ||
                   order.Values.S("basis")!=policy.Basis || order.Values.S("collector")!=policy.Polity ||
                   order.Values.N("limit")!=policy.Limit)continue;
                var authorized=WorldSave.Copy(policy);
                authorized.Limit=Math.Min(policy.Limit,desk.N("served"));
                authorized.Basis=order.Id;
                valid.Add(authorized);
            }
            return valid;
        }

        private void CloseAdministration(int day,DomainState frame)
        {
            state.Domains.TryGetValue(LevyPulse,out var pulse);
            state.Domains.Remove(LevyPulse);
            var batch=day%30==0?state.Batches[day/30]:null;
            var archive=new List<Fact>();
            foreach(string id in opening.Regions.Keys)
            {
                string key=LevyDesk+id;
                var desk=frame.Rows[key];
                if(LevyShifts(desk)>0)
                {
                    if(pulse==null || !pulse.Rows.TryGetValue(key,out var signed))
                        throw new InvalidOperationException("Unposted levy shift");
                    frame.Rows[key]=desk=batch==null?signed:EnvironmentRules.CloneRecord(signed);
                }
                if(batch==null)continue;
                long paid=state.Accounts[id].TaxRemitted-desk.N("debited_before");
                var tax=state.Domains["economy"].Rows.TryGetValue("tax/"+id,out var ledger)?ledger:null;
                desk.Numbers["debited"]=paid;
                desk.Numbers["unserved"]=desk.N("limit")-desk.N("served");
                desk.Numbers["unpaid"]=desk.N("served")-paid;
                desk.Numbers["outstanding"]=Math.Max(0,(tax?.N("assessed")??0)-state.Accounts[id].TaxRemitted);
                var bills=batch.PostedFlows.Select(k=>state.FlowPools[k]).Where(f=>f.Kind=="tax" && f.Origin==id).ToArray();
                if(paid<0 || paid>desk.N("served") || bills.Sum(f=>f.Silver)!=paid ||
                   bills.Any(f=>f.Basis!=desk.S("order") || f.StartMonth!=batch.Month))
                    throw new InvalidOperationException("Levy dispatch differs from the authorized docket");
                desk.Refs.AddRange(bills.Select(b=>b.Id));
                if(desk.S("order").Length==0)
                {
                    // Audit the issuer's lapsed authority without delivering
                    // the suppressed or still travelling letter to the office.
                    foreach(var p in state.Policies.Where(p=>p.Kind=="tax" && p.Purpose=="civil_levy" &&
                        p.Region==id && p.EndMonth==batch.Month))
                    {
                        string keyId=Key("stat",Number(batch.Month-1),"polity:"+p.Polity,"region:"+id,LevyOffice.Topic,"");
                        var expired=state.SignalPools[keyId];
                        var lapse=new Fact{Topic="levy_order_lapsed",Subject=id,Basis=keyId};
                        lapse.Numbers["period"]=batch.Month;
                        lapse.Numbers["limit"]=lapse.Numbers["unserved"]=p.Limit;
                        lapse.Numbers["debited"]=lapse.Numbers["unpaid"]=0;
                        lapse.Text["status"]=expired.Status=="received"?"unread_at_cut":expired.Status;
                        archive.Add(lapse);
                    }
                    continue;
                }
                if(!LevyOffice.Authorized(state.SignalPools[desk.S("order")],state.Jurisdictions[id],day))
                    desk.Text["status"]="authority_lapsed";
                else if(desk.S("return").Length!=0)
                    desk.Text["status"]=paid==desk.N("limit")?"remitted":paid<desk.N("served")?"short_payment":"expired";
                var fact=new Fact{Topic="levy_period_closed",Subject=id,Basis=desk.S("order")};
                foreach(var pair in desk.Numbers)fact.Numbers.Add(pair.Key,pair.Value);
                foreach(var pair in desk.Text)fact.Text.Add(pair.Key,pair.Value);
                fact.Refs.AddRange(desk.Refs);
                archive.Add(fact);
            }
            if(batch!=null)batch.Facts.Add("administration",archive);
        }

        private void ValidateAdministration(DomainState frame)
        {
            if(state.Day==0)return;
            foreach(string id in opening.Regions.Keys)
            {
                if(!frame.Rows.TryGetValue(LevyDesk+id,out var row) || row.N("day")!=state.Day ||
                   row.N("period")!=BusinessMonthForDay(state.Day) || row.N("served")<row.N("debited") ||
                   row.N("debited")<0 || row.N("verified")<row.N("served") || row.N("verified")>row.N("target") ||
                   row.N("target")>row.N("limit") || LevyShifts(row)>row.N("free") ||
                   row.N("signed_at")!=(LevyShifts(row)==0?0:CloseAt(state.Day-1)+WorkClose) ||
                   row.N("worked_seconds")!=checked((row.N("verified")+row.N("served"))*WorkLength) ||
                   (row.N("verified")>0 && (!state.SignalPools.TryGetValue(row.S("order"),out var order) ||
                    order.Recipient!="region:"+id || order.Topic!=LevyOffice.Topic || !LevyOffice.Delivered(order,state.Day) ||
                    !state.SignalPools.TryGetValue(row.S("return"),out var report) || !LevyOffice.Filed(report,order) ||
                    !LevyOffice.Delivered(report,state.Day))))
                    throw new InvalidDataException("Invalid levy receipt for "+id);
            }
        }
    }
}
