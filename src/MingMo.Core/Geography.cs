using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    public static class Geography
    {
        public static Opening Create(WorldOptions options)
        {
            if (options == null || options.StartYear < 1627 || options.StartYear > 1644 || options.Seed < 0)
                throw new ArgumentOutOfRangeException(nameof(options));
            if (options.Profile != "standard" && options.Profile != "jianghuai_limited_water" && options.Profile != "jianghuai_shallow_storage")
                throw new ArgumentException("Unknown opening profile.");
            var o = new Opening { Version="aggregate-opening/4", Profile=options.Profile, Seed=options.Seed,
                StartYear=options.StartYear, StartMonth=options.StartYear == 1644 ? 12 : 1 };
            OpeningRows.Populate(o);
            var steppe=o.Polities["steppe"];
            long localTreasury=steppe.TreasurySilver/3;
            steppe.TreasurySilver-=localTreasury;
            steppe.Label="草原其余地方集团（聚合）";
            Polity(o,"khorchin","科尔沁诸部（聚合）","steppe",localTreasury,true,"",4,4,2,2,2,"keep_partners",2);
            o.Regions["steppe"].Claimants.Add("khorchin");
            o.Regions["steppe"].AuthorityContacts.Add("khorchin");
            o.Polities["khorchin"].Text["historical_basis"]="khorchin_treaty_context";
            o.Metadata.Text["steppe_accounts"]="Finite split of the same synthetic regional treasury; the 1626 agreement attests a distinct political participant only.";
            o.Metadata.Text["market_registration_model"]="regional_register/1";
            o.Metadata.Text["strategic_scope"]="macro-regions/1";
            o.Metadata.Text["strategic_parameters"]="Abstract regional provisioning and administrative contest costs are synthetic; no battle outcome is scripted.";
            // Distinct synthetic growing environments. Seasonal recharge is a water input,
            // so any crop response still has to pass through soil, stores and plant use.
            foreach (var id in new[]{"wei","upper_yellow","steppe"})
            {
                BasinSpec b=o.Basins[id];
                int share=id=="steppe"?51:id=="upper_yellow"?58:66;
                for (int m=0;m<12;m++) b.RechargeByMonth[m]=Math.Max(1,b.RechargeByMonth[m]*share/100);
            }
            foreach (var r in o.Regions.Values)
            {
                r.Numbers["qualified_service_slots"]=4+r.People/90;
                r.Numbers["maturity_months"]=216;
                // Opening asset capacity in synthetic service units. Recorded events affect only the exposed local share.
                r.Numbers["irrigation_asset_units"]=Math.Min(r.WaterNeed,o.Basins[r.Basin].ReleaseCapacity);
            }
            o.Metadata.Text["irrigation_asset_basis"]="Synthetic local water-service capacity; historical asset counts, vulnerability and whole-region losses unknown.";
            o.Metadata.Text["maturity"]="Synthetic opening age distribution is uniform over 216 months; births carry a cohort date; unknown arrival ages retain a conservative waiting assumption.";
            o.Metadata.Text["synthetic_differences"]="The three dry catchment recharge profiles and four to seven local service appointments are experimental parameters, with no historical magnitude assumed.";
            if (o.Profile == "jianghuai_limited_water" || o.Profile == "jianghuai_shallow_storage")
            {
                var basin=o.Basins["huai_lower"];
                var region=o.Regions["jianghuai"];
                basin.ReleaseCapacity=region.WaterNeed;
                if (o.Profile == "jianghuai_shallow_storage")
                {
                    // Sensitivity test: an empty store and shallow soil, each holding one period of water demand.
                    basin.StorageCapacity=region.WaterNeed;
                    basin.OpeningWater=0;
                    region.SoilCapacity=region.WaterNeed;
                    region.OpeningSoilWater=0;
                    o.Metadata.Text["storage_profile_basis"]="Synthetic one-period reservoir and soil, initially empty; unchanged seasonal recharge and exposure.";
                }
            }
            foreach(var key in options.Parameters.Keys)
                if(key.StartsWith("nonfarm/raw/",StringComparison.Ordinal) && !o.Regions.ContainsKey(key.Substring("nonfarm/raw/".Length)))
                    throw new ArgumentException("Unknown fibre source region.");
            Connect(o,"southeast","joseon",2,24);
            foreach(var route in o.Routes.Values)
            {
                string corridor=route.Corridor;
                route.Text["route_transport_class"]=corridor=="joseon:southeast" || corridor=="lingnan:southeast" ||
                    corridor=="songjiang:southeast"?"sea":corridor.Contains("jianghuai") ||
                    corridor=="middle_yangtze:nanjing" || corridor=="songjiang:suzhou"?"river":"overland";
            }
            Spatial.Atlas.Configure(o,options);
            Port(o,"lingnan","Macao Portuguese merchant balances",10);
            Port(o,"southeast","Taiwan VOC-linked merchant balances",11);
            Port(o,"joseon","Joseon regional merchant balances",6);
            RegionalProduction.Configure(o);
            Nonfarm.Configure(o);
            LandTenure.ConfigureOpening(o);
            o.HistoryTemplates=History.DefaultTemplates();
            Continuity.CompoundExperiment.Configure(o,options);
            Continuity.RiverReaches.Configure(o,options);
            Continuity.HuaiExperiment.Configure(o,options);
            o.Metadata.Text["transport"]="The two directions share a physical corridor; a return payment reserves one slot.";
            o.Metadata.Text["units"]="Synthetic resident, grain, water, labour and silver units.";
            o.Metadata.Text["scope"]="Disjoint aggregate regional accounts. Fiscal figures, local preferences, boundaries and crop calendars are synthetic.";
            o.Metadata.Text["unknown"]="Historical population, treasury balance, parcel ownership and individual entitlements have not been calibrated.";
            o.Metadata.Text["bast_opening"]="Fujian material subarea within southeast: four opening stock units and at most six land units are synthetic. Other regions have no calibrated bast opening.";
            o.Metadata.Text["opening"]="The 1644 opening is late-year; existing games have their own chronology.";
            foreach (var r in o.Regions.Values)
            {
                r.MarketContacts.Sort(StringComparer.Ordinal);
                if (!o.Basins.ContainsKey(r.Basin) || r.Claimants.Any(id=>!o.Polities.ContainsKey(id)) ||
                    r.People<=0 || r.Grain<0 || r.Silver<0 || r.HarvestMonths.Count==0 || r.MarketContacts.Count==0)
                    throw new InvalidOperationException("Incomplete opening region: "+r.Id);
            }
            PopulationOpening.Configure(o,options);
            BuildingOpening.Configure(o,options);
            // A sensitivity run may change grain alone, not the number of stores.
            Continuity.PriorGrain.Configure(o,options);
            OpeningEvidence.Apply(o);
            History.ValidateOptions(o,options);
            if(Game.ReadBaseline(options)==Game.WorldBaseline)Spatial.AdministrativeIndex.ValidateOpening(o);
            return o;
        }

        private static void Port(Opening opening,string region,string label,long silver)
        {
            string id="private:"+region+":port_merchants";
            opening.PrivateHolders.Add(id,new PrivateHolder{Id=id,Region=region,Role="port_merchants",OpeningSilver=silver});
            opening.Regions[region].Text["port_merchant_group"]=label;
            opening.Regions[region].Text["port_merchant_policy"]=region=="lingnan"?"turnover":region=="southeast"?"spread":"keep_partners";
            opening.Regions[region].Text["port_opening_basis"]="synthetic_onshore_silver_partition";
        }

        internal static void Region(Opening o,string id,string label,string basin,long people,long grain,long silver,
            long yield,long need,long water,long soil,long openingWater,long evap,int[] growing,int[] harvest,int reserve,string areaClass)
        {
            var r=new RegionSpec { Id=id, Label=label,Basin=basin,People=people,Grain=grain,Silver=silver,
                YieldPerMonth=yield,NeedPerMonth=need,WaterNeed=water,SoilCapacity=soil,OpeningSoilWater=openingWater,
                SoilEvaporationBp=evap,CropCycleMonths=3,SaleReserveMonths=reserve,
                GrowingMonths=growing.ToList(),HarvestMonths=harvest.ToList(),
                YieldByMonthBp=Enumerable.Range(1,12).Select(m=>harvest.Contains(m)?10000:0).ToList() };
            r.Text["area_class"]=areaClass;
            o.Regions.Add(id,r);
        }

        internal static void Social(RegionSpec r,long dep,long need,long care,long labor,long slots,long months,
            long students,long qualified,long bonus,string preference)
        {
            r.Numbers["dependent_share_bp"]=dep; r.Numbers["care_need_bp"]=need;
            r.Numbers["care_slots"]=care; r.Numbers["care_labor_per_slot"]=labor;
            r.Numbers["training_slots"]=slots; r.Numbers["training_months"]=months;
            r.Numbers["students_per_teacher"]=students;r.Numbers["initial_qualified_bp"]=qualified;
            r.Numbers["qualified_yield_bonus_bp"]=bonus;r.Text["custom_priority"]=preference;
        }

        internal static void Basin(Opening o,string id,long water,long storage,long release,long evap,string lower,
            long downstreamCapacity,long[] recharge)
        {
            var b=new BasinSpec { Id=id,OpeningWater=water,StorageCapacity=storage,ReleaseCapacity=release,
                EvaporationBp=evap,Downstream=lower,RechargeByMonth=recharge.ToList() };
            b.Numbers["downstream_capacity"]=downstreamCapacity;
            o.Basins.Add(id,b);
        }

        internal static void Connect(Opening o,string a,string b,long capacity,int days)
        {
            string corridor=string.CompareOrdinal(a,b)<0?a+":"+b:b+":"+a;
            foreach (var origin in new[]{a,b})
            {
                string dest=origin==a?b:a, id=origin+">"+dest;
                o.Routes.Add(id,new RouteSpec { Id=id,Origin=origin,Destination=dest,Capacity=capacity,TravelDays=days,Corridor=corridor });
                o.Regions[origin].MarketContacts.Add(dest);
            }
        }

        internal static void Polity(Opening o,string id,string label,string seat,long silver,bool active,string predecessor,
            long reserve,long ceiling,long partners,long home,long challenge,string priority,long persistence)
        {
            var p=new PolitySpec { Id=id,Label=label,Seat=seat,TreasurySilver=silver,Active=active,Predecessor=predecessor };
            p.Numbers["reserve"]=reserve;p.Numbers["aid_ceiling"]=ceiling;p.Numbers["partners"]=partners;
            p.Numbers["home_grant"]=home;p.Numbers["challenger_grant"]=challenge;p.Numbers["persistence"]=persistence;
            p.Text["priority"]=priority;
            o.Polities.Add(id,p);
        }

        internal static void Office(Opening o,string rid,string legal,string controller,string[] claimants)
        {
            var r=o.Regions[rid];
            r.LegalPolity=legal;r.Polity=controller;r.Controller=controller;
            r.Claimants=claimants.ToList();r.AuthorityContacts=claimants.ToList();
        }
    }
}
