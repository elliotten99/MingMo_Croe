using System;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.Nature;

internal static partial class Program
{
    private static void BuildingOrdinaryMobility()
    {
        const string origin = "songjiang", home = "suzhou", host = "jianghuai";
        const int month = 3;
        DomainPlan Plan(bool enabled, bool careKnown, bool full = false)
        {
            var options = new WorldOptions { StartYear = 1640, Seed = 0, HistoryEnabled = false };
            var assets = new Record();
            assets.Numbers["enabled"] = 1;
            options.Parameters["building_assets"] = assets;
            if (enabled)
            {
                var mobility = new Record();
                mobility.Numbers["enabled"] = 1;
                options.Parameters[ResidentMobilityRules.Policy] = mobility;
            }
            var opening = Geography.Create(options);
            var state = Game.Open(options).State;
            opening.Regions[origin].MarketContacts.Clear();
            opening.Regions[origin].MarketContacts.Add(home);
            opening.Regions[origin].MarketContacts.Add(host);
            foreach (string destination in new[] { home, host })
            {
                string edge = origin + ">" + destination;
                opening.Routes[edge] = new RouteSpec { Id = edge, Origin = origin, Destination = destination,
                    TravelDays = 1, Capacity = 10 };
            }
            opening.Regions[origin].NeedPerMonth = opening.Regions[origin].People;
            var locals = state.Accounts[origin];
            locals.People = 100;
            locals.MigrationPressure = 10;
            locals.Need = 10;
            locals.Grain = 400;
            locals.Shortfall = 0;
            locals.AbleWorkers = 0;
            state.Assets[origin + "/housing"] = new AssetStock { Region = origin, Family = "housing", Opening = 100,
                Sound = 98, Destroyed = 2, CapacityPerUnit = 1 };
            foreach (string destination in new[] { home, host })
            {
                var residents = state.Accounts[destination];
                residents.People = 144;
                residents.Need = 10;
                residents.Grain = 500;
                state.Assets[destination + "/housing"] = new AssetStock { Region = destination, Family = "housing",
                    Opening = 160, Sound = full ? 144 : 160, CapacityPerUnit = 1 };
            }
            var previous = Economy.Initial(opening);
            previous.Row("assessment_period").Numbers["month"] = month - 1;
            var board = previous.Row("shelter/" + origin);
            board.Numbers["from/" + home] = 1;
            board.Numbers["as_of"] = month - 1;
            var input = new MonthInput { Month = month, MonthOfYear = month, Year = 1640, Opening = opening,
                Options = options, State = previous, Accounts = state.Accounts, Jurisdictions = state.Jurisdictions,
                Assets = state.Assets };
            foreach (var edge in opening.Routes.Values)
                input.RouteRoom[edge.Id] = edge.Capacity;
            Observation Add(string id, string sender, string topic)
            {
                var o = new Observation { Id = id, Topic = topic, Source = "region:" + sender, Recipient = "region:" + origin,
                    SourceMonth = 1, DueMonth = 2, ReceivedMonth = 2, Status = "received" };
                o.Values.Numbers["as_of"] = 1;
                o.Values.Text["region"] = sender;
                input.Known.Add(id, o);
                return o;
            }
            foreach (string destination in new[] { home, host })
            {
                var offer = Add("fixture/received-offer/" + destination, destination, "regional_offer");
                offer.Values.Numbers["host_places"] = offer.Values.Numbers["housing_room"] = destination == home ? 1 : 10;
                offer.Values.Numbers["unsheltered"] = 0;
            }
            var care = Add("fixture/local-care", origin, "local_recovery_return");
            care.Values.Text["service_completed_kind"] = "care";
            care.Values.Numbers["service_completed"] = care.Values.Numbers["service_units"] = 2;
            care.Values.Numbers["valid_until"] = month;
            care.Values.Refs.Add("fixture/completed-work");
            if (!careKnown)
                care.ReceivedMonth = month;
            Add("fixture/local-need", origin, "group_pressure").Values.Numbers["care_waiting"] = 2;
            input.Pools.Add(new FlowPool { Id = "fixture/grain-in-transit", Kind = "trade", Status = "in_transit",
                Origin = host, Destination = origin, DueMonth = month + 1, Grain = 1 });
            return Economy.Plan(input);
        }

        var known = Plan(enabled: true, careKnown: true);
        var selected = known.Facts.SingleOrDefault(f => f.Topic == "resident_group_mobility_choice" && f.Subject == origin);
        Check(selected != null, "Building mobility must invoke the opted-in original ordinary resident policy.");
        Check(selected.N("demand") == 7 && selected.N("retain_local") == 2
            && selected.N("wait_for_pending_food") == 1 && selected.N("search") == 4
            && selected.Refs.Contains("fixture/local-care"),
            "One source budget reserves one return and two unsheltered places before applying care and actual in-transit grain.");
        long Flow(DomainPlan plan, string purpose) => plan.Flows.Where(f => f.Kind == "migration" && f.Origin == origin
            && f.Purpose == purpose).Sum(f => f.People);
        Check(Flow(known, "housing_return") == 1 && Flow(known, "housing_displacement") == 2
            && Flow(known, "hosted_migration") == 4
            && known.Facts.Where(f => f.Topic == "regional_migration_wait" && f.Subject == origin
                && f.S("reason") == "expecting_purchased_food").Sum(f => f.N("people")) == 1,
            "Retained people are neither in transit nor routed, food waits once, and housing purposes stay separate.");
        var notDelivered = Plan(enabled: true, careKnown: false);
        var missing = notDelivered.Facts.Single(f => f.Topic == "resident_group_mobility_choice" && f.Subject == origin);
        Check(missing.N("retain_local") == 0 && missing.N("search") == 6
            && !missing.Refs.Contains("fixture/local-care") && Flow(notDelivered, "hosted_migration") == 6,
            "The same-day care receipt cannot change the source's earlier ordinary decision.");
        var disabled = Plan(enabled: false, careKnown: true);
        Check(!disabled.Facts.Any(f => f.Topic == "resident_group_mobility_choice")
            && Flow(disabled, "housing_return") == 1 && Flow(disabled, "housing_displacement") == 2
            && Flow(disabled, "hosted_migration") == 6,
            "Policy disabled keeps the pre-existing housing path.");
        var full = Plan(enabled: true, careKnown: true, full: true);
        Check(full.Facts.Any(f => f.Topic == "regional_migration_admission" && f.S("origin") == origin
                && f.N("requested") > 0 && f.N("offered") == 0)
            && full.Flows.All(f => f.Kind != "migration" || f.Origin != origin),
            "Still-valid old quotes do not override actual host refusal for lack of space.");
        Console.WriteLine($"Ordinary demand {selected.N("demand")}: retained {selected.N("retain_local")}, " +
            $"waiting for food {selected.N("wait_for_pending_food")}, search {selected.N("search")}. " +
            $"Host-admitted planning units: return {Flow(known, "housing_return")}, " +
            $"displaced {Flow(known, "housing_displacement")}, ordinary {Flow(known, "hosted_migration")}.");
        Console.WriteLine($"Care unavailable at cutoff: retained {missing.N("retain_local")}, " +
            $"waiting {missing.N("wait_for_pending_food")}, search {missing.N("search")}, " +
            $"host-admitted ordinary {Flow(notDelivered, "hosted_migration")}; policy absent: {Flow(disabled, "hosted_migration")}; " +
            $"real host space zero: {Flow(full, "hosted_migration")}.");
    }
}
