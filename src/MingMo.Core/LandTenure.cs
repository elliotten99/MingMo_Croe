using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;

namespace MingMo.Core
{
    // Aggregate holdings, not surveyed parcels or a historical national rent model.
    // Only this domain changes rights. World owns cash, residents and rent payment.
    public static partial class LandTenure
    {
        // This compatibility flag is for the former synthetic fixture only.
        // A regional count cannot identify the deceased owner of a private holding.
        public const string SyntheticRegionalDeathInheritance = "synthetic_regional_death_inheritance";

        private static string Num(long n) { return n.ToString(CultureInfo.InvariantCulture); }
        private static void Need(bool ok,string message) { if(!ok)throw new ArgumentException(message); }
        private static long Scale(long amount,long numerator,long denominator)
        { Need(amount>=0 && numerator>=0 && denominator>0,"Invalid land ratio");return checked((long)((BigInteger)amount*numerator/denominator)); }
        private static void Set(Record r,string key,long value) { if(!r.Numbers.ContainsKey(key))r.Numbers.Add(key,value); }
        private static string Holder(string rid,string role) {return "private:"+rid+":"+role;}
        public static void ConfigureOpening(Opening opening)
        {
            foreach(var pair in opening.Regions)
            {
                string id=pair.Key;var r=pair.Value;bool xiuning=id=="nanjing";
                Set(r,"land_units",r.People);Set(r,"tenure_holding_units",Math.Max(1,r.People/8));Set(r,"tenure_layers_enabled",xiuning?2:1);
                Set(r,"rent_silver_per_harvest",xiuning?4:2);Set(r,"head_rent_silver_per_harvest",2);
                Set(r,"operating_term_months",12);Set(r,"succession_death_threshold",Math.Max(2,r.People/100));
                Set(r,"interim_operating_bp",5000);Set(r,"land_labor_due",Math.Max(1,r.People/150));
                Set(r,"fiber_land_units",0);Set(r,"fiber_start_month",4);Set(r,"fiber_harvest_month",10);
                r.Text["land_numeric_basis"]="synthetic_area_rent_and_decision_parameters";
                r.Text["land_locality"]=xiuning?"徽州府休宁县材料样区":"synthetic regional holding";
                r.Text["land_source_ref"]=xiuning?"xiuning_tenancy_transcription":"synthetic_tenure_no_regional_calibration";
                AddHolder(opening,id,"land_title",0);AddHolder(opening,id,"land_heir",0);
                if(xiuning) {AddHolder(opening,id,"land_head",2);AddHolder(opening,id,"land_head_next",4);}
                ValidateProfile(r);
            }
            opening.Metadata.Text["land_units"]="Synthetic area units, not historical mu; balances are disjoint private holders carved from existing regional silver.";
            opening.Metadata.Text["land_layers"]="Two rent layers only in the Huizhou Xiuning material subarea, carried by nanjing aggregate. Academic transcription, 1641–42; original deed not inspected. Other regions' tenancy is synthetic, not a historical claim.";
        }
        private static void AddHolder(Opening o,string region,string role,long silver)
        {
            string id=Holder(region,role);
            if(!o.PrivateHolders.ContainsKey(id))o.PrivateHolders.Add(id,new PrivateHolder {Id=id,Region=region,Role=role,OpeningSilver=silver});
        }
        private static void ValidateProfile(RegionSpec r)
        {
            foreach(string k in new[]{"land_units","tenure_holding_units","tenure_layers_enabled","rent_silver_per_harvest","head_rent_silver_per_harvest","operating_term_months","succession_death_threshold","interim_operating_bp","land_labor_due","fiber_land_units","fiber_start_month","fiber_harvest_month"})Need(r.Numbers.ContainsKey(k)&&r.N(k)>=0,"Missing explicit land profile: "+k);
            Need(r.N("land_units")>0&&r.N("tenure_holding_units")>0&&r.N("tenure_holding_units")<=r.N("land_units")&&r.N("tenure_layers_enabled")>=1&&r.N("tenure_layers_enabled")<=2&&r.N("operating_term_months")>0&&r.N("succession_death_threshold")>0&&r.N("interim_operating_bp")<=10000,"Invalid land profile");
            Need(r.N("fiber_start_month")>=1&&r.N("fiber_start_month")<=r.N("fiber_harvest_month")&&r.N("fiber_harvest_month")<=12&&r.N("fiber_land_units")<=r.N("land_units"),"Invalid fibre season/area");
            PlantMaterials.Validate(r);
            Need(r.N("tenure_layers_enabled")!=2||(r.Id=="nanjing"&&r.S("land_source_ref")=="xiuning_tenancy_transcription"),"Two-level rent exceeds the registered local source scope");
        }
        public static DomainState Initial(Opening opening)
        {
            var result=new DomainState();result.Row("meta").Numbers["month"]=0;result.Row("meta").Text["schema"]="land-tenure/1";
            foreach(var p in opening.Regions)
            {
                var cfg=p.Value;ValidateProfile(cfg);var r=result.Row("parcel/"+p.Key+"/holding");
                r.Text["parcel_id"]=p.Key+"/holding";r.Text["region"]=p.Key;r.Text["title_owner"]=Holder(p.Key,"land_title");
                r.Text["operating_holder"]=cfg.N("tenure_layers_enabled")==2?Holder(p.Key,"land_head"):p.Key;
                r.Text["cultivator"]=p.Key;r.Text["source_ref"]=cfg.S("land_source_ref");r.Text["locality"]=cfg.S("land_locality");
                r.Numbers["land_units"]=cfg.N("tenure_holding_units");r.Numbers["right_version"]=1;r.Numbers["operating_version"]=1;
                r.Numbers["operating_expires"]=cfg.N("operating_term_months");r.Numbers["operating_transferable"]=1;
                r.Numbers["seen_deaths"]=0;r.Numbers["inheritance_started"]=0;r.Numbers["last_rent_harvest"]=0;
                var local=result.Row("area/"+p.Key);local.Text["region"]=p.Key;local.Text["unaffected_title"]=p.Key;local.Text["unaffected_operator"]=p.Key;
                local.Numbers["land_units"]=cfg.N("land_units");local.Numbers["unaffected_land_units"]=cfg.N("land_units")-cfg.N("tenure_holding_units");local.Numbers["fiber_cycle"]=0;local.Numbers["locked_fiber"]=0;local.Numbers["locked_grain"]=cfg.N("land_units");local.Numbers["locked_bast"]=0;
            }
            return result;
        }
        private static DomainState Copy(DomainState state)
        {
            var copy=new DomainState();foreach(var p in state.Rows){var r=copy.Row(p.Key);foreach(var v in p.Value.Numbers)r.Numbers.Add(v.Key,v.Value);foreach(var v in p.Value.Text)r.Text.Add(v.Key,v.Value);r.Refs.AddRange(p.Value.Refs);}return copy;
        }
        private static bool Enabled(MonthInput input,string key)
        {return !input.Options.Parameters.TryGetValue("land",out var p)||p.N(key,1)!=0;}
        private static IEnumerable<Fact> Previous(MonthInput input,string domain)
        {return input.PreviousFacts.TryGetValue(domain,out var facts)?facts:Enumerable.Empty<Fact>();}
        private static void Emit(DomainPlan plan,string topic,string subject,string basis,Record values)
        {var fact=new Fact {Topic=topic,Subject=subject,Basis=basis};foreach(var n in values.Numbers)fact.Numbers.Add(n.Key,n.Value);foreach(var s in values.Text)fact.Text.Add(s.Key,s.Value);fact.Refs.AddRange(values.Refs);plan.Facts.Add(fact);}
        private static void Send(DomainPlan plan,string rid,string topic,Record values)
        {plan.Signals.Add(new Signal {Sender="region:"+rid,Recipient="region:"+rid,Topic=topic,Lag=1,Values=values});}
        private static void ReadPayments(MonthInput input,DomainPlan plan,string rid)
        {
            foreach(var o in input.Observations("region:"+rid,"rent_settled").OrderBy(o=>o.ReceivedMonth).ThenBy(o=>o.Id,StringComparer.Ordinal))
            {
                if(o.Source!="region:"+rid||o.ReceivedMonth>input.Month||o.ReceivedMonth<=0||o.SourceMonth>=input.Month||plan.State.Rows.ContainsKey("seen/"+o.Id))continue;
                string id=o.Values.S("obligation_id");
                if(!plan.State.Rows.TryGetValue("rent/"+id,out var rent)||rent.S("region")!=rid||rent.S("payer")!=o.Values.S("payer")||rent.S("payee")!=o.Values.S("payee"))continue;
                long paid=o.Values.N("paid",-1);if(paid<rent.N("paid")||paid>rent.N("assessed")||o.Values.Refs.Count==0)continue;
                rent.Numbers["paid"]=paid;rent.Numbers["arrears"]=rent.N("assessed")-paid;rent.Refs.Add(o.Id);plan.State.Row("seen/"+o.Id).Text["kind"]="rent_receipt";
            }
        }
        private static bool DeliveredLocal(Observation notice,string address,int throughMonth)
        {
            return notice.Status=="received" && notice.Id.Length>0 && notice.Source==address &&
                notice.SourceMonth>0 && notice.SourceMonth<notice.ReceivedMonth && notice.ReceivedMonth<=throughMonth;
        }

        private static bool SameTitleCase(Record submitted,Record pending)
        {
            return submitted.S("case_id")==pending.S("case_id") &&
                submitted.S("parcel_id")==pending.S("parcel_id") &&
                submitted.S("region")==pending.S("region") && submitted.S("right_kind")=="title" &&
                submitted.S("from")==pending.S("from") && submitted.S("to")==pending.S("to") &&
                submitted.N("expected_version",-1)==pending.N("expected_version") &&
                submitted.N("area",-1)==pending.N("area");
        }

        internal static void Warrant(MonthInput input,DomainPlan plan,string rid,Record parcel,bool daily=false)
        {
            if(!daily && Game.ReadBaseline(input.Options)==Game.WorldBaseline)return;
            string address="region:"+rid;
            var petitions=input.Observations(address,"inheritance_petition").ToList();
            foreach(var o in input.Observations(address,"inheritance_warrant").OrderBy(o=>o.ReceivedMonth).ThenBy(o=>o.Id,StringComparer.Ordinal))
            {
                if(!DeliveredLocal(o,address,input.Month)||plan.State.Rows.ContainsKey("seen/"+o.Id))continue;
                var order=o.Values;
                string caseId=order.S("case_id");
                long decided=order.N("decided_month",-1);
                if(!plan.State.Rows.TryGetValue("case/"+caseId,out var pending) || pending.S("status")!="pending"
                    || pending.S("parcel_id")!=parcel.S("parcel_id") || pending.S("region")!=rid
                    || !SameTitleCase(order,pending) || order.N("limit",-1)!=order.N("area")
                    || decided<pending.N("as_of") || decided>o.SourceMonth
                    || !petitions.Any(p=>DeliveredLocal(p,address,(int)decided) && order.Refs.Contains(p.Id)
                        && SameTitleCase(p.Values,pending) && p.Values.N("as_of",-1)==pending.N("as_of")))
                    continue;

                bool current=input.Jurisdictions.TryGetValue(rid,out var court) && order.S("jurisdiction")==court.Controller &&
                    (!Game.IsEmploymentBaseline(input.Options) || decided>=court.ControllerSince);
                bool validTitle=order.S("from")==parcel.S("title_owner")
                    && order.N("expected_version")==parcel.N("right_version")
                    && pending.N("area")==parcel.N("land_units");
                bool applies=validTitle && current && Enabled(input,"inheritance_confirm_enabled");
                var receipt=new Record();foreach(var t in order.Text)receipt.Text[t.Key]=t.Value;receipt.Text["observation_key"]=caseId+"/execution";receipt.Text["result"]=applies?"applied":"refused";receipt.Numbers["area"]=applies?pending.N("area"):0;receipt.Numbers["expected_version"]=order.N("expected_version");receipt.Numbers["executed_month"]=input.Month;receipt.Refs.Add(o.Id);
                if(applies){parcel.Text["title_owner"]=pending.S("to");parcel.Numbers["right_version"]++;pending.Text["status"]="applied";pending.Numbers["executed_month"]=input.Month;pending.Refs.Add(o.Id);}
                bool retry=false;
                if(!applies && Game.IsEmploymentBaseline(input.Options))
                {
                    retry=validTitle && current;
                    if(retry && pending.S("deferred_warrant")==o.Id)continue;
                    receipt.Text["reason"]=!validTitle?"right_unavailable":!current?"jurisdiction_changed":"confirmation_suspended";
                    pending.Text["refusal"]=receipt.S("reason");
                    if(retry)pending.Text["deferred_warrant"]=o.Id;
                    if(!validTitle)pending.Text["status"]="closed_title_changed";
                }
                Send(plan,rid,"inheritance_execution_receipt",receipt);
                Emit(plan,!applies && Game.IsEmploymentBaseline(input.Options)?"inheritance_returned":"inheritance_executed",caseId,o.Id,receipt);
                if(!retry)plan.State.Row("seen/"+o.Id).Text["kind"]="inheritance_warrant";
            }
        }
        // While the title is disputed an expired lease is not renewed.
        // Keep a time-bounded record of the restricted area under the existing
        // operator. A fresh review never increases the configured interim cap.
        private static void Interim(MonthInput input,DomainPlan plan,Record parcel,RegionSpec cfg,
            bool pending,long units)
        {
            long expires=parcel.N("interim_through");
            if(!pending && expires==0)return;
            if(pending && expires>=input.Month)return;
            string key=parcel.S("inheritance_case");
            var status=plan.State.Rows["case/"+key];
            var facts=new Record { Text={["region"]=parcel.S("region"),["title_owner"]=parcel.S("title_owner"),
                ["operating_holder"]=parcel.S("operating_holder"),["case_status"]=status.S("status")},
                Numbers={["month"]=input.Month,["operating_units"]=units,["right_version"]=parcel.N("right_version")},
                Refs={key}};
            if(pending)
            {
                long through=checked(input.Month+cfg.N("operating_term_months")-1);
                facts.Numbers["through"]=parcel.Numbers["interim_through"]=through;
                facts.Numbers["prior_through"]=expires;
                if(status.S("deferred_warrant")!="")facts.Refs.Add(status.S("deferred_warrant"));
            }
            else parcel.Numbers.Remove("interim_through");
            Emit(plan,pending?"land_interim_reviewed":"land_interim_closed",parcel.S("parcel_id"),key,facts);
        }
        private static void Inheritance(MonthInput input,DomainPlan plan,string rid,RegionSpec cfg,Record parcel)
        {
            long deaths=input.Accounts[rid].Deaths;Need(deaths>=parcel.N("seen_deaths"),"Deaths went backwards");
            bool synthetic=input.Options.Parameters.TryGetValue("land",out var policy)
                && policy.N(SyntheticRegionalDeathInheritance)==1;
            if(Game.ReadBaseline(input.Options)==Game.WorldBaseline)
            {
                var claim=World.EstateClaim(input,rid,parcel);
                if(claim!=null)
                {
                    string id=claim.S("case_id");
                    plan.State.Rows.Add("case/"+id,claim);
                    parcel.Numbers["inheritance_started"]=1;
                    parcel.Text["inheritance_case"]=id;
                    Send(plan,rid,"inheritance_petition",CopyRow(claim));
                    Emit(plan,"inheritance_pending",id,claim.Refs[0],claim);
                }
            }
            else if(synthetic&&parcel.N("inheritance_started")==0&&deaths>=cfg.N("succession_death_threshold"))
            {
                string caseId="inheritance/"+parcel.S("parcel_id")+"/generation1";var c=plan.State.Row("case/"+caseId);
                c.Text["case_id"]=caseId;c.Text["parcel_id"]=parcel.S("parcel_id");c.Text["region"]=rid;c.Text["from"]=parcel.S("title_owner");c.Text["to"]=Holder(rid,"land_heir");c.Text["right_kind"]="title";c.Text["status"]="pending";c.Text["observation_key"]=caseId;
                c.Text["cause_basis"]="synthetic_regional_death_threshold";
                c.Numbers["expected_version"]=parcel.N("right_version");c.Numbers["area"]=parcel.N("land_units");c.Numbers["as_of"]=input.Month;c.Numbers["death_source_total"]=deaths;c.Refs.Add("land/"+parcel.S("parcel_id")+"/death-threshold/"+Num(deaths));
                parcel.Numbers["inheritance_started"]=1;parcel.Text["inheritance_case"]=caseId;Send(plan,rid,"inheritance_petition",CopyRow(c));Emit(plan,"inheritance_pending",caseId,c.Refs[0],c);
            }
            parcel.Numbers["seen_deaths"]=deaths;
        }
        private static Record CopyRow(Record source)
        {var r=new Record();foreach(var n in source.Numbers)r.Numbers.Add(n.Key,n.Value);foreach(var t in source.Text)r.Text.Add(t.Key,t.Value);r.Refs.AddRange(source.Refs);return r;}
        private static long Arrears(DomainState state,string payer)
        {return state.Rows.Where(p=>p.Key.StartsWith("rent/",StringComparison.Ordinal)&&p.Value.S("payer")==payer).Sum(p=>p.Value.N("arrears"));}
        private static void Assess(MonthInput input,DomainPlan plan,string rid,RegionSpec cfg,Record parcel)
        {
            var harvest=Previous(input,"environment").Where(f=>f.Topic=="region_environment_settled"&&f.Subject==rid&&f.N("harvest")==1&&f.N("month")==input.Month-1).FirstOrDefault();
            if(harvest!=null&&parcel.N("last_rent_harvest")<input.Month-1)
            {
                parcel.Numbers["last_rent_harvest"]=input.Month-1;
                Need(plan.State.Rows.TryGetValue("plan/"+rid+"/"+Num(input.Month-1),out var prior),"Harvest rent lacks the original period rights");
                AddRent(plan,rid,parcel,input.Month,1,rid,cfg.N("tenure_layers_enabled")==2?prior.S("operating_holder"):prior.S("title_owner"),cfg.N("rent_silver_per_harvest"));
                if(cfg.N("tenure_layers_enabled")==2)AddRent(plan,rid,parcel,input.Month,2,prior.S("operating_holder"),prior.S("title_owner"),cfg.N("head_rent_silver_per_harvest"));
            }
            if(Game.ReadBaseline(input.Options)==Game.WorldBaseline)return;
            var rents = plan.State.Rows.Where(p => p.Key.StartsWith("rent/",StringComparison.Ordinal)
                && p.Value.S("region") == rid).ToList();
            bool privateChoice = input.Options.Parameters.TryGetValue("land", out var policy)
                && policy.N("private_rent_choice_enabled") == 1;
            var remaining = new Dictionary<string,long>(StringComparer.Ordinal);
            if (privateChoice)
                rents = rents.OrderBy(p => p.Value.N("due")).ThenBy(p => p.Key, StringComparer.Ordinal).ToList();
            foreach (var claim in rents)
            {
                var rent = claim.Value;
                string id = claim.Key.Substring(5), payerId = rent.S("payer");
                long committed = input.RentClaims.TryGetValue(id, out var actual) ? actual.InPayment : 0;
                if (!input.Accounts.TryGetValue(payerId, out var payer))
                    continue;
                bool ownRent = privateChoice && rent.S("tier") == "2"
                    && input.Opening.PrivateHolders.TryGetValue(payerId, out var holder)
                    && holder.Region == rid && payer.Location == rid
                    && (holder.Role == "land_head" || holder.Role == "land_head_next");
                long paid = ownRent && actual != null ? actual.Paid : rent.N("paid");
                long unpaid = Math.Max(0, rent.N("assessed") - paid - committed);
                if (unpaid == 0)
                    continue;
                long amount = Math.Min(unpaid, payer.Silver);
                if (ownRent)
                {
                    if (!remaining.TryGetValue(payerId, out var cash))
                        cash = Math.Max(0, payer.Silver - payer.WorkingCapital);
                    amount = Math.Min(unpaid, cash);
                    remaining[payerId] = cash - amount;

                    var choice = new Record();
                    choice.Text["payer"] = payerId;
                    choice.Text["payee"] = rent.S("payee");
                    choice.Text["choice"] = amount == 0 ? "await_unrestricted_silver" : "offer_oldest_due_rent";
                    choice.Numbers["due_month"] = rent.N("due");
                    choice.Numbers["unpaid_uncommitted"] = unpaid;
                    choice.Numbers["own_unrestricted_silver_before_choice"] = cash;
                    choice.Numbers["offered"] = amount;
                    Emit(plan, "private_rent_choice", id, id, choice);
                }
                if (amount > 0)
                    plan.Flows.Add(new FlowProposal {Kind="rent",Origin=payerId,Destination=rent.S("payee"),
                        Silver=amount,Basis=id,Purpose="land_rent",Priority=15});
            }
        }
        private static void AddRent(DomainPlan plan,string rid,Record parcel,int month,int tier,string payer,string payee,long amount)
        {
            if(amount==0)return;Need(payer!=payee,"Rent cannot pay the same holder");string id=parcel.S("parcel_id")+"/harvest/"+Num(month-1)+"/tier"+Num(tier);
            Need(!plan.State.Rows.ContainsKey("rent/"+id),"Rent assessment repeated");var r=plan.State.Row("rent/"+id);
            r.Text["payer"]=payer;r.Text["payee"]=payee;r.Text["region"]=rid;r.Text["parcel_id"]=parcel.S("parcel_id");r.Text["tier"]=Num(tier);r.Text["asset"]="silver";
            r.Numbers["due"]=month;r.Numbers["assessed"]=amount;r.Numbers["paid"]=0;r.Numbers["arrears"]=amount;r.Refs.Add("harvest/"+rid+"/"+Num(month-1));
            Emit(plan,"land_rent_assessed",id,r.Refs[0],r);
        }
        public static DomainPlan Plan(MonthInput input)
        {
            Need(input!=null&&input.State.Rows.TryGetValue("meta",out var meta)&&meta.S("schema")=="land-tenure/1"&&input.Month==meta.N("month")+1,"Land requires the same consecutive World month");
            var plan=new DomainPlan {State=Copy(input.State)};
            foreach(var pair in input.Opening.Regions)
            {
                string rid=pair.Key;var cfg=pair.Value;ValidateProfile(cfg);Need(input.Accounts.ContainsKey(rid),"Land lacks physical residents");
                Need(plan.State.Rows.TryGetValue("parcel/"+rid+"/holding",out var parcel),"Missing original parcel");
                Need(parcel.S("region")==rid&&parcel.N("land_units")==cfg.N("tenure_holding_units")&&input.Opening.PrivateHolders.ContainsKey(parcel.S("title_owner")),"Orphan or moved title");
                ReadPayments(input,plan,rid);Warrant(input,plan,rid,parcel);Inheritance(input,plan,rid,cfg,parcel);
                bool pending=parcel.Text.TryGetValue("inheritance_case",out var ci)&&plan.State.Rows["case/"+ci].S("status")=="pending";
                var local=plan.State.Rows["area/"+rid];Need(local.N("land_units")==cfg.N("land_units")&&local.N("unaffected_land_units")+parcel.N("land_units")==local.N("land_units"),"Land holding scope exceeded regional area");
                long holdingOperating=parcel.N("land_units");
                if(input.Month>parcel.N("operating_expires"))
                {
                    if(pending)holdingOperating=Scale(holdingOperating,cfg.N("interim_operating_bp"),10000);
                    else if(cfg.N("tenure_layers_enabled")==2 && VoluntaryTerms(input))
                        ReviewTerm(input,plan,rid,cfg,parcel);
                    else
                    {
                        string old=parcel.S("operating_holder"), candidate=Holder(rid,"land_head_next");
                        if(cfg.N("tenure_layers_enabled")==2&&old!=candidate&&Arrears(plan.State,old)>0&&input.RentClaims.Values.Any(c=>c.Payer==old&&c.DueMonth<input.Month&&c.Assessed-c.Paid-c.InPayment>0)&&input.Accounts.TryGetValue(old,out var incumbent)&&incumbent.Silver<cfg.N("head_rent_silver_per_harvest")&&input.Accounts.TryGetValue(candidate,out var successor)
                            &&successor.Silver-successor.WorkingCapital>=cfg.N("head_rent_silver_per_harvest")
                            &&Enabled(input,"operating_transfers_enabled"))
                        {parcel.Text["operating_holder"]=candidate;parcel.Numbers["operating_version"]++;var moved=CopyRow(parcel);moved.Text["from"]=old;moved.Text["to"]=candidate;moved.Text["consent_basis"]="old term expired; insolvent incumbent declines new term; funded successor accepts";Emit(plan,"operating_right_transferred",parcel.S("parcel_id"),"lease_expiry/"+Num(input.Month),moved);}
                        parcel.Numbers["operating_expires"]=checked(input.Month+cfg.N("operating_term_months")-1);
                    }
                }
                if(Game.IsEmploymentBaseline(input.Options) && (parcel.N("interim_through")>0 ||
                    pending && input.Month>parcel.N("operating_expires")))
                    Interim(input,plan,parcel,cfg,pending,holdingOperating);
                long operating=local.N("unaffected_land_units")+holdingOperating;
                int start=Math.Min(cfg.GrowingMonths.Count==0?1:cfg.GrowingMonths.Min(),checked((int)cfg.N("fiber_start_month")));
                bool season=input.MonthOfYear>=start&&input.MonthOfYear<=cfg.N("fiber_harvest_month");
                if(season&&local.N("fiber_cycle")!=input.Year)
                {
                    long demand=Previous(input,"nonfarm").Where(f=>f.Topic=="nonfarm_labor_requested"&&f.Subject==rid).Select(f=>f.N("workers")).DefaultIfEmpty(0).Max();
                    // A deliberate reserve is not proof that staple was unavailable.
                    // Require physical cover now and retain the old conservative
                    // reading when an earlier window has no breakdown.
                    var meals=Previous(input,"environment").SingleOrDefault(f=>
                        f.Topic=="region_environment_settled" && f.Subject==rid);
                    long shortage=meals?.N("meal_supply_gap",meals.N("hunger_shortfall"))??0;
                    var account=input.Accounts[rid];
                    bool canInvest=account.Grain>=account.Need && shortage==0;
                    long bastDemand=Previous(input,"nonfarm").Where(f=>f.Topic=="bast_input_requested"&&f.Subject==rid).Select(f=>f.N("units")).DefaultIfEmpty(0).Max();
                    var crop=PlantMaterials.Choose(cfg,holdingOperating,Enabled(input,"fiber_enabled")&&demand>0&&canInvest?cfg.N("fiber_land_units"):0,Enabled(input,"bast_enabled")&&canInvest?bastDemand:0,input.Accounts[rid]);
                    local.Numbers["locked_fiber"]=crop.N("fiber_land_units");local.Numbers["locked_bast"]=crop.N("bast_land_units");
                    local.Numbers["locked_grain"]=operating-local.N("locked_fiber")-local.N("locked_bast");local.Numbers["fiber_cycle"]=input.Year;
                }
                long bast=Math.Min(holdingOperating,local.N("locked_bast"));
                long fiber=season?Math.Min(holdingOperating-bast,local.N("locked_fiber")):0;
                long grain=local.N("fiber_cycle")==input.Year?Math.Min(Math.Max(0,operating-fiber-bast),local.N("locked_grain")):operating-bast;
                var bastCalendar=PlantMaterials.Calendar(cfg,input.Year,input.MonthOfYear);
                bool bastActive=bast>0&&input.MonthOfYear>=bastCalendar.N("bast_start_month")&&input.MonthOfYear<=bastCalendar.N("bast_harvest_month");
                bool grainActive=cfg.GrowingMonths.Contains(input.MonthOfYear),fiberActive=fiber>0&&input.MonthOfYear>=cfg.N("fiber_start_month")&&input.MonthOfYear<=cfg.N("fiber_harvest_month");
                var physical=plan.Land[rid]=new Record();physical.Text["parcel_id"]=parcel.S("parcel_id");physical.Text["region"]=rid;
                physical.Text["title_owner"]=parcel.S("title_owner");physical.Text["operating_holder"]=parcel.S("operating_holder");
                physical.Numbers["land_units"]=local.N("land_units");physical.Numbers["case_land_units"]=parcel.N("land_units");physical.Numbers["case_operating_units"]=holdingOperating;physical.Numbers["unaffected_land_units"]=local.N("unaffected_land_units");physical.Numbers["operating_units"]=operating;physical.Numbers["grain_land_units"]=grain;physical.Numbers["fiber_land_units"]=fiber;physical.Numbers["bast_land_units"]=bast;physical.Numbers["fallow_land_units"]=local.N("land_units")-grain-fiber-bast;
                physical.Numbers["grain_active_units"]=grainActive?grain:0;physical.Numbers["fiber_active_units"]=fiberActive?fiber:0;physical.Numbers["bast_active_units"]=bastActive?bast:0;
                physical.Numbers["planted_share_bp"]=Scale(grain,10000,local.N("land_units"));physical.Numbers["water_need_bp"]=Scale(checked(((grainActive?grain:0)+(fiberActive?fiber:0))*10000+(bastActive?bast:0)*cfg.N("bast_water_need_bp")),1,local.N("land_units"));
                physical.Numbers["land_labor_due"]=(grainActive||fiberActive||bastActive)?cfg.N("land_labor_due"):0;
                physical.Numbers["fiber_start_month"]=cfg.N("fiber_start_month");physical.Numbers["fiber_harvest_month"]=cfg.N("fiber_harvest_month");physical.Numbers["fiber_cycle"]=local.N("fiber_cycle");physical.Numbers["right_version"]=parcel.N("right_version");
                foreach(var field in bastCalendar.Numbers)physical.Numbers[field.Key]=field.Value;
                physical.Numbers["bast_season"]=local.N("fiber_cycle");
                Need(grain+fiber+bast<=operating&&operating<=local.N("land_units")&&fiber+bast<=holdingOperating,"Land area allocated twice");
                plan.State.Rows["plan/"+rid+"/"+Num(input.Month)]=CopyRow(physical);Emit(plan,"land_planned",rid,"land-rights/"+Num(parcel.N("right_version")),physical);
                Assess(input,plan,rid,cfg,parcel);
            }
            plan.State.Rows["meta"].Numbers["month"]=input.Month;return plan;
        }
    }
}
