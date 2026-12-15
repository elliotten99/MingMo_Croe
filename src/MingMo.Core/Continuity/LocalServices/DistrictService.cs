using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MingMo.Core.Continuity
{
    internal static class DistrictService
    {
        internal static bool Enabled(MonthInput i) =>
            Game.ReadBaseline(i.Options)==Game.WorldBaseline && i.Opening.Metadata.S("atlas")==Spatial.Atlas.Model &&
            (!i.Options.Parameters.TryGetValue("v5/autonomy",out var mode) || mode.N("enabled",1)==1);

        private static string Num(long n)=>n.ToString(CultureInfo.InvariantCulture);

        // Only a settled register witnesses the routine office. A board just
        // rebound by OpenSelection cannot validate its predecessor's shift.
        private static string Tenure(MonthInput i,string id)
        {
            var j=i.Jurisdictions[id];
            if(j.Controller=="" || j.Region!=id || !i.State.Rows.TryGetValue(id,out var desk) ||
                desk.S("controller")!=j.Controller || desk.S("collector")!=j.Collector ||
                !i.State.Rows.TryGetValue("selection/"+id,out var roll) || roll.S("authority")!=j.Controller ||
                !AppointmentBook.Current(roll,j))return "";
            return string.Join("/",j.Controller,Num(j.ControllerSince),j.Collector,Num(j.CollectorSince),j.LegalPolity);
        }

        // A distinct incumbent of the routine desk, not a new commission.
        // No seat is expanded until there is qualified time and a real option.
        private static Record Holder(MonthInput i,DomainState state,string id,string tenure)
        {
            string prefix="member/"+id+"/clerk/2/", seat=prefix+Uri.EscapeDataString(tenure);
            if(state.Rows.TryGetValue(seat,out var member))return member;
            i.Options.Parameters.TryGetValue("v5/member/"+id+"/clerk/2",out var profile);
            if(profile!=null && state.Rows.Keys.Any(k=>k.StartsWith(prefix,StringComparison.Ordinal)))profile=null;
            member=state.Row(seat);
            member.Text["id"]=profile==null?seat:"local/"+Uri.EscapeDataString(profile.S("id"));
            member.Text["source"]=profile==null?"resident_cohort":"specified_resident";
            member.Text["region"]=id;
            member.Text["role"]="clerk";
            member.Text["seat"]=seat;
            member.Text["tenure"]=tenure;
            member.Numbers["index"]=2;
            member.Numbers["first_day"]=i.Day;
            member.Numbers["public_duty"]=profile?.N("duty",1)??1;
            member.Numbers["risk_basis"]=profile?.N("risk",1)??1;
            member.Numbers["care_basis"]=profile?.N("care")??0;
            return member;
        }

        internal static bool Signed(MonthInput i,DomainState state,string id,Record shift)
        {
            string tenure=Tenure(i,id);
            return tenure!="" && shift.S("tenure")==tenure &&
                shift.S("custodian")==i.Jurisdictions[id].Controller &&
                shift.S("decision")=="local_service_choice/"+id+"/"+Num(i.Month-2) &&
                shift.S("seat")=="member/"+id+"/clerk/2/"+Uri.EscapeDataString(tenure) &&
                state.Rows.TryGetValue(shift.S("seat"),out var member) &&
                member.S("tenure")==tenure && member.S("id")==shift.S("actor");
        }

        // Retire the original call before reusing its two-month slot. A missed
        // shift is different from work made redundant by a vanishing need.
        internal static void Observe(MonthInput i,DomainPlan p,Record shift,Fact done,long workers,bool live)
        {
            if(!p.State.Rows.TryGetValue(shift.S("seat"),out var member) ||
                member.S("tenure")!=shift.S("tenure") || member.S("id")!=shift.S("actor"))return;
            string service=shift.S("service");
            long missed=shift.N("requested")-workers, served=done?.N("service_units")??0;
            member.Text["receipt"]=shift.S("decision");
            member.Numbers["reported"]=i.Month;
            member.Numbers["served"]=checked(member.N("served")+served);
            member.Numbers["missed"]=checked(member.N("missed")+missed);
            member.Numbers["unused"]=checked(member.N("unused")+workers-served);
            if(live)
            {
                member.Numbers["missing/"+service]=missed;
                member.Numbers["fulfilled/"+service]=served;
            }
            if(done==null)return;
            done.Text["actor"]=member.S("id");
            done.Text["tenure"]=member.S("tenure");
            done.Refs.Add(shift.S("decision"));
        }

        // Only delivered, unspent credits in the existing payment order. The
        // office cannot substitute food relief, general silver or a future lot.
        internal static long Credits(DomainState state,string id,Record store,Record shift=null)
        {
            long available=0,held=Outstanding(state,id);
            string notice=held>0?state.Rows["asset_office/"+id].S("funding_notice"):"";
            foreach(string key in store.Refs)
            {
                if(!state.Rows.TryGetValue("recovery_grant/"+key,out var grant) ||
                    grant.S("sponsor")=="" || grant.Refs.Count==0 || grant.N("remaining")<=0 ||
                    grant.N("remaining")>grant.N("paid") || shift!=null && !shift.Refs.Contains(key))break;
                // Pay is FIFO. Funds behind a live site pledge cannot
                // be drawn until that site actually issues its kit.
                if(key==notice)
                    return Math.Min(store.N("credits"),checked(available+Math.Max(0,grant.N("remaining")-held)));
                available=checked(available+grant.N("remaining"));
            }
            return Math.Min(available,store.N("credits"));
        }

        // Site crews issue kits on the day clock. Only the unissued part
        // of a live, grant-backed job still competes for these same lots.
        private static long Outstanding(DomainState state,string id)
        {
            if(!state.Rows.TryGetValue("asset_office/"+id,out var job) ||
                job.S("status")!="started" || job.S("paid_lot")!="")return 0;
            return Math.Max(0,job.N("units")-job.N("grant/"+job.S("funding_notice")));
        }

        // A new site might take the first available grant. Leave the crew
        // its budget and use cloth for the remainder of the service. The
        // existing site book, not this estimate, determines actual issuance.
        internal static long Share(DomainState state,string id,Record store,Record other,Fact choice,
            string service,ref long builders,ref long request)
        {
            long credits=choice?.N("credits")??0;
            if(builders==0 || state.Rows.TryGetValue("asset_office/"+id,out var job) &&
                job.S("status")=="started")return credits;
            long pledged=other.N("grant_limit");
            if(store.Refs.Count>0)
            {
                long unpledged=Math.Max(0,state.Rows["recovery_grant/"+store.Refs[0]].N("remaining")-pledged);
                builders=Math.Min(builders,unpledged);
                if(builders>0)credits=Math.Min(credits,unpledged);
            }
            if(choice==null)return 0;
            if(service=="reconstruction")
                request=Math.Min(request,Math.Max(0,choice.N("kits")-builders));
            else if(request>0)
                builders=Math.Min(builders,Math.Max(0,credits+choice.N("cloth")-request));
            return builders==0?choice.N("credits"):Math.Max(0,credits-builders);
        }

        // Bind the surviving request after both volunteer decisions.
        // This is a ceiling on later issuance, not a debit.
        internal static void RecordCall(Record shift,Record store,Fact decision,string service,long request,
            long grantAvailable,long substitutes)
        {
            shift.Text["tenure"]=decision?.S("tenure")??"";
            shift.Text["actor"]=decision?.S("actor")??"";
            shift.Text["seat"]=decision?.S("seat")??"";
            shift.Text["decision"]=decision?.Basis??"";
            long grant=Math.Min(request,grantAvailable);
            shift.Numbers["grant_limit"]=grant;
            shift.Refs.Clear();
            if(grant>0)shift.Refs.AddRange(store.Refs);
            shift.Numbers["material_limit"]=service=="reconstruction"?request:request-grant;
            if(decision!=null)
            {
                decision.Numbers["requested"]=request;
                decision.Numbers["substitutes"]=substitutes;
                decision.Numbers["material_limit"]=shift.N("material_limit");
                decision.Numbers["grant_limit"]=grant;
                decision.Refs.AddRange(shift.Refs);
            }
        }

        internal static Fact Choose(MonthInput i,DomainPlan p,string id,Record store,Record other,
            List<(string Name,long Quantity)> needs,Fact social,Fact done,long cloth,long limit,
            bool permitBlocked,bool issue,long shortfall,bool crisis)
        {
            // The backlog belongs to the office and follows confirmed gaps.
            // Existing promises and fresh completions were netted by Work.
            foreach(var (name,gap) in needs)
            {
                string key="waiting/"+name;
                if(gap>0)store.Numbers[key]=done?.S("service")==name?1:Math.Min(6,store.N(key)+1);
                else store.Numbers.Remove(key);
            }
            string tenure=Tenure(i,id);
            if(limit<=0 || tenure=="" || social.N("people")<2 || i.Accounts[id].QualifiedWorkers<2 ||
                i.Accounts[id].QualifiedServiceWorkers<=p.OfficeHoursUsed[id] || !needs.Any(n=>n.Quantity>0))return null;
            bool pending=other.N("work_month")==i.Month && other.S("tenure")==tenure;
            long reserved=pending?other.N("material_limit"):0;
            long site=Outstanding(p.State,id);
            long credits=Math.Max(0,Credits(p.State,id,store)-(pending?other.N("grant_limit"):0));
            long kits=issue?Math.Max(0,BuildingWorks.FreeKits(p.State,id,store,"","")-site):0;
            if(other.S("service")=="reconstruction")kits=Math.Max(0,kits-reserved);
            else cloth=Math.Max(0,cloth-reserved);
            long support=checked(credits+cloth);
            var available=needs.Where(n=>n.Quantity>0 && (n.Name=="reconstruction"?kits>0:support>0) &&
                !(n.Name=="reception" && permitBlocked)).ToList();
            if(available.Count==0)return null;
            var member=Holder(i,p.State,id,tenure);
            string desk="selection/"+id, permit=desk+"/"+tenure+"/"+Num(i.Day);
            var actor=new Record{Text={["id"]=member.S("id"),["permit"]=permit,
                ["permit_action"]="call",["permit_target"]=desk},
                Numbers={["risk"]=member.N("risk_basis"),["hours"]=1,["stamina"]=1,
                    ["permit_from"]=i.Day,["permit_through"]=i.Day,["care"]=member.N("care_basis")}};
            if(i.Environment.Rows.TryGetValue("local/"+id,out var local) && local.N("day")==i.Day-1)
            {
                // The regional queue can displace at most the one
                // shift this incumbent could offer at home.
                actor.Numbers["care"]+=Math.Min(1,local.N("house_care_gap"));
                actor.Numbers["stay_home"]=local.N("house_care_gap")>local.N("house_care_pool")?1:0;
            }
            var options=new List<Record>();
            // Scenario utility in places, not a price. Bounded waiting lets
            // repeated small gaps compete. The last lot and missed calls
            // expose a cautious incumbent to more risk on that service.
            foreach(var (name,gap) in available)
            {
                long stock=name=="reconstruction"?kits:support;
                long useful=Math.Min(limit,Math.Min(stock,gap));
                long urgent=name=="reception" && social.N("migration_in")>0?2:
                    name=="care" && shortfall>0?(crisis?4:2):0;
                long benefit=(1+Math.Min(6,gap)+useful+urgent+store.N("waiting/"+name))*member.N("public_duty")+
                    Math.Min(2,member.N("fulfilled/"+name));
                long risk=1+(stock<=useful?1:0)+2*member.N("missing/"+name);
                options.Add(new Record{Text={["id"]=name,["action"]="call",["place"]="office/"+id,
                    ["target"]=desk,["permit"]=permit},Numbers={["benefit"]=benefit,["cost"]=1,
                    ["risk"]=risk,["hours"]=1,["stamina"]=1,["useful"]=useful}});
            }
            options.Add(new Record{Text={["id"]="retain",["action"]="retain",["place"]=id,["target"]=desk},
                Numbers={["benefit"]=2,["meets_duty"]=1}});
            var decision=LocalChoice.Select(actor,i.Day,id,"recovery_service",options);
            var f=new Fact{Topic="local_service_choice",Subject=id,Basis="local_service_choice/"+id+"/"+Num(i.Month),
                Text=decision.Text,Numbers=decision.Numbers,Refs=decision.Refs};
            f.Text["seat"]=member.S("seat");
            f.Text["tenure"]=tenure;
            f.Text["permit"]=permit;
            f.Numbers["credits"]=credits;
            f.Numbers["kits"]=kits;
            f.Numbers["cloth"]=cloth;
            f.Numbers["risk"]=actor.N("risk");
            f.Numbers["care"]=actor.N("care");
            f.Numbers["source_month"]=i.Month-1;
            f.Numbers["office_hours"]=f.S("action")=="call"?1:0;
            foreach(var (name,gap) in needs)
            {
                f.Numbers["gap/"+name]=gap;
                f.Numbers["waiting/"+name]=store.N("waiting/"+name);
            }
            foreach(var option in options)
                f.Numbers["possible/"+option.S("id")]=option.N("useful");
            if(member.S("receipt")!="")f.Refs.Add(member.S("receipt"));
            if(pending && other.N("requested")>0)f.Refs.Add(other.S("decision"));
            p.OfficeHoursUsed[id]+=f.N("office_hours");
            p.Facts.Add(f);
            return f;
        }
    }
}
