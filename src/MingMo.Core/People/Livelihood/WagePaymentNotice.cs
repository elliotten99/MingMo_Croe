using System;
using System.Linq;
using MingMo.Core.People.Decisions;

namespace MingMo.Core.People.Livelihood
{
    public static class WagePaymentNotice
    {
        public const string Topic = "wage_group_pay_received";

        // The payment exists in the original settlement journal. The World
        // writer separately owns scheduling, delivery, and the wallet balance.
        public static Signal Create(Batch paid, Account wallet, Fact payment)
        {
            if (!IsPayment(paid, wallet, payment) ||
                wallet.S("last_wage_basis") != payment.Basis ||
                wallet.N("last_wage_month") != paid.Month ||
                wallet.N("last_wage_hours") != payment.N("worked_hours"))
                return null;

            var values = new Record();
            values.Text["observation_key"] = payment.Basis;
            values.Text["region"] = payment.Subject;
            values.Text["holder"] = wallet.Id;
            values.Numbers["as_of"] = paid.Month;
            values.Numbers["worked_hours"] = payment.N("worked_hours");
            values.Numbers["paid_silver"] = payment.N("paid_silver");
            if (wallet.Numbers.ContainsKey(WageGroupCustody.Rate))
                values.Numbers["unit_wage"] = payment.N("unit_wage");
            if (WageWorkEvidence.Tagged(payment))
            {
                values.Text["work_cohort"] = payment.S("work_cohort");
                values.Text["labor_basis"] = payment.S("labor_basis");
                values.Numbers["cohort_workers"] = payment.N("cohort_workers");
            }
            values.Refs.Add(payment.Basis);
            return new Signal { Topic = Topic, Sender = "region:" + payment.Subject,
                Recipient = "group:" + wallet.Id, Lag = 1, Values = values };
        }

        // This is knowledge of a particular payment, not new spending power.
        // The consuming action still checks today's actual spendable balance.
        public static CommittedDecisionNotice Read(WorldState committed, WageHolding holding, string receiptId,
            DecisionReadPoint reached, DecisionReadPoint cut, int throughDay)
        {
            if (committed == null || holding == null || string.IsNullOrEmpty(receiptId) ||
                !ValidReadPoint(committed, reached, cut, throughDay) ||
                !committed.Accounts.TryGetValue(holding.Holder, out var wallet) ||
                wallet.S("last_wage_basis") != holding.PayBasis || wallet.N("last_wage_month") != holding.PayMonth ||
                wallet.N("last_wage_hours") != holding.PaidHours ||
                !committed.SignalPools.TryGetValue(receiptId, out var delivery) || delivery.Id != receiptId ||
                delivery.Topic != Topic || delivery.Status != "received" ||
                delivery.Recipient != holding.Address || delivery.Source != "region:" + holding.Region ||
                delivery.SourceMonth != holding.PayMonth ||
                !committed.Batches.TryGetValue(delivery.SourceMonth, out var paid) || paid.Id != delivery.BatchId ||
                !FindPayment(paid, holding.PayBasis, out var payment) || !IsPayment(paid, wallet, payment))
                return null;

            var data = delivery.Values;
            if (data == null || data.S("observation_key") != payment.Basis ||
                data.S("region") != holding.Region || data.S("holder") != holding.Holder ||
                data.N("as_of") != paid.Month || data.N("worked_hours") != holding.PaidHours ||
                data.N("paid_silver") != payment.N("paid_silver") || data.N("unit_wage", 1) != holding.UnitWage ||
                payment.N("unit_wage") != holding.UnitWage ||
                WageWorkEvidence.Tagged(data) != WageWorkEvidence.Tagged(payment) ||
                data.S("work_cohort") != payment.S("work_cohort") ||
                data.S("labor_basis") != payment.S("labor_basis") ||
                data.N("cohort_workers") != payment.N("cohort_workers") ||
                data.Refs.Count != 1 || data.Refs[0] != payment.Basis ||
                data.N("sent_day") != paid.CutoffExclusive ||
                data.N("due_day") <= paid.CutoffExclusive || data.N("due_day") > reached.Day ||
                data.N("received_day") != reached.Day || data.S("received_commit") != reached.CommitId ||
                delivery.ReceivedMonth != (reached.Day - 1) / 30 + 1 ||
                delivery.DueMonth != (data.N("due_day") - 1) / 30 + 1)
                return null;

            return new CommittedDecisionNotice(reached, new DecisionNotice
            {
                Id = receiptId, Topic = Topic, Status = "received", Source = delivery.Source,
                Recipient = delivery.Recipient, SubjectId = holding.Holder, ReferenceId = payment.Basis,
                Response = "paid", SentDay = paid.CutoffExclusive, ReceivedDay = reached.Day, ThroughDay = throughDay
            });
        }

        private static bool ValidReadPoint(WorldState committed, DecisionReadPoint reached,
            DecisionReadPoint cut, int throughDay)
        {
            if (reached == null || cut == null || reached.WorldKey != cut.WorldKey ||
                reached.Phase != DecisionReadPhase.DayClosed || cut.Phase != DecisionReadPhase.DayClosed ||
                cut.Day != committed.Day || throughDay < cut.Day)
                return false;

            return reached.Day == cut.Day ? reached.Same(cut) :
                reached.Day < cut.Day && reached.Version < cut.Version;
        }

        private static bool FindPayment(Batch batch, string basis, out Fact payment)
        {
            payment = null;
            if (string.IsNullOrEmpty(basis) || !batch.Facts.TryGetValue("settlement", out var rows))
                return false;
            var matches = rows.Where(f => f.Topic == "private_wage_settled" && f.Basis == basis).Take(2).ToArray();
            if (matches.Length != 1) return false;
            payment = matches[0];
            return true;
        }

        private static bool IsPayment(Batch batch, Account wallet, Fact row)
        {
            if (batch == null || wallet == null || row == null || batch.Month <= 0 ||
                batch.CutoffExclusive != 30L * batch.Month || string.IsNullOrWhiteSpace(batch.Id) ||
                !FindPayment(batch, row.Basis, out var original) || !ReferenceEquals(original, row) ||
                string.IsNullOrEmpty(row.Subject) || wallet.Location != row.Subject || wallet.People != 0 ||
                wallet.Id != WageGroupCustody.HolderId(row.Subject) || row.S("recipient") != wallet.Id ||
                row.S("employer") != row.Subject || row.S("worker_group") != WageLivelihoodRules.Group ||
                row.S("task") != WageLivelihoodRules.Task || row.N("as_of") != batch.Month || row.N("unit_wage") <= 0)
                return false;

            long hours = row.N("worked_hours");
            if (!WageWorkEvidence.ValidCohort(row) || !WageGroupCustody.Anchored(wallet, row) || row.N("fiber_used") != hours ||
                row.N("output_units") != hours)
                return false;

            const string fundingPrefix = "funding/";
            long remaining = row.N("paid_silver");
            foreach (var part in row.Numbers.Where(n => n.Key.StartsWith(fundingPrefix, StringComparison.Ordinal)))
            {
                string source = part.Key.Substring(fundingPrefix.Length);
                if (source.Length == 0 || !row.Refs.Contains(source) || part.Value <= 0 || part.Value > remaining)
                    return false;
                remaining -= part.Value;
            }
            return remaining == 0;
        }
    }
}
