using System;
using System.Linq;
using MingMo.Core.People.Livelihood;
using MingMo.Core.People.Nature;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // An offer can only draw from the assigned nonfarm pool intersected
        // with willingness for this task. Neither a population estimate nor
        // a prior wage receipt is an additional worker.
        private static long ReadWillingShift(WageReservation job)
        {
            // No independent proof yet places a returning paid subset inside
            // this shift's free workforce. Only demonstrated trial capacity clears.
            job.Allocation=ShiftLaborAllocation.Read(job.Region,job.Month,job.NonfarmWorkers,
                job.Labor,job.AcceptedLimit);
            return job.Allocation.Total;
        }

        private static string WorkCohortId(Fact pay) =>
            Key("paid-cohort",pay.S("recipient"),pay.Basis,pay.S("labor_basis"));

        // This shift has one worker per unit of spinning. Record the bounded
        // intersection on its original posting, never as a second census.
        private static void BindPaidWork(WageReservation job,Fact reserved,Fact paid)
        {
            var pool=job.Allocation.ProjectPaid(paid);
            var workers=pool.Slices.Where(s=>s.Labels.TryGetValue("pay_basis",out string basis) &&
                basis==paid.Basis && s.Labels["work"]=="paid" && s.Labels["task"]==WageTask).ToArray();
            long count=workers.Sum(s=>s.People);
            if(count!=job.WorkedUnits || pool.Slices.Sum(s=>s.People)!=job.NonfarmWorkers ||
               workers.Any(s=>s.Labels["qualification"]!="qualification_unknown"))
                throw new InvalidOperationException("Spinning settlement changed worker coverage or invented a qualification.");

            var bounds=job.Allocation.ForWorked(count);
            paid.Text["allocation_identity"]=job.Allocation.IdentityFor(count);
            paid.Text["labor_basis"]=pool.CensusOrFlow;
            paid.Text["work_cohort"]=WorkCohortId(paid);
            paid.Text["qualification"]="qualification_unknown";
            paid.Numbers["cohort_workers"]=count;
            paid.Numbers["trial_min"]=bounds.TrialMin;
            paid.Numbers["trial_max"]=bounds.TrialMax;
            paid.Numbers["renewal_min"]=bounds.RenewalMin;
            paid.Numbers["renewal_max"]=bounds.RenewalMax;
            if(!WageWorkEvidence.ValidateExecution(job.Offer,job.Labor,reserved,paid,job.Response,
                    job.Allocation,job.AvailableFiber,job.UsableFrames))
                throw new InvalidOperationException("Paid group does not reconcile to the funded offer and completed work.");
        }

        // Do not route the omniscient settlement journal to the renewal rule.
        // A posted shift and the money still exist even if its confirmation
        // is pending or withheld. The holder retains its independent trial.
        private bool KnowsWageForRenewal(MonthInput input,Fact pay)
        {
            if(pay.S("work_cohort")!=WorkCohortId(pay))return false;
            var holding=WageGroupCustody.ReadHolding(pay.Subject,input.Month,input.Accounts[pay.Subject],
                input.Accounts[WageHolder(pay.Subject)],UsesDailyWagePayment);
            if(holding.PayBasis!=pay.Basis)return false;
            return ReceivedWages(holding,pay,DailyStatusPoint(state.Day,ClosedDayReference()),input.Day)!=null;
        }

        private void BindPriorWorkEvidence(MonthInput input,DomainPlan natural)
        {
            if(!UsesDailyWagePayment || state.Month==0 ||
               !state.Batches[state.Month].Facts.TryGetValue("settlement",out var entries))return;
            var posted=entries.Where(f=>f.Topic=="private_wage_settled").ToArray();
            if(posted.Length==0)return;
            var choices=natural.Facts.Where(f=>f.Topic=="private_wage_labor_available")
                .ToDictionary(f=>f.Subject,StringComparer.Ordinal);
            foreach(var pay in posted)
            {
                var choice=choices[pay.Subject];
                choice.Text["prior_shift"]=pay.S("labor_basis");
                choice.Numbers["prior_shift_workers"]=pay.N("cohort_workers");
                choice.Numbers["read_day"]=state.Day;
                if(!KnowsWageForRenewal(input,pay))
                {
                    if(choice.N("source_paid_silver")!=0 || choice.N("renewal_willing_lower_bound")!=0 ||
                       choice.Refs.Contains(pay.Basis))
                        throw new InvalidOperationException("Undelivered pay cannot support renewal.");
                    continue;
                }
                if(!choice.Refs.Contains(pay.Basis) || choice.N("source_worked_hours")!=pay.N("cohort_workers") ||
                   choice.N("source_paid_silver")!=pay.N("paid_silver") ||
                   choice.N("prior_rate/"+pay.Basis,1)!=pay.N("unit_wage"))
                    throw new InvalidOperationException("Work choice lost the paid group it relied on.");
                choice.Text["prior_work_cohort"]=pay.S("work_cohort");
                choice.Text["payment_receipt"]=WagePaymentMailId(pay);
            }
        }
    }
}
