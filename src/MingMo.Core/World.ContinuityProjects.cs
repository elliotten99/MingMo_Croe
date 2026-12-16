using System;
using System.IO;
using System.Linq;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // Scenario values in eight-hour person shifts per physical unit.
        // One gang builds one unit at a time. No surplus carries through
        // the overnight inspection hold or into another site.
        private const int SiteOpen=8*3600, SiteShift=8*3600, SiteInspection=18*3600;
        private const string SiteRow="project/";
        private static long UnitShifts(string op) => op=="repair"?12:op=="new_build"?24:36;

        private void PlanProjectDay(int day,WorldState closed,DomainState plan)
        {
            var prior=closed.Domains[DayFrame];
            var office=closed.Domains["public"];
            int month=BusinessMonthForDay(day);
            foreach(string id in opening.Regions.Keys)
            {
                string key=SiteRow+id;
                var old=prior.Rows["local/"+id];
                var local=plan.Rows["local/"+id];
                long free=CrewAvailable(closed,plan,id);
                if(!office.Rows.TryGetValue(id,out var board))continue;
                office.Rows.TryGetValue("asset_office/"+id,out var job);
                long call=job?.N("work_month")==month?job.N("builder_call"):0;
                long requested=board.N("public_labor");
                long routine=Math.Min(free,call==0?requested:Math.Min(requested,job.N("prior_calls")));
                long crew=Math.Min(call,Math.Min(free-routine,requested-routine));
                if(office.Rows.TryGetValue("recovery_shift/"+id+"/"+Number((month+1)%2),out var shift) &&
                   shift.N("work_month")==month && shift.S("service")=="care")
                    local.Numbers["public_care_today"]=Math.Min(shift.N("requested"),Math.Max(0,routine-shift.N("ordinary_work")));
                if(prior.Rows.TryGetValue(key,out var before))
                {
                    var row=plan.Rows[key]=EnvironmentRules.CloneRecord(before);
                    row.Numbers["today"]=0;
                    if(closed.AssetProjects.TryGetValue(row.S("project"),out var project))
                    {
                        if(job==null || job.S("project")!=project.Id || job.S("status")!="started")
                            throw new InvalidOperationException("Unmatched public construction register");
                        PlanSite(day,closed,project,job,row,crew);
                    }
                    local.Numbers["project_today"]=row.N("today");
                }
                long builders=local.N("project_today");
                bool first=day%30==1;
                local.Numbers["public_today"]=checked(routine+builders);
                local.Numbers["public_routine_floor"]=first?routine:Math.Min(routine,old.N("public_routine_floor"));
                local.Numbers["public_days"]=checked((first?0:old.N("public_days"))+routine+builders);
                local.Numbers["project_days"]=checked((first?0:old.N("project_days"))+builders);
            }
        }

        // Public labour was already reserved day by day. The existing
        // monthly census counts integral people. Only fulfilled standing
        // calls can be claimed by the older road and relief planners.
        private static long PublicWorkDue(DomainState plan,string id) =>
            checked(plan.Rows["local/"+id].N("public_days")+29)/30;

        private static void RecordPublicShifts(DomainPlan natural,DomainState plan)
        {
            foreach(var f in natural.Facts.Where(f=>f.Topic=="region_social_settled"))
            {
                var local=plan.Rows["local/"+f.Subject];
                foreach(string field in new[]{"public_routine_floor","public_days","project_days"})
                    f.Numbers[field]=local.N(field);
            }
        }

        internal static long RoutineWorkers(Fact social) => social==null?0:
            Math.Min(social.N("public_labor_used"),social.N("public_routine_floor",long.MaxValue));

        // The public register reserves whole worker-days. The site ledger
        // carries actual person-seconds, including an unfinished last shift.
        private static long Installed(Record row) =>
            checked((row.N("work_days")-row.N("lost_days"))*SiteShift+row.N("work_remainder"));

        private static long SiteOutstanding(Record row) =>
            checked((row.N("commissioned_units")+1)*UnitShifts(row.S("operation"))*SiteShift-Installed(row));

        private void PlanSite(int day,WorldState closed,AssetProject project,Record job,Record row,long crew)
        {
            string id=project.Region;
            void Stop(string reason)
            {
                row.Text["state"]="stopped";
                row.Text["reason"]=reason;
                Add(row,"stopped_days",1);
            }
            if(closed.Jurisdictions[id].Controller!=project.Controller)
            { Stop("authority"); return; }
            if(day>30L*project.ValidUntil)
            { Stop("expired"); return; }

            long outstanding=SiteOutstanding(row);
            row.Text["reason"]="";
            if(outstanding==0)
            {
                if(row.N("finished_day")>=day || row.N("finished_at")<=0 || row.N("finished_at")>CloseAt(day-1) ||
                   row.N("issued_units")!=row.N("commissioned_units")+1)
                    throw new InvalidOperationException("Premature construction inspection");
                Add(row,"commissioned_units",1);
                row.Numbers["inspection_day"]=day;
                row.Text["state"]=project.Units==1?"completed":"registered";
                return;
            }
            if(crew<=0){ Stop("crew"); return; }
            if(row.N("issued_units")==row.N("commissioned_units"))
            {
                string failure=ReserveKit(closed,project,job,row);
                if(failure!=""){ Stop(failure); return; }
                Add(row,"issued_units",1);
                row.Numbers["issue_day"]=day;
            }
            long roster=Math.Min(1+(outstanding-1)/SiteShift,crew);
            row.Numbers["today"]=roster;
            var shift=exposure.Outdoor(id,day,SiteOpen,SiteOpen+SiteShift,SiteOpen+SiteShift,roster,outstanding);
            Add(row,"weather_stopped_seconds",shift.Stopped);
            if(shift.Worked==0){ Stop("weather"); return; }
            if(row.N("first_work_day")==0)row.Numbers["first_work_day"]=day;
            long seconds=checked(row.N("work_remainder")+shift.Worked);
            Add(row,"work_days",seconds/SiteShift);
            row.Numbers["work_remainder"]=seconds%SiteShift;
            row.Text["state"]=shift.FinishedAt!=0?"inspection_due":"building";
            if(shift.FinishedAt!=0)
            {
                row.Numbers["finished_day"]=day;
                row.Numbers["finished_at"]=shift.FinishedAt;
            }
        }

        internal static bool GrantEligible(DomainState state,string rid,string lot,string family,string operation) =>
            BuildingWorks.Eligible(state,rid,lot,family,operation) &&
            (!state.Rows.TryGetValue("repair_delivery/"+rid+"/"+lot,out var receipt) || receipt.S("kind")!="repair_purchase");

        internal static void ReceiveRepairLot(DomainState state,string rid,Record stock,Fact lot,int month)
        {
            string id=lot.Basis, claim=lot.S("case_id");
            if(id.Length==0 || claim.Length==0 || !lot.Refs.Contains(id) ||
                lot.N("tools")!=1 || lot.N("building_material")!=1)
                throw new InvalidOperationException("Incomplete settled repair kit at "+rid);
            string key="repair_delivery/"+rid+"/"+id;
            if(state.Rows.ContainsKey(key))return;
            var receipt=state.Row(key);
            receipt.Text["case_id"]=claim;receipt.Numbers["settled_month"]=lot.N("as_of");
            receipt.Numbers["received_month"]=month;receipt.Refs.AddRange(lot.Refs);
            if(lot.S("controller").Length>0)receipt.Text["controller"]=lot.S("controller");
            if(state.Rows.TryGetValue("building_supply/"+claim,out var earmark))
            {
                receipt.Text["family"]=earmark.S("family");receipt.Text["operation"]=earmark.S("operation");
                receipt.Text["kind"]=lot.S("kind");
            }
            foreach(string asset in new[]{"building_material","tools"})
            {
                LocalInstitutions.Store(state,rid,asset,1,lot,checked((int)lot.N("as_of")));
                Add(stock,asset,1);Add(stock,asset+"_received",1);
            }
            if(state.Rows.TryGetValue("repair_request/"+rid,out var request) && request.S("case_id")==claim)
                request.Text["delivered_pool"]=id;
        }

        private Fact RepairReceipt(FlowPool p)
        {
            var f=new Fact{Topic="repair_materials_delivered",Subject=state.Accounts[p.Destination].Location,Basis=p.Id};
            f.Refs.AddRange(new[]{p.Id,p.Authorization,p.Basis});
            f.Text["case_id"]=p.Purpose;f.Text["seller"]=p.Origin;f.Text["kind"]=p.Kind;
            if(state.SignalPools.TryGetValue(p.Basis,out var order) && order.Topic=="public_material_request")
            {
                f.Text["controller"]=order.Values.S("controller");
                f.Text["family"]=order.Values.S("family");f.Text["operation"]=order.Values.S("operation");
            }
            f.Numbers["settled_month"]=p.SettledMonth;f.Numbers["tools"]=1;f.Numbers["building_material"]=1;f.Numbers["as_of"]=p.SettledMonth;
            return f;
        }

        private static string ReserveKit(WorldState closed,AssetProject project,Record job,Record row)
        {
            var office=closed.Domains["public"];
            string id=project.Region, fund=job.S("funding_pool"), notice=job.S("funding_notice"), paid=job.S("paid_lot");
            if(!closed.FlowPools.TryGetValue(fund,out var cash) || cash.Status!="settled" ||
               !closed.SignalPools.TryGetValue(notice,out var n) || n.Status!="received" || n.Recipient!="region:"+id ||
               n.Values.S("region")!=id || !n.Values.Refs.Contains(fund))return "funding";
            var store=office.Rows["recovery/"+id];
            if(paid=="")
            {
                if(cash.Kind!="relief" || cash.Purpose!="recovery_service" || cash.Destination!=id ||
                   n.Topic!="relief_arrived" || n.Source!=cash.Origin || n.Values.S("purpose")!=cash.Purpose ||
                   store.Refs.FirstOrDefault()!=notice || store.N("credits")<=0 ||
                   !office.Rows.TryGetValue("recovery_grant/"+notice,out var grant) || grant.N("remaining")<=0 ||
                   grant.Refs.Count!=1 || grant.Refs[0]!=fund)return "grant";
            }
            else if(cash.Kind!="repair_payment" || cash.Basis!=paid || n.Topic!="repair_seller_paid" ||
                n.Source!="region:"+id || n.Values.N("amount")!=cash.Silver || !n.Values.Refs.Contains(paid) ||
                !office.Rows.TryGetValue("repair_delivery/"+id+"/"+paid,out var delivery) ||
                delivery.S("case_id")!=n.Values.S("case_id"))return "payment";
            long price=paid==""?1:cash.Silver;
            closed.AssetFundingUsed.TryGetValue(fund,out var used);
            if(price<=0 || cash.Silver-used<price)return "spent";
            foreach(string item in new[]{"tools","building_material"})
            {
                if(store.N(item)<=0 || !office.Rows.TryGetValue("public_store/"+id+"/"+item,out var lots))return item;
                string lot=lots.Refs.FirstOrDefault(x=>lots.N(x)>0 && (paid==""
                    ? GrantEligible(office,id,x,project.Family,project.Operation)
                    : x==paid && BuildingWorks.Eligible(office,id,x,project.Family,project.Operation)));
                if(lot==null)return item;
                row.Text["lot/"+item]=lot;
            }
            row.Numbers["price"]=price;
            return "";
        }

        // Freight physically lands in the escrow account. The following
        // morning's intake transfers that same pair into its named store,
        // even when delivery and intake belong to different months.
        private void ReceiveProjectLot(int day,FlowPool goods)
        {
            var dock=state.Accounts[goods.Destination];
            var office=state.Domains["public"]=WorldSave.Copy(state.Domains["public"]);
            string key=WarehouseReceipt(goods,dock.Location);
            if(goods.Status!="settled" || office.Rows.ContainsKey(key))
                throw new InvalidOperationException("Duplicate or premature warehouse intake");
            var receipt=RepairReceipt(goods);
            ReceiveRepairLot(office,dock.Location,office.Row("recovery/"+dock.Location),
                receipt,BusinessMonthForDay(day));
            office.Rows[key].Numbers["received_day"]=day;
            office.Rows[key].Numbers["arrived_day"]=day-1;
            RemoveKit(dock);
        }

        private void ScheduleProjects(int day,DomainState plan,Action<int,int,string,Action> at)
        {
            if(RepairsEnabled)
                foreach(var landed in WithPrefix(state.Domains[DayFrame],FreightLine))
                {
                    var prior=landed.Value;
                    if(prior.N("arrived_day")!=day-1 || !RepairDelivery(prior.S("kind")))continue;
                    var goods=state.FlowPools[prior.Refs[0]];
                    at(SiteOpen,1,"receive/"+goods.Id,()=>ReceiveProjectLot(day,goods));
                }
            foreach(var pair in WithPrefix(plan,SiteRow))
            {
                var row=pair.Value;
                if(row.N("issue_day")==day)
                    at(SiteOpen,1,"issue/"+pair.Key,()=>IssueSiteKit(row));
                if(row.N("inspection_day")==day)
                    at(SiteInspection,3,"inspect/"+pair.Key,()=>InspectSite(day,row));
            }
        }

        private void IssueSiteKit(Record row)
        {
            var p=state.AssetProjects[row.S("project")];
            string id=p.Region;
            var office=state.Domains["public"]=WorldSave.Copy(state.Domains["public"]);
            var job=office.Rows["asset_office/"+id];
            var store=office.Rows["recovery/"+id];
            string fund=job.S("funding_pool");
            var receipt=new Fact{Topic="asset_project_completed",Subject=id,Basis=p.Id,
                Text={["family"]=p.Family,["operation"]=p.Operation,["controller"]=p.Controller}};
            foreach(string item in new[]{"tools","building_material"})
            {
                string lot=row.S("lot/"+item);
                if(state.FlowPools.TryGetValue(lot,out var kit) && RepairDelivery(kit.Kind))
                    CheckAssetMaterialPurpose(state,kit,receipt);
                LocalInstitutions.Consume(office,id,item,1,receipt,x=>x==lot);
                Add(store,item,-1);
                Add(store,item+"_used",1);
                Add(job,"input/"+item+"/"+lot,1);
                if(!job.Refs.Contains(lot))job.Refs.Add(lot);
            }
            if(job.S("paid_lot")=="")
            {
                LocalInstitutions.Pay(store,office,receipt,1);
                Add(job,"grant/"+job.S("funding_notice"),1);
            }
            state.AssetFundingUsed=Table(state.AssetFundingUsed);
            state.AssetFundingUsed.TryGetValue(fund,out var prior);
            long price=row.N("price");
            state.AssetFundingUsed[fund]=checked(prior+price);
            Add(job,"silver_used",price);
        }

        private void InspectSite(int day,Record row)
        {
            state.Assets=Table(state.Assets);
            state.AssetProjects=Table(state.AssetProjects);
            string key=row.S("project");
            var project=state.AssetProjects[key]=WorldSave.Copy(state.AssetProjects[key]);
            string site=project.Region+"/"+project.Family;
            var stock=state.Assets[site]=WorldSave.Copy(state.Assets[site]);
            checked
            {
                if(project.Operation=="repair"){--stock.Repairing;++stock.RepairsCompleted;}
                else if(project.Operation=="rebuild"){--stock.Rebuilding;++stock.RebuildsCompleted;}
                else {--stock.NewBuilding;++stock.NewCompleted;}
                ++stock.Sound;
            }
            CheckAssetStock(stock);
            if(--project.Units!=0)return;
            state.AssetProjects.Remove(key);
            var office=state.Domains["public"]=new DomainState{Rows=Table(state.Domains["public"].Rows)};
            string name="asset_office/"+project.Region;
            var job=office.Rows[name]=EnvironmentRules.CloneRecord(office.Rows[name]);
            job.Text["status"]="completed";
            job.Numbers["completed_day"]=day;
            job.Numbers["completed_month"]=BusinessMonthForDay(day);
            var receipt=new Fact{Numbers=EnvironmentRules.CloneRecord(job).Numbers};
            receipt.Numbers["workers_used"]=row.N("work_days");
            DistrictBuildingReview.RememberCompletion(new MonthInput{Month=BusinessMonthForDay(day),Options=options},
                new DomainPlan{State=office},project.Region,job,receipt);
        }

        // Register at the actual authorizing close. No use of the cohort is
        // possible on that same cut. Older baselines still register next month.
        private void ProjectConstructionMonth(WorldState draft,Batch batch)
        {
            var journal=batch.Facts["assets"];
            foreach(var f in batch.Facts["public"].Where(x=>x.Topic=="asset_project_started"))
            {
                var a=Asset(draft,f);
                var job=draft.Domains["public"].Rows["asset_office/"+f.Subject];
                long units=f.N("units");
                if(job.S("project")!=f.Basis || job.S("status")!="started" || job.N("units")!=units ||
                    job.S("family")!=a.Family || job.S("controller")!=f.S("controller") ||
                    job.S("operation")!=f.S("operation") || job.N("valid_until")!=f.N("valid_until") ||
                    draft.AssetProjects.Values.Any(p=>p.Region==a.Region))
                    throw new InvalidOperationException("Inconsistent construction authorization");
                if(job.S("operation")=="repair"){a.Damaged-=units;a.Repairing=checked(a.Repairing+units);}
                else if(job.S("operation")=="rebuild"){a.Destroyed-=units;a.Rebuilding=checked(a.Rebuilding+units);}
                else a.NewBuilding=checked(a.NewBuilding+units);
                CheckAssetStock(a);
                draft.AssetProjects.Add(f.Basis,new AssetProject{Id=f.Basis,StartMonth=batch.Month,
                    ValidUntil=checked((int)f.N("valid_until")),Units=units,Region=a.Region,Family=a.Family,
                    Operation=job.S("operation"),Controller=job.S("controller")});
                journal.Add(Posting(f,"asset_project_registered",batch.Month));
            }
        }

        // Damage observations are still dated to their administrative
        // close. Apply each validated event once at publication. Only whole
        // shifts already installed on the unfinished unit can be lost.
        private void ReportSite(Batch batch,Record row)
        {
            if(row.S("state")=="completed" && row.N("inspection_day")<=batch.CutoffExclusive-30 ||
               row.S("state")=="expired" && row.N("last_day")<batch.CutoffExclusive)return;
            if(row.S("state")!="expired" && row.S("state")!="completed")
            {
                foreach(var f in batch.Facts["environment"].Where(x=>x.Topic=="asset_exposure" &&
                    x.Subject==row.S("site") && x.S("family")==row.S("family")))
                {
                    if(row.Refs.Contains(f.Basis))continue;
                    long vulnerable=row.N("work_days")-row.N("lost_days")-row.N("commissioned_units")*UnitShifts(row.S("operation"));
                    long loss=checked(vulnerable*f.N("intensity_bp")*f.N("exposure_bp"))/100000000;
                    if(loss==0)continue;
                    row.Refs.Add(f.Basis);
                    Add(row,"lost_days",loss);
                    row.Text["state"]="stopped";
                    row.Text["reason"]="damage";
                }
            }
            var summary=EnvironmentRules.CloneRecord(row);
            batch.Facts["assets"].Add(new Fact{Topic="asset_site_progress",Basis=row.S("project"),Subject=row.S("site"),
                Text=summary.Text,Numbers=summary.Numbers,Refs=summary.Refs});
        }

        private void DeliverProjects(int day,DomainState frame)
        {
            if(!AssetsEnabled)return;
            foreach(var pair in WithPrefix(frame,SiteRow))
            {
                var row=pair.Value;
                if(row.N("issue_day")==day)
                {
                    foreach(string item in new[]{"building_material","tools"})
                    {
                        string lot=row.S("lot/"+item);
                        Add(row,"input/"+item+"/"+lot,1);
                        if(!row.Refs.Contains(lot))row.Refs.Add(lot);
                    }
                    Add(row,"silver_used",row.N("price"));
                }
                if(row.N("inspection_day")==day)row.Numbers["opened/"+Number(row.N("commissioned_units"))]=day;
                if(row.S("state")!="completed" && !state.AssetProjects.ContainsKey(row.S("project")))
                    row.Text["state"]="expired";
                if(day%30==0)ReportSite(state.Batches[state.Month],row);
            }
            if(day%30!=0)return;
            foreach(var p in state.AssetProjects.Values.Where(x=>x.StartMonth==state.Month))
            {
                var job=state.Domains["public"].Rows["asset_office/"+p.Region];
                frame.Rows[SiteRow+p.Region]=new Record{
                    Text={["project"]=p.Id,["site"]=p.Region,["operation"]=p.Operation,["family"]=p.Family,
                        ["state"]="registered",["funding_pool"]=job.S("funding_pool")},
                    Numbers={["registered_day"]=day,["last_day"]=p.ValidUntil*30L,["units"]=p.Units,
                        ["required_days"]=checked(UnitShifts(p.Operation)*p.Units)},
                    Refs={job.S("funding_pool"),job.S("funding_notice")}};
            }
        }

        private void ReadProjectTime(DomainState view)
        {
            foreach(var pair in WithPrefix(LatestClose.Domains[DayFrame],SiteRow))
            {
                var original=pair.Value;
                var row=view.Row("works/"+original.S("project"));
                var current=secondInDay==0?original:reservedDay.Rows[pair.Key];
                bool began=secondInDay>=SiteOpen && current.N("today")>0;
                bool posted=secondInDay>=SiteInspection || began && secondInDay>=SiteOpen+SiteShift;
                var visible=posted?current:original;
                foreach(string key in new[]{"site","operation","family","reason","state"})row.Text[key]=visible.S(key);
                long worked=checked(original.N("work_days")*SiteShift+original.N("work_remainder"));
                long held=original.N("weather_stopped_seconds");
                if(began)
                {
                    string id=original.S("site");
                    var progress=exposure.Outdoor(id,Day+1,SiteOpen,SiteOpen+SiteShift,secondInDay,
                        current.N("today"),SiteOutstanding(original));
                    worked=checked(worked+progress.Worked);
                    held=checked(held+progress.Stopped);
                    row.Numbers["crew"]=current.N("today");
                    if(progress.FinishedAt!=0)
                    {
                        row.Text["state"]="inspection_due";
                        row.Text["reason"]="";
                        row.Numbers["finished_at"]=progress.FinishedAt;
                    }
                    else if(!posted)
                    {
                        bool stopped=exposure.Stopped(id,ElapsedSeconds,false);
                        row.Text["state"]=stopped?"stopped":"building";
                        row.Text["reason"]=stopped?"weather":"";
                    }
                }
                else if(secondInDay>=SiteOpen && current.S("state")=="stopped")
                {row.Text["state"]="stopped";row.Text["reason"]=current.S("reason");}
                if(row.S("state")=="inspection_due" && !began)row.Numbers["finished_at"]=visible.N("finished_at");
                row.Numbers["weather_stopped_seconds"]=held;
                row.Numbers["elapsed"]=worked;
                row.Numbers["lost"]=checked(original.N("lost_days")*SiteShift);
                row.Numbers["remaining"]=checked(original.N("required_days")*SiteShift+row.N("lost")-worked);
                row.Numbers["units_held"]=visible.S("state")=="expired"?0:visible.N("units")-visible.N("commissioned_units");
                row.Numbers["commissioned_units"]=visible.N("commissioned_units");
                row.Numbers["registered"]=CloseAt(original.N("registered_day"));
                row.Numbers["deadline"]=CloseAt(original.N("last_day"));
                if(visible.N("inspection_day")>0)
                    row.Numbers["last_inspection"]=CloseAt(visible.N("inspection_day")-1)+SiteInspection;
            }
        }

        private void ValidateProjects(DomainState frame)
        {
            foreach(string id in opening.Regions.Keys)
            {
                var local=frame.Rows["local/"+id];
                if(local.N("project_today")<0 || local.N("project_today")>local.N("public_today") ||
                    local.N("public_today")+local.N("canal_today")>local.N("house_work_cap"))
                    throw new InvalidDataException("Public work exceeds today's available shifts");
            }
            foreach(var p in state.AssetProjects.Values)
            {
                if(!frame.Rows.TryGetValue(SiteRow+p.Region,out var row) || row.S("project")!=p.Id ||
                   row.N("units")-row.N("commissioned_units")!=p.Units ||
                   row.N("work_remainder")<0 || row.N("work_remainder")>=SiteShift || row.N("weather_stopped_seconds")<0 ||
                   row.N("lost_days")<0 || Installed(row)<checked(row.N("commissioned_units")*UnitShifts(p.Operation)*SiteShift) ||
                   Installed(row)>checked(row.N("issued_units")*UnitShifts(p.Operation)*SiteShift) ||
                   row.N("issued_units")>row.N("commissioned_units")+1 ||
                   row.N("required_days")!=UnitShifts(p.Operation)*row.N("units"))
                    throw new InvalidDataException("Invalid active site balance");
            }
        }
    }
}
