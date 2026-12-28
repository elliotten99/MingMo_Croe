using System;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // A local proposal can materialize the incumbent. Merely checking
        // authority must neither create a resident nor fill a vacant office.
        private string AuthorizedSteward(DomainState frame,string owner)
        {
            string seat=Key(owner,"steward","1");
            if(!CanSignToday(frame,owner) || !frame.Rows.TryGetValue(Member+seat,out var steward) ||
                steward.S("region")!=owner || steward.S("role")!="steward" ||
                steward.S("seat")!=Member+seat || steward.N("index")!=1)return null;
            string actor=options.Parameters.TryGetValue(OpeningMember+seat,out var profile)
                ? "local/"+Uri.EscapeDataString(profile.S("id")) : Member+seat;
            return steward.S("id")==actor ? actor : null;
        }

        // Current permission covers just the identified lot at this cut.
        // The labour and travel records retain custody after it is spent.
        private static bool SignDispatch(Record record,long at,string source,string account,string actor,
            string other,string purpose,string basis,long quantity,long free)
        {
            var right=new Commitment(source,account,actor,other,purpose,basis,quantity,at,at,at+1);
            if(!right.Allows(at,account,actor,other,purpose,basis,quantity,free))return false;
            right.Stamp(record,at,quantity);
            return true;
        }

        private static string CanalBasis(Record order,string grant,string officer) =>
            Key(order.S("request"),order.S("fund"),order.S("supply"),grant,officer);

        // The deputy may release a public kit. Only the payer's steward may
        // pledge that region's wages and, separately, its own timber and tools.
        private bool FundCanal(int day,DomainState plan,CanalShifts.Bid bid,string worker,long wage)
        {
            var order=bid.Case;
            string site=order.S("site");
            string actor=AuthorizedSteward(plan,site);
            if(actor==null || order.S("payer")!=site || order.S("applicant")!="region:"+site ||
                order.N("pledged")!=1 || wage!=order.N("wage") || worker!="worker/"+order.S("origin"))
                return false;
            long at=CloseAt(day-1)+CanalIssue;
            string basis=CanalBasis(order,bid.Decision.GrantId,bid.Decision.Officer);
            string source=Key("canal_contribution",site,Number(day),order.S("request"));
            var cash=new Record();
            if(!SignDispatch(cash,at,source,site,actor,worker,"canal_wage",basis,wage,
                plan.Rows["local/"+site].N("available_cash")))return false;
            if(order.S("supply")=="pledge")
            {
                var kit=new Record();
                if(!SignDispatch(kit,at,source,site,actor,bid.Decision.Officer,"canal_kit",basis,
                    1,HasKit(state.Accounts[site])?1:0))return false;
                plan.Rows.Add("canal_kit/"+site,kit);
            }
            plan.Rows.Add("canal_wage/"+site,cash);
            return true;
        }

        private static bool CanalFunded(int day,DomainState plan,string site,Record order)
        {
            long at=CloseAt(day-1)+CanalIssue;
            string basis=CanalBasis(order,order.S("release_grant"),order.S("releaser"));
            string source=Key("canal_contribution",site,Number(day),order.S("request"));
            if(site!=order.S("payer") || site!=order.S("site") ||
                !plan.Rows.TryGetValue(Member+Key(site,"steward","1"),out var sponsor))return false;
            bool Match(string purpose,string other,long amount)
            {
                if(!plan.Rows.TryGetValue(purpose+"/"+site,out var receipt))return false;
                var right=Commitment.Read(receipt);
                return right.Source==source && right.Limit==amount && right.Issued==at && right.Known==at &&
                    right.Until==at+1 && receipt.N("authority/at")==at &&
                    receipt.N("authority/amount")==amount &&
                    right.Allows(at,site,sponsor.S("id"),other,purpose,basis,amount,amount);
            }
            return Match("canal_wage",order.S("worker"),order.N("wage_held")) &&
                (order.S("supply")=="public" || order.S("supply")=="pledge" &&
                    Match("canal_kit",order.S("releaser"),1));
        }
    }
}
