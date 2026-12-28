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
                    ?kv.Value.Topic=="craft_report"||kv.Value.Topic=="fiber_offer"||kv.Value.Topic=="fiber_received"||kv.Value.Topic=="fiber_paid"||
                     kv.Value.Topic=="working_capital_request"||kv.Value.Topic=="loan_settled"
                    :kv.Value.Topic=="rent_settled"||kv.Value.Topic=="inheritance_warrant"||
                     kv.Value.Topic=="inheritance_petition"&&kv.Value.Source==kv.Value.Recipient)
                    .ToDictionary(kv=>kv.Key,kv=>WorldSave.Copy(kv.Value),StringComparer.Ordinal));
                input.RouteRoom=ServiceRoom(room);input.Pools=WorldSave.Copy(active);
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
                var facts=prior.Facts["nonfarm"];
                var visible=facts.Where(f=>domain=="public" ? f.Topic=="cloth_provided" :
                    f.Topic=="nonfarm_labor_requested" ||
                    domain=="land"&&f.Topic=="bast_input_requested" ||
                    domain=="environment"&&f.Topic=="bast_processing_requested");
                input.PreviousFacts["nonfarm"]=WorldSave.Copy(visible.ToList());
                if(domain=="public"||domain=="environment")
                    foreach(var issued in facts.Where(f=>f.Topic=="regional_supplies_delivered"))
                    {
                        var local=new Fact{Topic=issued.Topic,Subject=issued.Subject,Basis=issued.Basis};
                        foreach(string key in domain=="public"?new[]{"tools","building_material"}:new[]{"medicine"})
                            local.Numbers[key]=issued.N(key);
                        input.PreviousFacts["nonfarm"].Add(local);
                    }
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
                    {
                        foreach(string field in new[]{"harvest","crop_started_month","water_used","water_need"})
                            fact.Numbers[field]=original.N(field);
                        if(original.Numbers.TryGetValue("meal_supply_gap",out long gap))
                        {
                            fact.Numbers["meal_supply_gap"]=gap;
                            fact.Numbers["meal_deferred"]=original.N("meal_deferred");
                        }
                    }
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
                if(v.WorkersUsed<0||v.WorkersUsed>a.NonfarmWorkers||v.FiberProduced<0||v.FiberUsed<0||v.BastFiberProduced<0||v.BastFiberUsed<0||
                    v.YarnProduced<0||v.YarnUsed<0||v.ClothProduced<0||v.ClothUsed<0||
                    v.FiberUsed>a.Fiber||v.BastFiberUsed>a.BastFiber||v.YarnUsed>a.Yarn||v.ClothUsed>a.Cloth||
                    v.YarnProduced!=checked(v.FiberUsed+v.BastFiberUsed)||v.ClothProduced!=v.YarnUsed||
                    v.WorkersUsed==0&&(v.FiberProduced>0||v.BastFiberProduced>0||v.YarnProduced>0||v.ClothProduced>0))
                    throw new InvalidOperationException("Industry exceeds opening stock, conversion or shared labor");
                var cap=capacities[item.Key];
                if(v.FiberProduced>cap.HarvestCeiling||v.BastFiberProduced>cap.BastHarvestCeiling||
                    v.BastFiberUsed>cap.BastProcessingWater||v.BastFiberUsed>0&&!cap.BastSpinningEnabled||
                    v.YarnProduced>cap.Frames||v.ClothProduced>cap.Frames||v.SectorWorkers<0||
                    checked(cap.RequiredLabor(v)+v.SectorWorkers)>v.WorkersUsed)
                    throw new InvalidOperationException("Industry exceeds real land, water, frames or person-months");
                checked
                {
                    PostSectors(a,v,plan.Facts.Where(f=>f.Topic=="regional_supplies_delivered"&&f.Subject==item.Key));
                    a.BastFiber+=v.BastFiberProduced-v.BastFiberUsed;
                    a.BastFiberProduced+=v.BastFiberProduced;a.BastFiberUsed+=v.BastFiberUsed;
                    a.Fiber+=v.FiberProduced-v.FiberUsed;a.Yarn+=v.YarnProduced-v.YarnUsed;a.Cloth+=v.ClothProduced-v.ClothUsed;
                    a.FiberProduced+=v.FiberProduced;a.FiberUsed+=v.FiberUsed;a.YarnProduced+=v.YarnProduced;
                    a.YarnUsed+=v.YarnUsed;a.ClothProduced+=v.ClothProduced;a.ClothUsed+=v.ClothUsed;
                }
            }
            if(plan.Facts.Any(f=>f.Topic=="regional_supplies_delivered"&&!plan.Industry.ContainsKey(f.Subject)))
                throw new InvalidOperationException("A regional supply has no matching workshop settlement");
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
            if(UsesWorldDay && IsContractPayment(p.Kind))return false;
            if(p.Kind=="rent")
            {
                if(!draft.RentClaims.TryGetValue(p.Basis,out var rent)||p.Purpose!="land_rent"||p.Origin!=rent.Payer||
                    p.Destination!=rent.Payee||month<rent.DueMonth)return false;
                Limit(c,limits,Key("rent",p.Basis),rent.Assessed-rent.Paid-rent.InPayment);
                return true;
            }
            bool regionalPair=opening.Regions.ContainsKey(p.Origin)&&opening.Regions.ContainsKey(p.Destination);
            if(p.Kind=="trade" && Game.IsEmploymentBaseline(options))return AllowQuotedTrade(draft,c,limits);
            if(!regionalPair&&p.Kind=="trade")return AllowMerchantTrade(draft,c,limits);
            if(!regionalPair)
            {
                // A title holder may lend its realised local rent to the resident
                // account. Both balances and both identities remain distinct.
                bool lending=p.Kind=="loan", returning=p.Kind=="repayment"||p.Kind=="court_collection";
                string lender=lending?p.Origin:p.Destination, borrower=lending?p.Destination:p.Origin;
                if((!lending&&!returning)||!opening.PrivateHolders.TryGetValue(lender,out var h)||
                    (h.Role!="land_title"&&h.Role!="land_heir")||h.Region!=borrower||
                    !opening.Regions.ContainsKey(borrower)||p.Route.Count!=0)return false;
                if(lending&&!state.RentClaims.Values.Any(r=>r.Payee==lender&&r.Region==borrower&&r.Paid>0))return false;
            }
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
                var request=Received(offer.Refs[0],"credit_request","region:"+draft.Accounts[p.Origin].Location,month);
                if(request==null||request.Source!="region:"+p.Destination||request.Values.S("purpose")!=p.Purpose||
                    request.Values.S("lender")!=p.Origin||request.Values.S("borrower")!=p.Destination||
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
                award.Values.S("jurisdiction")!=draft.Jurisdictions[p.Origin].Controller||month<credit.DueMonth||
                Game.IsEmploymentBaseline(options)&&award.SourceMonth<draft.Jurisdictions[p.Origin].ControllerSince)return false;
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
            string source="region:"+draft.Accounts[pool.Destination].Location;
            var addresses=new[]{draft.Accounts[c.Borrower].Location,draft.Accounts[c.Lender].Location};
            foreach(string region in addresses.Distinct(StringComparer.Ordinal))
                AddSignal(draft,batch,new Signal{Topic=pool.Kind+"_settled",Sender=source,
                          Recipient="region:"+region,Values=v},true);
        }

        private void ValidateRegionalReport(WorldState draft,Batch batch,Signal report)
        {
            var data=report.Values;
            string region=data.S("region");
            if(!draft.Jurisdictions.TryGetValue(region,out var j)||report.Sender!="region:"+region||
                data.S("controller")!=j.Controller||data.S("collector")!=j.Collector||
                data.N("as_of",-1)!=batch.Month)
                throw new InvalidOperationException("Regional return requires the actual local office and period");
            bool local=report.Recipient==report.Sender;
            bool authority=report.Recipient=="polity:"+j.Controller;
            if(report.Topic=="regional_assessment_return"&&!local ||
               report.Topic=="regional_register_petition"&&!authority ||
               report.Topic=="regional_office_return"&&!local&&!authority)
                throw new InvalidOperationException("Invalid audience for regional administration");
            if(report.Topic!="regional_office_return")return;
            CheckRegisterSigner(draft,batch,report);
            // Certification needs the actual survey and its later independent
            // confirmation. Last register totals are not the counted population.
            var receipts=data.Refs.Select(id=>Received(id,"regional_assessment_return",report.Sender,batch.Month))
                .Where(o=>o!=null&&o.Source==report.Sender&&o.Values.S("region")==region&&
                    o.Values.S("controller")==j.Controller&&o.Values.S("collector")==j.Collector).ToList();
            long survey=data.N("return_month"),confirmation=data.N("confirmation_month");
            if(confirmation<=survey||!receipts.Any(o=>o.SourceMonth==survey&&
                    o.Values.N("people",-1)>=0&&o.Values.N("people")==data.N("registered_people",-1))||
                !receipts.Any(o=>o.SourceMonth==confirmation))
                throw new InvalidOperationException("A regional certificate lacks two received matching population returns");
        }

        private void ValidateSender(WorldState draft,Batch batch,string domain,Signal s)
        {
            if(IsArrivalMail(s.Topic))throw new InvalidOperationException("Only the arrival handover can publish these records");
            if(s.Topic==MingMo.Core.People.LocalContact.ControlledTitleAppearance.Topic)
                throw new InvalidOperationException("Only a verified hearing appearance may publish this record");
            if(s.Topic=="worker_food_offer"){VerifyFoodPublication(batch,domain,s);return;}
            if(s.Topic=="public_material_request"||s.Topic=="public_material_offer"){ValidateRepairPublication(draft,batch,domain,s);return;}
            if(s.Topic==Continuity.CaseCustody.Mail){CheckDossier(draft,batch,domain,s);return;}
            if(UsesWorldDay && s.Topic==Continuity.JusticeBook.Notice){CheckMediation(draft,batch,domain,s);return;}
            if(ValidateStrategicReport(draft,batch,domain,s))return;
            string owner;
            switch(s.Topic)
            {
                case "craft_report": case "fiber_offer": case "working_capital_request":owner="nonfarm";break;
                case "port_market_offer": case "regional_assessment_return": case "credit_terms": case "credit_request": case PrivateCredit.Withdrawal: case "credit_dispute":owner="economy";break;
                case "inheritance_petition": case "inheritance_execution_receipt":owner="land";break;
                case "regional_register_petition": case "regional_office_return":
                case "justice_award": case "inheritance_warrant": case "justice_service_demand":owner="public";break;
                default:return;
            }
            if(domain!=owner)throw new InvalidOperationException("Unlicensed domain statistic: "+s.Topic);
            if(s.Topic=="craft_report"||s.Topic=="port_market_offer")
            {
                if(!s.Sender.StartsWith("region:",StringComparison.Ordinal)||!s.Recipient.StartsWith("region:",StringComparison.Ordinal))
                    throw new InvalidOperationException("Trade and craft reports require regional endpoints");
                string src=s.Sender.Substring(7),dest=s.Recipient.Substring(7);
                if(!opening.Regions.ContainsKey(src)||!opening.Regions.ContainsKey(dest)||src==dest||
                    s.Topic=="craft_report"&&!opening.Routes.Values.Any(e=>e.Origin==src&&e.Destination==dest)||
                    s.Topic=="port_market_offer"&&(!PortMerchant(s.Values.S("merchant"))||
                        opening.PrivateHolders[s.Values.S("merchant")].Region!=src||s.Values.S("destination")!=dest))
                    throw new InvalidOperationException("Invalid local producer, merchant or audience");
                return;
            }
            if(s.Topic=="regional_office_return"||s.Topic=="regional_register_petition"||s.Topic=="regional_assessment_return")
            {
                ValidateRegionalReport(draft,batch,s);
                return;
            }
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
                if(UsesWorldDay)CheckAdjudication(draft,batch,s,original);
                if(!draft.Credits.TryGetValue(v.S("claim"),out var c)||v.S("debtor")!=rid||
                    c.Borrower!=rid||v.S("creditor")!=c.Lender||v.S("asset")!="silver"||
                    original.Source!="region:"+draft.Accounts[c.Lender].Location||batch.Month<c.DueMonth||v.N("limit")>c.Principal)
                    throw new InvalidOperationException("Court source or award does not match the actual obligation");
            }
            var duplicate=state.SignalPools.Values.Any(x=>x.Topic==s.Topic&&x.Source==s.Sender&&x.Values.Refs.Contains(original.Id)&&
                (!Game.IsEmploymentBaseline(options)||x.SourceMonth>=j.ControllerSince));
            if(duplicate)throw new InvalidOperationException("A single petition cannot generate a second executable warrant");
        }
    }
}
