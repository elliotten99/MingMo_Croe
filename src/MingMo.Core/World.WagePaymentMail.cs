using System;
using System.Collections.Generic;
using MingMo.Core.People.Livelihood;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private bool UsesDailyWagePayment => UsesDailyArrivalReview && WorkerGroupDelivery &&
            options.Parameters["earned_livelihood"].N("worker_payment_day_delivery_enabled",1)==1;

        private static bool IsDailyWagePayment(Observation mail) =>
            mail.Topic==WagePaymentNotice.Topic && mail.Values.N(DailyStatusSent)>0;

        private static string WagePaymentMailId(Fact pay) => Key(WagePaymentNotice.Topic,pay.Basis);

        private void PublishDailyWagePayments(WorldState draft,Batch batch)
        {
            if(!UsesDailyWagePayment || !batch.Facts.TryGetValue("settlement",out var settlements))return;
            foreach(var pay in settlements)
            {
                if(pay.Topic!="private_wage_settled" || pay.N("paid_silver")<=0 ||
                   !draft.Accounts.TryGetValue(pay.S("recipient"),out var holder))continue;
                var mail=WagePaymentNotice.Create(batch,holder,pay);
                if(mail==null || WorkerGroupLocation(holder.Id)!=pay.Subject ||
                   mail.Sender!="region:"+pay.Subject || mail.Recipient!=WorkerFoodInbox(pay.Subject))
                    throw new InvalidOperationException("The paid wage notice lacks its actual local beneficiary.");
                int due=checked(batch.CutoffExclusive+LocalHandoverDays);
                mail.Values.Numbers[DailyStatusSent]=batch.CutoffExclusive;
                mail.Values.Numbers[DailyStatusDue]=due;
                string id=WagePaymentMailId(pay);
                draft.SignalPools.Add(id,new Observation{Id=id,Topic=WagePaymentNotice.Topic,
                    Source=mail.Sender,Recipient=mail.Recipient,BatchId=batch.Id,SourceMonth=batch.Month,
                    DueMonth=BusinessMonthForDay(due),Status="pending",Values=mail.Values});
            }
        }

        private void StageDailyWagePaymentMail(int day,WorldState authority,ref List<Observation> updates)
        {
            if(!UsesDailyWagePayment || !state.Batches.TryGetValue(state.Month,out var paid) ||
               day!=checked(paid.CutoffExclusive+LocalHandoverDays) ||
               !paid.Facts.TryGetValue("settlement",out var settlements))return;
            foreach(var pay in settlements)
            {
                if(pay.Topic!="private_wage_settled" || pay.N("paid_silver")<=0 ||
                   !state.SignalPools.TryGetValue(WagePaymentMailId(pay),out var pending) ||
                   pending.Status!="pending" || !IsDailyWagePayment(pending) ||
                   pending.BatchId!=paid.Id || pending.Values.N(DailyStatusDue)!=day)continue;
                if(!authority.Accounts.TryGetValue(pay.S("recipient"),out var holder) ||
                   holder.Id!=WageHolder(pay.Subject) || holder.Location!=pay.Subject ||
                   pending.Recipient!=WorkerFoodInbox(pay.Subject))
                    throw new InvalidOperationException("A wage notice cannot be delivered to a different holder.");
                var reached=WorldSave.Copy(pending);
                ReachDailyEnvelope(reached,day);
                (updates??=new List<Observation>()).Add(reached);
            }
        }
    }
}
