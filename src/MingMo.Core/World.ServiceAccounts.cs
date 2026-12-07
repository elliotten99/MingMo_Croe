using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private bool CanRenew(ProvisionOrder p,int month)
        {
            if(string.IsNullOrEmpty(p.RenewalOf))return true;
            if(!state.ServiceAccounts.TryGetValue(p.RenewalOf,out var old)||old.RenewedBy!=""||
                old.RenewalDueMonth!=month||old.Region!=p.Region||old.Target!=p.Target||
                old.Polity!=p.Polity||old.Posture!=p.Posture)return false;
            string cabinet="polity:"+p.Polity;
            var note=Received(Key("stat",Number(old.StartMonth),cabinet,cabinet,"muster_ready",old.Id),
                "muster_ready",cabinet,month);
            return note!=null&&note.Values.Refs.Contains(old.Id);
        }

        private static ServiceAccount OpenService(WorldState draft,Batch batch,ProvisionSettlement paid,FlowPool access)
        {
            int first=access?.DueMonth??checked(batch.Month+1);
            int through=checked(first+paid.TermMonths-1);
            var term=new ServiceAccount{Id=paid.Id,Region=paid.Region,Polity=paid.Polity,Target=paid.Target,Posture=paid.Posture,
                StartMonth=batch.Month,FirstWorkMonth=first,ArrivedMonth=access==null?batch.Month:0,
                TransitPool=access?.Id??"",ThroughMonth=through,RenewalDueMonth=paid.PledgeRenewal?through:0,
                RenewalOf=paid.RenewalOf,FundedGrain=paid.Grain,FundedSilver=paid.Silver};
            draft.ServiceAccounts.Add(term.Id,term);
            if(!string.IsNullOrEmpty(term.RenewalOf))draft.ServiceAccounts[term.RenewalOf].RenewedBy=term.Id;
            return term;
        }

        private static long ServiceDue(ServiceAccount s,int month)
        {
            int age=month-s.FirstWorkMonth+1, length=s.ThroughMonth-s.FirstWorkMonth+1;
            if(age<=0||age>length)return 0;
            long total=Math.Min(s.FundedGrain,s.FundedSilver);
            return total/length+(age<=total%length?1:0);
        }

        private static void RequestServiceWorkers(WorldState draft,int month)
        {
            foreach(var a in draft.Accounts.Values)a.ServiceLaborDue=0;
            foreach(var s in draft.ServiceAccounts.Values)
            {
                var local=draft.Accounts[s.Region];
                local.ServiceLaborDue=checked(local.ServiceLaborDue+ServiceDue(s,month));
            }
        }

        private void CloseServicePeriod(WorldState draft,Batch batch)
        {
            var remaining=draft.Accounts.ToDictionary(x=>x.Key,x=>x.Value.ServiceWorkers,StringComparer.Ordinal);
            foreach(var s in draft.ServiceAccounts.Values.Where(x=>x.StartMonth<batch.Month&&x.ThroughMonth>=batch.Month)
                     .OrderBy(x=>x.ThroughMonth).ThenBy(x=>x.StartMonth).ThenBy(x=>x.Id,StringComparer.Ordinal))
            {
                long due=ServiceDue(s,batch.Month),worked=Math.Min(remaining[s.Region],due);
                if(due>0&&s.ArrivedMonth==0)throw new InvalidOperationException("Service access has not arrived");
                remaining[s.Region]-=worked;
                s.ScheduledWork=checked(s.ScheduledWork+due);s.Worked=checked(s.Worked+worked);
                s.Unstaffed=checked(s.Unstaffed+due-worked);
                if(worked>0)
                {
                    batch.ServiceWorked.Add(s.Id,worked);ServiceReport(draft,batch,s,"service_performed","worked",worked);
                }
                if(worked<due)ServiceReport(draft,batch,s,"service_suspended","insufficient_available_workers",due-worked);
                if(s.ThroughMonth!=batch.Month)continue;
                s.Status="completed";
                if(s.RenewalDueMonth==0)continue;
                long paid=0;
                if(s.RenewedBy!="")
                {
                    var next=draft.ServiceAccounts[s.RenewedBy];
                    paid=Math.Min(next.FundedGrain,next.FundedSilver);
                }
                s.UnrenewedUnits=Math.Max(0,Math.Min(s.FundedGrain,s.FundedSilver)-paid);
                s.Status=s.UnrenewedUnits==0?"renewed":paid==0?"renewal_declined":"partly_renewed";
                if(s.UnrenewedUnits>0)ServiceReport(draft,batch,s,"service_suspended","pledged_supply_not_received",s.UnrenewedUnits);
            }
            if(remaining.Values.Any(x=>x!=0))throw new InvalidOperationException("Unassigned funded service person-month");
        }

        private void ServiceReport(WorldState draft,Batch batch,ServiceAccount s,string topic,string reason,long units)
        {
            string observed=topic=="service_support_arrived"||topic=="service_performed"?s.Target:s.Region;
            string source="region:"+observed;var v=new Record();
            v.Text["service_id"]=s.Id;v.Text["polity"]=s.Polity;v.Text["source_region"]=s.Region;v.Text["region"]=s.Target;
            v.Text["target"]=s.Target;v.Text["posture"]=s.Posture;v.Text["reason"]=reason;
            v.Text["observation_key"]=Key(s.Id,reason);v.Numbers["units"]=units;v.Numbers["as_of"]=batch.Month;
            v.Numbers["through_month"]=s.ThroughMonth;v.Numbers["pledged"]=s.RenewalDueMonth>0?1:0;
            v.Numbers["arrived_month"]=s.ArrivedMonth;v.Text["transit_pool"]=s.TransitPool;
            v.Refs.Add(s.Id);if(s.TransitPool!="")v.Refs.Add(s.TransitPool);
            if(s.RenewedBy!="")v.Refs.Add(s.RenewedBy);
            foreach(string recipient in new[]{"region:"+s.Region,"region:"+s.Target,"polity:"+s.Polity}.Distinct(StringComparer.Ordinal))
                AddSignal(draft,batch,new Signal{Topic=topic,Sender=source,Recipient=recipient,Values=v},true,observed);
        }
    }
}
