using System;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // The first decision by a borrower occurs before mail leaves. Failure
        // must not leave a fictitious recently-sent marker, or the household
        // will skip its next financing opportunity. The lender's later choice
        // is a separate commitment against the delivered terms.
        private void ReviewCreditApplications(DomainPlan economy,int month)
        {
            var requests=economy.Signals.Where(x=>x.Topic=="credit_request").ToArray();
            if(requests.Length==0)return;
            int day=checked(30*month);
            long at=CloseAt(day);
            foreach(var group in requests.GroupBy(x=>x.Values.S("borrower"),StringComparer.Ordinal))
            {
                var letter=group.First();
                var terms=letter.Values;
                string owner=group.Key,lender=terms.S("lender"),purpose=terms.S("purpose");
                string actor=ResidentSigner(reservedDay,owner);
                long amount=terms.N("limit");
                string source=Key("direct_credit_request",owner,lender,Number(month));
                string id=Key("borrow",Number(month),owner,lender,purpose);
                var note=new Fact { Subject=owner,Basis=id };
                string reason="";
                if(!opening.Regions.TryGetValue(owner,out var site) || actor=="")reason="no_signer";
                else if(group.Skip(1).Any())reason="competing_requests";
                else if(!state.Accounts.TryGetValue(lender,out var creditor) || owner==lender ||
                    letter.Sender!="region:"+owner || letter.Recipient!="region:"+creditor.Location ||
                    terms.N("term_months")<=0 || string.IsNullOrWhiteSpace(purpose))reason="invalid_terms";
                else if(terms.Refs.Count==0)
                {
                    if(!site.MarketContacts.Contains(lender) &&
                        !(opening.PrivateHolders.TryGetValue(lender,out var privateOwner) &&
                           privateOwner.Region==owner && (privateOwner.Role=="land_title" ||
                               privateOwner.Role=="land_heir")))reason="no_contact";
                }
                else
                {
                    // Quotations from different lenders may have the same
                    // subject. Check the referenced envelope, not the newest.
                    var quotes=terms.Refs.Select(key=>state.SignalPools.TryGetValue(key,out var o)?o:null)
                        .Where(x=>x!=null && x.Topic=="credit_terms").ToArray();
                    if(quotes.Length!=1 || !TermsCurrent(quotes[0],day) ||
                       quotes[0].Source!=letter.Recipient || quotes[0].Recipient!=letter.Sender ||
                       quotes[0].SourceMonth>=month || month-quotes[0].SourceMonth>3 ||
                       quotes[0].Values.S("borrower")!=owner || quotes[0].Values.S("lender")!=lender ||
                       quotes[0].Values.N("limit")<amount)reason="unavailable_terms";
                    else source=quotes[0].Id;
                }
                var authority=new Commitment(source,owner,actor,lender,"credit_request/"+purpose,id,
                    amount,at,at,at+1);
                if(reason=="" && !authority.Allows(at,owner,actor,lender,"credit_request/"+purpose,id,
                    amount,amount))reason="invalid_limit";
                if(reason=="")
                {
                    note.Topic="credit_request_signed";
                    authority.Stamp(note,at,amount);
                    note.Numbers["term_months"]=terms.N("term_months");
                }
                else
                {
                    note.Topic="credit_request_refused";
                    note.Text["reason"]=reason;
                    foreach(var item in group)economy.Signals.Remove(item);
                    string key="credit/solicitation/"+owner;
                    if(state.Domains["economy"].Rows.TryGetValue(key,out var prior))
                        economy.State.Rows[key]=WorldSave.Copy(prior);
                    else economy.State.Rows.Remove(key);
                }
                economy.Facts.Add(note);
            }
        }
    }
}
