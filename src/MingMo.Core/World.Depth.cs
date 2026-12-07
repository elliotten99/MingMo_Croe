using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private void OpenPrivateHolders()
        {
            foreach(var pair in opening.PrivateHolders)
            {
                var h=pair.Value;
                if(h==null||!opening.Regions.ContainsKey(h.Region)||string.IsNullOrWhiteSpace(h.Role)||
                    h.Id!=pair.Key||h.Id!="private:"+h.Region+":"+h.Role||h.OpeningSilver<0)
                    throw new ArgumentException("Invalid locally held private account");
                var residents=state.Accounts[h.Region];
                if(residents.Silver<h.OpeningSilver)throw new ArgumentException("Opening split exceeds existing local money");
                residents.Silver-=h.OpeningSilver;
                state.Accounts.Add(h.Id,new Account{Id=h.Id,Location=h.Region,Polity=residents.Polity,Silver=h.OpeningSilver});
            }
        }

        private void DepthInput(MonthInput input,string domain,SortedDictionary<string,long> room,List<FlowPool> active)
        {
            if(domain=="nonfarm"||domain=="land")
            {
                input.Known=Table(state.Known.Where(kv=>domain=="nonfarm"
                    ?kv.Value.Topic=="fiber_offer"||kv.Value.Topic=="fiber_received"||kv.Value.Topic=="fiber_paid"||
                     kv.Value.Topic=="working_capital_request"||kv.Value.Topic=="loan_settled"
                    :kv.Value.Topic=="rent_settled"||kv.Value.Topic=="inheritance_warrant"||
                     kv.Value.Topic=="inheritance_petition"&&kv.Value.Source==kv.Value.Recipient)
                    .ToDictionary(kv=>kv.Key,kv=>WorldSave.Copy(kv.Value),StringComparer.Ordinal));
                input.RouteRoom=Table(room);input.Pools=WorldSave.Copy(active);
            }
            if(domain=="land")input.RentClaims=WorldSave.Copy(state.RentClaims);
            if(domain=="economy")
            {
                input.Credits=WorldSave.Copy(state.Credits);
                input.AwardDebits=Table(state.AwardDebits);
            }
            if(state.Month==0)
            {
                if(rules.ContainsKey("nonfarm")&&(domain=="environment"||domain=="public"||domain=="land"))input.PreviousFacts["nonfarm"]=new List<Fact>();
                if(domain=="land"||domain=="nonfarm")input.PreviousFacts["environment"]=new List<Fact>();
                return;
            }
            var prior=state.Batches[state.Month];
            if(rules.ContainsKey("nonfarm")&&(domain=="environment"||domain=="public"||domain=="land"))
            {
                var topic=domain=="public"?"cloth_provided":"nonfarm_labor_requested";
                var facts=prior.Facts.TryGetValue("nonfarm",out var produced)?produced:new List<Fact>();
                input.PreviousFacts["nonfarm"]=WorldSave.Copy(facts.Where(f=>f.Topic==topic).ToList());
            }
            if(domain=="land" ||domain=="nonfarm")
            {
                var facts=new List<Fact>();
                var local=prior.Facts["environment"].Where(f=>f.Topic=="region_environment_settled")
                    .ToDictionary(f=>f.Subject,f=>f,StringComparer.Ordinal);
                foreach(var kv in prior.Regions)
                {
                    var r=kv.Value;var fact=new Fact{Topic="region_environment_settled",Subject=kv.Key,Basis=prior.Id};
                    if(local.TryGetValue(kv.Key,out var original))
                        foreach(string field in new[]{"harvest","crop_started_month","water_used","water_need"})
                            fact.Numbers[field]=original.N(field);
                    fact.Numbers["hunger_shortfall"]=r.Need-r.Consumed;fact.Numbers["production"]=r.Produced;
                    fact.Numbers["month"]=prior.Month;fact.Numbers["produced"]=r.Produced;fact.Numbers["consumed"]=r.Consumed;
                    fact.Numbers["need"]=r.Need;fact.Numbers["births"]=r.Births;fact.Numbers["deaths"]=r.Deaths;
                    fact.Numbers["nonfarm_workers"]=r.NonfarmWorkers;facts.Add(fact);
                }
                input.PreviousFacts["environment"]=facts;
            }
        }

        private static SortedDictionary<string,T> Table<T>(Dictionary<string,T> items)
        { return new SortedDictionary<string,T>(items,StringComparer.Ordinal); }

        private void PostIndustry(WorldState draft,DomainPlan plan,Dictionary<string,IndustryCapacity> capacities)
        {
            foreach(var item in plan.Industry)
            {
                var v=item.Value;
                if(!opening.Regions.ContainsKey(item.Key)||v==null)throw new InvalidOperationException("Unknown industrial location");
                var a=draft.Accounts[item.Key];
                if(v.WorkersUsed<0||v.WorkersUsed>a.NonfarmWorkers||v.FiberProduced<0||v.FiberUsed<0||
                    v.YarnProduced<0||v.YarnUsed<0||v.ClothProduced<0||v.ClothUsed<0||
                    v.FiberUsed>a.Fiber||v.YarnUsed>a.Yarn||v.ClothUsed>a.Cloth||
                    v.YarnProduced>v.FiberUsed||v.ClothProduced>v.YarnUsed||
                    v.WorkersUsed==0&&(v.FiberProduced>0||v.YarnProduced>0||v.ClothProduced>0))
                    throw new InvalidOperationException("Industry exceeds opening stock, conversion or shared labor");
                var cap=capacities[item.Key];
                if(v.FiberProduced>cap.HarvestCeiling||v.YarnProduced>cap.Frames||v.ClothProduced>cap.Frames||
                    checked(cap.HarvestLabor(v.FiberProduced)+v.YarnProduced+v.ClothProduced)>v.WorkersUsed)
                    throw new InvalidOperationException("Industry exceeds real land, water, frames or person-months");
                checked
                {
                    a.Fiber+=v.FiberProduced-v.FiberUsed;a.Yarn+=v.YarnProduced-v.YarnUsed;a.Cloth+=v.ClothProduced-v.ClothUsed;
                    a.FiberProduced+=v.FiberProduced;a.FiberUsed+=v.FiberUsed;a.YarnProduced+=v.YarnProduced;
                    a.YarnUsed+=v.YarnUsed;a.ClothProduced+=v.ClothProduced;a.ClothUsed+=v.ClothUsed;
                }
            }
            foreach(var group in plan.Facts.Where(f=>f.Topic=="cloth_provided").GroupBy(f=>f.Subject))
                if(!plan.Industry.TryGetValue(group.Key,out var v)||group.Any(f=>f.N("amount")<0)||group.Sum(f=>f.N("amount"))>v.ClothUsed)
                    throw new InvalidOperationException("Public cloth exceeds actual stock issued");
        }

        private void RegisterRents(WorldState draft,DomainPlan plan)
        {
            foreach(var kv in plan.State.Rows.Where(kv=>kv.Key.StartsWith("rent/",StringComparison.Ordinal)))
            {
                var r=kv.Value;string id=kv.Key.Substring(5),region=r.S("region"),payer=r.S("payer"),payee=r.S("payee");
                if(id==""||r.S("asset","silver")!="silver"||r.N("assessed")<0||r.N("due")<=0||
                    !opening.Regions.ContainsKey(region)||!draft.Accounts.TryGetValue(payer,out var a)||
                    !draft.Accounts.TryGetValue(payee,out var b)||a.Location!=region||b.Location!=region||payer==payee||
                    (!opening.PrivateHolders.ContainsKey(payer)&&payer!=region)||(!opening.PrivateHolders.ContainsKey(payee)&&payee!=region))
                    throw new InvalidOperationException("Rent must have distinct local holders with an assessed liability");
                if(!draft.RentClaims.TryGetValue(id,out var rent))
                {
                    rent=new RentAccount{Id=id,Region=region,Payer=payer,Payee=payee,DueMonth=checked((int)r.N("due")),Assessed=r.N("assessed")};
                    draft.RentClaims.Add(id,rent);
                }
                else if(rent.Region!=region||rent.Payer!=payer||rent.Payee!=payee||rent.DueMonth!=r.N("due")||rent.Assessed!=r.N("assessed"))
                    throw new InvalidOperationException("A previously assessed rent cannot be rewritten");
            }
        }

        private static bool IsTrade(string kind){return kind=="trade"||kind=="fiber_trade";}
        private static bool PermittedFlow(string domain,string kind)
        {
            if(domain=="nonfarm")return kind=="fiber_trade";
            if(domain=="public")return kind=="investment";
            if(domain=="land")return kind=="rent";
            return domain=="economy"&&(kind=="tax"||kind=="relief"||kind=="trade"||kind=="migration"||
                   kind=="loan"||kind=="repayment"||kind=="court_collection");
        }

        private static bool IsDepthReceipt(string topic)
        {
            return topic=="fiber_received"||topic=="fiber_paid"||topic=="rent_settled"||topic=="loan_settled"||
                   topic=="repayment_settled"||topic=="court_collection_settled";
        }

        private Observation Received(string id,string topic,string recipient,int month)
        {
            return id!=null&&state.SignalPools.TryGetValue(id,out var o)&&o.Status=="received"&&o.ReceivedMonth<month&&
                   o.Topic==topic&&o.Recipient==recipient?o:null;
        }

        private static void Limit(Claim claim,Dictionary<string,long> limits,string key,long amount)
        {
            if(!limits.ContainsKey(key))limits[key]=Math.Max(0,amount);
            claim.ExtraLimits.Add(key);
        }

        private bool AllowPrivateClaim(WorldState draft,Claim c,Dictionary<string,long> limits)
        {
            var p=c.Order;int month=state.Month+1;
            if(p.Kind=="rent")
            {
                if(!draft.RentClaims.TryGetValue(p.Basis,out var rent)||p.Purpose!="land_rent"||p.Origin!=rent.Payer||
                    p.Destination!=rent.Payee||month<rent.DueMonth)return false;
                Limit(c,limits,Key("rent",p.Basis),rent.Assessed-rent.Paid-rent.InPayment);
                return true;
            }
            if(!opening.Regions.ContainsKey(p.Origin)||!opening.Regions.ContainsKey(p.Destination))return false;
            if(p.Kind=="fiber_trade")
            {
                var offer=Received(p.Authorization,"fiber_offer","region:"+p.Destination,month);
                if(offer==null||offer.Source!="region:"+p.Origin||month-offer.SourceMonth>4)return false;
                var price=offer.Values.N("unit_price");
                draft.FiberOfferSold.TryGetValue(offer.Id,out var prior);
                var units=offer.Values.N("units")-prior;
                if(price<=0||units<=0||(System.Numerics.BigInteger)p.Fiber*price!=p.Silver)return false;
                long remaining=(long)System.Numerics.BigInteger.Min(long.MaxValue,(System.Numerics.BigInteger)units*price);
                Limit(c,limits,Key("offer",offer.Id),remaining);
                return true;
            }
            if(p.Kind=="loan")
            {
                if(p.Basis!="credit/"+Number(month)+"/"+p.Origin+"/"+p.Destination||draft.Credits.ContainsKey(p.Basis)||
                    !draft.Domains["economy"].Rows.TryGetValue("credit/offer/"+p.Basis,out var offer)||offer.Refs.Count==0||
                    offer.S("lender")!=p.Origin||offer.S("borrower")!=p.Destination||offer.S("purpose")!=p.Purpose||
                    offer.N("issue_month")!=month||offer.N("term_months")<=0||offer.N("limit")<=0)return false;
                var request=Received(offer.Refs[0],"credit_request","region:"+p.Origin,month);
                if(request==null||request.Source!="region:"+p.Destination||request.Values.S("purpose")!=p.Purpose||
                    request.Values.N("term_months")!=offer.N("term_months")||draft.Credits.Values.Any(x=>x.Request==request.Id))return false;
                Limit(c,limits,Key("loan",p.Basis),Math.Min(offer.N("limit"),request.Values.N("limit")));
                return true;
            }
            if(p.Kind!="repayment"&&p.Kind!="court_collection")return true;
            if(!draft.Credits.TryGetValue(p.Basis,out var credit)||credit.Lender!=p.Destination||credit.Borrower!=p.Origin||
                credit.Principal==0)return false;
            Limit(c,limits,Key("due",credit.Id),credit.Principal-credit.Repaid-credit.InRepayment);
            if(p.Kind=="repayment")return true;
            var award=Received(p.Authorization,"justice_award","region:"+p.Origin,month);
            if(award==null||award.Source!=award.Recipient||award.Values.S("claim")!=credit.Id||
                award.Values.S("jurisdiction")!=draft.Jurisdictions[p.Origin].Controller||month<credit.DueMonth)return false;
            Limit(c,limits,Key("award",award.Id),award.Values.N("limit")-(draft.AwardDebits.TryGetValue(award.Id,out var spent)?spent:0));
            return true;
        }

        private void BookDeparture(WorldState draft,Batch batch,FlowProposal p,long silver,long fiber)
        {
            if(p.Kind=="fiber_trade")
            {
                draft.FiberOfferSold.TryGetValue(p.Authorization,out var prior);
                draft.FiberOfferSold[p.Authorization]=checked(prior+fiber);
                return;
            }
            if(p.Kind=="tax"){draft.Accounts[p.Origin].TaxRemitted=checked(draft.Accounts[p.Origin].TaxRemitted+silver);return;}
            if(p.Kind=="rent"){var rent=draft.RentClaims[p.Basis];rent.InPayment=checked(rent.InPayment+silver);return;}
            if(p.Kind=="loan")
            {
                if(!draft.Credits.ContainsKey(p.Basis))
                {
                    var offer=draft.Domains["economy"].Rows["credit/offer/"+p.Basis];
                    draft.Credits.Add(p.Basis,new CreditAccount{Id=p.Basis,Lender=p.Origin,Borrower=p.Destination,
                        Purpose=p.Purpose,Request=offer.Refs[0],TermMonths=checked((int)offer.N("term_months"))});
                }
                return;
            }
            if(p.Kind!="repayment"&&p.Kind!="court_collection")return;
            var c=draft.Credits[p.Basis];c.InRepayment=checked(c.InRepayment+silver);
            if(p.Kind=="court_collection")
            {
                draft.AwardDebits.TryGetValue(p.Authorization,out var spent);
                draft.AwardDebits[p.Authorization]=checked(spent+silver);
            }
        }

        private void SettleObligation(WorldState draft,Batch batch,FlowPool pool)
        {
            var v=new Record();v.Numbers["as_of"]=batch.Month;v.Numbers["amount"]=pool.Silver;v.Numbers["silver"]=pool.Silver;
            v.Text["authorization"]=pool.Authorization;v.Refs.Add(pool.Id);
            if(pool.Kind=="rent")
            {
                var rent=draft.RentClaims[pool.Basis];
                rent.InPayment-=pool.Silver;rent.Paid=checked(rent.Paid+pool.Silver);
                if(rent.InPayment<0||rent.Paid>rent.Assessed)throw new InvalidOperationException("Rent settled above its assessment");
                v.Text["observation_key"]=v.Text["obligation_id"]=rent.Id;v.Text["region"]=rent.Region;
                v.Text["payer"]=rent.Payer;v.Text["payee"]=rent.Payee;
                v.Numbers["paid"]=rent.Paid;v.Numbers["settled_month"]=batch.Month;
                string local="region:"+rent.Region;
                AddSignal(draft,batch,new Signal{Topic="rent_settled",Sender=local,Recipient=local,Values=v},true);
                return;
            }
            if(pool.Kind!="loan"&&pool.Kind!="repayment"&&pool.Kind!="court_collection")throw new InvalidOperationException("Unknown maturing obligation");
            var c=draft.Credits[pool.Basis];
            if(pool.Kind=="loan")
            {
                if(c.OpenedMonth==0){c.OpenedMonth=batch.Month;c.DueMonth=checked(batch.Month+c.TermMonths);}
                c.Principal=checked(c.Principal+pool.Silver);
                if(c.Purpose=="working_capital")
                {
                    c.WorkingBalance=checked(c.WorkingBalance+pool.Silver);
                    var holder=draft.Accounts[c.Borrower];
                    holder.WorkingCapital=checked(holder.WorkingCapital+pool.Silver);
                }
            }
            else
            {
                c.InRepayment-=pool.Silver;c.Repaid=checked(c.Repaid+pool.Silver);
                if(c.InRepayment<0||c.Repaid>c.Principal)throw new InvalidOperationException("Debt settled above its principal");
            }
            v.Text["claim"]=v.Text["contract"]=c.Id;v.Text["creditor"]=v.Text["lender"]=c.Lender;
            v.Text["region"]=v.Text["debtor"]=v.Text["borrower"]=c.Borrower;
            v.Text["purpose"]=c.Purpose;v.Numbers["opened_month"]=c.OpenedMonth;v.Numbers["term_months"]=c.TermMonths;
            v.Numbers["principal"]=c.Principal;v.Numbers["cumulative_repaid"]=c.Repaid;v.Numbers["due_month"]=c.DueMonth;
            v.Text["observation_key"]=pool.Authorization.Length==0?c.Id:Key(c.Id,pool.Authorization);
            if(pool.Kind=="court_collection")
            {
                draft.AwardSettled.TryGetValue(pool.Authorization,out var prior);
                v.Numbers["cumulative_collected"]=draft.AwardSettled[pool.Authorization]=checked(prior+pool.Silver);
            }
            foreach(string region in new[]{c.Borrower,c.Lender})
                AddSignal(draft,batch,new Signal{Topic=pool.Kind+"_settled",Sender="region:"+pool.Destination,
                          Recipient="region:"+region,Values=v},true);
        }

        private void ValidateSender(WorldState draft,Batch batch,string domain,Signal s)
        {
            string owner;
            switch(s.Topic)
            {
                case "fiber_offer": case "working_capital_request":owner="nonfarm";break;
                case "credit_terms": case "credit_request": case "credit_dispute":owner="economy";break;
                case "inheritance_petition": case "inheritance_execution_receipt":owner="land";break;
                case "justice_award": case "inheritance_warrant": case "justice_service_demand":owner="public";break;
                default:return;
            }
            if(domain!=owner)throw new InvalidOperationException("Unlicensed domain statistic: "+s.Topic);
            if(s.Topic!="justice_award"&&s.Topic!="inheritance_warrant")return;
            var v=s.Values;string rid=v.S("region");
            if(!draft.Jurisdictions.TryGetValue(rid,out var j)||v.S("jurisdiction")!=j.Controller||
                s.Sender!="region:"+rid||s.Recipient!=s.Sender||v.N("limit")<=0||
                !batch.OfficeHoursUsed.TryGetValue(rid,out var hours)||hours==0)
                throw new InvalidOperationException("Local court lacks competent authority or allocated staff");
            bool debt=s.Topic=="justice_award";
            var original=v.Refs.Select(id=>Received(id,debt?"credit_dispute":"inheritance_petition",s.Recipient,batch.Month))
                .FirstOrDefault(o=>o!=null);
            if(original==null||original.Values.S(debt?"claim":"case_id")!=v.S(debt?"claim":"case_id"))
                throw new InvalidOperationException("Warrant is missing a prior locally received petition");
            if(debt)
            {
                if(!draft.Credits.TryGetValue(v.S("claim"),out var c)||v.S("debtor")!=rid||
                    c.Borrower!=rid||v.S("creditor")!=c.Lender||v.S("asset")!="silver"||
                    original.Source!="region:"+c.Lender||batch.Month<c.DueMonth||v.N("limit")>c.Principal)
                    throw new InvalidOperationException("Court source or award does not match the actual obligation");
            }
            var duplicate=state.SignalPools.Values.Any(x=>x.Topic==s.Topic&&x.Source==s.Sender&&x.Values.Refs.Contains(original.Id));
            if(duplicate)throw new InvalidOperationException("A single petition cannot generate a second executable warrant");
        }
    }
}
