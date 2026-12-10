using System;
using System.Linq;
using MingMo.Core;

namespace MingMo.Tests
{
    public static class RegionalEmploymentChecks
    {
        // The two regions have the same terrain, headcounts, total qualifications and duty
        // roster in both runs. Only the composition of the district's three shifts varies.
        private static DomainState Empty(Opening opening) => new DomainState();
        private static DomainPlan Idle(MonthInput input) => new DomainPlan();

        private static DomainPlan Census(MonthInput input)
        {
            var plan = new DomainPlan();
            foreach (var pair in input.Accounts.Where(a => input.Opening.Regions.ContainsKey(a.Key)))
            {
                var spec = input.Opening.Regions[pair.Key];
                long clerks = spec.N("fixture_clerks");
                var entry = new RegionSettlement {
                    Need = spec.NeedPerMonth, Consumed = Math.Min(pair.Value.Grain, spec.NeedPerMonth),
                    AbleWorkers = 8, QualifiedWorkers = 3, QualifiedServiceWorkers = 3,
                    ClericalServiceWorkers = clerks
                };
                entry.ResidentGroups["clerical"] = clerks;
                entry.ResidentGroups["other_qualified"] = 3 - clerks;
                entry.ResidentGroups["other_residents"] = pair.Value.People - 3;
                plan.Regions[pair.Key] = entry;
            }
            return plan;
        }

        private static DomainPlan Civil(MonthInput input)
        {
            var plan = new DomainPlan();
            foreach (var rid in input.Opening.Regions.Keys)
                plan.Jurisdictions[rid] = new Jurisdiction { Region=rid, Collector="p", Controller="p", LegalPolity="p" };
            if (input.Month == 3 && input.Opening.Metadata.N("request") > 0)
                plan.Policies.Add(new Policy { Kind="tax", Purpose="civil_levy", Region="district", Polity="p",
                    StartMonth=3, EndMonth=3, Limit=4, Basis="period-3-regional-policy" });
            return plan;
        }

        private static DomainPlan Office(MonthInput input)
        {
            var plan = new DomainPlan();
            if (input.Month == 3 && input.Opening.Metadata.N("committed") > 0)
            {
                plan.OfficeHoursUsed["district"] = 1;
                plan.ClericalHoursUsed["district"] = 1;
            }
            return plan;
        }

        private static World Open(long clerks, bool policy=true, bool publicShift=false,
                                  long cash=10, bool openRoad=true, string save=null, bool specialistCollections=true)
        {
            var o = new WorldOptions { StartYear=1627, HistoryEnabled=false };
            o.Parameters["population_composition"] = new Record();
            o.Parameters["population_composition"].Numbers["enabled"] = 1;
            if (!specialistCollections)
            {
                o.Parameters["economy"] = new Record();
                o.Parameters["economy"].Numbers["clerical_collection_enabled"] = 0;
            }
            if (!openRoad) o.BlockedRoutes.Add("district>supplier");
            var g = new Opening { StartYear=1627 };
            g.Metadata.Numbers["request"] = policy ? 1 : 0;
            g.Metadata.Numbers["committed"] = publicShift ? 1 : 0;
            g.Polities["p"] = new PolitySpec { Id="p", Seat="supplier" };
            foreach (string rid in new[] { "district", "supplier" })
            {
                bool buyer = rid == "district";
                string other = buyer ? "supplier" : "district";
                var r = new RegionSpec { Id=rid, Polity="p", LegalPolity="p", Controller="p",
                    People=buyer ? 84 : 30, Grain=buyer ? 0 : 250, Silver=buyer ? cash : 0,
                    NeedPerMonth=buyer ? 12 : 18, SaleReserveMonths=1 };
                r.MarketContacts.Add(other); r.AuthorityContacts.Add("p");
                r.Numbers["fixture_clerks"] = buyer ? clerks : 0;
                g.Regions[rid] = r;
                string edge = rid + ">" + other;
                g.Routes[edge] = new RouteSpec { Id=edge, Origin=rid, Destination=other, Corridor="land",
                    Capacity=20, TravelDays=6 };
            }
            var rules = new[] { new DomainRule("environment","fixture-census",Empty,Census),
                new DomainRule("polities","fixture-fiscal-policy",Empty,Civil),
                new DomainRule("public","fixture-office",Empty,Office),
                new DomainRule("history","fixture-idle",Empty,Idle),
                new DomainRule("economy","regional-economy",Economy.Initial,Economy.Plan) };
            return save == null ? new World(g,o,rules) : World.Load(save,g,o,rules);
        }

        private static (long tax,long grain,long shifts,long hours) Posted(World world)
        {
            world.AdvanceTo(90);
            var s=world.State;
            var flows=s.Batches[3].PostedFlows.Select(id=>s.FlowPools[id]).ToList();
            var tax=flows.Where(f=>f.Kind=="tax" && f.Origin=="district" && f.Destination=="treasury:p").Sum(f=>f.Silver);
            var grain=flows.Where(f=>f.Kind=="trade" && f.Origin=="supplier" && f.Destination=="district").Sum(f=>f.Grain);
            s.Batches[3].EconomyClericalHoursUsed.TryGetValue("district",out var shifts);
            s.Batches[3].EconomyOfficeHoursUsed.TryGetValue("district",out var hours);
            return (tax,grain,shifts,hours);
        }

        private static void Check(bool value,string message)
        {
            if (!value) throw new InvalidOperationException(message);
        }

        public static void Run()
        {
            var general=Open(0); var specialized=Open(1);
            specialized.AdvanceTo(60);
            var restarted=Open(1,save:specialized.Save());
            var a=Posted(general); var b=Posted(specialized);
            Check(a==(1L,5L,0L,0L) && b==(2L,4L,1L,1L),
                "Same local silver must fund the settled tax claim and the competing grain order: "+a+" / "+b);
            Check(Posted(restarted)==b,"Restored office assigned a different aggregate shift");
            foreach (var w in new[] {general,specialized,restarted}) w.AdvanceTo(150);
            Check(specialized.StateHash()==restarted.StateHash(),"Restored actual settlements diverged");
            foreach (var row in new[] {(world:general,tax:1L,grain:5L),(world:specialized,tax:2L,grain:4L)})
            {
                var s=row.world.State;
                var purchase=s.FlowPools.Values.Single(f=>f.Kind=="trade" && f.StartMonth==3 && f.Destination=="district");
                var paid=s.FlowPools.Values.Single(f=>f.Kind=="payment" && f.Basis==purchase.Id);
                Check(purchase.SettledMonth==4 && purchase.Grain==row.grain && paid.SettledMonth==5 &&
                    paid.Silver==row.grain && s.Accounts["treasury:p"].Silver==row.tax &&
                    row.world.Conservation().N("silver")==10,"Assets, proceeds or treasury did not actually settle");
            }
            Check(Posted(Open(1,policy:false))==(0L,6L,0L,0L),"A missing tax mandate consumed labour or cash");
            Check(Posted(Open(1,publicShift:true))==a,"A physically occupied clerk also worked in the economy");
            Check(Posted(Open(1,specialistCollections:false))==a,"With equal composition a cut service link still added fiscal throughput");
            Check(Posted(Open(1,cash:4))==(0L,0L,0L,0L),"Reserved household cash was assigned to an extra shift");
            Check(Posted(Open(1,openRoad:false))==(0L,0L,0L,0L),"A cut goods/payment road was treated as executable");
        }
    }
}
