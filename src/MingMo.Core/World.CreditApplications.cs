using System;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // The first decision by the borrower precedes dispatch. Both the
        // reported use of funds and the addressed terms belong to the desk's
        // closed inbox. A later or unrelated letter cannot justify the order.
        private Observation CreditBasis(string key,string topic,string borrower,int month)
        {
            if(!state.SignalPools.TryGetValue(key,out var mail) || mail.Topic!=topic ||
               mail.Id!=key || mail.Recipient!="region:"+borrower || mail.SourceMonth<=0 ||
               mail.ReceivedMonth<mail.SourceMonth || mail.ReceivedMonth>=month ||
               month-mail.SourceMonth>PrivateCredit.RequestLife || !TermsCurrent(mail,30*month) ||
               !state.Known.TryGetValue(PostKey(mail),out var current) || current.Id!=key)return null;
            return mail;
        }

        private string CheckCreditTerms(Signal letter,int month,out Observation quote,out Observation need)
        {
            quote=need=null;
            var v=letter.Values;
            string owner=v.S("borrower"),lender=v.S("lender"),purpose=v.S("purpose");
            if(!opening.Regions.TryGetValue(owner,out var site) ||
               !state.Accounts.TryGetValue(lender,out var creditor) || owner==lender ||
               letter.Sender!="region:"+owner || letter.Recipient!="region:"+creditor.Location ||
               v.S("creditor")!=lender || v.S("debtor")!=owner || v.S("observation_key")!=purpose ||
               v.N("as_of")!=month || v.N("limit")<=0 || v.Refs.Count<2 ||
               purpose!="working_capital" && purpose!="food_purchase" ||
               v.N("term_months")!=PrivateCredit.Term(site,purpose))return "invalid_terms";

            quote=CreditBasis(v.Refs[1],"credit_terms",owner,month);
            if(quote==null || quote.Source!=letter.Recipient ||
               quote.Values.S("borrower")!=owner || quote.Values.S("lender")!=lender ||
               quote.Values.N("limit")<v.N("limit"))return "unavailable_terms";

            if(opening.PrivateHolders.TryGetValue(lender,out var local))
            {
                if(local.Region!=owner || local.Role!="land_title" && local.Role!="land_heir" ||
                   purpose!="working_capital" || quote.Values.Refs.Count==0 ||
                   !v.Refs.Skip(2).SequenceEqual(quote.Values.Refs))return "no_rental_basis";
            }
            else if(!site.MarketContacts.Contains(lender) || v.Refs.Count!=2)return "no_contact";

            bool shop=purpose=="working_capital";
            need=CreditBasis(v.Refs[0],shop?"working_capital_request":"regional_offer",owner,month);
            if(need==null)return "no_current_need";
            var basis=need.Values;
            if(shop)
            {
                if(need.Source!=letter.Sender || basis.N("limit",basis.N("unfunded"))<v.N("limit"))
                    return "unfunded_use";
            }
            else if(need.Source!="region:"+basis.S("region") || basis.N("grain")<=0 ||
                    basis.N("unit_price")<=0 ||
                    (System.Numerics.BigInteger)basis.N("grain")*basis.N("unit_price")<v.N("limit"))
                return "unavailable_goods";
            return "";
        }

        private void ReviewCreditApplications(DomainPlan economy,int month)
        {
            const string request="credit_request";
            var letters=economy.Signals.Where(x=>x.Topic==request ||
                x.Topic==PrivateCredit.Withdrawal).ToArray();
            long at=CloseAt(30L*month);
            foreach(var group in letters.GroupBy(x=>x.Values.S("borrower"),StringComparer.Ordinal))
            {
                var letter=group.First();
                bool revoke=letter.Topic==PrivateCredit.Withdrawal;
                var terms=letter.Values;
                string owner=group.Key,lender=terms.S("lender"),purpose=terms.S("purpose");
                string actor=ResidentSigner(reservedDay,owner);
                string key="credit/solicitation/"+owner;
                state.Domains["economy"].Rows.TryGetValue(key,out var prior);
                string order=Key("stat",Number(month),letter.Sender,letter.Recipient,letter.Topic,
                    terms.S("observation_key"));
                string scope=letter.Topic+"/"+purpose;
                var note=new Fact { Subject=owner,Basis=order };
                Observation quote=null,need=null;
                string reason=actor==""?"no_signer":group.Skip(1).Any()?"competing_requests":
                    revoke?CheckWithdrawal(letter,prior,month):CheckCreditTerms(letter,month,out quote,out need);
                if(reason=="" && !revoke && prior!=null && month-prior.N("month")<=PrivateCredit.RequestLife)
                    reason="outstanding_request";

                if(reason=="")
                {
                    // The firm order is a capped mandate, not spendable money.
                    // Its own receipt stays here; only the request and the terms
                    // that concern the counterparty travel to the lender.
                    long limit=revoke?prior.N("limit"):terms.N("limit");
                    long until=revoke?at+1:CloseAt(30L*(month+PrivateCredit.RequestLife))+1;
                    string source=revoke?prior.S("request"):quote.Id;
                    var mandate=new Commitment(source,owner,actor,lender,scope,order,limit,at,at,until);
                    if(!mandate.Allows(at,owner,actor,lender,scope,order,limit,limit))
                        reason="invalid_limit";
                    else
                    {
                        note.Topic=letter.Topic+"_signed";
                        mandate.Stamp(note,at,limit);
                        var mark=revoke?WorldSave.Copy(prior):new Record();
                        if(revoke)mark.Text["withdrawal"]=order;
                        else
                        {
                            mark.Text["request"]=order;
                            mark.Text["lender"]=lender;
                            mark.Text["purpose"]=purpose;
                            mark.Numbers["month"]=month;
                            mark.Numbers["limit"]=limit;
                            mark.Numbers["required_cash"]=need.Values.N("required_cash");
                            note.Numbers["term_months"]=terms.N("term_months");
                            note.Refs.Add(need.Id);
                            terms.Numbers["valid_until"]=month+PrivateCredit.RequestLife;
                        }
                        economy.State.Rows[key]=mark;
                    }
                }
                if(reason!="")
                {
                    // A refused application never starts a fictitious cooldown.
                    note.Topic=letter.Topic+"_refused";
                    note.Text["reason"]=reason;
                    foreach(var item in group)economy.Signals.Remove(item);
                    if(prior!=null)economy.State.Rows[key]=WorldSave.Copy(prior);
                    else economy.State.Rows.Remove(key);
                }
                economy.Facts.Add(note);
            }
        }

        // At release, even a notice newer than the planning cut must be
        // honoured if this desk has actually received and read it. Only this
        // particular request is at issue. Existing loan accounts never come
        // through this gate again, including while the advance is in transit.
        private bool CreditMandateOpen(Batch batch,Observation request,string lender,string owner,
            string purpose,long amount)
        {
            int end=checked(request.SourceMonth+PrivateCredit.RequestLife);
            if(batch.Month>end || request.Values.N("valid_until",end)!=end)return false;
            long withdrawn=0,noticed=0;
            for(int month=request.SourceMonth+1;month<=batch.Month;month++)
            {
                string id=Key("stat",Number(month),request.Source,request.Recipient,
                    PrivateCredit.Withdrawal,request.Id);
                if(!state.SignalPools.TryGetValue(id,out var letter) ||
                   !PrivateCredit.Withdraws(letter,request,batch.CutoffExclusive))continue;
                withdrawn=CloseAt(letter.Values.N("post_sent_day"));
                noticed=CloseAt(letter.Values.N("post_readable_day")-1);
                var decline=new Fact { Topic="credit_request_retired",Subject=lender,Basis=request.Id };
                decline.Refs.Add(id);
                Journal(batch,decline);
                break;
            }
            long issued=CloseAt(30L*request.SourceMonth);
            long known=IsPost(request)?CloseAt(request.Values.N("post_readable_day")-1):
                CloseAt(30L*request.ReceivedMonth);
            var v=request.Values;
            var mandate=new Commitment(request.Id,v.S("borrower"),v.S("lender"),v.S("lender"),
                "credit_request/"+v.S("purpose"),request.Id,v.N("limit"),issued,known,CloseAt(30L*end)+1,
                withdrawn,noticed);
            return mandate.Allows(CloseAt(batch.CutoffExclusive),owner,lender,lender,
                "credit_request/"+purpose,request.Id,amount,v.N("limit"));
        }

        private string CheckWithdrawal(Signal letter,Record prior,int month)
        {
            var v=letter.Values;
            if(prior==null || prior.S("withdrawal")!="" || prior.S("request")=="" ||
               prior.N("month")>=month || month-prior.N("month")>PrivateCredit.RequestLife ||
               v.Refs.Count!=1 || v.Refs[0]!=prior.S("request") ||
               v.S("observation_key")!=prior.S("request") || v.S("lender")!=prior.S("lender") ||
               v.S("purpose")!=prior.S("purpose") || letter.Sender!="region:"+v.S("borrower") ||
               !state.Accounts.TryGetValue(prior.S("lender"),out var creditor) ||
               letter.Recipient!="region:"+creditor.Location)return "no_matching_order";
            return "";
        }
    }
}
