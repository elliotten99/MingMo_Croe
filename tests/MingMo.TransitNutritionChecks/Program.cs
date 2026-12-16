using System.Reflection;
using MingMo.Core;

static class TransitNutritionChecks
{
    const int Day = World.SecondsPerDay, Noon = 12 * 3600;
    const string From = "suzhou", To = "songjiang", Route = From + ">" + To;
    static void Check(bool ok, string why)
    {
        if (!ok) throw new InvalidOperationException(why);
    }

    static World Setup(bool sole = false, bool stop = false, int capacity = 12, int people = 8,
        int rate = 120, bool split = false, bool young = false, string save = null, int extraDays = 0)
    {
        var opts = Game.PrepareNewOptions(new WorldOptions(), Game.WorldBaseline);
        if (stop) opts.Parameters["v5/closure/test"] = new Record {
            Text = { ["corridor"] = "songjiang:suzhou" },
            Numbers = { ["from"] = 30L * Day + 1, ["until"] = (32L + extraDays) * Day + 1 + Day / 4 } };
        if (sole) opts.Parameters["v5/passage/sole_food"] = new Record {
            Text = { ["assumption"] = "synthetic_no_other_food" }, Numbers = { ["enabled"] = 1 } };
        if (split) opts.Parameters["test_multi"] = new Record();
        // This controlled fixture supplies its own travel times.
        opts.Parameters["v5/atlas"].Numbers["enabled"]=0;
        var opening = Geography.Create(opts);
        foreach (string key in new[] {"base_death_rate_bp", "hunger_death_rate_bp", "birth_rate_bp"})
            opening.NaturePolicy.Numbers[key] = 0;
        var site = opening.Regions[From];
        site.People = people;
        site.NeedPerMonth = rate;
        site.Numbers["care_need_bp"] = 0;
        site.Numbers["dependent_share_bp"] = young ? 10000 : 0;
        site.Numbers["maturity_months"] = young ? 1 : 216;
        foreach (var other in opening.Regions.Values.Where(r => r.Id != From))
        {
            long transfer = Math.Min(Math.Max(other.Grain - other.NeedPerMonth, 0), Math.Max(0, 720 - site.Grain));
            other.Grain -= transfer;
            site.Grain += transfer;
        }
        foreach (string route in new[] { Route, To + ">" + From })
        {
            opening.Routes[route].TravelDays = 4;
            opening.Routes[route].Capacity = capacity;
        }
        var rules = new DomainRule[] {
            new("land","tenure/1",LandTenure.Initial,LandTenure.Plan),
            new("nonfarm","textiles/2",Nonfarm.Initial,Nonfarm.Plan),
            new("environment","environment/1",EnvironmentRules.Initial,EnvironmentRules.Plan),
            new("history","history/1",History.Initial,History.Plan),
            new("polities","polities/2",Polities.Initial,Polities.Plan),
            new("economy","economy/1",Economy.Initial,Orders),
            new("public","public/1",PublicWorks.Initial,PublicWorks.Plan)
        };
        return save == null ? new World(opening, opts, rules) : World.Load(save, opening, opts, rules);
    }

    static DomainPlan Orders(MonthInput x)
    {
        var plan = new DomainPlan { State = x.State };
        int groups = x.Options.Parameters.ContainsKey("test_multi") ? 2 : 1;
        if (x.Month == 1) for (int i = 0; i < groups; i++)
            plan.Flows.Add(new FlowProposal { Kind = "migration", Origin = From, Destination = To,
                People = 2 / groups, Purpose = "household_move", Basis = "test/" + i, Route = { Route } });
        return plan;
    }

    static void Main(string[] args)
    {
        if (args.Contains("panel"))
        {
            var w = Game.OpenNew(new WorldOptions { StartYear = 1627 }, Game.WorldBaseline);
            for (int day = 30; day <= 300; day += 30)
            {
                w.AdvanceTo(day);
                var s = w.State;
                var trips = s.FlowPools.Values.Where(p => p.Kind == "migration").ToArray();
                var f = w.Conservation();
                var packs = s.Batches.Values.SelectMany(b => b.Facts.GetValueOrDefault("passage_food") ?? new List<Fact>())
                    .Where(f=>f.Topic=="traveller_pack").ToArray();
                var packed = packs.Sum(f=>f.N("packed"));
                var eaten = s.Accounts.Values.Sum(a=>a.N("passage_consumed"));
                var delivered = trips.Where(t=>t.Status=="settled").Sum(t=>t.Grain);
                var travelling = trips.Where(t=>t.Status!="settled").Sum(t=>t.Grain);
                var refused = packs.Count(f=>f.N("required")>f.N("packed"));
                Check(packed + packs.Sum(f=>f.N("private")) == eaten + delivered + travelling +
                    trips.Sum(t=>t.Load-t.People-t.Grain), "Default custody");
                Console.WriteLine($"D{day} packed={packed} eaten={eaten} delivered={delivered} underway={travelling} refused={refused} trips={trips.Length} people={trips.Sum(p => p.People)} with_grain={trips.Count(p=>p.Load>p.People)} private={s.Accounts.Values.Count(a=>a.S("custody_status")=="transit")} net={f.N("grain")+f.N("consumed")-f.N("produced")}");
            }
            return;
        }
        if (args.Contains("boundary")) { LongStop(); return; }
        Physical();
        StopAndExposure();
        Fractions();
        Boundary();
        PrivateLot();
        LongStop();
    }

    static FlowPool Trip(World w) => w.State.FlowPools.Values.Single(p => p.Kind == "migration");
    static Record Receipt(World w) => w.ReadWorldDay().Rows["freight/" + Trip(w).Id];
    static Record Time(World w) => w.ReadWorldTime().Rows["route/freight/" + Trip(w).Id];
    static Record Local(World w,string id = To) => w.ReadWorldDay().Rows["local/" + id];

    static void Balance(World w, Record start)
    {
        var end = w.Conservation();
        Check(end.N("grain") + end.N("consumed") - end.N("produced") == start.N("grain") &&
            end.N("people") + end.N("deaths") - end.N("births") == start.N("people") &&
            end.N("silver") == start.N("silver"), "Conservation at " + w.ElapsedSeconds);
    }

    static void Physical()
    {
        var game = Setup();
        var start = game.Conservation();
        game.AdvanceTo(30);
        var trip = game.State.FlowPools.Values.Single(p => p.Kind == "migration");
        Check(trip.Grain == 4 && trip.Load == 6, $"Unprovisioned trip grain={trip.Grain}, load={trip.Load}");
        var pack = game.State.Batches[1].Facts["passage_food"].Single(f => f.Topic == "traveller_pack");
        Check(game.State.Accounts[From].Grain == pack.N("opening") - 4 && pack.N("packed") == 4 &&
            pack.N("free") >= 4 && pack.N("road_room") >= 4, "No source debit");
        Balance(game, start);
        game.AdvanceToSecond(30L * Day + Noon - 1);
        Check(Time(game).N("passage_posted_today") == 0 && Trip(game).Load == 6 &&
            Time(game).N("passage_issued") == 0, "Foresaw noon meal");
        var prior = Setup(save:game.Save());
        game.AdvanceToSecond(30L * Day + Noon);
        Check(Time(game).N("passage_posted_today") == 1 && Time(game).N("passage_eaten") == 1 &&
            Trip(game).Grain == 3 && Trip(game).Load == 5 && Receipt(game).N("passage_stock") == 4,
            "Meal unavailable at noon, late load or prior frame edited");
        Balance(game, start);
        var after = Setup(save:game.Save());
        game.AdvanceTo(34);
        prior.AdvanceTo(34);
        after.AdvanceTo(34);
        Check(game.StateHash() == after.StateHash() && after.StateHash() == prior.StateHash(),
            "Checkpoint duplicated or dropped a ration");
        Check(Receipt(game).N("passage_eaten_total") == 4 && Trip(game).Status == "settled" &&
            Trip(game).Grain == 0 && Trip(game).Load == 2 && Local(game).N("opened_people") + 2 == Local(game).N("closed_people") &&
            Local(game, From).N("opened_people") == 6 && game.State.Accounts[From].N("passage_consumed") == 4,
            "Displaced ration duplicated at an endpoint");
        game.AdvanceTo(60);
        Check(game.State.Batches[2].Facts["passage_food"].Single().N("passage_period_used") == 4 &&
            game.State.Accounts[From].N("passage_consumed") == 4, "Month replayed meals");
        Balance(game, start);
        Console.WriteLine("PASS actual source, noon debit, reduced road load, both checkpoint cuts and month close");
    }

    static void StopAndExposure()
    {
        var normal = Setup(stop:true);
        var only = Setup(stop:true,sole:true);
        var start = normal.Conservation();
        foreach (var world in new[] {normal, only})
        {
            world.AdvanceToSecond(30L * Day + Noon);
            Check(Time(world).S("passage_where") == "stopped" && Time(world).N("passage_used") == 1,
                "A stopped group skipped its meal");
            world.AdvanceTo(36);
            Check(Trip(world).Status == "in_transit" && Trip(world).Grain == 0 && Trip(world).Load == 2 &&
                Receipt(world).N("passage_need_total") == 6 && Receipt(world).N("passage_gap_total") == 2,
                "Food duplicated during closure");
            world.AdvanceToSecond(36L * Day + Noon);
            Check(Time(world).S("passage_where") == "awaiting_intake" && Trip(world).Status == "in_transit" &&
                Time(world).N("passage_eaten_total") == 4, "Arrived before noon and claimed an earlier local meal");
            world.AdvanceTo(37);
            var r = Receipt(world);
            Check(Trip(world).Status == "settled" && r.N("passage_gap_total") == 3 &&
                r.N("stopped_seconds") == 2L * Day + Day / 4 && Local(world).N("nutrition_debt_in") == r.N("nutrition_debt_total"),
                "Delayed intake or transferred burden mismatch");
            Balance(world, start);
        }
        Check(Receipt(normal).N("passage_unknown_days") == 3 && Receipt(normal).N("nutrition_debt_total") == 0 &&
            Receipt(only).N("passage_sole_days") == 3 && Receipt(only).N("nutrition_debt_total") == 6000,
            "A missing meal became a fabricated fast or a full meal");
        normal.AdvanceTo(38);
        only.AdvanceTo(38);
        Check(Local(only).N("house_full_fit") < Local(normal).N("house_full_fit"),
            "Prolonged shortage did not reach next-day work");
        Console.WriteLine("PASS 54-hour closure and morning arrival, 3 unverified days vs 6000 milli-person-days with sole supply");
    }

    static void LongStop()
    {
        var w = Setup(stop:true, extraDays:30);
        var start = w.Conservation();
        w.AdvanceTo(60);
        var a = w.State.Batches[2].Facts["passage_food"].Single();
        Check(Trip(w).Status=="in_transit" && a.N("passage_period_used")==4 &&
            a.N("passage_gap_total")==26 && a.N("arrived_day")==0, "Blocked traveller lost at month end");
        var copy = Setup(stop:true, extraDays:30, save:w.Save());
        w.AdvanceTo(67);
        copy.AdvanceTo(67);
        Check(w.StateHash()==copy.StateHash() && Receipt(w).N("passage_gap_total")==33 &&
            Receipt(w).N("passage_unknown_days")==33 && Trip(w).Status=="settled", "Closure replay failed");
        w.AdvanceTo(90);
        var b = w.State.Batches[3].Facts["passage_food"].Single();
        Check(b.N("passage_period_used")==0 && b.N("passage_eaten_total")==4 &&
            b.N("arrived_day")==67 && a.N("arrived_day")==0, "Prior month ration or arrival replayed");
        Balance(w,start);
        Console.WriteLine("PASS 32-day 6-hour closure, D60 checkpoint, D67 arrival and D90 monthly debit bridge");
    }

    static void Fractions()
    {
        var together = Setup(people:7, rate:30);
        var split = Setup(people:7, rate:30, split:true);
        foreach (var w in new[] {together,split})
        {
            var start = w.Conservation();
            w.AdvanceTo(30);
            Check(w.State.FlowPools.Values.Where(p => p.Kind=="migration").Sum(p => p.Grain) == 2,
                "Packing rounded up on each ticket");
            w.AdvanceTo(34);
            var trips = w.ReadWorldDay().Rows.Where(p => p.Key.StartsWith("freight/") && p.Value.S("kind")=="migration")
                .Select(p => p.Value).ToArray();
            var host = w.State.Accounts[To];
            Check(trips.Sum(r=>r.N("passage_eaten_total"))==1 && trips.Sum(r=>r.N("passage_stock"))==1 &&
                trips.Sum(r=>r.N("passage_carry"))==30 && host.N("passage_ration_points")==878 &&
                host.S("passage_fraction")=="4/7", "Arrival remainder conversion or incomplete lot lost");
            w.AdvanceTo(35);
            Check(w.State.Accounts[To].N("passage_ration_points")==0, "Repeated arrival carry");
            Balance(w,start);
        }
        Check(Enumerable.Range(0,2).All(i=>{
            string id = i==0 ? From : To;
            var a = together.State.Accounts[id];
            var b = split.State.Accounts[id];
            return a.Grain==b.Grain && a.Consumed==b.Consumed && a.N("daily_household_remainder")==b.N("daily_household_remainder");
        }), "Split party changed demand or stock");
        Console.WriteLine("PASS single and split parties, 1/7 transferred as 878 + 4/7 host points, only one unused unit");
    }

    // Detached custody fixture. The real high-demand trip and source account
    // supply both the load and one purchased unit. This exercises the holder
    // debit even when ordinary seeded departures include no returning buyer.
    static void PrivateLot()
    {
        var w = Setup();
        w.AdvanceTo(30);
        var closed = w.State;
        var trip = closed.FlowPools.Values.Single(p => p.Kind=="migration");
        var owner = new Account { Id = "beneficiary/lot", Location = From, Grain = 1,
            Text = { ["account_type"]="employment_beneficiary", ["custody_journey"]=trip.Id,
                ["custody_status"]="transit", ["grain_site"]=From },
            Numbers = { ["beneficiary_count"]=1, ["acquired_day"]=27, ["trial_carry"]=120 } };
        closed.Accounts.Add(owner.Id,owner);
        closed.Accounts[From].Grain--;
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        object Call(string name, params object[] args) => typeof(World).GetMethod(name,instance)!.Invoke(w,args)!;
        var room = new SortedDictionary<string,long>(StringComparer.Ordinal) { [Route]=0, [To+">"+From]=0 };
        Check((long)Call("PackPrivateGrain",owner,trip,room)==0 && owner.S("grain_site")==From && trip.Load==6,
            "Owner bypassed road capacity");
        room[Route]=room[To+">"+From]=1;
        Check((long)Call("PackPrivateGrain",owner,trip,room)==1 && owner.S("grain_site")==trip.Id &&
            trip.Load==7 && room.Values.All(v=>v==0), "Private lot did not use road space");
        var plan = new DomainState();
        var key = "freight/"+trip.Id;
        var row = plan.Rows[key] = w.ReadWorldDay().Rows[key];
        row.Numbers["load"] = trip.Load;
        row.Numbers["passage_private_stock"] = row.Numbers["passage_private_packed"] = 1;
        Call("PlanPassageFood",31,closed,plan);
        Check(row.N("passage_owner/"+owner.Id)==1 && row.N("passage_used")==0 &&
            row.N("passage_private_stock")==0 && row.N("passage_eaten")==1, "Wrong owner or duplicate issue");
        var next = (WorldState)typeof(WorldState).GetMethod("ForDay",instance)!.Invoke(closed,null)!;
        typeof(World).GetMethod("PostPassengerMeals",BindingFlags.NonPublic|BindingFlags.Static)!
            .Invoke(null,new object[]{next,31,closed,plan});
        var wallet = next.Accounts[owner.Id];
        var source = next.Accounts[From];
        Check(wallet.Grain==0 && wallet.Consumed==1 && wallet.N("passage_private_used")==1 &&
            source.Consumed==closed.Accounts[From].Consumed && next.FlowPools[trip.Id].Load==6 &&
            next.FlowPools[trip.Id].Grain==4 && owner.Grain==1 && trip.Load==7, "Lost private title or prior state");
        var waiting = Setup(sole:true,capacity:3);
        waiting.AdvanceTo(30);
        closed = waiting.State;
        trip = closed.FlowPools.Values.Single(p=>p.Kind=="migration");
        Check(trip.Grain==1, "No whole reserve for detached private fixture");
        // Reassign title to the only loaded unit. The purchaser has no
        // entitlement due yet. Under sole-food only the companion is hungry.
        owner.Text["custody_journey"]=owner.Text["grain_site"]=trip.Id;
        owner.Numbers["passage_private_start"]=0;
        closed.Accounts.Add(owner.Id,owner);
        trip.Grain=0;
        plan = new DomainState();
        key = "freight/"+trip.Id;
        row = plan.Rows[key] = waiting.ReadWorldDay().Rows[key];
        row.Numbers["passage_private_stock"] = row.Numbers["passage_private_packed"] = 1;
        row.Numbers["passage_stock"] = row.Numbers["passage_packed"] = 0;
        typeof(World).GetMethod("PlanPassageFood",instance)!.Invoke(waiting,new object[]{31,closed,plan});
        Check(row.N("passage_private_wait")==1 && row.N("passage_private_stock")==1 &&
            row.N("passage_eaten")==0 && row.N("nutrition_debt_total")==1000, "Unused lot treated as a fast or meal");
        Console.WriteLine("PASS detached purchaser fixture, refused baggage, owner-only debit and unused lot");
    }

    static void Boundary()
    {
        var w = Setup(capacity:2,young:true);
        w.AdvanceTo(30);
        Check(Trip(w).Load == 2 && Trip(w).Grain == 0 &&
            w.State.Batches[1].Facts["passage_food"].Single(f => f.Topic == "traveller_pack").S("outcome")=="road_full",
            "No capacity left but passenger bags loaded");
        w.AdvanceToSecond(31L * Day - 1);
        Check(Time(w).N("age_matured_aboard")==0, "Premature birthday");
        w.AdvanceTo(31);
        Check(Time(w).N("age_matured_aboard")==2 && Receipt(w).N("nutrition_adults")==2,
            "Did not carry real maturity into nutrition history");
        w.AdvanceTo(33);
        long previous = Local(w).N("nutrition_adults");
        w.AdvanceTo(34);
        Check(Receipt(w).N("passage_matured")==2 && w.ReadWorldDay().Rows["vital/"+To].N("arrival_matured")==2 &&
            Local(w).N("nutrition_adults")==previous + 2, "Maturity applied twice on arrival");
        Console.WriteLine("PASS road full, en-route birthday, one arrival maturity");
    }
}
