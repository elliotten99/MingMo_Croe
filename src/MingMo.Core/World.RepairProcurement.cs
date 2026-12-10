using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    // The candidate uses one indivisible lot: one unit of timber and one iron tool.
    // The local escrow holds dedicated silver and landed materials awaiting warehouse intake.
    public static class RepairProcurement
    {
        public static string Escrow(string region) => "repair_escrow:"+region;
        public static bool Enabled(WorldOptions options) =>
            options.Parameters.TryGetValue("repair_procurement",out var config) && config.N("enabled")==1;
    }

    public sealed partial class World
    {
        private static bool RepairDelivery(string kind) => kind=="repair_purchase" || kind=="repair_gift";
        private static bool RepairOrder(string kind) => RepairDelivery(kind) || kind=="repair_funding";
        private bool RepairsEnabled => RepairProcurement.Enabled(options);

        private void OpenRepairEscrow()
        {
            if(!RepairsEnabled)return;
            foreach(var id in opening.Regions.Keys)
            {
                string holder=RepairProcurement.Escrow(id);
                state.Accounts.Add(holder,new Account {Id=holder,Location=id});
            }
        }

        private void ShowRepairReceipts(MonthInput input,string domain)
        {
            if(!RepairsEnabled || domain!="public" || state.Month==0)return;
            var deliveries=new List<Fact>();
            foreach(string id in state.Batches[state.Month].SettledFlows)
            {
                var p=state.FlowPools[id];
                if(!RepairDelivery(p.Kind))continue;
                var f=new Fact{Topic="repair_materials_delivered",Subject=state.Accounts[p.Destination].Location,Basis=p.Id};
                f.Refs.AddRange(new[]{p.Id,p.Authorization,p.Basis});
                f.Text["case_id"]=p.Purpose;f.Text["seller"]=p.Origin;f.Text["kind"]=p.Kind;
                if(state.SignalPools.TryGetValue(p.Basis,out var order) && order.Topic=="public_material_request")
                {
                    f.Text["controller"]=order.Values.S("controller");
                    f.Text["family"]=order.Values.S("family");f.Text["operation"]=order.Values.S("operation");
                }
                f.Numbers["settled_month"]=p.SettledMonth;f.Numbers["tools"]=1;f.Numbers["building_material"]=1;f.Numbers["as_of"]=p.SettledMonth;
                deliveries.Add(f);
            }
            input.PreviousFacts["settlement"]=deliveries;
        }

        private static string WarehouseReceipt(FlowPool p,string region) => "repair_delivery/"+region+"/"+p.Id;

        private void HandOffRepairMaterials(WorldState draft,DomainPlan office)
        {
            if(!RepairsEnabled || state.Month==0)return;
            foreach(string id in state.Batches[state.Month].SettledFlows)
            {
                var p=state.FlowPools[id];
                if(!RepairDelivery(p.Kind))continue;
                var dock=draft.Accounts[p.Destination];
                var key=WarehouseReceipt(p,dock.Location);
                if(!office.State.Rows.TryGetValue(key,out var accepted))continue;
                if(accepted.S("case_id")!=p.Purpose || accepted.N("settled_month")!=p.SettledMonth ||
                    accepted.N("received_month")!=state.Month+1 || !accepted.Refs.Contains(p.Id))
                    throw new InvalidOperationException("Warehouse intake does not match the landed lot");
                RemoveKit(dock);
            }
        }

        private void RepairCustody(Record result)
        {
            if(!RepairsEnabled)return;
            foreach(var p in state.FlowPools.Values.Where(f=>RepairDelivery(f.Kind)))
            {
                if(p.Status=="in_transit")
                {
                    Add(result,"repair/kits_in_transit",1);
                    Add(result,"sector/timber",1);Add(result,"sector/iron_tools",1);continue;
                }
                string rid=state.Accounts[p.Destination].Location;var rows=state.Domains["public"].Rows;
                if(!rows.ContainsKey(WarehouseReceipt(p,rid)))continue; // In the dock account until acknowledged.
                foreach(var asset in new[]{"building_material","tools"})
                {
                    long held=rows.TryGetValue("public_store/"+rid+"/"+asset,out var stock)?stock.N(p.Id):0;
                    if(held<0||held>1)throw new InvalidOperationException("Invalid warehouse quantity for a settled repair lot");
                    Add(result,asset=="tools"?"sector/iron_tools":"sector/timber",held);
                    Add(result,"repair/consumed/"+asset,1-held);
                }
            }
        }

        private void ValidateRepairPublication(WorldState draft,Batch b,string domain,Signal s)
        {
            var v=s.Values;string region=v.S("region"),pid=v.S("controller"),id=v.S("case_id");
            if(!RepairsEnabled || !draft.Jurisdictions.TryGetValue(region,out var j) ||
                !opening.Polities.ContainsKey(pid) || string.IsNullOrWhiteSpace(id) || v.N("units")!=1 ||
                v.N("as_of")!=b.Month || v.N("valid_until")<b.Month)
                throw new InvalidOperationException("Invalid repair authority, units, or offer window");
            if(s.Topic=="public_material_request")
            {
                bool audience=s.Recipient=="region:"+region || s.Recipient=="polity:"+pid ||
                    opening.Routes.Values.Any(e=>e.Origin==region && s.Recipient=="region:"+e.Destination);
                bool loss=state.Month>0 && state.Batches[state.Month].Facts["environment"].Any(f=>f.Topic=="group_pressure" &&
                    f.Subject==region && f.N("infrastructure_damage")>0 && v.Refs.Contains(
                    f.Basis.Length==0?f.Topic+"/"+region+"/"+Number(state.Month):f.Basis));
                if(v.S("family").Length>0)loss=AuthorizedAssetRequest(draft,v,b.Month);
                bool signed=draft.Domains["public"].Rows.TryGetValue("repair_request/"+region,out var application) &&
                    application.S("case_id")==id && application.S("controller")==pid && SameProjectUse(application,v) &&
                    application.N("issued")==b.Month && application.N("uncovered")==1 &&
                    b.OfficeHoursUsed.TryGetValue(region,out var hours) && hours>0;
                if(domain!="public" || s.Sender!="region:"+region || j.Controller!=pid || !audience || !loss ||
                   !signed || v.S("observation_key")!=id)
                    throw new InvalidOperationException("Repair request lacks local authority or observed damage");
                return;
            }
            string seller=v.S("seller"),mode=v.S("mode");long price=v.N("unit_price",-1);
            var request=Received(v.Refs.FirstOrDefault(),"public_material_request","region:"+seller,b.Month);
            if(domain!="economy" || !opening.Regions.ContainsKey(seller) || s.Sender!="region:"+seller ||
               (s.Recipient!="region:"+region && s.Recipient!="polity:"+pid) ||
               request==null || !SameRepairCase(request,v) || request.Values.N("valid_until")<b.Month ||
               v.N("retained_timber")<0 || v.N("retained_iron_tools")<0 ||
               v.S("observation_key")!=id+"/"+seller || !(mode=="purchase"&&price>0 || mode=="gift"&&price==0))
                throw new InvalidOperationException("Repair offer lacks a valid delivered request or seller");
        }

        private static bool SameRepairCase(Observation request,Record q) =>
            request.Values.S("region")==q.S("region") && request.Values.S("controller")==q.S("controller") &&
            request.Values.S("case_id")==q.S("case_id");

        private static bool SameProjectUse(Record a,Record b) =>
            a.S("family")==b.S("family") && a.S("operation")==b.S("operation");

        private static bool HasKit(Account a,Record quote=null) =>
            Units(a.SectorStock,"timber")>(quote?.N("retained_timber")??0) &&
            Units(a.SectorStock,"iron_tools")>(quote?.N("retained_iron_tools")??0);

        private static void RemoveKit(Account a)
        {
            if(!HasKit(a))throw new InvalidOperationException("No complete repair lot");
            a.SectorStock["timber"]--;a.SectorStock["iron_tools"]--;
        }

        private static void LimitOldMaterials(Account a,Account openingBalance,IndustrySettlement industry)
        {
            foreach(string item in new[]{"timber","iron_tools"})
            {
                long old=Units(openingBalance.SectorStock,item);
                long used=industry==null?0:Units(industry.SectorUsed,item);
                a.SectorStock[item]=Math.Min(Units(a.SectorStock,item),checked(old-used));
            }
        }

        private IEnumerable<FlowPool> CaseFlows(string escrow,string id) =>
            state.FlowPools.Values.Where(f=>f.Destination==escrow && f.Purpose==id && (RepairDelivery(f.Kind)||f.Kind=="repair_funding"));

        private bool AlreadyRefunded(string funding) =>
            state.FlowPools.Values.Any(f=>f.Kind=="repair_refund" && f.Basis==funding);

        private Claim MatchRepair(WorldState draft,FlowProposal p,string domain,Dictionary<string,long> limits)
        {
            if(!RepairsEnabled || domain!="economy" || p.Grain!=0 || p.People!=0 || p.Fiber!=0)return null;
            int m=state.Month+1;
            bool funding=p.Kind=="repair_funding";
            var account=draft.Accounts[p.Destination];
            string rid=account.Location,escrow=RepairProcurement.Escrow(rid);
            if(p.Destination!=escrow || !draft.Jurisdictions.TryGetValue(rid,out var j))return null;
            string pid=j.Controller,recipient=funding?"polity:"+pid:"region:"+rid;
            var req=Received(p.Basis,"public_material_request",recipient,m);
            var offer=Received(p.Authorization,"public_material_offer",recipient,m);
            if(req==null || offer==null || !SameRepairCase(req,offer.Values) || req.Source!="region:"+rid ||
                req.Values.S("region")!=rid || req.Values.S("controller")!=pid || req.Values.S("case_id")!=p.Purpose ||
                req.Values.N("valid_until")<m || offer.Values.N("valid_until")<m)return null;
            string seller=offer.Values.S("seller"),mode=offer.Values.S("mode");
            var invitation=Received(offer.Values.Refs.FirstOrDefault(),"public_material_request","region:"+seller,m);
            if(invitation==null || invitation.SourceMonth!=req.SourceMonth || !SameRepairCase(invitation,req.Values) ||
                !SameProjectUse(invitation.Values,req.Values) || p.Silver>req.Values.N("max_unit_price",long.MaxValue))return null;
            var policy=options.Parameters["repair_procurement"];
            if(policy.S("mode","purchase")!=mode || offer.Values.N("unit_price")!=p.Silver ||
                (funding?p.Origin!="treasury:"+pid:p.Origin!=seller) || offer.Source!="region:"+seller ||
                (p.Kind=="repair_gift"?mode!="gift"||p.Silver!=0:mode!="purchase"||p.Silver<=0))return null;
            // A treasury can act on its last delivered notice. The county checks its
            // live intake at the moment of using escrow, before any seller stock moves.
            if(!funding && (!draft.Domains["public"].Rows.TryGetValue("repair_request/"+rid,out var local) ||
                local.S("case_id")!=p.Purpose || local.S("controller")!=pid || !SameProjectUse(local,req.Values) || local.N("reviewed")!=m ||
                local.N("closed")!=0 || local.N("uncovered")!=1 || local.S("delivered_pool").Length!=0))return null;
            var past=CaseFlows(escrow,p.Purpose).ToList();
            if(past.Any(f=>RepairDelivery(f.Kind)))return null;
            if(funding)
            {
                if(policy.N("funding_enabled",1)==0 || past.Any(f=>f.Kind=="repair_funding"&&
                    (!AlreadyRefunded(f.Id)||f.Authorization==p.Authorization)))return null;
            }
            else if(p.Kind=="repair_purchase")
            {
                var paid=past.SingleOrDefault(f=>f.Kind=="repair_funding" && !AlreadyRefunded(f.Id));
                if(paid==null || paid.Status!="settled" || paid.Origin!="treasury:"+pid || paid.Silver!=p.Silver ||
                    !state.SignalPools.TryGetValue(paid.Authorization,out var original) ||
                    original.Values.S("seller")!=seller || original.Values.N("valid_until")<m ||
                    state.SignalPools[paid.Basis].Values.N("valid_until")<m || !SameProjectUse(state.SignalPools[paid.Basis].Values,req.Values) ||
                    !state.Known.Values.Any(o=>o.Topic=="repair_funds_received" && o.Recipient==recipient &&
                        o.Status=="received" && o.ReceivedMonth<m && o.Values.Refs.Contains(paid.Id)))return null;
            }
            var key=Key("repair_case",escrow,p.Purpose);
            if(!limits.ContainsKey(key))limits.Add(key,1);
            return new Claim{Order=p,Identity=Key(p.Kind,p.Origin,p.Destination,p.Purpose,p.Basis,p.Authorization,string.Join("|",p.Route)),
                RepairCase=key,RepairQuote=offer.Values,Target=1,Silver=p.Silver};
        }

        private void AddRepairRefunds(WorldState d,Batch b,List<Claim> claims,SortedDictionary<string,long> room)
        {
            if(!RepairsEnabled)return;
            foreach(var f in state.FlowPools.Values.Where(x=>x.Kind=="repair_funding" && x.Status=="settled"))
            {
                if(AlreadyRefunded(f.Id) || CaseFlows(f.Destination,f.Purpose).Any(x=>RepairDelivery(x.Kind)))continue;
                var quote=state.SignalPools[f.Authorization];var request=state.SignalPools[f.Basis];
                string region=d.Accounts[f.Destination].Location;
                if(Math.Min(quote.Values.N("valid_until"),request.Values.N("valid_until"))>=b.Month &&
                    d.Jurisdictions[region].Controller==quote.Values.S("controller"))continue;
                var p=new FlowProposal{Kind="repair_refund",Origin=f.Destination,Destination=f.Origin,Silver=f.Silver,
                    Purpose=f.Purpose,Basis=f.Id,Priority=30};
                int days=0;
                foreach(var id in f.Route.AsEnumerable().Reverse())
                {
                    var edge=opening.Routes[id];
                    var back=opening.Routes.FirstOrDefault(x=>x.Value.Origin==edge.Destination && x.Value.Destination==edge.Origin && room[x.Key]>0);
                    if(back.Key==null)break;
                    p.Route.Add(back.Key);days=checked(days+back.Value.TravelDays);
                }
                if(p.Route.Count!=f.Route.Count)continue;
                claims.Add(new Claim{Order=p,Identity=Key(p.Kind,f.Id),Target=1,Silver=f.Silver,Days=days});
            }
        }

        private void RepairNotice(WorldState d,Batch b,FlowPool f,string topic,string site,string seller)
        {
            var v=new Record();v.Text["case_id"]=f.Purpose;v.Text["region"]=site;v.Text["seller"]=seller;
            v.Text["observation_key"]=f.Purpose;v.Numbers["amount"]=f.Silver;v.Numbers["as_of"]=b.Month;
            if(topic=="repair_funds_received")v.Text["controller"]=f.Origin.Substring("treasury:".Length);
            v.Refs.Add(f.Id);v.Refs.Add(f.Basis);v.Refs.Add(f.Authorization);
            string local="region:"+site;
            AddSignal(d,b,new Signal{Sender=local,Recipient=local,Topic=topic,Values=v},true);
        }

        private void SettleRepair(WorldState d,Batch b,FlowPool f)
        {
            var dest=d.Accounts[f.Destination];
            if(RepairDelivery(f.Kind))
            {
                if(f.Kind=="repair_purchase")
                {
                    int days=f.ReturnRoute.Sum(id=>opening.Routes[id].TravelDays);
                    AddPool(d,b,"repair_payment",f.Destination,f.Origin,f.ReturnRoute,new List<string>(),
                        0,f.Silver,0,days,f.Purpose,f.Id,0);
                }
                foreach(string good in new[]{"timber","iron_tools"})
                    dest.SectorStock[good]=checked(Units(dest.SectorStock,good)+1);
                RepairNotice(d,b,f,"repair_materials_received",dest.Location,f.Origin);
                return;
            }
            dest.Silver=checked(dest.Silver+f.Silver);
            if(f.Kind=="repair_funding")RepairNotice(d,b,f,"repair_funds_received",dest.Location,d.SignalPools[f.Authorization].Values.S("seller"));
            if(f.Kind=="repair_payment")RepairNotice(d,b,f,"repair_seller_paid",dest.Location,f.Destination);
        }
    }
}
