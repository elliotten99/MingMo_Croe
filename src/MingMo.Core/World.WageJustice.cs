using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // A payroll claim is not a loan. Only a prior local order may unlock
        // this assignment's escrow. A shortfall still needs separate funding.
        private static void ExecuteWageOrders(WorldState draft,Batch batch)
        {
            if(!draft.Domains.TryGetValue("public",out var surface))return;
            foreach(var pair in surface.Rows.Where(p=>p.Key.StartsWith("case/wage/",StringComparison.Ordinal)))
            {
                var row=pair.Value;
                string region=row.S("region"),job=row.S("work");
                if(row.S("kind")!="wage" || row.S("stage")!="authorized" ||
                    row.N("authorized_month")>=batch.Month ||
                    !draft.Jurisdictions.TryGetValue(region,out var jurisdiction) ||
                    row.S("authorized_controller")!=jurisdiction.Controller ||
                    row.N("authorized_month")<jurisdiction.ControllerSince ||
                    !draft.Accounts.TryGetValue(row.S("respondent"),out var employer) ||
                    !draft.Accounts.ContainsKey(row.S("claimant")) ||
                    !draft.Batches.TryGetValue(checked((int)row.N("work_month")),out var source) ||
                    !source.Facts.TryGetValue("settlement",out var records))continue;
                var earned=records.SingleOrDefault(f=>f.Topic=="employment_earned" && f.Subject==region &&
                    f.Basis==job && f.S("employer")==employer.Id && f.S("recipient")==row.S("claimant"));
                if(earned==null)continue;
                string prefix=Key("employment",job)+"/";
                long paid=employer.N(prefix+"settled"),reserve=row.N("reserved_silver");
                long available=Math.Min(reserve-paid-employer.N(prefix+"released"),
                    Math.Min(row.N("enforceable")-(paid-row.N("paid_at_order")),row.N("due")-paid));
                if(available<=0 || employer.S(prefix+"agreement")!=WorldSave.Digest(earned,reserve))continue;
                var receipt=PostInstallment(draft,earned,checked((int)employer.N(prefix+"last")+1),
                    batch.CutoffExclusive,reserve,available);
                receipt.Text["court_order"]=pair.Key;
                receipt.Refs.Add(row.S("petition_id"));
                if(!batch.Facts.TryGetValue("settlement",out var rows))
                    batch.Facts["settlement"]=rows=new List<Fact>();
                rows.Add(receipt);
            }
        }

        internal static bool BindsWageClaim(MonthInput input,Record values)
        {
            string key=Key("employment",values.S("work"))+"/claim/"+Number(values.N("installment"));
            return input.Accounts.TryGetValue(values.S("debtor"),out var payer) &&
                payer.Location==values.S("region") && payer.S(key)==WorldSave.Digest(values);
        }

        private void PublishWageDisputes(WorldState draft,Batch batch)
        {
            ExecuteWageOrders(draft,batch);
            if(!batch.Facts.TryGetValue("settlement",out var records))return;
            foreach(var paid in records.Where(p=>p.Topic=="employment_installment"))
            {
                string job=paid.S("business_key"),region=paid.Subject;
                if(!draft.Accounts.TryGetValue(paid.S("employer"),out var employer) ||
                    !draft.Accounts.TryGetValue(paid.S("recipient"),out var wallet) ||
                    employer.Location!=region || employer.Id==wallet.Id || !opening.Regions.ContainsKey(region))continue;
                string prefix=Key("employment",job)+"/";
                long installment=paid.N("installment"),reserve=paid.N("reserved_silver");
                if(installment<=0 || employer.N(prefix+"last")!=installment ||
                    employer.N(prefix+"settled")!=paid.N("settled_silver") ||
                    paid.N("received_silver")!=paid.N("paid_silver") ||
                    !paid.Refs.Contains(job) || paid.Basis!=Key("employment-installment",job,Number(installment)))continue;
                long month=employer.N(prefix+"claim_month");
                if(month==0)
                {
                    if(paid.N("arrears_silver")<=0 || wallet.Location!=region ||
                        paid.S("knowledge")!="received_in_person" || wallet.S("received_in_person")!=paid.Basis)continue;
                    var earned=records.SingleOrDefault(f=>f.Topic=="employment_earned" && f.Subject==region &&
                        f.Basis==job && f.S("employer")==employer.Id && f.S("recipient")==wallet.Id);
                    if(earned==null || employer.S(prefix+"agreement")!=WorldSave.Digest(earned,reserve))continue;
                    employer.Numbers[prefix+"claim_month"]=month=batch.Month;
                }
                var values=new Record {Text={["region"]=region,["work"]=job,["asset"]="silver",
                    ["debtor"]=employer.Id,["claimant"]=wallet.Id,["observation_key"]="wage/"+job},
                    Numbers={["due"]=paid.N("due_silver"),["settled"]=paid.N("settled_silver"),
                        ["remaining"]=paid.N("arrears_silver"),["as_of"]=batch.Month,
                        ["work_month"]=month,["installment"]=installment,["reserved_silver"]=reserve},
                    Refs={job,paid.Basis}};
                employer.Text[prefix+"claim/"+Number(installment)]=WorldSave.Digest(values);
                // Delivery is delayed exactly like other local petitions.
                AddSignal(draft,batch,new Signal {Sender="region:"+region,Recipient="region:"+region,
                    Topic="wage_dispute",Lag=1,Values=values},true);
            }
        }
    }
}
