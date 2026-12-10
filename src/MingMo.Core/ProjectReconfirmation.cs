using System;
using System.Linq;

namespace MingMo.Core
{
    internal static class ProjectReconfirmation
    {
        internal static bool Enabled(MonthInput input)=>BuildingWorks.Enabled(input) &&
            input.Options.Parameters["building_assets"].N("reconfirm_expired_project")==1;

        // A county may retain an earmarked project on evidence it already holds.
        // The escrow balance alone does not tell it which project was funded.
        internal static bool Committed(MonthInput input,DomainPlan plan,string region,Record store,
            Record active,BuildingWorks.Opportunity named)
        {
            if(active==null || named==null || active.S("controller")!=input.Jurisdictions[region].Controller ||
                active.S("family")!=named.Stock.Family || active.S("operation")!=named.Operation)return false;
            string local="region:"+region, controller=active.S("controller");
            bool activeRound=active.N("closed")==0 && active.N("valid_until")>=input.Month;
            if(active.S("delivered_pool").Length>0 &&
                !BuildingWorks.PriorProjectPosted(plan.State,input,region,active.S("delivered_pool")) &&
                BuildingWorks.FreeKits(plan.State,region,store,named.Stock.Family,named.Operation)>0)return true;
            if(activeRound && input.Observations(local,"repair_funds_received").Any(n=>
                n.Source==local && n.Status=="received" && n.SourceMonth>=active.N("issued") &&
                n.SourceMonth<n.ReceivedMonth && n.ReceivedMonth<input.Month && n.Values.N("as_of")==n.SourceMonth &&
                n.Values.S("region")==region && n.Values.S("controller")==controller &&
                n.Values.S("case_id")==active.S("case_id") && n.Values.N("amount")>0 && n.Values.Refs.Count>=3) &&
                input.Accounts.TryGetValue("repair_escrow:"+region,out var escrow) && escrow.Silver>0)return true;
            return false;
        }

        // A late local quote can justify one fresh inquiry. It conveys no price,
        // cash or material entitlement to the new round.
        internal static BuildingWorks.Opportunity Select(MonthInput input,DomainPlan plan,string region,Record store,
            Fact social,Fact pressure,Observation market,BuildingWorks.Opportunity preferred,bool held)
        {
            if(preferred==null || preferred.Operation!="new_build" || held ||
                !Enabled(input) ||
                !input.Options.Parameters.TryGetValue("repair_procurement",out var procurement) || procurement.N("enabled")!=1 ||
                !LocalInstitutions.Enabled(input,"service_enabled") || !LocalInstitutions.Enabled(input,"material_issue_enabled") ||
                store.N("credits")<=0 || !store.Refs.Any(id=>plan.State.Rows.TryGetValue("recovery_grant/"+id,out var grant) &&
                    grant.N("remaining")>0 && grant.Refs.Count==1))return preferred;

            string controller=input.Jurisdictions[region].Controller,local="region:"+region;
            if(!plan.State.Rows.TryGetValue("repair_request/"+region,out var active) || active.S("controller")!=controller ||
                plan.State.Rows.TryGetValue("asset_office/"+region,out var work) &&
                (work.S("status")=="started" || work.N("completed_month")==input.Month))return preferred;
            BuildingWorks.Opportunity Need(string family)=>BuildingWorks.Choose(input,region,social,pressure,market,family);
            var named=Need(active.S("family"));
            bool stillNeeded=named!=null && named.Operation==active.S("operation");
            bool activeRound=active.N("closed")==0 && active.N("valid_until")>=input.Month;
            if(stillNeeded && Committed(input,plan,region,store,active,named))return named;
            if(activeRound && stillNeeded && plan.State.Rows.TryGetValue("building_supply/"+active.S("case_id"),out var supply) &&
                supply.N("reconfirmed_month")==active.N("issued"))return named;

            if(activeRound || BuildingWorks.FreeKits(plan.State,region,store,preferred.Stock.Family,preferred.Operation)>0 ||
                input.Accounts[region].QualifiedServiceWorkers<=plan.OfficeHoursUsed[region])return preferred;

            // Read only the district's own received notices. A seller's response
            // cannot be carried forward after expiration or reused as consent.
            var quotes=input.Observations(local,"public_material_offer").Where(q=>q.Status=="received" &&
                q.ReceivedMonth==input.Month-1 && q.SourceMonth>0 && q.SourceMonth<q.ReceivedMonth &&
                q.Values.N("as_of")==q.SourceMonth && q.Values.N("valid_until")>=q.SourceMonth &&
                q.Values.N("valid_until")<q.ReceivedMonth && q.Values.S("region")==region &&
                q.Values.S("controller")==controller && q.Source=="region:"+q.Values.S("seller") &&
                q.Values.S("seller").Length>0 && q.Values.N("units")==1 && q.Values.Refs.Count==1)
                .OrderBy(q=>q.Values.N("request_month")).ThenBy(q=>q.Id,StringComparer.Ordinal);
            foreach(var quote in quotes)
            {
                string claim=quote.Values.S("case_id");
                if(!plan.State.Rows.TryGetValue("building_supply/"+claim,out var filing) ||
                    filing.N("reconfirmed_month")!=0 || filing.S("operation")!="new_build")continue;
                var original=input.Observations(local,"public_material_request").FirstOrDefault(r=>r.Source==local &&
                    r.Status=="received" && r.SourceMonth>0 && r.ReceivedMonth>r.SourceMonth && r.ReceivedMonth<input.Month &&
                    r.SourceMonth==quote.Values.N("request_month") && r.SourceMonth<quote.SourceMonth &&
                    r.Values.N("as_of")==r.SourceMonth && r.Values.S("region")==region && r.Values.S("controller")==controller &&
                    r.Values.S("case_id")==claim && r.Values.S("family")==filing.S("family") &&
                    r.Values.S("operation")==filing.S("operation") && r.Values.N("valid_until")==quote.Values.N("valid_until") &&
                    (quote.Source!=local || quote.Values.Refs[0]==r.Id));
                if(original==null || plan.State.Rows.Any(k=>k.Key.StartsWith("repair_delivery/"+region+"/",StringComparison.Ordinal) &&
                    k.Value.S("case_id")==claim))continue;
                var project=Need(filing.S("family"));
                if(project==null || project.Operation!="new_build")continue;
                project.PreviousRequest=original;project.LateQuote=quote;
                return project;
            }
            return preferred;
        }
    }
}
