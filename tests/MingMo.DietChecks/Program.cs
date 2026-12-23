using MingMo.Core;

internal static class DietChecks
{
    const int Day = World.SecondsPerDay;
    const string Site = "songjiang";
    const int Hour = 3600;

    static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    static void Conserved(World world, Record initial)
    {
        var now = world.Conservation();
        Check(now.N("silver") == initial.N("silver"), "silver custody diverged at "+world.ElapsedSeconds);
        Check(now.N("grain")+now.N("consumed") == initial.N("grain")+now.N("produced"),
            "food custody diverged at "+world.ElapsedSeconds);
    }

    static DomainRule[] Rules() => new DomainRule[] {
        new("land","tenure/1",LandTenure.Initial,LandTenure.Plan),
        new("nonfarm","textiles/2",Nonfarm.Initial,Nonfarm.Plan),
        new("environment","environment/1",EnvironmentRules.Initial,EnvironmentRules.Plan),
        new("history","history/1",History.Initial,History.Plan),
        new("polities","polities/2",Polities.Initial,Polities.Plan),
        new("economy","economy/1",Economy.Initial,Economy.Plan),
        new("public","public/1",PublicWorks.Initial,PublicWorks.Plan)
    };

    static World Open(long fish, long stock=1, long salt=0, long grain=0, string mode="", string save=null)
    {
        var options = Game.PrepareNewOptions(new WorldOptions(), Game.WorldBaseline);
        options.Parameters["economy"] = new Record { Numbers={ ["trade_enabled"]=0 } };
        var opening = Geography.Create(options);
        var site = opening.Regions[Site];
        site.SectorStock["fish"]=fish;
        site.SectorStock["livestock"]=stock;
        site.SectorStock["salt"]=salt;
        site.Grain=grain;
        if (mode=="storm") options.Parameters["v5/weather/stop"] = new Record {
            Text = { ["kind"]="gale", ["region"]=Site },
            Numbers = { ["from"]=10*Hour+17, ["until"]=14*Hour, ["rain_per_hour"]=0 }
        };
        if (mode=="stored") site.NeedPerMonth=0;
        if (mode=="uneven") site.NeedPerMonth=45;
        if (mode=="summer") opening.StartMonth=6;
        if (mode=="closed") opening.Polities[site.Controller].Active=false;
        return save==null ? new World(opening,options,Rules()) : World.Load(save,opening,options,Rules());
    }

    static Record Diet(World w) => w.ReadWorldDay().Rows["diet/"+Site];
    static Record Now(World w) => w.ReadWorldTime().Rows["diet/"+Site];
    static Record Family(World w) => w.ReadWorldDay().Rows["local/"+Site];

    static void Meal()
    {
        var w = Open(3);
        var control = Open(0);
        var initial = w.Conservation();
        w.AdvanceToSecond(12*Hour-1);
        Check(w.State.Accounts[Site].SectorStock["fish"]==3 && Now(w).N("food_eaten")==0,
            "used food before the meal");
        w = Open(3,save:w.Save());
        w.AdvanceToSecond(12*Hour);
        Check(w.State.Accounts[Site].SectorStock["fish"]==2 && Now(w).N("fresh_eaten")==1,
            "missed the actual noon debit");
        Conserved(w,initial);
        w.AdvanceTo(1);
        var meal = w.ReadDailyHouseholdRation(Site);
        var a = w.State.Accounts[Site];
        Console.WriteLine($"D1 need {meal.N("need")}, consumed {meal.N("consumed")}, fish remaining {a.SectorStock["fish"]}, livestock {a.SectorStock["livestock"]}, grain {a.Grain}");
        Check(meal.N("need")>0,"fixture needs a real meal");
        Check(meal.N("consumed")>0 && a.SectorStock["fish"]<3, "residents went hungry beside already landed fish");
        Check(meal.N("fresh_fish")==1 && meal.N("regional_grain")==0 && a.Grain==0 &&
            a.Produced==1 && a.IndustryFoodProduced==1 && a.N("daily_household_month_public_grain")==0,
            "non-staple ration entered the commercial inventory");
        control.AdvanceTo(1);
        Check(Family(w).N("house_full_fit")==Family(control).N("house_full_fit"),
            "meal retroactively changed morning fitness");
        w.AdvanceTo(2);
        control.AdvanceTo(2);
        Check(Family(w).N("house_debt_milli")<Family(control).N("house_debt_milli"),
            "actual coverage did not affect tomorrow's health");
        w.AdvanceTo(3);
        control.AdvanceTo(3);
        long fit = Family(w).N("house_full_fit"), without = Family(control).N("house_full_fit");
        Check(fit>without,"two missed meals left full-shift capacity unchanged");
        Console.WriteLine($"D3 full shifts with fish {fit}, without {without}");
        Conserved(w,initial);
    }

    static void Preparation()
    {
        var w = Open(12,salt:1,grain:200,mode:"storm");
        var clear = Open(12,salt:1,grain:200);
        var initial = w.Conservation();
        foreach (var item in new[]{clear,w}) item.AdvanceToSecond(10*Hour+16);
        Check(Now(w).Numbers.SequenceEqual(Now(clear).Numbers) &&
            w.ReadWorldTime().Rows["labour/"+Site].Numbers.SequenceEqual(
            clear.ReadWorldTime().Rows["labour/"+Site].Numbers),"leaked the later gale");
        w.AdvanceToSecond(12*Hour+90);
        var work = w.ReadWorldTime().Rows["labour/"+Site];
        Check(work.N("diet_seconds")==2*Hour+17 && work.N("capacity")==work.N("reserved")+work.N("unused")+
            work.N("diet_workers")+work.N("industry")+work.N("farm")+work.N("field_prep"),"overlapping shifts");
        clear.AdvanceToSecond(17*Hour-1);
        Check(clear.State.Accounts[Site].SectorStock["salt"]==1 && Now(clear).N("cure_remaining")==1,
            "salt posted before the full shift");
        clear.AdvanceToSecond(17*Hour);
        Check(clear.State.Accounts[Site].SectorStock["salt"]==0 && Now(clear).N("salted")==1,
            "salted stock missing or made for free");
        w.AdvanceTo(1);
        long missed = 3*Hour-17;
        Check(Diet(w).N("cure_carry")==8*Hour-missed && Diet(w).N("stopped_seconds")==missed &&
            w.State.Accounts[Site].SectorStock["salt"]==1,"storm erased prior work or ignored actual hours");
        w = Open(12,salt:1,grain:200,mode:"storm",save:w.Save());
        w.AdvanceToSecond(Day+8*Hour+missed-1);
        Check(Now(w).N("cure_remaining")==1,"lost fractional progress across save and lunch");
        w.AdvanceTo(2);
        Check(Diet(w).N("salt_used")==1 && Diet(w).N("salted")==1 && Diet(w).N("cure_worked")==missed,
            "resumed shift duplicated a whole day's labour");
        w.AdvanceTo(3);
        var row = Diet(w);
        Check(row.N("fish_lost")>0 && row.N("fresh")==0 && row.N("salted")==1 &&
            12==row.N("month_fish_eaten")+row.N("month_fish_lost")+row.N("closing_fish"),
            "fresh and salted batches shared an expiration or stock survived unaccounted");
        Console.WriteLine($"D3 fresh used {row.N("month_fish_eaten")}, salted {row.N("salted")}, lost {row.N("fish_lost")}, delay {missed}s");
        Conserved(w,initial);
    }

    static void Herd()
    {
        var w = Open(0,stock:4);
        var initial = w.Conservation();
        w.AdvanceToSecond(17*Hour-1);
        Check(Now(w).N("live")==4 && Now(w).N("meat")==0 && Now(w).N("food_eaten")==0,
            "slaughter result credited early");
        w.AdvanceToSecond(17*Hour);
        Check(Now(w).N("live")==3 && Now(w).N("meat")==1 && w.State.Accounts[Site].Consumed==0,
            "later slaughter covered past hunger");
        w.AdvanceTo(2);
        Check(w.ReadDailyHouseholdRation(Site).N("meat")==1 && w.State.Accounts[Site].SectorStock["livestock"]==3,
            "prepared livestock did not feed tomorrow's meal");
        w.AdvanceTo(8);
        var a=w.State.Accounts[Site];
        Check(a.SectorStock["livestock"]==1 && a.IndustryFoodProduced==3 &&
            Diet(w).N("live")==1 && Diet(w).N("month_livestock_eaten")==3 && Diet(w).N("meat")==0,
            "breeding reserve entered the kitchen or already consumed meat returned");
        Console.WriteLine("4 livestock, 3 prepared and eaten, 1 breeding unit retained");
        Conserved(w,initial);
    }

    static void Tomorrow()
    {
        // One portion today, two tomorrow. Work cannot backfill the noon meal.
        var w = Open(0,stock:3,grain:2,mode:"uneven");
        var enough = Open(0,stock:3,grain:3,mode:"uneven");
        var initial=w.Conservation();
        w.AdvanceToSecond(17*Hour-1);
        Check(Now(w).N("meat")==0,"advance preparation posted before completion");
        var copy=Open(0,stock:3,grain:2,mode:"uneven",save:w.Save());
        w.AdvanceTo(1); enough.AdvanceTo(1);
        Check(Family(w).N("need")==1 && Family(w).N("grain_after_ration")==1 &&
              Diet(w).N("dress_workers")==1 && Diet(w).N("dressed")==1 &&
              Diet(enough).N("dress_workers")==0,"kitchen did not distinguish the next meal from today's");
        w.AdvanceTo(2); copy.AdvanceTo(2);
        Check(w.StateHash()==copy.StateHash() && Family(w).N("need")==2 &&
              Family(w).N("eaten")==2 && Diet(w).N("livestock_eaten")==1 &&
              w.State.Accounts[Site].SectorStock["livestock"]==2,"tomorrow's supply or custody diverged");
        Conserved(w,initial);
        Console.WriteLine("PASS one portion today, two tomorrow, prepared once before the second meal");
    }

    static void Storage()
    {
        var w = Open(8,salt:1,grain:200,mode:"stored");
        var initial = w.Conservation();
        w.AdvanceTo(3);
        Check(Diet(w).N("month_fish_lost")==7 && Diet(w).N("salted")==1,"storage fixture changed");
        w.AdvanceTo(29);
        var token=w.CommitDayPhase(30,"P1",w.DayPhaseToken());
        w=Open(8,salt:1,grain:200,mode:"stored",save:w.Save());
        w.CommitDayPhase(30,"P2",token.ResultToken);
        w.CommitDayPhase(30,"P2",token.ResultToken);
        Check(Diet(w).N("salted")==1 && Diet(w).N("month_salt_used")==1 &&
            w.State.Batches[1].Industry[Site].FoodDelivered==0, "monthly food credit or preservation repeated");
        w.AdvanceToSecond(31L*Day-1);
        Check(Now(w).N("salted")==1, "salted lot disappeared before expiry");
        w.AdvanceTo(31);
        Check(Diet(w).N("salted_lost")==1 && Diet(w).N("salted")==0 && Diet(w).N("salted_eaten")==0,
            "salted inventory lasted indefinitely");
        Conserved(w,initial);
        Console.WriteLine("D1 preservation, D30 monthly close retry, D31 end-of-day discard");
    }

    static void Conditions()
    {
        var winter = Open(12,grain:200);
        var summer = Open(12,grain:200,mode:"summer");
        var suspended = Open(12,salt:1,grain:200,mode:"closed");
        winter.AdvanceTo(2);
        summer.AdvanceTo(2);
        suspended.AdvanceTo(2);
        Check(Diet(winter).N("fresh")>0 && Diet(summer).N("fresh")==0 && Diet(summer).N("fish_lost")>0 &&
            Diet(winter).N("salt_used")==0, "season or absent salt did not constrain the batch");
        Check(Diet(suspended).N("salted")==0 && Diet(suspended).N("closing_salt")==1 &&
            Diet(suspended).S("status")=="no_authority" && Diet(suspended).N("month_fish_eaten")>0,
            "communal processing lacked authority or already landed meals were blocked");
        Console.WriteLine("Summer D2 fresh loss, winter D2 stock still available, no curing without salt or authority");
    }

    static void Integrated(int end,int year=1640)
    {
        var w = Game.OpenNew(new WorldOptions { StartYear=year, Seed=0 }, Game.WorldBaseline);
        Console.WriteLine($"Unmodified world year {year}, seed 0");
        var initial = w.Conservation();
        long fish=0,live=0,lost=0,salt=0,incoming=0;
        for (int day=30;day<=end;day+=30)
        {
            w.AdvanceTo(day);
            var state=w.State;
            var frame=state.Domains[World.DayFrame];
            var batch=state.Batches[day/30];
            foreach(var p in batch.Industry)
            {
                string id = p.Key;
                var unit=p.Value;
                var row=frame.Rows["diet/"+id];
                var account=state.Accounts[id];
                var meal=w.ReadDailyHouseholdRation(id);
                Check(unit.FoodDelivered==0 && unit.FoodInputs.Count==0 &&
                    !unit.SectorUsed.Keys.Intersect(new[]{"fish","livestock","salt"}).Any(),
                    "monthly conversion or salt issue survived");
                Check(batch.Regions[id].Consumed==account.N("daily_household_month_consumed") &&
                    account.N("daily_household_month_public_grain")+row.N("month_food_eaten")<=batch.Regions[id].Consumed &&
                    meal.N("consumed")==meal.N("regional_grain")+meal.N("relief_grain")+meal.N("wage_grain")+
                        meal.N("beneficiary_grain")+meal.N("fresh_fish")+meal.N("salted_fish")+meal.N("meat"),
                    "inconsistent household source totals");
                fish+=row.N("month_fish_eaten");
                live+=row.N("month_livestock_eaten");
                lost+=row.N("month_fish_lost");
                salt+=row.N("month_salt_used");
                incoming+=row.N("landed_fish");
                Check(row.N("fresh")==row.N("landed_fish") && row.N("fresh_eaten")==0,
                    "new landing fed an earlier meal");
            }
            Conserved(w,initial);
            Check(fish+live==w.Conservation().N("industry_food_produced"),"conversion totals");
            Console.WriteLine($"D{day} fish eaten {fish}, livestock eaten {live}, fish lost {lost}, salt used {salt}, new fish {incoming}");
            var landed = batch.Industry.Keys.Where(id=>frame.Rows["diet/"+id].N("landed_fish")>0).ToArray();
            if (landed.Length==0) continue;
            w.AdvanceToSecond(day*(long)Day+12*Hour-1);
            var before=w.ReadWorldTime();
            w.AdvanceToSecond(day*(long)Day+12*Hour);
            var after=w.ReadWorldTime();
            foreach (string site in landed)
            {
                var prior=before.Rows["diet/"+site];
                var served=after.Rows["diet/"+site];
                Check(prior.N("fresh")==frame.Rows["diet/"+site].N("landed_fish") &&
                    prior.N("fresh")-served.N("fresh")==served.N("fresh_eaten"),
                    "stock moved outside the meal after landing in "+site);
            }
            Conserved(w,initial);
        }
    }

    static void Main(string[] args)
    {
        if(args.Contains("probe")) { Integrated(180,args.Contains("1627")?1627:1640); return; }
        Tomorrow();
        Meal();
        Preparation();
        Herd();
        Conditions();
        Storage();
        Integrated(60);
    }
}
