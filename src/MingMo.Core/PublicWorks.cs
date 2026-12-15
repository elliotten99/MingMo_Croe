using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    public static class PublicWorks
    {
        public static DomainState Initial(Opening opening)
        {
            var state=new DomainState();
            foreach (var r in opening.Regions.Values)
            {
                var row=state.Row(r.Id);
                row.Text["controller"]=r.Controller;
                row.Text["collector"]=r.Controller;
                row.Numbers["backlog"]=r.Controller==r.LegalPolity?0:1;
            }
            return state;
        }

        public static DomainPlan Plan(MonthInput input)
        {
            var output=new DomainPlan();
            foreach (var pair in input.State.Rows)
            {
                var row=output.State.Row(pair.Key);
                foreach (var n in pair.Value.Numbers) row.Numbers[n.Key]=n.Value;
                foreach (var t in pair.Value.Text) row.Text[t.Key]=t.Value;
                row.Refs.AddRange(pair.Value.Refs);
            }
            var roads=Economy.Roads.ForHire(input,input.Opening.Routes.Values);
            foreach (var rid in input.Opening.Regions.Keys) Perform(input,output,rid);
            foreach (var p in input.Opening.Polities.Values) Fund(input,output,roads,p);
            return output;
        }

        private static void Perform(MonthInput input,DomainPlan output,string rid)
        {
            var office=output.State.Row(rid);
            var j=input.Jurisdictions[rid];
            long backlog=office.N("backlog")-office.N("registrar_backlog"), works=office.N("works"), slots=office.N("slots");
            if (office.S("collector")!=j.Collector) ++backlog;
            if (office.S("controller")!=j.Controller) ++backlog;
            office.Text["collector"]=j.Collector;
            office.Text["controller"]=j.Controller;
            // Bind real work to the locally observed service chosen when
            // labor was called. A completed work does not move every month
            // to whichever route currently has the highest demand.
            bool dynamicRoads=input.Environment.Rows.TryGetValue("relay/"+rid,out var traffic);
            var localRoads=input.Opening.Routes.Values.Where(e=>e.Origin==rid);
            string preferred=dynamicRoads?localRoads.Where(e=>traffic.N(e.Id)>0)
                .OrderByDescending(e=>traffic.N(e.Id)).ThenBy(e=>e.Id,StringComparer.Ordinal)
                .Select(e=>e.Id).FirstOrDefault()??"":"";
            if (input.Month%6==0 && works>0)
            {
                --works;
                if(dynamicRoads)
                {
                    string expired=localRoads.Where(e=>office.N("maintained/"+e.Id)>0)
                        .OrderBy(e=>traffic.N(e.Id)).ThenBy(e=>e.Id,StringComparer.Ordinal).Select(e=>e.Id).FirstOrDefault();
                    if(expired!=null)office.Numbers["maintained/"+expired]--;
                }
            }
            bool timed=Continuity.AppointmentBook.Timed(input);
            if(timed)Continuity.AppointmentBook.Review(input,output,rid,ref backlog,ref slots);
            else if (input.Month%4==0 && slots>0) --slots;
            long remaining=Math.Max(0,input.Accounts[rid].AbleWorkers/25), used=0;
            bool clothRequired=input.PreviousFacts.TryGetValue("nonfarm",out var industrial);
            long stock=office.N("cloth_stock"),clothUsed=0;
            if (clothRequired && office.N("cloth_receipt_month",-1)<input.Month-1)
            {
                long received=industrial.Where(f=>f.Topic=="cloth_provided" && f.Subject==rid).Sum(f=>f.N("amount"));
                if(industrial.Any(f=>f.Topic=="cloth_provided" && f.Subject==rid && f.N("amount")<0)) throw new InvalidOperationException("Negative public cloth delivery");
                office.Numbers["cloth_receipt_month"]=input.Month-1;
                office.Numbers["cloth_received"]=checked(office.N("cloth_received")+received);
                stock=checked(stock+received);
                foreach(var delivery in industrial.Where(f=>f.Topic=="cloth_provided" && f.Subject==rid))
                    LocalInstitutions.Store(output.State,rid,"cloth",delivery.N("amount"),delivery,input.Month-1);
            }
            bool actual=Game.IsEmploymentBaseline(input.Options);
            Record road=null;
            if(actual)
            {
                // Like recovery shifts, a call in M is worked in M+1 and reported in M+2.
                road=output.State.Row("road_shift/"+rid+"/"+(input.Month%2));
                if(road.N("work_month")==input.Month-1 && road.N("requested")>0)
                {
                    Fact crew=input.PreviousFacts.TryGetValue("environment",out var prior)
                        ? prior.SingleOrDefault(f=>f.Subject==rid && f.Topic=="region_social_settled" && f.N("month")==input.Month-1) : null;
                    long done=Math.Min(8-works,Math.Min(road.N("requested"),World.RoutineWorkers(crew)));
                    if(clothRequired)done=Math.Min(done,stock);
                    var result=new Fact {Topic=done>0?"public_service_performed":"route_upkeep_unfilled",Subject=rid,Basis=road.S("basis")};
                    result.Text["polity"]=road.S("polity");result.Text["purpose"]="route_upkeep";
                    result.Numbers["funded"]=road.N("funded");result.Numbers["requested"]=road.N("requested");
                    result.Numbers["units"]=result.Numbers["workers_used"]=done;
                    result.Numbers["labor_month"]=input.Month-1;result.Numbers["effective_month"]=input.Month+1;
                    if(crew!=null)result.Refs.Add(crew.Basis.Length>0?crew.Basis:"region_social_settled/"+rid+"/"+(input.Month-1));
                    if(clothRequired && done>0)
                    {
                        stock-=done;clothUsed+=done;
                        LocalInstitutions.Consume(output.State,rid,"cloth",done,result);
                    }
                    if(dynamicRoads)
                    {
                        string edge=road.S("edge");
                        if(edge=="" || !localRoads.Any(e=>e.Id==edge))throw new InvalidOperationException("Unassigned upkeep");
                        result.Text["edge"]=edge;
                        string key="maintained/"+edge;
                        office.Numbers[key]=checked(office.N(key)+done);
                    }
                    works+=done;output.Facts.Add(result);
                }
                road.Numbers["requested"]=road.Numbers["funded"]=0;
            }
            var receipts=input.Observations("region:"+rid,"investment_settled")
                .OrderBy(v=>v.SourceMonth).ThenBy(v=>v.Source,StringComparer.Ordinal).ThenBy(v=>v.Values.S("purpose"),StringComparer.Ordinal).ToList();
            if(timed)Continuity.JusticeBook.Open(input,output.State,office,rid);
            foreach(var notice in receipts.Where(o=>o.Values.S("purpose")=="civil_justice"))
            {
                var v=notice.Values;string key="justice_payment/"+notice.Source;
                if(v.S("region")!=rid || notice.Source!="treasury:"+v.S("polity") || notice.SourceMonth<=office.N(key) ||
                   notice.ReceivedMonth<=0 || notice.ReceivedMonth>input.Month || notice.SourceMonth>=input.Month) continue;
                office.Numbers[key]=notice.SourceMonth;
                if(v.S("polity")!=j.Controller || v.N("amount")<=0) continue;
                if(timed && !Continuity.JusticeBook.Fund(input,output.State,rid,notice))continue;
                office.Numbers["justice_credits"]=checked(office.N("justice_credits")+v.N("amount"));
                office.Numbers["justice_financed"]=checked(office.N("justice_financed")+v.N("amount"));
            }
            RegionalOfficeDuty.Open(input,output,rid);
            long reserved=RegionalOffice.Prepare(input,output,rid);
            CivilJustice.Process(input,output,rid,office,reserved);
            RegionalOffice.Work(input,output,rid,reserved);
            bool localBoard=LocalInstitutions.QualifiedCandidates(input,office,rid)!=long.MaxValue;
            if(localBoard || timed)LocalInstitutions.OpenSelection(input,output,rid);
            foreach (var notice in receipts.Where(o=>o.Values.S("purpose")!="civil_justice"))
            {
                var v=notice.Values;
                string pid=v.S("polity"), purpose=v.S("purpose"), key="receipt/"+notice.Source+"/"+purpose;
                if (v.S("region")!=rid || notice.SourceMonth<=office.N(key)) continue;
                office.Numbers[key]=notice.SourceMonth;
                if (pid!=j.Controller && pid!=j.Collector) continue;
                long funded=v.N("amount"), service=Math.Min(remaining,funded);
                if (purpose=="commission_review")
                {
                    if(localBoard || timed){LocalInstitutions.Commission(input,output,rid,notice);continue;}
                    long left=Math.Max(0,input.Accounts[rid].QualifiedServiceWorkers-output.OfficeHoursUsed[rid]);
                    service=Math.Min(Math.Min(service,left),backlog);
                    output.OfficeHoursUsed[rid]=checked(output.OfficeHoursUsed[rid]+service);
                    backlog-=service;
                    slots=Math.Min(4,slots+service);
                    office.Numbers["appointments_reviewed"]=office.N("appointments_reviewed")+service;
                }
                else if (purpose=="route_upkeep")
                {
                    if(dynamicRoads && preferred=="")continue;
                    service=Math.Min(service,8-works);
                    if(actual)
                    {
                        service=Math.Min(service,8-works-used);
                        if(clothRequired)service=Math.Min(service,Math.Max(0,stock-used));
                        if(service<=0)continue;
                        road.Numbers["work_month"]=input.Month+1;
                        road.Numbers["requested"]+=service;
                        road.Numbers["funded"]=checked(road.N("funded")+funded);
                        road.Text["basis"]=notice.BatchId;road.Text["polity"]=pid;
                        var call=new Fact {Topic="route_upkeep_requested",Subject=rid,Basis=notice.BatchId};
                        call.Numbers["work_month"]=input.Month+1;call.Numbers["requested"]=service;
                        if(dynamicRoads)road.Text["edge"]=call.Text["edge"]=preferred;
                        call.Numbers["funded"]=funded;call.Refs.Add(notice.Id);
                        output.Facts.Add(call);
                        remaining-=service;used+=service;
                        continue;
                    }
                    if(clothRequired) {service=Math.Min(service,stock);stock-=service;clothUsed+=service;}
                    if(dynamicRoads)
                    {
                        string assignedLane="maintained/"+preferred;
                        office.Numbers[assignedLane]=checked(office.N(assignedLane)+service);
                    }
                    works+=service;
                }
                else continue;
                if (service<=0) continue;
                remaining-=service;
                if(purpose=="route_upkeep")used+=service;
                var fact=new Fact { Topic="public_service_performed",Subject=rid,Basis=notice.BatchId };
                fact.Text["purpose"]=purpose; fact.Text["polity"]=pid;
                fact.Numbers["units"]=service; fact.Numbers["funded"]=funded; fact.Numbers["effective_month"]=input.Month+1;
                if(purpose=="route_upkeep" && clothRequired)LocalInstitutions.Consume(output.State,rid,"cloth",service,fact);
                output.Facts.Add(fact);
            }
            long registrarVacancy=localBoard?RegionalOfficeDuty.Staff(input,output,rid):0;
            if(localBoard)LocalInstitutions.SelectOfficers(input,output,rid,office,ref backlog,ref slots);
            long recoveryLabor=LocalInstitutions.Work(input,output,rid,office,used,ref stock,ref clothUsed);
            ClericalServiceGroup.Review(input,output,rid,office);
            office.Numbers["cloth_stock"]=stock;
            office.Numbers["cloth_used_this_month"]=clothUsed;
            office.Numbers["cloth_used"]=checked(office.N("cloth_used")+clothUsed);
            office.Numbers["works"]=works;
            if(RegionalOfficeDuty.Enabled(input,rid))office.Numbers["registrar_backlog"]=registrarVacancy;
            office.Numbers["backlog"]=checked(backlog+registrarVacancy);
            office.Numbers["slots"]=slots;
            office.Numbers["public_labor"]=checked(used+recoveryLabor);
            output.AdminBonus[rid]=slots;
            if(dynamicRoads)
            {
                long assigned=0;
                foreach(var lane in localRoads)
                {
                    long slotsHere=office.N("maintained/"+lane.Id);
                    if(slotsHere>0)output.CapacityBonus[lane.Id]=slotsHere;
                    assigned+=slotsHere;
                }
                if(assigned!=works)throw new InvalidOperationException("Misdirected upkeep for "+rid);
            }
            else if (works>0)
            {
                var lane=localRoads
                    .OrderByDescending(e=>e.Capacity).ThenBy(e=>e.Id,StringComparer.Ordinal).FirstOrDefault();
                if (lane!=null) output.CapacityBonus[lane.Id]=works;
            }
        }

        private static void Fund(MonthInput input,DomainPlan output,Economy.Roads roads,PolitySpec p)
        {
            var previous=output.State.Row("budget/"+p.Id);
            long free=input.Accounts["treasury:"+p.Id].Silver-p.N("reserve");
            if (!p.Active || free<=0 || input.Month-previous.N("month",-4)<3) return;
            var choices=new List<(string Place,string Purpose,long Need,long Works,Economy.Path Route,string Basis)>();
            foreach (var r in input.Opening.Regions.Values)
            {
                var report=input.Observations("polity:"+p.Id,"regional_return").FirstOrDefault(o=>o.Source=="region:"+r.Id);
                long court=CivilJustice.FundingDemand(input,p.Id,r.Id);
                var register=RegionalOffice.Application(input,previous,p.Id,r.Id);
                if (r.Id!=p.Seat && register==null && court==0 && (report==null || !report.Values.Numbers.ContainsKey("public_works"))) continue;
                var seat=output.State.Row(p.Seat);
                var route=roads.Find(p.Seat,r.Id);
                if(route==null)continue;
                if(register!=null)
                {
                    string awaiting="register_waiting_since/"+r.Id;
                    if(!previous.Numbers.ContainsKey(awaiting))previous.Numbers[awaiting]=register.SourceMonth;
                    long age=Math.Max(0,input.Month-previous.N(awaiting));
                    long priority=Math.Min(3,register.Values.N("register_due"))+age/3;
                    choices.Add((r.Id,RegionalOffice.Purpose,priority,0,route,register.Id));
                }
                else previous.Numbers.Remove("register_waiting_since/"+r.Id);
                if(court>0)
                {
                    var notice=input.Observations("polity:"+p.Id,"justice_service_demand").First(n=>n.Source=="region:"+r.Id);
                    choices.Add((r.Id,"civil_justice",court,0,route,notice.Id));
                }
                string collector= r.Id==p.Seat ? seat.S("collector") : report?.Values.S("collector");
                if (p.Id!=collector) continue;
                long reviews=r.Id==p.Seat ? seat.N("backlog") : report.Values.N("public_backlog");
                long works=r.Id==p.Seat ? seat.N("works") : report.Values.N("public_works");
                if (reviews==0 && works>=5) continue;
                choices.Add((r.Id,reviews>0?"commission_review":"route_upkeep",reviews,works,route,
                    report?.BatchId??"seat/"+p.Seat));
            }
            if (choices.Count==0) return;
            // A fresh unmet register can secure a turn after another service has
            // been funded. It cannot monopolize the next appropriation.
            var pool=choices.AsEnumerable();
            if(previous.S("purpose")==RegionalOffice.Purpose && choices.Any(x=>x.Purpose!=RegionalOffice.Purpose))
                pool=pool.Where(x=>x.Purpose!=RegionalOffice.Purpose);
            var completed=RegionalOffice.CompletedCommission(input,previous,p.Id);
            bool extend=completed!=null && pool.Any(x=>x.Purpose==RegionalOffice.Purpose && x.Place!=completed.Values.S("region"));
            if(extend)pool=pool.Where(x=>x.Purpose==RegionalOffice.Purpose && x.Place!=completed.Values.S("region"));
            var c=pool.OrderByDescending(x=>x.Need).ThenBy(x=>x.Works).ThenBy(x=>x.Place==previous.S("region"))
                .ThenBy(x=>x.Route.Days).ThenBy(x=>x.Place,StringComparer.Ordinal).First();
            long limit=c.Purpose=="civil_justice"?Math.Min(3,c.Need):2;
            if(c.Purpose==RegionalOffice.Purpose)
            {
                var application=RegionalOffice.Application(input,previous,p.Id,c.Place);
                limit=Math.Min(2,application.Values.N("units"));
            }
            var claim=new FlowProposal { Kind="investment",Origin="treasury:"+p.Id,Destination=c.Place,
                Route=c.Route.Edges.ToList(),Silver=Math.Min(limit,free),Priority=24,Purpose=c.Purpose,Basis=c.Basis };
            output.Flows.Add(claim);
            var fact=new Fact { Topic="public_appropriation_proposed",Subject=c.Place,Basis=c.Basis };
            if(extend)
            {
                if(Game.IsEmploymentBaseline(input.Options))fact.Numbers["completion_source_month"]=completed.SourceMonth;
                else previous.Numbers["completed_commission_used"]=completed.SourceMonth;
                fact.Text["reason"]="extend_completed_register";fact.Text["previous_office"]=completed.Values.S("region");
                fact.Refs.Add(completed.Id);fact.Refs.AddRange(completed.Values.Refs);
            }
            fact.Text["polity"]=p.Id;fact.Text["purpose"]=c.Purpose;fact.Numbers["amount"]=claim.Silver;
            output.Facts.Add(fact);
            if(!Game.IsEmploymentBaseline(input.Options))CommitAllocation(previous,fact,input.Month);
        }

        // Only dispatch spends a funding turn. Unfilled petitions retain their
        // original place in the queue and their commission-extension evidence.
        internal static void CommitAllocation(Record budget,Fact proposal,int month)
        {
            budget.Numbers["month"]=month;
            budget.Text["region"]=proposal.Subject;
            budget.Text["purpose"]=proposal.S("purpose");
            if(proposal.S("purpose")==RegionalOffice.Purpose)
            {
                budget.Text["last_register_place"]=proposal.Subject;
                budget.Numbers["register_allocation/"+proposal.Subject]=month;
                budget.Numbers.Remove("register_waiting_since/"+proposal.Subject);
            }
            if(proposal.N("completion_source_month")>0)
                budget.Numbers["completed_commission_used"]=proposal.N("completion_source_month");
        }
    }
}
