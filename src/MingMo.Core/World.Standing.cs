using System;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // A detached research projection. Do not give participants this table:
        // delivery, source credibility and authority are checked by their own
        // observation gates. The last period's decisions retain their date;
        // no percentage is inferred between two discrete institutional acts.
        private void ReadStandingWorld(DomainState view)
        {
            long cut=CloseAt(30L*state.Month);
            long daily=CloseAt(Day);
            void Row(string table,string key,string label,long time)
            {
                if (!state.Domains.TryGetValue(table,out var source) || !source.Rows.TryGetValue(key,out var data)) return;
                var row=EnvironmentRules.CloneRecord(data);
                row.Numbers["snapshot_at"]=time;
                view.Rows.Add(label,row);
            }
            foreach(string rid in opening.Regions.Keys)
            {
                Row("environment","social/"+rid,"society/"+rid,daily);
                // Tenure can change after service of a warrant outside the accounting close.
                Row("land","parcel/"+rid+"/holding","tenure/"+rid,daily);
                Row("land","area/"+rid,"land/"+rid,cut);
                Row("public",rid,"district_office/"+rid,cut);
                Row("public","selection/"+rid,"selection/"+rid,cut);
                Row("economy","tax/"+rid,"assessment/"+rid,cut);
                Row("economy","market_register/"+rid,"market_license/"+rid,cut);
                var a=state.Accounts[rid];
                var item=view.Row("stock/"+rid);
                var n=item.Numbers;
                n["snapshot_at"]=ElapsedSeconds;
                foreach(var entry in a.SectorStock)n["raw/"+entry.Key]=entry.Value;
                n["fiber"]=a.Fiber;
                n["bast"]=a.BastFiber;
                n["yarn"]=a.Yarn;
                n["cloth"]=a.Cloth;
                n["medicine_issued"]=a.CareMedicine;
                n["working_capital"]=a.WorkingCapital;
                n["tax_remitted"]=a.TaxRemitted;
                n["food_equivalent_produced"]=a.Produced;
                n["other_food_produced"]=a.IndustryFoodProduced;
                n["food_consumed"]=a.Consumed;
                n["service_consumed"]=a.ProvisionConsumed;
                n["grain"]=a.Grain;
                n["silver"]=a.Silver;
                n["relief_grain"]=a.N(AidStock);
                n["relief_silver"]=a.N(GrantBalance);
            }
            foreach(string pid in opening.Polities.Keys)
            {
                Row("polities","cabinet/"+pid,"cabinet/"+pid,cut);
                Row("public","budget/"+pid,"public_budget/"+pid,cut);
            }
            void Records(string source,string prefix,string label)
            {
                if(!state.Domains.TryGetValue(source,out var data))return;
                foreach(var p in WithPrefix(data,prefix))
                    Row(source,p.Key,label+p.Key.Substring(prefix.Length),cut);
            }
            Records("polities","relation/","relation/");
            Records("public","case/","docket/");
            foreach(var pair in state.Assets)
            {
                var a=pair.Value;
                var item=view.Row("asset/"+pair.Key);
                item.Text["region"]=a.Region;
                item.Text["family"]=a.Family;
                item.Text["unit"]=a.Unit;
                item.Text["capacity_unit"]=a.CapacityUnit;
                item.Text["basis"]=a.Basis;
                var n=item.Numbers;
                n["snapshot_at"]=ElapsedSeconds;
                n["opening"]=a.Opening;
                n["sound"]=a.Sound;
                n["damaged"]=a.Damaged;
                n["destroyed"]=a.Destroyed;
                n["repairing"]=a.Repairing;
                n["rebuilding"]=a.Rebuilding;
                n["new_building"]=a.NewBuilding;
                n["completed"]=a.NewCompleted;
                n["repaired"]=a.RepairsCompleted;
                n["rebuilt"]=a.RebuildsCompleted;
                n["usable_capacity"]=a.UsableCapacity;
            }
            foreach(var pair in opening.PrivateHolders)
            {
                if(!state.Accounts.TryGetValue(pair.Key,out var a))continue;
                var item=view.Row("balance/"+pair.Key);
                item.Text["role"]=pair.Value.Role;
                item.Text["region"]=pair.Value.Region;
                item.Numbers["snapshot_at"]=ElapsedSeconds;
                item.Numbers["grain"]=a.Grain;
                item.Numbers["silver"]=a.Silver;
                item.Numbers["working_capital"]=a.WorkingCapital;
                item.Numbers["frozen"]=FrozenEstate(a)?1:0;
            }
        }
    }
}
