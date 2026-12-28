using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // The same reservation-time roster is visible to all local signers.
        // A later release of a carer is not evidence of earlier availability.
        private bool CanSignToday(DomainState plan,string owner) =>
            plan.Rows.TryGetValue("local/"+owner,out var local) &&
            state.Accounts.TryGetValue(owner,out var holder) && holder.People>0 &&
            !FrozenEstate(holder) && GrainBuyerAvailable(local);

        private string ResidentSigner(DomainState plan,string owner)
        {
            if(!CanSignToday(plan,owner))return "";
            // A regional mandate is not a census addition. Preserve the role's
            // identity if its seat has already been materialized, including a
            // specified first holder. Do not create a member to make a bid pass.
            string seat=Key(owner,"factor","1");
            if(plan.Rows.TryGetValue(Member+seat,out var signed))
                return signed.S("region")==owner && signed.S("role")=="factor" ? signed.S("id") : "";
            return options.Parameters.TryGetValue(OpeningMember+seat,out var name)
                ? "local/"+Uri.EscapeDataString(name.S("id")) : Member+seat;
        }

        private bool ApproveLocal(DomainState plan,int day,int second,string owner,string counterparty,
            string purpose,string basis,long amount,long free,Record receipt,Record fund=null)
        {
            if(!plan.Rows.TryGetValue("local/"+owner,out var local) || receipt==null ||
               !state.Accounts.TryGetValue(owner,out var holder) || day<1 || second<0 || second>=SecondsPerDay)
                return false;
            long at=checked(CloseAt(day-1)+second);
            string actor,source;
            if(fund==null)
            {
                actor=ResidentSigner(plan,owner);
                if(actor=="")return false;
                source=Key("local_order",owner,Number(day),purpose,counterparty,basis);
                free=Math.Min(free,local.N("available_cash"));
            }
            else
            {
                // The fund is already restricted to readable grants in custody.
                // Never debit this authority from ordinary free capital.
                if(purpose!="grain_order" || !ReliefOrder(receipt) ||
                   !plan.Rows.TryGetValue(Fund+owner,out var available) ||
                   !ReferenceEquals(fund,available) || fund.Refs.Count==0)return false;
                actor=Fund+owner;
                source=Key("relief_order",owner,Number(day),basis);
                free=Math.Min(free,Math.Min(holder.N(GrantBalance),fund.N("available")));
            }
            var order=new Commitment(source,owner,actor,counterparty,purpose,basis,amount,at,at,at+1);
            if(!order.Allows(at,owner,actor,counterparty,purpose,basis,amount,free))return false;
            order.Stamp(receipt,at,amount);
            return true;
        }

        private static bool ConfirmLocal(Record receipt,int day,int second,string owner,string counterparty,
            string purpose,string basis,long amount)
        {
            var order=Commitment.Read(receipt);
            long at=checked(CloseAt(day-1)+second);
            return receipt.N("authority/at")==at && receipt.N("authority/amount")==amount &&
                order.Allows(at,owner,order.Actor,counterparty,purpose,basis,amount,amount);
        }
    }
}
