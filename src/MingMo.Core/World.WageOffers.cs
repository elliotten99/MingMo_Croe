using System;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // The producer can use its own closed order, never the workers'
        // private spending target, wallet, or undelivered application.
        private Fact PreviousSpinningOrder(string site)
        {
            if(state.Month<=0 || !state.Batches.TryGetValue(state.Month,out var batch) ||
               !batch.Facts.TryGetValue("settlement",out var entries))return null;
            return entries.SingleOrDefault(f=>f.Topic=="production_choice" && f.Subject==site &&
                f.N("as_of")==state.Month && f.N("unit_wage")>0 &&
                f.Basis=="regional-accounts/"+site+"/"+Number(state.Month));
        }

        private void RecordSpinningOrder(WageReservation job)
        {
            var order=job.Choice;
            var reply=job.Refusal??job.Response;
            order.Numbers["unit_wage"]=job.UnitWage;
            order.Text["group_response"]=job.Refusal!=null?"below_floor":job.Response!=null?"accepted":"unheard";
            if(reply!=null)order.Refs.Add(reply.Id);
            var previous=PreviousSpinningOrder(job.Region);
            var post=PostedShift(job.Region,job.Month,job.Month*30);
            // Explain the frozen quote from the same prior order. Never
            // substitute the employer's later cash balance for the opening.
            var target=Piecework.Target(previous);
            order.Text["rate_reason"]=options.Parameters["private_employment"].Numbers.ContainsKey("controlled_piece_rate")
                ? "controlled" : job.UnitWage<target.Rate?"cash_limit":target.Reason;
            order.Numbers["posted_day"]=post.N(DailyStatusSent);
            order.Numbers["posted_units"]=post.N("hours");
            if(previous!=null && order.S("rate_reason")!="controlled")
            {
                order.Refs.Add(previous.Basis);
                order.Numbers["prior_unit_wage"]=previous.N("unit_wage");
                order.Numbers["prior_hired"]=previous.N("hire_units");
                order.Numbers["prior_capacity"]=previous.N("additional_capacity");
            }
        }

        // Only a live market letter addressed to this holder and readable
        // by today's decision may affect the group's answer.
        private static Observation KnownWorkerPrice(WorldState closed,string rid,int day)
        {
            string holder=WageHolder(rid), inbox="group:"+holder, seller="region:"+rid;
            if(day!=closed.Day+1 || !closed.Known.TryGetValue(Key(inbox,"worker_food_offer",seller,""),out var note) ||
               note.Topic!="worker_food_offer" || note.Source!=seller || note.Recipient!=inbox ||
               note.Status!="received" || !IsPost(note) || !PostCurrent(note,day) ||
               !closed.SignalPools.TryGetValue(note.Id,out var sent) || WorldSave.Digest(sent)!=WorldSave.Digest(note) ||
               !closed.Batches.TryGetValue(note.SourceMonth,out var batch) || note.BatchId!=batch.Id ||
               !batch.Facts.TryGetValue("economy",out var records))return null;
            var terms=note.Values;
            long price=terms.N("unit_price"), received=terms.N("post_received_day");
            if(price<=0 || terms.S("buyer")!=holder || terms.S("seller")!=rid || terms.N("grain")<=0 ||
               terms.N("as_of")!=note.SourceMonth || terms.N("valid_until")<BusinessMonthForDay(day) ||
               terms.N("post_sent_day")!=batch.CutoffExclusive || received<=batch.CutoffExclusive ||
               received>=day || terms.N("post_readable_day")!=received+1 || terms.Refs.Count!=1)return null;
            return records.Any(f=>f.Topic==note.Topic && f.Subject==rid && f.Basis==terms.Refs[0] &&
                f.S("buyer")==holder && f.S("seller")==rid && f.N("unit_price")==price &&
                f.N("grain")==terms.N("grain") && f.N("valid_until")==terms.N("valid_until"))?note:null;
        }

        // A beneficiary is a selected share, so the remaining ticket
        // cannot borrow that share's experience. Only a whole-ticket prior
        // installment paid in person at this site can guide a new trial.
        private long TicketWageReference(Record application)
        {
            string ticket=application.S("ticket"), site=application.S("region");
            if(state.Month==0 || !state.FlowPools.TryGetValue(ticket,out var journey) ||
               journey.People!=application.N("people") || journey.Destination!=site ||
               !state.Batches[state.Month].Facts.TryGetValue("settlement",out var entries))return 0;
            var paid=entries.SingleOrDefault(f=>f.Topic=="employment_installment" && f.Subject==site &&
                f.S("ticket")==ticket && f.S("knowledge")=="received_in_person" && f.N("installment")==1);
            if(paid==null || !state.Accounts.TryGetValue(paid.S("recipient"),out var wallet) ||
               wallet.S("received_in_person")!=paid.Basis || wallet.S("agreement")!=paid.S("business_key") ||
               wallet.S("ticket")!=ticket || wallet.N("beneficiary_count")!=journey.People ||
               !WageGroupCustody.Matches(journey.People,paid.N("unit_wage"),paid.N("received_silver")))return 0;
            application.Refs.Add(paid.Basis);
            application.Numbers["prior_unit_wage"]=paid.N("unit_wage");
            return paid.N("unit_wage");
        }

        private Record GroupWageBasis(string rid,int day)
        {
            var basis=new Record();
            var food=KnownWorkerPrice(state,rid,day);
            if(food!=null)
            {
                basis.Numbers["food_price"]=food.Values.N("unit_price");
                basis.Refs.Add(food.Id);
            }
            var wallet=state.Accounts[WageHolder(rid)];
            if(wallet.N("last_wage_month")==state.Month && state.Month>0 &&
               state.Batches[state.Month].Facts.TryGetValue("settlement",out var entries))
            {
                var pay=entries.SingleOrDefault(p=>p.Topic=="private_wage_settled" && p.Subject==rid &&
                    p.Basis==wallet.S("last_wage_basis"));
                var holding=WageGroupCustody.ReadHolding(rid,state.Month+1,state.Accounts[rid],wallet,true);
                if(pay!=null && holding.PresentPaidWorkers>0 &&
                   ReceivedWages(holding,pay,DailyStatusPoint(state.Day,ClosedDayReference()),day)!=null)
                {
                    basis.Numbers["paid_rate"]=holding.UnitWage;
                    basis.Refs.Add(WagePaymentMailId(pay));
                }
            }
            basis.Numbers["floor"]=Piecework.Floor(basis.N("paid_rate"),basis.N("food_price"));
            return basis;
        }
    }
}
