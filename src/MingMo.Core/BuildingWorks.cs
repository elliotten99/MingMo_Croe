using System;
using System.Linq;
using System.Globalization;

namespace MingMo.Core
{
    // One regional crew call and one aggregate project at a time. Units and
    // costs are scenario quantities. The world owns all changes to AssetStock.
    internal static class BuildingWorks
    {
        internal sealed class Opportunity
        {
            public AssetStock Stock;
            public string Operation, Evidence;
            public long Units;
        }

        internal static bool Enabled(MonthInput i) =>
            i.Options.Parameters.TryGetValue("building_assets",out var policy) && policy.N("enabled")==1;
        static string Period(long n) => n.ToString(CultureInfo.InvariantCulture);
        static string Key(string rid) => "asset_office/"+rid;
        static long Kits(Record r) => Math.Min(r.N("building_material"),r.N("tools"));
        static string Evidence(Fact f,int month) => f.Basis.Length>0?f.Basis:f.Topic+"/"+f.Subject+"/"+Period(month);
        static long Required(long demand,AssetStock s)
        {
            long gap=Math.Max(0,demand-s.UsableCapacity);
            return gap==0?0:1+(gap-1)/s.CapacityPerUnit;
        }

        internal static Opportunity Choose(MonthInput i,string rid,Fact social,Fact pressure,Observation market)
        {
            if(!Enabled(i)||pressure==null||social==null)return null;
            var assets=new[]{"granary","housing","public_service","waterworks"}
                .Select(family=>i.Assets.TryGetValue(rid+"/"+family,out var a)?a:null)
                .Where(a=>a!=null && a.CapacityPerUnit>0 && (a.Family!="waterworks" || a.Segment.Length>0)).ToList();
            foreach(string op in new[]{"rebuild","repair","new_build"})
            {
                Opportunity best=null;
                foreach(var a in assets)
                {
                    if(a.UnderConstruction>0)continue;
                    long units;
                    string basis=Evidence(pressure,i.Month-1);
                    if(op=="rebuild")units=a.Destroyed;
                    else if(op=="repair")units=a.Damaged;
                    else if(a.Family=="housing")
                    {
                        if(social.N("migration_in")<=0 && pressure.N("people_at_risk")<=0)continue;
                        units=Required(social.N("people"),a);basis=Evidence(social,i.Month-1);
                    }
                    else if(a.Family=="granary")
                    {
                        // A local grain return indicates pressure on regional storage.
                        // It conveys no title to the reported grain.
                        if(market==null || market.Values.N("grain")<=0)continue;
                        units=Required(market.Values.N("grain"),a);basis=market.Id;
                    }
                    else if(a.Family=="public_service")
                    {
                        units=Required(social.N("care_waiting"),a);basis=Evidence(social,i.Month-1);
                    }
                    else continue;
                    if(units>0 && (best==null || units>best.Units))
                        best=new Opportunity{Stock=a,Operation=op,Evidence=basis,Units=units};
                }
                if(best!=null)return best;
            }
            return null;
        }

        internal static bool Eligible(DomainState state,string rid,string lot,string family,string operation)
        {
            if(!state.Rows.TryGetValue("repair_delivery/"+rid+"/"+lot,out var receipt))return true;
            return receipt.S("family")==family && receipt.S("operation")==operation;
        }

        internal static long FreeKits(DomainState state,string rid,Record store,string family,string operation)
        {
            if(Kits(store)<=0)return 0;
            long Free(string asset) => state.Rows.TryGetValue("public_store/"+rid+"/"+asset,out var lots)
                ?lots.Refs.Where(lot=>Eligible(state,rid,lot,family,operation)).Sum(lot=>lots.N(lot)):0;
            return Math.Min(Free("tools"),Free("building_material"));
        }

        static long CountCompleted(AssetStock a,string op) =>
            op=="repair"?a.RepairsCompleted:op=="rebuild"?a.RebuildsCompleted:a.NewCompleted;

        internal static bool PriorProjectPosted(DomainState state,MonthInput i,string rid,string lot) =>
            state.Rows.TryGetValue(Key(rid),out var job) && job.S("status")=="completed" && job.N("completed_month")<i.Month &&
            job.Refs.Contains(lot) && i.Assets.TryGetValue(rid+"/"+job.S("family"),out var a) &&
            CountCompleted(a,job.S("operation"))>job.N("opening_completed");

        sealed class Funding
        {
            public string Pool="",Notice="",Lot="";
            public long Units,Silver;
        }

        static Funding Finance(MonthInput i,DomainPlan p,string rid,Record store,string family,string op,string onlyPool="")
        {
            if(Kits(store)<=0)return null;
            var state=p.State;
            if(state.Rows.TryGetValue("public_store/"+rid+"/tools",out var tools) &&
                state.Rows.TryGetValue("public_store/"+rid+"/building_material",out var wood))
            {
                foreach(var n in i.Observations("region:"+rid,"repair_seller_paid").Where(n=>
                    n.Status=="received" && n.Source=="region:"+rid && n.SourceMonth>0 &&
                    n.SourceMonth<n.ReceivedMonth && n.ReceivedMonth<=i.Month && n.Values.S("region")==rid &&
                    n.Values.N("amount")>0 && n.Values.Refs.Count>=2).OrderBy(n=>n.SourceMonth).ThenBy(n=>n.Id,StringComparer.Ordinal))
                {
                    string lot=n.Values.Refs[1];
                    if((onlyPool=="" || onlyPool==n.Values.Refs[0]) && tools.N(lot)>0 && wood.N(lot)>0 &&
                        state.Rows.TryGetValue("repair_delivery/"+rid+"/"+lot,out var receipt) &&
                        receipt.S("case_id")==n.Values.S("case_id") && receipt.S("family")==family && receipt.S("operation")==op)
                        return new Funding{Pool=n.Values.Refs[0],Notice=n.Id,Lot=lot,Units=1,Silver=n.Values.N("amount")};
                }
            }
            if(store.N("credits")<=0 || store.Refs.Count==0)return null;
            string notice=store.Refs[0];
            if(!state.Rows.TryGetValue("recovery_grant/"+notice,out var grant) || grant.Refs.Count!=1 ||
                grant.N("remaining")<=0 || onlyPool.Length>0 && grant.Refs[0]!=onlyPool)return null;
            long Free(string asset)=>state.Rows.TryGetValue("public_store/"+rid+"/"+asset,out var lots)
                ?lots.Refs.Where(lot=>Eligible(state,rid,lot,family,op)).Sum(lot=>lots.N(lot)):0;
            long units=Math.Min(grant.N("remaining"),Math.Min(Free("tools"),Free("building_material")));
            return units<=0?null:new Funding{Pool=grant.Refs[0],Notice=notice,Units=units,Silver=1};
        }

        static void ConsumePaidLot(DomainState state,string rid,string asset,string source,Fact f)
        {
            var stock=state.Rows["public_store/"+rid+"/"+asset];
            if(stock.N(source)!=1)throw new InvalidOperationException("Missing single paid building kit");
            stock.Numbers.Remove(source);stock.Refs.Remove(source);
            f.Numbers["input/"+asset+"/"+source]=1;
            if(!f.Refs.Contains(source))f.Refs.Add(source);
        }

        static Fact Entry(string topic,string rid,Record job,int month)
        {
            var f=new Fact{Topic=topic,Subject=rid,Basis=job.S("project")};
            foreach(string key in new[]{"controller","family","operation","unit","segment"})f.Text[key]=job.S(key);
            f.Numbers["units"]=job.N("units");f.Numbers["as_of"]=month;
            f.Numbers["valid_until"]=job.N("valid_until");f.Refs.AddRange(job.Refs);
            return f;
        }

        internal static void Settle(MonthInput i,DomainPlan p,string rid,Record store,Fact social)
        {
            if(!Enabled(i) || !p.State.Rows.TryGetValue(Key(rid),out var job) || job.S("status")!="started")return;
            if(i.Month>job.N("valid_until")){job.Text["status"]="expired";return;}
            if(job.S("controller")!=i.Jurisdictions[rid].Controller || job.N("work_month")!=i.Month-1 ||
                !LocalInstitutions.Enabled(i,"service_enabled") || !LocalInstitutions.Enabled(i,"material_issue_enabled"))return;
            if(!i.Assets.TryGetValue(rid+"/"+job.S("family"),out var asset))return;
            long booked=job.S("operation")=="repair"?asset.Repairing:job.S("operation")=="rebuild"?asset.Rebuilding:asset.NewBuilding;
            long units=job.N("units");
            long workers=Math.Min(units,Math.Max(0,social.N("public_labor_used")-job.N("prior_calls")));
            job.Numbers["last_actual_workers"]=workers;
            if(booked<units || workers<units)return;
            var funds=Finance(i,p,rid,store,job.S("family"),job.S("operation"),job.S("funding_pool"));
            if(funds==null || funds.Units<units || funds.Pool!=job.S("funding_pool"))return;
            var f=Entry("asset_project_completed",rid,job,i.Month);
            f.Text["funding_pool"]=funds.Pool;f.Text["funding_kind"]=funds.Lot==""?"recovery_grant":"paid_materials";
            f.Numbers["silver_used"]=funds.Lot==""?units:funds.Silver;
            f.Numbers["workers_used"]=units;f.Numbers["labor_month"]=i.Month-1;
            f.Refs.Add(Evidence(social,i.Month-1));f.Refs.Add(funds.Pool);f.Refs.Add(funds.Notice);
            foreach(string assetKey in new[]{"building_material","tools"})
            {
                if(funds.Lot=="")LocalInstitutions.Consume(p.State,rid,assetKey,units,f,
                    lot=>Eligible(p.State,rid,lot,job.S("family"),job.S("operation")));
                else ConsumePaidLot(p.State,rid,assetKey,funds.Lot,f);
                store.Numbers[assetKey]=checked(store.N(assetKey)-units);
                store.Numbers[assetKey+"_used"]=checked(store.N(assetKey+"_used")+units);
                f.Numbers[assetKey+"_used"]=units;
            }
            if(funds.Lot=="")
            {
                LocalInstitutions.Pay(store,p.State,f,units);
                f.Numbers["grant/"+funds.Notice]=units;
            }
            p.Facts.Add(f);
            foreach(string lot in f.Refs.Where(id=>p.State.Rows.ContainsKey("repair_delivery/"+rid+"/"+id)).Distinct())
                if(!job.Refs.Contains(lot))job.Refs.Add(lot);
            job.Text["status"]="completed";job.Numbers["completed_month"]=i.Month;
        }

        internal static long Desired(MonthInput i,DomainPlan p,string rid,Record store,Opportunity opportunity,long spare)
        {
            if(!Enabled(i) || !LocalInstitutions.Enabled(i,"service_enabled") ||
                !LocalInstitutions.Enabled(i,"material_issue_enabled") || spare<=0)return 0;
            if(p.State.Rows.TryGetValue(Key(rid),out var job))
            {
                if(job.S("status")=="completed" && job.N("completed_month")>=i.Month)return 0;
                if(job.S("status")=="started")
                {
                    if(job.S("controller")!=i.Jurisdictions[rid].Controller || job.N("work_month")>=i.Month ||
                        i.Month+2>job.N("valid_until") || spare<job.N("units"))return 0;
                    var existing=Finance(i,p,rid,store,job.S("family"),job.S("operation"),job.S("funding_pool"));
                    return existing!=null && existing.Pool==job.S("funding_pool") && existing.Units>=job.N("units")?job.N("units"):0;
                }
            }
            if(opportunity==null || i.Accounts[rid].QualifiedServiceWorkers<=p.OfficeHoursUsed[rid])return 0;
            var funds=Finance(i,p,rid,store,opportunity.Stock.Family,opportunity.Operation);
            return funds==null?0:Math.Min(spare,Math.Min(opportunity.Units,funds.Units));
        }

        internal static long Call(MonthInput i,DomainPlan p,string rid,Record store,Opportunity selected,long units,long priorCalls)
        {
            if(units<=0)return 0;
            var job=p.State.Row(Key(rid));
            if(job.S("status")=="started")
            {
                if(units<job.N("units"))return 0;
            }
            else
            {
                var funds=Finance(i,p,rid,store,selected.Stock.Family,selected.Operation);
                string id="asset-work/"+Period(i.Month)+"/"+rid+"/"+selected.Stock.Family+"/"+selected.Operation;
                job.Numbers.Clear();job.Text.Clear();job.Refs.Clear();
                job.Text["status"]="started";job.Text["project"]=id;job.Text["family"]=selected.Stock.Family;
                job.Text["operation"]=selected.Operation;job.Text["unit"]=selected.Stock.Unit;job.Text["segment"]=selected.Stock.Segment;
                job.Text["controller"]=i.Jurisdictions[rid].Controller;job.Text["funding_pool"]=funds.Pool;
                job.Numbers["opening_completed"]=CountCompleted(selected.Stock,selected.Operation);
                job.Numbers["valid_until"]=i.Month+5;job.Numbers["units"]=units;
                job.Refs.Add(selected.Evidence);if(selected.Stock.Basis.Length>0)job.Refs.Add(selected.Stock.Basis);
                ++p.OfficeHoursUsed[rid];var started=Entry("asset_project_started",rid,job,i.Month);
                started.Numbers["office_hours"]=1;p.Facts.Add(started);
            }
            job.Numbers["work_month"]=i.Month+1;job.Numbers["prior_calls"]=priorCalls;
            return units;
        }
    }
}
