using System;
using System.Linq;
using MingMo.Core.People.Livelihood;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // The first call receives the reservation already deducted by the
        // employer. A retry must use the same immutable assignment and terms.
        internal static Fact PostInstallment(WorldState draft, Fact earned, int installment, int day,
            long reservedSilver, long paymentLimit, bool cancel = true) =>
            PostWages(draft, earned, installment, day, reservedSilver, paymentLimit, cancel, null);

        // The caller authorizes a particular remaining sale share for an old debt.
        // Never replenish an exhausted reservation from unrelated free cash.
        internal static Fact PostArrears(WorldState draft, Fact earned, int installment, int day,
            long reservedSilver, long paymentLimit, string proceedsKey)
        {
            if (installment < 2 || string.IsNullOrEmpty(proceedsKey) ||
                !(proceedsKey.StartsWith(CottonIncome, StringComparison.Ordinal) ||
                  proceedsKey.StartsWith(GeneralIncome, StringComparison.Ordinal)))
                throw new InvalidOperationException("Missing proceeds authorization for employment arrears");
            return PostWages(draft, earned, installment, day, reservedSilver, paymentLimit, true, proceedsKey);
        }

        private static Fact PostWages(WorldState draft, Fact earned, int installment, int day,
            long reservedSilver, long paymentLimit, bool cancel, string proceedsKey)
        {
            if (draft == null || earned == null || string.IsNullOrWhiteSpace(earned.Basis) ||
                string.IsNullOrWhiteSpace(earned.Subject) || installment <= 0 || day <= 0 ||
                !draft.Accounts.TryGetValue(earned.S("employer"), out var employer) ||
                !draft.Accounts.TryGetValue(earned.S("recipient"), out var recipient) ||
                employer.Id != earned.S("employer") || recipient.Id != earned.S("recipient") ||
                employer == recipient || employer.Silver < 0 || recipient.Silver < 0)
                throw new InvalidOperationException("Invalid employment payment parties or date");

            string key = Key("employment", earned.Basis) + "/";
            string receipt = key + Number(installment);
            string agreement = WorldSave.Digest(earned, reservedSilver);
            string request = WorldSave.Digest(agreement, installment, day, paymentLimit, cancel, proceedsKey);
            if (employer.Text.TryGetValue(receipt, out var previous))
            {
                if (previous != request) throw new InvalidOperationException("Conflicting employment installment");
                return null;
            }
            if (employer.N(key + "last") != installment - 1 || day < employer.N(key + "day") ||
                (installment > 1 && employer.S(key + "agreement") != agreement) ||
                (installment == 1 && draft.Accounts.Values.Any(a => a.Text.ContainsKey(key + "agreement"))))
                throw new InvalidOperationException("Conflicting assignment or out-of-order employment installment");

            long settled = employer.N(key + "settled"), released = employer.N(key + "released");
            long funds = 0;
            if (proceedsKey != null)
            {
                if (employer.WorkingCapital < 0 || employer.N(proceedsKey) < 0)
                    throw new InvalidOperationException("Invalid operating balance for arrears");
                funds = Math.Min(employer.N(proceedsKey), Math.Max(0, employer.Silver - employer.WorkingCapital));
            }
            var row = EmploymentSettlement.Calculate(earned, reservedSilver, paymentLimit, cancel, settled, released, funds);
            var fact = new Fact { Topic = "employment_installment", Subject = earned.Subject,
                Basis = Key("employment-installment", earned.Basis, Number(installment)),
                Text = row.Text, Numbers = row.Numbers };
            fact.Text["business_key"] = earned.Basis;
            fact.Text["employer"] = employer.Id;
            fact.Text["recipient"] = recipient.Id;
            fact.Numbers["installment"] = installment;
            fact.Numbers["day"] = day;
            fact.Numbers["received_silver"] = row.N("paid_silver");
            fact.Refs.Add(earned.Basis);
            if (proceedsKey != null) fact.Text["new_funding_key"] = proceedsKey;

            // Validate all credits before mutating either side. Escrow is
            // monetary custody, separate from the employer's spendable balance.
            checked
            {
                long oldLock = installment == 1 ? 0 : reservedSilver - Math.Min(reservedSilver, settled) - released;
                long otherLocks = employer.N("employment_locked_silver") - oldLock;
                if (otherLocks < 0) throw new InvalidOperationException("Missing employment escrow");
                long nextLock = otherLocks + row.N("locked_silver") + row.N("unexpired_silver");
                long supplemental = row.N("new_funding_used");
                long refund = employer.Silver - supplemental + row.N("released_silver");
                long credit = recipient.Silver + row.N("paid_silver");
                if (supplemental > 0) ChargeShare(employer, proceedsKey, supplemental);
                employer.Silver = refund;
                recipient.Silver = credit;
                employer.Numbers["employment_locked_silver"] = nextLock;
                employer.Numbers[key + "settled"] = row.N("settled_silver");
                employer.Numbers[key + "released"] = row.N("total_released_silver");
                employer.Numbers[key + "last"] = installment;
                employer.Numbers[key + "day"] = day;
                employer.Text[key + "agreement"] = agreement;
                employer.Text[receipt] = request;
            }
            return fact;
        }
    }
}
