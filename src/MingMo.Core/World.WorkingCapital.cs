using System;
using System.Linq;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // Working capital is an encumbrance on cash already held, never another
        // asset. All spending passes the same currency allocation in TakeLot.
        private static void ReleaseWorkingCapital(WorldState draft,int month)
        {
            foreach(var c in draft.Credits.Values.Where(c=>c.WorkingBalance>0&&c.DueMonth<=month))
            {
                draft.Accounts[c.Borrower].WorkingCapital-=c.WorkingBalance;
                c.WorkingReleased=checked(c.WorkingReleased+c.WorkingBalance);
                c.WorkingBalance=0;
            }
        }

        private void UseWorkingCapital(WorldState draft,FlowPool shipment,long amount,int day)
        {
            if(shipment.Kind!="fiber_trade" || amount>shipment.Silver)
                throw new InvalidOperationException("Earmarked funds require an actual purchased fibre shipment");
            var buyer=draft.Accounts[shipment.Destination];
            if(amount>buyer.WorkingCapital)throw new InvalidOperationException("Working capital used twice");
            long remaining=amount;
            foreach(var loan in draft.Credits.Values.Where(c=>c.Borrower==buyer.Id&&c.WorkingBalance>0&&!WorkingHeld(c,day))
                         .OrderBy(c=>c.DueMonth).ThenBy(c=>c.OpenedMonth).ThenBy(c=>c.Id,StringComparer.Ordinal))
            {
                var applied=Math.Min(remaining,loan.WorkingBalance);
                loan.WorkingBalance-=applied;loan.WorkingSpent=checked(loan.WorkingSpent+applied);
                shipment.WorkingCapitalUses.TryGetValue(loan.Id,out var before);
                shipment.WorkingCapitalUses[loan.Id]=checked(before+applied);
                remaining-=applied;
                if(remaining==0)break;
            }
            if(remaining!=0)throw new InvalidOperationException("Earmarked cash has no funded contract");
            buyer.WorkingCapital-=amount;
        }

        private static void CheckWorkingCapital(WorldState draft)
        {
            var balances=draft.Credits.Values.Where(c=>c.Purpose=="working_capital")
                .GroupBy(c=>c.Borrower).ToDictionary(g=>g.Key,g=>g.Sum(c=>c.WorkingBalance),StringComparer.Ordinal);
            foreach(var a in draft.Accounts.Values)
            {
                balances.TryGetValue(a.Id,out long expected);
                if(a.WorkingCapital<0||a.WorkingCapital>a.Silver||a.WorkingCapital!=expected)
                    throw new InvalidOperationException("Earmark exceeds cash or the matched contracts");
            }
            foreach(var c in draft.Credits.Values.Where(c=>c.Purpose=="working_capital"))
                if(c.WorkingBalance<0||c.WorkingSpent<0||c.WorkingReleased<0||
                   checked(c.WorkingBalance+c.WorkingSpent+c.WorkingReleased)!=c.Principal)
                    throw new InvalidOperationException("Loan proceeds do not reconcile");
        }
    }
}
