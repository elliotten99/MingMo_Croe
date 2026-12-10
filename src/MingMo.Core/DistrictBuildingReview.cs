using System;
using System.Linq;

namespace MingMo.Core
{
    // A bounded local forecast can postpone an uncommitted inquiry. It has no
    // standing to order a house, reserve a bed, transfer property or spend a grant.
    internal static class DistrictBuildingReview
    {
        static bool Enabled(MonthInput i)=>BuildingWorks.Enabled(i) &&
            i.Options.Parameters["building_assets"].N("defer_uncommitted_granary")==1 &&
            i.Options.Parameters["building_assets"].N("local_crowding_new_build")==1 &&
            i.Options.Parameters["building_assets"].N("marginal_local_use")==1;

        static bool Report(MonthInput i,string id,Observation n)
        {
            return n!=null && n.Status=="received" && n.Topic=="regional_return" && n.Id.Length!=0 &&
                n.Source=="region:"+id && n.Source==n.Recipient && n.SourceMonth>0 &&
                n.SourceMonth<n.ReceivedMonth && n.ReceivedMonth<i.Month && i.Month-n.SourceMonth<=4 &&
                n.Values.S("region")==id && n.Values.S("controller")==i.Jurisdictions[id].Controller &&
                n.Values.N("as_of")==n.SourceMonth && n.Values.N("people",-1)>=0 && n.Values.N("migration_in",-1)>=0;
        }

        internal static void RememberInquiry(MonthInput i,string id,Record docket,Observation market)
        {
            if(!Enabled(i) || docket.S("family")!="housing" || docket.S("operation")!="new_build" || !Report(i,id,market))return;
            docket.Numbers["local_survey_issue"]=i.Month;
            docket.Numbers["local_survey_month"]=market.SourceMonth;
            docket.Numbers["local_survey_people"]=market.Values.N("people");
            docket.Numbers["local_survey_arrivals"]=market.Values.N("migration_in");
            docket.Text["local_survey"]=market.Id;
        }

        internal static void RememberCompletion(MonthInput i,DomainPlan p,string id,Record job,Fact delivery)
        {
            if(!Enabled(i) || job.S("family")!="housing" || job.S("operation")!="new_build" ||
                !p.State.Rows.TryGetValue("repair_request/"+id,out var request) ||
                !p.State.Rows.TryGetValue("building_supply/"+request.S("case_id"),out var docket))return;
            string lot=request.S("delivered_pool");
            if(lot.Length==0 || delivery.N("input/tools/"+lot)<=0 || delivery.N("input/building_material/"+lot)<=0 ||
                delivery.N("workers_used")<=0 || delivery.N("silver_used")<=0 ||
                request.S("controller")!=job.S("controller") || docket.S("local_survey").Length==0 ||
                docket.N("local_survey_issue")!=request.N("issued") || request.N("issued")>=i.Month)return;
            job.Numbers["observed_lead"]=i.Month-request.N("issued");
            job.Numbers["survey_month"]=docket.N("local_survey_month");
            job.Numbers["survey_people"]=docket.N("local_survey_people");
            job.Numbers["survey_arrivals"]=docket.N("local_survey_arrivals");
            job.Text["survey"]=docket.S("local_survey");
        }

        internal static bool Defer(MonthInput i,DomainPlan p,string id,Record store,Fact social,Fact pressure,
            Observation market,BuildingWorks.Opportunity project,bool held)
        {
            if(!Enabled(i) || held || project?.Operation!="new_build" || project.Stock.Family!="granary" ||
                project.PreviousRequest!=null || !Report(i,id,market) || pressure==null ||
                pressure.N("infrastructure_damage")>0 || !LocalInstitutions.Enabled(i,"service_enabled") ||
                !LocalInstitutions.Enabled(i,"material_issue_enabled") || !i.Opening.Polities.ContainsKey(i.Jurisdictions[id].Controller) ||
                !i.Options.Parameters.TryGetValue("repair_procurement",out var procurement) || procurement.N("enabled")!=1 ||
                store.N("credits")<=0 || !store.Refs.Any(n=>p.State.Rows.TryGetValue("recovery_grant/"+n,out var grant) &&
                    grant.N("remaining")>0 && grant.Refs.Count==1) ||
                BuildingWorks.FreeKits(p.State,id,store,"granary","new_build")>0 ||
                i.Accounts[id].QualifiedServiceWorkers<=p.OfficeHoursUsed[id])return false;
            if(p.State.Rows.TryGetValue("repair_request/"+id,out var live) && live.N("closed")==0 &&
                live.N("valid_until")>=i.Month && (live.S("delivered_pool").Length==0 ||
                !BuildingWorks.PriorProjectPosted(p.State,i,id,live.S("delivered_pool"))))return false;
            if(!p.State.Rows.TryGetValue("asset_office/"+id,out var last) || last.S("status")!="completed" ||
                last.S("family")!="housing" || last.S("operation")!="new_build" ||
                last.S("controller")!=i.Jurisdictions[id].Controller ||
                !i.Assets.TryGetValue(id+"/housing",out var home) || home.UnderConstruction>0 ||
                home.NewCompleted<=last.N("opening_completed"))return false;
            long lead=last.N("observed_lead"), finished=last.N("completed_month");
            long elapsed=market.SourceMonth-last.N("survey_month");
            if(lead<=0 || finished>=i.Month || i.Month-finished>lead || elapsed<=0)return false;

            var v=market.Values;
            if(v.N("housing_capacity",-1)<0 || v.N("kin_hosted",-1)<0 || v.N("service_hosted",-1)<0 ||
                v.N("granary_capacity",-1)<0 || v.N("need",-1)<=0 || v.N("consumed",-1)<0 ||
                v.N("consumed")>v.N("need") || v.N("food_kept_for_recovery",-1)<0 ||
                v.N("food_need",-1)!=0 || v.N("shortfall",-1)!=0)return false;
            long accessible=Math.Min(v.N("grain"),Math.Min(v.N("granary_capacity"),project.Stock.UsableCapacity));
            long operatingUse=checked(v.N("need")*i.Opening.Regions[id].SaleReserveMonths +
                v.N("food_kept_for_recovery")+v.N("consumed"));
            if(accessible<operatingUse)return false;

            long residents=Math.Min(social.N("people"),v.N("people"));
            long arrivals=v.N("migration_in")-last.N("survey_arrivals");
            long change=residents-last.N("survey_people");
            if(arrivals<0 || change<=arrivals || residents>home.UsableCapacity)return false;
            // Round down, exclude observed arrivals, and consider at most one local unit.
            long expected=Math.Min(home.CapacityPerUnit,checked((change-arrivals)*lead)/elapsed);
            long remaining=checked(home.UsableCapacity-residents+v.N("kin_hosted")+v.N("service_hosted"));
            if(expected<=remaining)return false;
            var f=new Fact{Topic="local_project_deferred",Subject=id,Basis=last.S("project")};
            f.Text["family"]="granary";f.Text["reason"]="recheck_current_resident_growth";f.Text["controller"]=last.S("controller");
            f.Numbers["as_of"]=i.Month;f.Numbers["survey_people"]=last.N("survey_people");
            f.Numbers["residents"]=residents;f.Numbers["arrivals_excluded"]=arrivals;f.Numbers["observed_lead"]=lead;
            f.Numbers["expected_local_growth"]=expected;f.Numbers["remaining_places"]=remaining;
            f.Numbers["accessible_grain"]=accessible;f.Numbers["operating_food_use"]=operatingUse;
            f.Refs.Add(last.S("survey"));f.Refs.Add(market.Id);p.Facts.Add(f);
            return true;
        }
    }
}
