using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    // Region-level fibre, yarn and cloth. Each transformation consumes opening inventory.
    public static class Nonfarm
    {
        public static void Configure(Opening opening)
        {
            var land = new Dictionary<string,int>(StringComparer.Ordinal) {
                {"jianghuai",8},{"north_china",5},{"middle_yangtze",4},{"southeast",3},{"songjiang",2}
            };
            foreach (var region in opening.Regions.Values)
            {
                int plots = land.TryGetValue(region.Id, out var n) ? n : 0;
                bool textileCentre = region.Id=="songjiang" || region.Id=="suzhou" || region.Id=="nanjing";
                region.Numbers["fiber_land_units"] = plots;
                region.Numbers["textile_frames"] = textileCentre ? 5 : plots>0 ? 2 : 1;
                region.Fiber = 3 * plots;
                region.Yarn = textileCentre ? 4 : 1;
                region.Cloth = textileCentre ? 4 : 2;
            }
            opening.Metadata.Text["textile_quantities"] =
                "Fibre land, inventories, work rates and prices are synthetic scenario units. Region-specific evidence describes processes only.";
        }

        public static DomainState Initial(Opening opening)
        {
            var state = new DomainState();
            foreach (var id in opening.Regions.Keys) state.Row(id);
            return state;
        }

        public static DomainPlan Plan(MonthInput input)
        {
            var plan = new DomainPlan();
            var roads = new Economy.Roads(input.Opening.Routes.Values
                .Where(r=>input.RouteRoom.TryGetValue(r.Id,out var room) && room>0)
                .Select(r=>(r.Id,r.Origin,r.Destination,r.TravelDays)));
            foreach (var region in input.Opening.Regions.Values)
            {
                var balance = input.Accounts[region.Id];
                var previous = input.State.Rows[region.Id];
                var local = plan.State.Row(region.Id);
                var work = Process(input,region,balance,previous,local,plan);
                plan.Industry.Add(region.Id,work);
                Trade(input,region,balance,work,local,roads,plan);
            }
            return plan;
        }

        private static IndustrySettlement Process(MonthInput input, RegionSpec region, Account balance,
            Record previous, Record local, DomainPlan plan)
        {
            string id=region.Id;
            var limits=IndustryCapacity.For(input,id);
            long frames=limits.Frames;
            long workers=balance.NonfarmWorkers;
            var output=new IndustrySettlement();
            long otherWork=RegionalProduction.Plan(input,region,balance,previous,local,plan,output);
            workers-=otherWork;
            output.FiberProduced=Math.Min(limits.HarvestCeiling,checked(workers*IndustryCapacity.FiberPerWorker));
            workers-=limits.HarvestLabor(output.FiberProduced);
            output.BastFiberProduced=Math.Min(limits.BastHarvestCeiling,
                checked(workers*IndustryCapacity.BastFiberPerWorker));
            workers-=limits.BastHarvestLabor(output.BastFiberProduced);
            // Prioritise the slower-selling stage only while there is unmet local use.
            // No current harvest can be spun and no current yarn can be woven again.
            long householdNeed=balance.People==0?0:Math.Max(1,(balance.People+159)/160);
            long clothGoal=2*householdNeed+2;
            output.ClothProduced=Math.Min(Math.Min(Math.Min(frames,balance.Yarn),workers),
                Math.Max(0,clothGoal-balance.Cloth));
            output.YarnUsed=output.ClothProduced;
            workers-=output.ClothProduced;
            long reservedFrames=balance.N("contracted_spinning_frames");
            long desiredYarn=Math.Min(frames-reservedFrames,Math.Max(0,2*frames-balance.Yarn+output.YarnUsed-reservedFrames));
            output.FiberUsed=Math.Min(desiredYarn,Math.Min(workers,balance.Fiber));
            workers-=output.FiberUsed;
            long uncoveredYarn=desiredYarn-output.FiberUsed;
            bool spinBast=limits.BastSpinningEnabled;
            long bastLabor=1+IndustryCapacity.ExtraBastSpinningLabor;
            if(spinBast)
                output.BastFiberUsed=Math.Min(Math.Min(uncoveredYarn,balance.BastFiber),
                    Math.Min(limits.BastProcessingWater,workers/bastLabor));
            workers-=bastLabor*output.BastFiberUsed;
            output.YarnProduced=checked(output.FiberUsed+output.BastFiberUsed);
            output.WorkersUsed=balance.NonfarmWorkers-workers;

            // Local crop and water authorities act on these records in the following batch.
            // Wet processing can be requested for newly harvested stock only after it exists.
            long waterRequest=0;
            if(region.N("bast_crop_enabled")!=0 || balance.BastFiber>0)
            {
                long localBastDemand=spinBast?Math.Max(0,desiredYarn-balance.Fiber):0;
                var crop=LocalFact("bast_input_requested",id,input.Month);
                crop.Numbers["units"]=localBastDemand;
                plan.Facts.Add(crop);
                long remainingBast=balance.BastFiber+output.BastFiberProduced-output.BastFiberUsed;
                waterRequest=Math.Min(localBastDemand,remainingBast);
                var processing=LocalFact("bast_processing_requested",id,input.Month);
                processing.Numbers["water_units"]=waterRequest;
                plan.Facts.Add(processing);
                local.Numbers["bast_processing_water"]=limits.BastProcessingWater;
                local.Numbers["bast_input_requested"]=localBastDemand;
                local.Numbers["bast_input_used"]=output.BastFiberUsed;
            }

            // The physical public allotment leaves private custody before it reaches the office.
            long clothForHomes=Math.Min(balance.Cloth,householdNeed);
            long allowance=Math.Min(1,balance.Cloth-clothForHomes);
            output.ClothUsed=clothForHomes+allowance;
            if(allowance>0)
            {
                var provided=LocalFact("cloth_provided",id,input.Month);
                provided.Numbers["amount"]=allowance;
                plan.Facts.Add(provided);
            }
            long nextMonth=input.MonthOfYear%12+1;
            long harvestNeed=nextMonth==limits.HarvestMonth ? limits.HarvestLabor(limits.RawCapacity) : 0;
            if(nextMonth==limits.BastHarvestMonth)
                harvestNeed+=limits.BastHarvestLabor(limits.BastRawCapacity);
            long additionalProcessingLabor=waterRequest*IndustryCapacity.ExtraBastSpinningLabor;
            long nextWorkers=Math.Min(2*frames,Math.Max(0,clothGoal-balance.Cloth+output.ClothUsed))
                +harvestNeed+additionalProcessingLabor+(region.N("sector_enabled")==1?2:0);
            var request=LocalFact("nonfarm_labor_requested",id,input.Month);
            request.Numbers["workers"]=nextWorkers;
            plan.Facts.Add(request);
            local.Numbers["labor_requested"]=nextWorkers;
            local.Numbers["labor_granted"]=balance.NonfarmWorkers;
            local.Numbers["labor_used"]=output.WorkersUsed;
            local.Numbers["household_cloth"]=clothForHomes;
            local.Numbers["cloth_provided"]=allowance;
            local.Numbers["cloth_unmet"]=householdNeed-clothForHomes;
            local.Numbers["total_household_cloth"]=checked(previous.N("total_household_cloth")+clothForHomes);
            local.Numbers["total_public_cloth"]=checked(previous.N("total_public_cloth")+allowance);
            return output;
        }

        private static Fact LocalFact(string topic,string id,int month)
        {
            return new Fact{Topic=topic,Subject=id,Basis="regional-accounts/"+id+"/"+month.ToString(System.Globalization.CultureInfo.InvariantCulture)};
        }

        private static void Trade(MonthInput input,RegionSpec region,Account balance,
            IndustrySettlement industry,Record local,Economy.Roads roads,DomainPlan plan)
        {
            long frames=region.N("textile_frames");
            long available=Math.Max(0,balance.Fiber-industry.FiberUsed);
            long surplus=Math.Max(0,available-2*frames);
            long price=surplus>6 ? 1 : 2;
            foreach(string other in region.MarketContacts)
            {
                var quote=new Signal{Sender="region:"+region.Id,Recipient="region:"+other,Topic="fiber_offer"};
                quote.Values.Numbers["units"]=surplus;
                quote.Values.Numbers["unit_price"]=price;
                plan.Signals.Add(quote);
            }

            long onOrder=input.Pools.Where(p=>p.Kind=="fiber_trade" && p.Destination==region.Id
                && p.Status=="in_transit").Sum(p=>p.Fiber);
            // Repeat only the substitution that was feasible locally. An expected harvest
            // or unreceived water is not a binding offer of raw material.
            long localCover=Math.Min(industry.BastFiberUsed,balance.BastFiber-industry.BastFiberUsed);
            long target=Math.Max(0,2*frames-available-onOrder-localCover);
            local.Numbers["cotton_order_not_needed"]=Math.Min(localCover,Math.Max(0,2*frames-available-onOrder));
            if(target==0) return;
            long ordinary=Math.Max(0,balance.Silver-Math.Max(2,balance.Need/3));
            long spendable=Math.Min(balance.Silver,Math.Max(ordinary,balance.WorkingCapital));
            var offers=input.Observations("region:"+region.Id,"fiber_offer")
                .Where(o=>o.Source.StartsWith("region:",StringComparison.Ordinal) &&
                    o.ReceivedMonth>0 && o.ReceivedMonth<=input.Month && o.SourceMonth<input.Month && input.Month-o.SourceMonth<=4)
                .GroupBy(o=>o.Source,StringComparer.Ordinal).Select(g=>g.OrderByDescending(o=>o.SourceMonth).First())
                .Where(o=>o.Values.N("units")>0 && o.Values.N("unit_price")>0)
                .Select(o=>new {Report=o, Seller=o.Source.Substring(7), Price=o.Values.N("unit_price")})
                .Where(o=>region.MarketContacts.Contains(o.Seller))
                .Select(o=>new {o.Report,o.Seller,o.Price,Route=roads.Find(o.Seller,region.Id,true)})
                .Where(o=>o.Route!=null)
                .OrderBy(o=>o.Price).ThenBy(o=>o.Route.Days).ThenBy(o=>o.Seller,StringComparer.Ordinal);
            long unmetCash=0;
            long quotedCost=0;
            foreach(var offer in offers)
            {
                long wanted=Math.Min(target,offer.Report.Values.N("units"));
                quotedCost=checked(quotedCost+wanted*offer.Price);
                long units=Math.Min(wanted,spendable/offer.Price);
                if(units>0)
                {
                    long cost=checked(units*offer.Price);
                    plan.Flows.Add(new FlowProposal {Kind="fiber_trade",Origin=offer.Seller,Destination=region.Id,
                        Purpose="textile_input",Basis=offer.Report.BatchId,Authorization=offer.Report.Id,
                        Fiber=units,Silver=cost,Priority=27,Route=offer.Route.Edges.ToList()});
                    spendable-=cost;
                }
                unmetCash=checked(unmetCash+(wanted-units)*offer.Price);
                target-=wanted;
                if(target==0) break;
            }
            // Only an identified and reachable offer produces a request for finance.
            // A region lacking raw material suppliers cannot solve that problem by borrowing.
            if(unmetCash>0)
            {
                var notice=new Signal{Sender="region:"+region.Id,Recipient="region:"+region.Id,Topic="working_capital_request"};
                notice.Values.Numbers["limit"]=unmetCash;
                notice.Values.Numbers["unfunded"]=unmetCash;
                notice.Values.Numbers["required_cash"]=quotedCost;
                plan.Signals.Add(notice);
            }
            local.Numbers["working_capital_shortfall"]=unmetCash;
        }
    }
}
