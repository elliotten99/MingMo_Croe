using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    // Stock, qualification and worker-months belong to their original ledgers.
    // The quantities below are aggregate scenario costs, not measured period rates.
    internal static class LocalInstitutions
    {
        internal static bool Enabled(MonthInput i,string key)
        { return !i.Options.Parameters.TryGetValue("local_recovery",out var o) || o.N(key,1)!=0; }

        static void Add(Record row,string key,long n)
        { row.Numbers[key]=checked(row.N(key)+n); }

        static string Address(string rid) { return "region:"+rid; }

        static bool Reached(MonthInput i,Observation n)
        { return n.Status=="received" && n.Id.Length>0 && n.SourceMonth>0 && n.SourceMonth<n.ReceivedMonth && n.ReceivedMonth<=i.Month; }

        internal static Fact Prior(MonthInput i,string domain,string topic,string rid)
        {
            if(!i.PreviousFacts.TryGetValue(domain,out var fs))return null;
            return fs.SingleOrDefault(f=>f.Topic==topic && f.Subject==rid &&
                f.N("month",f.N("as_of",i.Month-1))==i.Month-1);
        }

        static string Evidence(Fact f,int m)
        { return f.Basis.Length>0?f.Basis:f.Topic+"/"+f.Subject+"/"+m.ToString(System.Globalization.CultureInfo.InvariantCulture); }

        internal static void Store(DomainState state,string rid,string asset,long units,Fact source,int month)
        {
            if(units==0)return;
            if(units<0)throw new InvalidOperationException("Negative public stores");
            var stock=state.Row("public_store/"+rid+"/"+asset);
            string basis=Evidence(source,month);
            if(!stock.Numbers.ContainsKey(basis))stock.Refs.Add(basis);
            Add(stock,basis,units);
        }

        internal static void Consume(DomainState state,string rid,string asset,long units,Fact outcome,Func<string,bool> eligible=null)
        {
            if(units==0)return;
            var stock=state.Row("public_store/"+rid+"/"+asset);
            while(units>0)
            {
                if(stock.Refs.Count==0)throw new InvalidOperationException("Public material lacks a delivered lot: "+rid+"/"+asset);
                string basis=eligible==null?stock.Refs[0]:stock.Refs.First(eligible);
                long used=Math.Min(units,stock.N(basis));
                if(used<=0)throw new InvalidOperationException("Nonpositive public stock lot");
                if(outcome!=null)
                {
                    if(!outcome.Refs.Contains(basis))outcome.Refs.Add(basis);
                    Add(outcome,"input/"+asset+"/"+basis,used);
                }
                units-=used;Add(stock,basis,-used);
                if(stock.N(basis)==0){stock.Refs.Remove(basis);stock.Numbers.Remove(basis);}
            }
        }

        static void ReceiveRepairLots(MonthInput i,DomainState state,string rid,Record stock)
        {
            if(!i.PreviousFacts.TryGetValue("settlement",out var settlements))return;
            foreach(var lot in settlements.Where(f=>f.Topic=="repair_materials_delivered" &&
                f.Subject==rid && f.N("as_of")==i.Month-1).OrderBy(f=>f.Basis,StringComparer.Ordinal))
                World.ReceiveRepairLot(state,rid,stock,lot,i.Month);
        }

        // One limited civil request per confirmed loss. Each subsequent kit
        // needs evidence that the preceding kit's work reduced an actual loss.
        static void ReviewRepairRequest(MonthInput i,DomainPlan p,string rid,Record stock,Fact pressure,Fact completed,bool held,BuildingWorks.Opportunity building,Observation market)
        {
            if(!i.Options.Parameters.TryGetValue("repair_procurement",out var policy) || policy.N("enabled")!=1 ||
                pressure==null)return;
            string rowKey="repair_request/"+rid, controller=i.Jurisdictions[rid].Controller;
            p.State.Rows.TryGetValue(rowKey,out var request);
            if(BuildingWorks.Enabled(i) && p.State.Rows.TryGetValue("asset_office/"+rid,out var underway) &&
                (underway.S("status")=="started" || underway.N("completed_month")==i.Month))
            {
                if(request!=null){request.Numbers["reviewed"]=i.Month;request.Numbers["uncovered"]=0;}
                return;
            }
            long damage=pressure.N("infrastructure_damage");
            if(building?.Operation=="new_build" && stock.N("credits")<=0)building=null;
            long finished=completed?.N("reconstruction_units")??0;
            long awaitingVerification=stock.N("reconstruction_work_month")==i.Month-1?stock.N("reconstruction_work_units"):0;
            if(finished>0)
            {
                stock.Numbers["reconstruction_work_month"]=i.Month;
                stock.Numbers["reconstruction_work_units"]=finished;
            }
            if(request!=null && request.S("delivered_pool").Length>0)
            {
                if(request.N("work_month")>0 && request.N("work_month")==i.Month-2 && pressure.N("infrastructure_repaired")>0)
                    request.Numbers["verified_month"]=i.Month;
                if(finished>0 && completed.Refs.Contains(request.S("delivered_pool")))
                    request.Numbers["work_month"]=i.Month;
            }
            string family=building?.Stock.Family??"", op=building?.Operation??"";
            bool uncovered=building==null
                ?damage>checked(finished+awaitingVerification) && BuildingWorks.FreeKits(p.State,rid,stock,"","")==0
                :BuildingWorks.FreeKits(p.State,rid,stock,family,op)==0;
            if(request!=null)
            {
                request.Numbers["uncovered"]=uncovered?1:0;
                request.Numbers["reviewed"]=i.Month;
            }
            if(building==null && damage==0 || request!=null && (request.S("controller")!=controller || request.S("family")!=family || request.S("operation")!=op))
            {
                if(request!=null)request.Numbers["closed"]=1;
                if(damage==0 && building==null)return;
            }
            if(held || !Enabled(i,"service_enabled") || !Enabled(i,"material_issue_enabled") ||
                !i.Opening.Polities.ContainsKey(controller) || !uncovered)return;
            // Earlier openings suppress all new requests while any kit is on its way.
            // The candidate separates a district inquiry from warehouse clearance:
            // an unseen consignment for another case cannot change its signed intent.
            if(!ProjectReconfirmation.Enabled(i) && i.Pools.Any(f=>(f.Kind=="repair_purchase" || f.Kind=="repair_gift") &&
                f.Destination=="repair_escrow:"+rid && f.Status=="in_transit"))return;

            string claim="";
            if(request!=null && request.N("closed")==0)
            {
                claim=request.S("case_id");
                if(request.S("delivered_pool").Length!=0)
                {
                    if(building==null && request.N("verified_month")==0)return;
                    if(building!=null && !BuildingWorks.PriorProjectPosted(p.State,i,rid,request.S("delivered_pool")))return;
                    claim="";
                }
                else if(request.N("valid_until")>=i.Month)return;
            }
            if(i.Accounts[rid].QualifiedServiceWorkers<=p.OfficeHoursUsed[rid])return;
            if(building?.PreviousRequest!=null)claim=building.PreviousRequest.Values.S("case_id");
            if(claim.Length==0)claim="repair/"+rid+"/"+controller+"/"+i.Month.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var values=new Record();
            values.Text["region"]=rid;values.Text["controller"]=controller;
            values.Text["case_id"]=claim;values.Text["observation_key"]=claim;
            values.Numbers["units"]=1;values.Numbers["as_of"]=i.Month;
            values.Numbers["valid_until"]=checked(i.Month+11); // Twelve synthetic monthly periods, issue month included.
            values.Refs.Add(Evidence(pressure,i.Month-1));
            if(building!=null)
            {
                values.Text["family"]=family;values.Text["operation"]=op;
                values.Refs.Add(building.Stock.Basis);values.Refs.Add(building.Evidence);
                var earmark=p.State.Row("building_supply/"+claim);earmark.Text["family"]=family;earmark.Text["operation"]=op;
                DistrictBuildingReview.RememberInquiry(i,rid,earmark,market);
                if(building.PreviousRequest!=null)
                {
                    earmark.Numbers["reconfirmed_month"]=i.Month;
                    // Only the office retains the source of this decision. Other
                    // workshops receive normal inquiry terms, not a rival's quote.
                    earmark.Text["previous_request"]=building.PreviousRequest.Id;
                    earmark.Text["prior_late_quote"]=building.LateQuote.Id;
                }
            }
            var local=Address(rid);
            var seen=i.Observations(local,"group_pressure").FirstOrDefault(o=>o.Source==local &&
                Reached(i,o) && o.SourceMonth==i.Month-1 && o.Values.S("region")==rid);
            if(seen!=null)values.Refs.Add(seen.Id);

            request=p.State.Row(rowKey);
            if(building!=null || request.Text.ContainsKey("family")){request.Text["family"]=family;request.Text["operation"]=op;}
            request.Text["case_id"]=claim;request.Text["controller"]=controller;request.Text["delivered_pool"]="";
            request.Numbers["uncovered"]=1;request.Numbers["reviewed"]=i.Month;
            request.Numbers["closed"]=0;request.Numbers["work_month"]=0;request.Numbers["verified_month"]=0;
            request.Numbers["issued"]=i.Month;request.Numbers["valid_until"]=values.N("valid_until");
            request.Refs.Clear();request.Refs.AddRange(values.Refs);
            ++p.OfficeHoursUsed[rid];
            var recipients=new SortedSet<string>(StringComparer.Ordinal){local,"polity:"+controller};
            foreach(var road in i.Opening.Routes.Values.Where(e=>e.Origin==rid))
                recipients.Add(Address(road.Destination));
            foreach(string address in recipients)
                p.Signals.Add(new Signal{Sender=local,Recipient=address,Topic="public_material_request",Lag=1,Values=values});
        }

        static void Receive(MonthInput i,DomainPlan p,string rid,Record r)
        {
            ReceiveRepairLots(i,p.State,rid,r);
            var supplies=Prior(i,"nonfarm","regional_supplies_delivered",rid);
            if(supplies!=null && r.N("delivery_period")<i.Month-1)
            {
                foreach(string k in new[]{"building_material","tools"})
                {
                    long n=supplies.N(k);
                    if(n<0)throw new InvalidOperationException("Negative regional store delivery");
                    Add(r,k,n);Add(r,k+"_received",n);Store(p.State,rid,k,n,supplies,i.Month-1);
                }
                r.Numbers["delivery_period"]=i.Month-1;
            }
            foreach(var n in i.Observations(Address(rid),"relief_arrived").Where(n=>Reached(i,n) &&
                n.Values.S("region")==rid && n.Values.S("purpose")=="recovery_service" &&
                n.Source=="treasury:"+n.Values.S("polity") && n.Values.N("amount")>0 && n.Values.Refs.Count>0)
                .OrderBy(n=>n.SourceMonth).ThenBy(n=>n.Source,StringComparer.Ordinal))
            {
                var cash=p.State.Row("recovery_grant/"+n.Id);
                if(cash.N("paid")!=0)continue;
                long amount=n.Values.N("amount");
                cash.Numbers["paid"]=amount;cash.Numbers["remaining"]=amount;cash.Text["sponsor"]=n.Values.S("polity");
                cash.Refs.AddRange(n.Values.Refs);r.Refs.Add(n.Id);Add(r,"financed",amount);Add(r,"credits",amount);
            }
        }

        internal static void Pay(Record r,DomainState state,Fact f,long amount)
        {
            while(amount>0)
            {
                var id=r.Refs[0];var grant=state.Rows["recovery_grant/"+id];
                long n=Math.Min(amount,grant.N("remaining"));
                if(n<=0)throw new InvalidOperationException("Missing settled recovery grant");
                Add(grant,"remaining",-n);Add(r,"credits",-n);Add(r,"spent",n);
                f.Refs.Add(id);f.Refs.AddRange(grant.Refs);string sponsor=grant.S("sponsor");
                f.Text["sponsor"]=f.S("sponsor",sponsor)==sponsor?sponsor:"multiple";Add(f,"grant/"+sponsor,n);
                if(grant.N("remaining")==0)r.Refs.RemoveAt(0);
                amount-=n;
            }
        }

        static Observation Advisory(MonthInput i,string rid)
        {
            return new[]{"regional_crisis_assessment","regional_recovery_assessment"}.SelectMany(topic=>i.Observations(Address(rid),topic))
                .Where(o=>o.Source==Address(rid) && Reached(i,o) && o.Values.S("region")==rid &&
                    o.Values.N("source_period",o.SourceMonth)<=o.SourceMonth && i.Month-o.SourceMonth<=4)
                .OrderByDescending(o=>o.SourceMonth).ThenBy(o=>o.Id,StringComparer.Ordinal).FirstOrDefault();
        }

        static Observation Market(MonthInput i,string rid)
        {
            return i.Observations(Address(rid),"regional_return").Where(o=>o.Source==Address(rid) &&
                Reached(i,o) && o.Values.S("region")==rid && i.Month-o.SourceMonth<=4)
                .OrderByDescending(o=>o.SourceMonth).FirstOrDefault();
        }

        internal static long QualifiedCandidates(MonthInput i,Record office,string rid)
        {
            var s=Prior(i,"environment","region_social_settled",rid);
            if(s==null)return long.MaxValue;
            if(office.N("qualification_period")<i.Month-1)
            {
                long candidates=checked(Math.Max(0,office.N("eligible_candidates")-s.N("lost_qualifications"))+s.N("new_qualifications"));
                office.Numbers["eligible_candidates"]=Math.Min(s.N("qualified"),candidates);
                office.Numbers["qualification_period"]=i.Month-1;
            }
            return office.N("eligible_candidates");
        }

        internal static void Commission(MonthInput i,DomainPlan p,string rid,Observation payment)
        {
            var board=p.State.Row("selection/"+rid);
            if(payment.Values.S("polity")!=i.Jurisdictions[rid].Controller || !Reached(i,payment) ||
                payment.Source!="treasury:"+i.Jurisdictions[rid].Controller || payment.SourceMonth<board.N("authority_since") || payment.Values.Refs.Count==0)return;
            long paid=payment.Values.N("amount");if(paid<=0)return;
            string key="appointment/"+i.Jurisdictions[rid].Controller;
            var source=new Fact{Basis=payment.Id,Subject=rid,Topic="investment_settled"};
            Store(p.State,rid,key,paid,source,i.Month);
            var receipt=p.State.Row("appointment_fee/"+payment.Id);receipt.Refs.AddRange(payment.Values.Refs);
            Add(board,"financed",paid);Add(board,"credits",paid);
        }

        internal static void OpenSelection(MonthInput i,DomainPlan p,string rid)
        {
            var board=p.State.Row("selection/"+rid);string authority=i.Jurisdictions[rid].Controller;
            if(!Continuity.AppointmentBook.TenureChanged(i,rid,board) && board.S("authority")==authority)return;
            if(board.S("authority").Length>0)
            {
                Consume(p.State,rid,"appointment/"+board.S("authority"),board.N("credits"),null);
                Consume(p.State,rid,"exam/"+board.S("authority"),board.N("passed"),null);
                Add(board,"expired",board.N("credits"));Add(board,"withdrawn",board.N("passed"));
                board.Numbers["authority_since"]=i.Month;
            }
            board.Text["authority"]=authority;board.Numbers["credits"]=0;board.Numbers["passed"]=0;
            board.Text["procedure"]="synthetic_local_selection";
        }

        internal static void BoardWork(DomainPlan p,string rid,Record board,Fact fact,long units)
        {
            Consume(p.State,rid,"appointment/"+board.S("authority"),units,fact);
            foreach(string original in fact.Refs.ToArray())
                if(p.State.Rows.TryGetValue("appointment_fee/"+original,out var source))fact.Refs.AddRange(source.Refs);
            Add(board,"credits",-units);Add(board,"spent",units);
            p.OfficeHoursUsed[rid]=checked(p.OfficeHoursUsed[rid]+units);
            fact.Text["controller"]=board.S("authority");fact.Text["procedure"]=board.S("procedure");
            fact.Numbers["persons"]=units;fact.Numbers["office_hours"]=units;p.Facts.Add(fact);
        }

        internal static void SelectOfficers(MonthInput i,DomainPlan p,string rid,Record office,ref long backlog,ref long slots)
        {
            if(Continuity.AppointmentBook.Timed(i))
            {
                Continuity.AppointmentBook.Select(i,p,rid,office,backlog,slots);
                return;
            }
            var board=p.State.Row("selection/"+rid);
            long room=Math.Min(Math.Max(0,4-slots),backlog);
            long certified=i.Accounts[rid].QualifiedServiceWorkers-p.OfficeHoursUsed[rid];
            long actuallyQualified=i.Accounts[rid].QualifiedWorkers;
            if(board.N("passed")>actuallyQualified)
            {
                long withdrawn=board.N("passed")-actuallyQualified;
                Consume(p.State,rid,"exam/"+board.S("authority"),withdrawn,null);Add(board,"withdrawn",withdrawn);
                board.Numbers["passed"]=actuallyQualified;
            }
            long appointed=Math.Min(room,Math.Min(board.N("passed"),Math.Min(certified,board.N("credits"))));
            if(appointed>0)
            {
                var f=new Fact{Topic="local_officers_appointed",Subject=rid};
                Consume(p.State,rid,"exam/"+board.S("authority"),appointed,f);f.Basis=f.Refs[0];
                BoardWork(p,rid,board,f,appointed);Add(board,"passed",-appointed);Add(board,"appointed",appointed);
                Add(office,"appointments_reviewed",appointed);backlog-=appointed;slots+=appointed;
                room-=appointed;certified-=appointed;
            }
            long candidates=Math.Min(office.N("eligible_candidates"),Math.Max(0,actuallyQualified-board.N("passed")));
            long sitting=Math.Min(Math.Max(0,room-board.N("passed")),Math.Min(candidates,Math.Min(certified,board.N("credits"))));
            if(sitting<=0)return;
            var social=Prior(i,"environment","region_social_settled",rid);
            string id="selection/"+rid+"/"+i.Month.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var exam=new Fact{Topic="local_qualification_examined",Subject=rid,Basis=id};exam.Refs.Add(Evidence(social,i.Month-1));
            BoardWork(p,rid,board,exam,sitting);Store(p.State,rid,"exam/"+board.S("authority"),sitting,exam,i.Month);
            Add(office,"eligible_candidates",-sitting);Add(board,"passed",sitting);
            Add(board,"examined",sitting);board.Text["examination"]=id;board.Numbers["exam_month"]=i.Month;
        }

        static long Available(Record r,string service,long cloth)
        {
            return service=="reconstruction"? Math.Min(r.N("building_material"),r.N("tools")):
                checked(r.N("credits")+cloth);
        }

        static long Need(string service,long care,long reception,long damage)
        { return service=="care"?care:service=="reception"?reception:service=="reconstruction"?damage:0; }

        static Fact Complete(MonthInput i,DomainPlan p,string rid,Record r,Record shift,Fact social,
            long care,long reception,long damage,LocalShelter shelter,ref long cloth,ref long clothUsed)
        {
            if(shift.N("work_month")!=i.Month-1 || shift.N("requested")==0)return null;
            long available=Math.Max(0,World.RoutineWorkers(social)-shift.N("ordinary_work"));
            long workers=Math.Min(available,shift.N("requested"));
            Add(r,"workers_served",workers);
            string service=shift.S("service");
            bool authorized=Enabled(i,"material_issue_enabled") && shift.S("custodian")==i.Jurisdictions[rid].Controller;
            bool autonomy=DistrictService.Enabled(i);
            bool live=!autonomy || (Enabled(i,"service_enabled") &&
                DistrictService.Signed(i,p.State,rid,shift));
            long credits=autonomy?Math.Min(shift.N("grant_limit"),DistrictService.Credits(p.State,rid,r,shift)):r.N("credits");
            long issued=authorized?shift.N("material_limit"):0;
            long usable=service=="reconstruction"?Math.Min(issued,BuildingWorks.FreeKits(p.State,rid,r,"","")):checked(credits+Math.Min(issued,cloth));
            long units=live?Math.Min(workers,Math.Min(Need(service,care,reception,damage),usable)):0;
            bool residentPermit=service=="reception" && shift.S("resident_report").Length>0;
            if(residentPermit)
            {
                bool canIssue=authorized && Enabled(i,"service_enabled") && shelter!=null &&
                    i.Accounts[rid].QualifiedServiceWorkers>p.OfficeHoursUsed[rid];
                units=canIssue?Math.Min(units,shelter.Ready):0;
            }
            long substitutes=shift.N("substitutes");
            long volunteers=shift.N("requested")-substitutes;
            units=Math.Min(units,checked(volunteers+Math.Min(substitutes,credits)));
            long paidSubstitutes=Math.Max(0,units-volunteers);
            Add(r,"total_substitutes_worked",paidSubstitutes);
            Add(r,"unused_work",workers-units);
            if(units==0)
            {
                if(autonomy)DistrictService.Observe(i,p,shift,null,workers,live);
                return null;
            }
            var f=new Fact{Topic="local_recovery_completed",Subject=rid,Basis=shift.S("basis")};
            f.Text["region"]=rid;f.Text["controller"]=i.Jurisdictions[rid].Controller;f.Text["store_custodian"]=shift.S("custodian");f.Text["purpose"]="recovery_service";f.Text["service"]=service;
            f.Numbers["substitutes_worked"]=paidSubstitutes;f.Numbers["volunteer_workers"]=units-paidSubstitutes;f.Numbers["as_of"]=i.Month;f.Numbers["labor_month"]=i.Month-1;f.Numbers["workers_used"]=units;
            f.Numbers["service_units"]=units;f.Numbers["care_units"]=service=="care"?units:0;
            f.Numbers["reconstruction_units"]=service=="reconstruction"?units:0;f.Numbers["reception_units"]=service=="reception"?units:0;
            f.Refs.Add(Evidence(social,i.Month-1));
            if(residentPermit)
            {
                ++p.OfficeHoursUsed[rid];f.Numbers["office_hours"]=1;f.Numbers["resident_places"]=units;
                f.Text["resident_report"]=shift.S("resident_report");f.Text["rechecked_housing_report"]=shelter.Report.Id;
                f.Refs.Add(shift.S("resident_report"));
                if(!f.Refs.Contains(shelter.Report.Id))f.Refs.Add(shelter.Report.Id);
                r.Numbers["resident_permit_until"]=i.Month+2;
            }
            if(service=="reconstruction")
            {
                foreach(string key in new[]{"building_material","tools"})
                {
                    Consume(p.State,rid,key,units,f,lot=>BuildingWorks.Eligible(p.State,rid,lot,"",""));
                    Add(r,key,-units);Add(r,key+"_used",units);f.Numbers[key+"_used"]=units;
                }
            }
            long financed=Math.Min(credits,units);Pay(r,p.State,f,financed);
            if(service!="reconstruction")
            {
                long donated=units-financed;Consume(p.State,rid,"cloth",donated,f);cloth-=donated;clothUsed+=donated;Add(r,"mutual_cloth_used",donated);f.Numbers["cloth_used"]=donated;
            }
            f.Numbers["grant_sessions"]=financed;Add(r,service+"_completed",units);
            if(autonomy)DistrictService.Observe(i,p,shift,f,workers,live);
            p.Facts.Add(f);return f;
        }

        // A local remonstrance can demand a second reading of contradictory
        // observations. It occupies a credentialed official and holds the local
        // discretionary labor call. It cannot withdraw aid or change a title.
        static bool Review(MonthInput i,DomainPlan p,string rid,Record r,Observation advice,Fact pressure)
        {
            string authority=i.Jurisdictions[rid].Controller;
            if(r.S("review_authority")!=authority)
            {r.Numbers["review_pending"]=0;r.Text["review_authority"]=authority;}
            bool pending=r.N("review_pending")>0;
            if(pending && i.Month>r.N("review_opened") && pressure!=null &&
                i.Accounts[rid].QualifiedServiceWorkers>p.OfficeHoursUsed[rid])
            {
                ++p.OfficeHoursUsed[rid];r.Numbers["review_pending"]=0;Add(r,"reviews_resolved",1);
                var f=new Fact{Topic="local_review_resolved",Subject=rid,Basis=r.S("review_source")};
                f.Text["procedure"]="synthetic_local_review";f.Text["controller"]=authority;
                f.Refs.Add(Evidence(pressure,i.Month-1));f.Numbers["office_hours"]=1;p.Facts.Add(f);
                return false;
            }
            if(!pending && advice!=null && pressure!=null && advice.Values.S("stage")=="recovered" &&
                pressure.N("distress_months")>=2 && pressure.N("people_at_risk")>0 && r.S("review_source")!=advice.Id)
            {
                r.Numbers["review_pending"]=1;r.Numbers["review_opened"]=i.Month;r.Text["review_source"]=advice.Id;
                var f=new Fact{Topic="local_review_requested",Subject=rid,Basis=advice.Id};
                f.Text["procedure"]="synthetic_local_review";f.Text["controller"]=authority;
                f.Refs.Add(Evidence(pressure,i.Month-1));p.Facts.Add(f);
            }
            return r.N("review_pending")>0;
        }

        // Aggregates of the same residents can withhold optional work. Recent
        // real grain, a completed local service, or sustained relief of strain
        // can restore participation. No decision here subtracts people or food.
        static long Enlist(MonthInput i,DomainPlan p,string rid,Record r,Fact pressure,Fact social,
            Fact completed,long waitingToLeave,long shortfall,long requested,long availableGrant,out long replacements)
        {
            bool enabled=Enabled(i,"mutual_refusal_enabled");string local=Address(rid);
            var arrival=i.Observations(local,"trade_received").Where(n=>Reached(i,n) && n.Values.Refs.Count>0 &&
                n.Values.N("grain")>0 && n.Values.S("destination")==rid && i.Month-n.SourceMonth<=3)
                .OrderByDescending(n=>n.SourceMonth).ThenBy(n=>n.Id,StringComparer.Ordinal).FirstOrDefault();
            bool newFood=arrival!=null && arrival.SourceMonth>r.N("last_grain_period");
            if(newFood){r.Numbers["last_grain_period"]=arrival.SourceMonth;r.Text["food_evidence"]=arrival.Id;}
            bool aided=completed!=null || newFood;
            if(aided){r.Numbers["help_seen"]=i.Month;r.Text["help_basis"]=newFood?arrival.Id:completed.Basis;}
            bool strain=pressure!=null && pressure.N("distress_months")>=2 && pressure.N("people_at_risk")>0 &&
                (shortfall>0 || waitingToLeave>0 || social.N("care_waiting")>0);
            r.Numbers["strain_periods"]=strain?checked(r.N("strain_periods")+1):0;
            r.Numbers["quiet_periods"]=strain?0:checked(r.N("quiet_periods")+1);
            bool previous=r.N("withholding")!=0;bool withholding=enabled && previous;
            if(withholding && (aided || r.N("quiet_periods")>=2))withholding=false;
            else if(enabled && !previous && r.N("strain_periods")>=2 && i.Month-r.N("help_seen",-5)>2 &&
                r.N("requested")>0)withholding=true;
            r.Numbers["withholding"]=withholding?1:0;
            long declined=withholding?requested:0;
            replacements=withholding?Math.Min(1,Math.Min(declined,availableGrant)):0;
            r.Numbers["volunteer_hours_declined"]=declined;r.Numbers["substitute_hours_requested"]=replacements;
            Add(r,"total_declined",declined);Add(r,"total_substitutes_requested",replacements);
            if(previous!=withholding)
            {
                var f=new Fact{Topic=withholding?"mutual_service_withheld":"mutual_service_resumed",Subject=rid,
                    Basis=aided?r.S("help_basis"):pressure!=null?Evidence(pressure,i.Month-1):Evidence(social,i.Month-1)};
                f.Text["decision"]=withholding?"keep_workers_at_home":aided?"aid_reached_or_performed":"pressure_eased";
                f.Numbers["declined"]=declined;f.Numbers["substitutes_requested"]=replacements;
                f.Numbers["previous_call"]=r.N("requested");f.Numbers["strain_periods"]=r.N("strain_periods");
                if(aided && completed!=null)f.Refs.AddRange(completed.Refs);
                if(newFood)f.Refs.AddRange(arrival.Values.Refs);
                p.Facts.Add(f);
            }
            return checked(requested-declined+replacements);
        }

        internal static long Work(MonthInput i,DomainPlan p,string rid,Record office,long ordinary,
            ref long cloth,ref long clothUsed)
        {
            var social=Prior(i,"environment","region_social_settled",rid);
            var r=p.State.Row("recovery/"+rid);Receive(i,p,rid,r);
            if(social==null || r.N("processed_period")>=i.Month-1)return 0;
            r.Numbers["processed_period"]=i.Month-1;
            var pressure=Prior(i,"environment","group_pressure",rid);
            var weather=Prior(i,"environment","region_environment_settled",rid);
            var market=Market(i,rid);var advice=Advisory(i,rid);var j=i.Jurisdictions[rid];
            long care=social.N("care_waiting");
            long incoming=social.N("migration_in"),outgoing=social.N("migration_out");
            long damage=pressure?.N("recovery_backlog")??0;
            long shortfall=weather?.N("hunger_shortfall")??0,atRisk=pressure?.N("people_at_risk")??0;
            // The county sizes its next intake shift from actual recent arrivals.
            // Residents waiting to leave have a distinct need; they are not empty beds.
            int window=i.Month%3;
            r.Numbers["arrivals/"+window]=incoming;
            long recent=checked(r.N("arrivals/0")+r.N("arrivals/1")+r.N("arrivals/2"));
            long stalls=market?.Values.N("stalled_people")??0;
            if(r.N("host_expiry")<i.Month)r.Numbers["host_unoccupied"]=0;
            r.Numbers["host_unoccupied"]=Math.Max(0,r.N("host_unoccupied")-incoming);
            long arrivals=Math.Min(social.N("people"),recent);
            long reception=Math.Max(0,arrivals-r.N("host_unoccupied"));
            var shift=p.State.Row("recovery_shift/"+rid+"/"+(i.Month%2));
            var shelter=LocalShelter.Read(i,rid,r,market);
            long arrivalNeed=reception;
            if(shelter!=null)reception=Math.Max(arrivalNeed,shelter.Ready);
            var done=Complete(i,p,rid,r,shift,social,care,reception,damage,shelter,ref cloth,ref clothUsed);
            if(done!=null && done.S("service")=="reception")
            {Add(r,"host_unoccupied",done.N("service_units"));r.Numbers["host_expiry"]=i.Month+2;}
            // Completion can have opened a permit during this cutoff.
            if(shelter!=null && r.N("resident_permit_until")>=i.Month)
            {shelter.Ready=0;reception=arrivalNeed;}
            bool hold=Review(i,p,rid,r,advice,pressure);
            BuildingWorks.Settle(i,p,rid,r,social);
            var project=BuildingWorks.Choose(i,rid,social,pressure,market);
            project=BuildingWorks.CompareLocalUse(i,p,rid,r,social,pressure,market,project);
            project=ProjectReconfirmation.Select(i,p,rid,r,social,pressure,market,project,hold);
            if(DistrictBuildingReview.Defer(i,p,rid,r,social,pressure,market,project,hold))project=null;
            ReviewRepairRequest(i,p,rid,r,pressure,done,hold,project,market);
            var services=new[]{("care",care),("reception",reception),("reconstruction",damage)};
            bool activeAdvice=advice!=null && (advice.Values.S("stage")=="persistent" || advice.Values.S("stage")=="crisis");
            // Before choosing, subtract the just-reported and still scheduled work.
            var other=p.State.Row("recovery_shift/"+rid+"/"+((i.Month+1)%2));
            var needs=services.Select(c=>(Name:c.Item1,Quantity:Math.Max(0,c.Item2-
                (done?.S("service")==c.Item1?done.N("service_units"):0)-
                (other.N("work_month")==i.Month&&other.S("service")==c.Item1?other.N("requested"):0)))).ToList();
            var ranked=needs.Where(x=>x.Quantity>0).OrderByDescending(x=>x.Name=="reception" && incoming>0)
                .ThenByDescending(x=>x.Name=="care" && activeAdvice && shortfall>0)
                .ThenByDescending(x=>x.Quantity).ThenBy(x=>x.Name,StringComparer.Ordinal).ToList();
            string preferred=ranked.Count==0?"none":ranked[0].Name;
            // The storekeeper may release only locally delivered public stock.
            // The assembly decides whether to supply workers; it cannot open the store.
            bool issue=Enabled(i,"material_issue_enabled");
            long maintenanceReserve=office.N("works")>0 || ordinary>0?1:0;
            long availableCloth=issue?Math.Max(0,cloth-maintenanceReserve):0;
            bool learning=social.N("students")>0 && social.N("teachers")>0;
            long spare=Math.Max(0,social.N("working_age")-social.N("care_workers")-social.N("students")-social.N("teachers")-ordinary);
            long ceiling=hold || !Enabled(i,"service_enabled")?0:Math.Min(3,spare);
            if(learning && !activeAdvice && shortfall==0 && atRisk==0)ceiling=Math.Min(1,ceiling);
            bool residentDemand=shelter!=null && shelter.Ready>arrivalNeed;
            bool permitBlocked=residentDemand && (other.N("work_month")==i.Month && other.S("resident_report").Length>0 ||
                i.Accounts[rid].QualifiedServiceWorkers<=p.OfficeHoursUsed[rid]);
            bool autonomy=DistrictService.Enabled(i);
            Fact decision=null;
            string service;
            long request;
            if(autonomy)
            {
                decision=DistrictService.Choose(i,p,rid,r,other,needs,social,done,availableCloth,ceiling,
                    permitBlocked,issue,shortfall,activeAdvice);
                service=decision?.S("action")=="call"?decision.S("choice"):"none";
                request=service=="none"?0:decision.N("possible/"+service);
                if(request>0)preferred=service;
                if(decision!=null)
                {
                    decision.Refs.Add(Evidence(social,i.Month-1));
                    if(pressure!=null)decision.Refs.Add(Evidence(pressure,i.Month-1));
                    if(weather!=null)decision.Refs.Add(Evidence(weather,i.Month-1));
                    if(shelter!=null)decision.Refs.Add(shelter.Report.Id);
                    if(advice!=null)decision.Refs.Add(advice.Id);
                }
            }
            else
            {
                var feasible=ranked.FirstOrDefault(x=>(issue || x.Name!="reconstruction") &&
                    Available(r,x.Name,availableCloth)>0);
                service=feasible.Name??"none";
                request=Math.Min(ceiling,Math.Min(feasible.Quantity,Available(r,service,availableCloth)));
                if(service=="reception" && permitBlocked)request=0;
            }
            bool residentCall=service=="reception" && residentDemand;
            long builders=0;
            if(BuildingWorks.Enabled(i) && !hold)
            {
                if(service=="reconstruction")
                    request=Math.Min(request,BuildingWorks.FreeKits(p.State,rid,r,"",""));
                // Care and reception keep priority. For structural works, avoid
                // pledging the same on-hand kit to two calls in this month.
                long shiftLimit=Math.Min(3,spare);
                long immediate=(service=="care" || service=="reception")?Math.Min(1,request):0;
                builders=BuildingWorks.Desired(i,p,rid,r,project,shiftLimit-immediate);
                if(builders>0)
                {
                    request=Math.Min(request,shiftLimit-builders);
                    if(service=="reconstruction")
                        request=Math.Min(request,Math.Max(0,Available(r,service,cloth)-builders));
                }
            }
            long grantAvailable=autonomy?DistrictService.Share(p.State,rid,r,other,decision,service,ref builders,ref request):r.N("credits");
            long willing=Enlist(i,p,rid,r,pressure,social,done,stalls,shortfall,checked(request+builders),grantAvailable,out long substitutes);
            request=Math.Min(request,willing);substitutes=Math.Min(request,substitutes);
            long withdrawn=MutualClock.Review(i,p,rid,shift,other,social,done,service,request,substitutes);
            request-=withdrawn;willing-=withdrawn;
            if(withdrawn>0){Add(r,"volunteer_hours_declined",withdrawn);Add(r,"total_declined",withdrawn);}
            builders=BuildingWorks.Call(i,p,rid,r,project,Math.Min(builders,Math.Max(0,willing-request-r.N("substitute_hours_requested"))),ordinary+request);
            string choice=r.N("withholding")>0?(substitutes>0?"hire_limited_substitute":"withhold_volunteers"):request==0?(hold?"refer_for_review":learning?"retain_schooling":"retain_stores"):
                service=="reconstruction"?"release_materials":grantAvailable>0?"use_recovery_grant":"release_cloth";
            if(withdrawn>0)choice="prior_volunteer_commitment";
            shift.Text["service"]=service;shift.Text["basis"]=pressure!=null?Evidence(pressure,i.Month-1):Evidence(social,i.Month-1);
            if(residentCall && request>0)shift.Text["resident_report"]=shelter.Report.Id;
            else shift.Text.Remove("resident_report");
            shift.Text["custodian"]=j.Controller;
            if(autonomy)DistrictService.RecordCall(shift,r,decision,service,request,grantAvailable,substitutes);
            else shift.Numbers["material_limit"]=!issue?0:Math.Min(request,
                service=="reconstruction"?Math.Min(r.N("tools"),r.N("building_material")):availableCloth);
            shift.Numbers["substitutes"]=substitutes;shift.Numbers["work_month"]=i.Month+1;shift.Numbers["requested"]=request;shift.Numbers["ordinary_work"]=ordinary;
            r.Numbers["authorized_material"]=shift.N("material_limit");r.Text["store_custodian"]=j.Controller;
            r.Text["mutual_choice"]=choice;r.Text["school_choice"]=learning?(request<=1?"preserve_teaching":"permit_extra_work"):"no_class_in_session";
            r.Text["service"]=preferred;r.Text["stage"]=advice?.Values.S("stage")??"unreported";
            r.Numbers["receiving_demand"]=arrivals;r.Numbers["requested"]=request;r.Numbers["last_completed"]=done?.N("service_units")??0;
            var v=new Record();v.Text["region"]=rid;v.Text["controller"]=j.Controller;v.Text["collector"]=j.Collector;
            v.Text["purpose"]="recovery_service";v.Text["service"]=preferred;v.Text["service_completed_kind"]=done?.S("service")??"none";
            v.Text["sponsor"]=done?.S("sponsor")??"";v.Text["mutual_choice"]=choice;v.Text["school_choice"]=r.S("school_choice");
            v.Numbers["as_of"]=i.Month;v.Numbers["valid_until"]=i.Month+2;v.Numbers["people"]=social.N("people");
            v.Numbers["care_waiting"]=care;v.Numbers["displaced"]=Math.Min(social.N("people"),checked(arrivals+stalls));
            v.Numbers["arrivals_recent"]=arrivals;v.Numbers["waiting_to_leave"]=stalls;v.Numbers["damage"]=damage;
            v.Numbers["recovery_need"]=needs.Max(x=>x.Quantity);v.Numbers["capacity"]=request;
            v.Numbers["service_units"]=r.N("last_completed");v.Numbers["service_completed"]=r.N("last_completed");
            v.Numbers["grant_sessions"]=done?.N("grant_sessions")??0;
            v.Numbers["shortfall"]=shortfall;v.Numbers["migration_in"]=incoming;v.Numbers["migration_out"]=outgoing;
            v.Numbers["hosting_places"]=done?.N("reception_units")??0;v.Numbers["prior_support"]=r.N("financed");
            v.Numbers["review_pending"]=hold?1:0;v.Numbers["withholding"]=r.N("withholding");
            v.Numbers["declined_hours"]=r.N("volunteer_hours_declined");v.Numbers["substitute_hours"]=substitutes;v.Numbers["at_risk"]=atRisk;
            v.Refs.Add(Evidence(social,i.Month-1));if(pressure!=null)v.Refs.Add(Evidence(pressure,i.Month-1));
            if(market!=null)v.Refs.Add(market.Id);if(advice!=null)v.Refs.Add(advice.Id);
            if(shelter!=null)
            {
                shelter.Describe(v);
                v.Numbers["displaced"]=Math.Max(v.N("displaced"),shelter.Report.Values.N("displaced"));
                v.Numbers["resident_places"]=done?.N("resident_places")??0;
            }
            if(done!=null)
            {
                v.Refs.Add(done.Basis);v.Refs.AddRange(done.Refs);
                foreach(var contribution in done.Numbers.Where(n=>n.Key.StartsWith("grant/",StringComparison.Ordinal)))
                    v.Numbers[contribution.Key]=contribution.Value;
            }
            foreach(string address in new[]{Address(rid),"polity:"+j.Controller})
                p.Signals.Add(new Signal{Sender=Address(rid),Recipient=address,Topic="local_recovery_return",Lag=1,Values=v});
            return checked(request+builders);
        }
    }
}
