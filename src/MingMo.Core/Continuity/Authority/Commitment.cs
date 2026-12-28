using System;

namespace MingMo.Core.Continuity
{
    // A mandate bounds what one party can commit. It is neither an account
    // nor another balance. The holder's own book still reserves every unit.
    // Read and withdrawal are local events. A remote decision that has not
    // arrived cannot change a prior decision at this desk.
    internal readonly struct Commitment
    {
        internal readonly string Source, Account, Actor, Other, Purpose, Basis;
        internal readonly long Limit, Issued, Known, Until, Withdrawal, Notice;

        internal Commitment(string source,string account,string actor,string other,string purpose,
            string basis,long limit,long issued,long known,long until,long withdrawal=0,long notice=0)
        {
            Source=source; Account=account; Actor=actor; Other=other; Purpose=purpose; Basis=basis;
            Limit=limit; Issued=issued; Known=known; Until=until; Withdrawal=withdrawal; Notice=notice;
        }

        internal bool Allows(long at,string owner,string agent,string other,string purpose,string basis,
            long amount,long available,long used=0)
        {
            if(string.IsNullOrWhiteSpace(Source) || string.IsNullOrWhiteSpace(Account) ||
               string.IsNullOrWhiteSpace(Actor) || string.IsNullOrWhiteSpace(Other) ||
               string.IsNullOrWhiteSpace(Purpose) || string.IsNullOrWhiteSpace(Basis) ||
               Actor!=agent || Account!=owner || Other!=other || Purpose!=purpose || Basis!=basis)
                return false;
            if(Issued<0 || Known<Issued || Known>at || at>=Until ||
                Withdrawal<0 || Notice<0 || Withdrawal>0 && Withdrawal<Issued ||
                Notice>0 && (Withdrawal==0 || Notice<Withdrawal || at>=Notice))return false;
            return used>=0 && amount>0 && amount<=available && used<=Limit && amount<=Limit-used;
        }

        // Only the new obligation is signed. The dispatch, use, payment and
        // refund are still identified by the original trade/credit/work ticket.
        internal void Stamp(Record row,long at,long amount)
        {
            row.Text["authority/source"]=Source;
            row.Text["authority/account"]=Account;
            row.Text["authority/actor"]=Actor;
            row.Text["authority/other"]=Other;
            row.Text["authority/purpose"]=Purpose;
            row.Text["authority/basis"]=Basis;
            row.Numbers["authority/limit"]=Limit;
            row.Numbers["authority/issued"]=Issued;
            row.Numbers["authority/known"]=Known;
            row.Numbers["authority/until"]=Until;
            row.Numbers["authority/at"]=at;
            row.Numbers["authority/amount"]=amount;
            if(Withdrawal>0)row.Numbers["authority/withdrawal"]=Withdrawal;
            if(Notice>0)row.Numbers["authority/notice"]=Notice;
        }

        internal static Commitment Read(Record row) => new Commitment(
            row.S("authority/source"),row.S("authority/account"),row.S("authority/actor"),
            row.S("authority/other"),row.S("authority/purpose"),row.S("authority/basis"),
            row.N("authority/limit"),row.N("authority/issued",-1),row.N("authority/known",-1),
            row.N("authority/until"),row.N("authority/withdrawal"),row.N("authority/notice"));
    }
}
