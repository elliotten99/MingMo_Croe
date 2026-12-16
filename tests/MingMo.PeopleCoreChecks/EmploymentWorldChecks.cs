using System.Reflection;
using MingMo.Core;

internal static class EmploymentWorldChecks
{
    static int assertions;
    static void Check(bool value,string message)
    {
        assertions++;
        if(!value)throw new InvalidOperationException(message);
    }

    static World Open(bool checkpoint)
    {
        var o=new WorldOptions { StartYear=1640,Seed=0 };
        o.Parameters[World.DailyPhaseCheckpointOption]=new Record {Numbers={["enabled"]=checkpoint?1:0}};
        return Game.OpenNew(o,Game.EmploymentBaseline);
    }

    // Use a detached copy of the actual daily balance sheet to exercise a
    // small lot through both sides of the same P1 and P2 ration calculation.
    static void Food()
    {
        var world=Open(true);
        var accounts=world.State.Accounts;
        var vendor=accounts["jianghuai"];
        const string id="beneficiary/food-test";
        var wallet=new Account { Id=id,Location=vendor.Id,Silver=1,
            Numbers={["beneficiary_count"]=1,["day"]=0,["food_price"]=1,["food_offered"]=1},
            Text={["account_type"]="employment_beneficiary",["received_in_person"]="controlled/pay",
                ["food_quote"]="controlled/offer"} };
        accounts.Add(id,wallet);
        var choose=typeof(World).GetMethod("TrialFoodAction",BindingFlags.NonPublic|BindingFlags.Static)!;
        Record Read(long stock)=>(Record)choose.Invoke(null,new object[]{wallet,vendor,1,stock,1L,1L,1L})!;
        Check(Read(0).S("reason")=="no_accessible_stock","No supply");
        wallet.Silver=0;
        Check(Read(1).S("reason")=="unaffordable","No cash");
        wallet.Silver=1;
        wallet.Text.Remove("received_in_person");
        Check(Read(1).S("reason")=="receipt_unknown","Unobserved payment");
        wallet.Text["received_in_person"]="controlled/pay";
        vendor.MigrationOut++;
        Check(Read(1).S("reason")=="presence_unknown","Anonymous exit");
        vendor.MigrationOut--;
        Check(Read(1).N("grain_bought")==1 && Read(1).N("grain_eaten")==0,"Access before eating");

        var prepare=typeof(World).GetMethod("PrepareHouseholdRations",BindingFlags.NonPublic|BindingFlags.Instance)!;
        var apply=typeof(World).GetMethod("ApplyHouseholdRations",BindingFlags.NonPublic|BindingFlags.Static)!;
        long silver=vendor.Silver+wallet.Silver, food=vendor.Grain+wallet.Grain;
        for(int day=1;day<=360;day++)
        {
            long before=vendor.Grain, already=vendor.Consumed;
            var pending=prepare.Invoke(world,new object[]{accounts,day});
            Check(vendor.Grain==before && vendor.Consumed==already,"Read phase changed holdings");
            apply.Invoke(null,new object[]{accounts,pending!});
            Check(vendor.Silver+wallet.Silver==silver && vendor.Grain+wallet.Grain+vendor.Consumed==food,
                "Food or silver imbalance");
            if(day==1)Check(wallet.Grain==1 && wallet.Silver==0,"Sale not paired");
            if(wallet.Grain!=0)continue;
            Check(day>1 && vendor.N("daily_trial_food")==1 && vendor.Consumed-already==before-vendor.Grain+1,
                "Meal was not substituted for a regional ration");
            Console.WriteLine($"controlled purchase=1 meal_day={day} once=1");
            return;
        }
        throw new InvalidOperationException("No independently evidenced meal");
    }

    public static void Run()
    {
        Food();
        var world=Open(true);
        var initial=world.Conservation();
        world.AdvanceTo(330);
        var d330=world.State;
        var first=d330.Batches[11].Facts["settlement"].Single(f=>f.Topic=="production_choice" &&
            f.Subject=="jianghuai");
        Check(first.N("baseline_output")==2 && first.N("chosen_output")==2 && first.N("hire_units")==0,
            "Unnecessary paid displacement at full output");
        Check(d330.Domains["public"].Rows.Keys.All(k=>!k.StartsWith("employment_trial/")),
            "Closed applications leaked into the next work window");
        world.AdvanceTo(358);
        var p1=world.CommitDayPhase(359,"P1",world.DayPhaseToken());
        var from=Game.Restore(world.Save());
        Check(from.OpenDayPhase==359 && from.DayPhaseToken()==p1.ResultToken,"Pending receipt changed");
        world.AdvanceTo(360);
        from.AdvanceTo(360);
        Check(world.StateHash()==from.StateHash(),"Monthly cutoff replay diverged");
        var closed=world.State;
        var b=closed.Batches[12];
        int jobs=0;
        foreach(var g in b.Facts.GetValueOrDefault("employment_agreement")??new List<Fact>())
        {
            jobs++;
            var wallet=closed.Accounts[g.S("recipient")];
            var earned=b.Facts["settlement"].Single(f=>f.Topic=="employment_earned" && f.Basis==g.Basis);
            var paid=b.Facts["settlement"].Single(f=>f.Topic=="employment_installment" && f.S("business_key")==g.Basis);
            Check(wallet.People==0 && wallet.Silver==paid.N("paid_silver") &&
                wallet.S("received_in_person")==paid.Basis && earned.N("output_units")==wallet.Silver,
                "Unbacked beneficiary");
            Check(b.Facts["employment_trial"].Count(t=>t.S("notice")==g.S("notice"))==1,
                "Trial application archive multiplicity");
        }
        Check(world.Conservation().N("silver")==initial.N("silver"),"Unbalanced world");
        var after=Game.Restore(world.Save());
        after.CommitDayPhase(361,"P1",after.DayPhaseToken());
        var pending=Game.Restore(after.Save());
        world.AdvanceTo(390);
        pending.AdvanceTo(390);
        Check(pending.StateHash()==world.StateHash(),"New-account or open food replay diverged");
        var s=world.State;
        Check(s.Batches[13].Facts["settlement"].Count(f=>f.Topic=="employment_food_choice" &&
            f.N("day")==361)==jobs,"Missing cash-to-household decision");
        Check(world.Conservation().N("silver")==initial.N("silver"),"A meal changed total silver");
        var noPhases=Open(false);
        noPhases.AdvanceTo(390);
        var other=noPhases.State;
        Check(noPhases.Conservation().N("silver")==initial.N("silver") &&
            s.Accounts.Values.Select(a=>(a.Id,a.Silver,a.Grain,a.People,a.Consumed)).SequenceEqual(
                other.Accounts.Values.Select(a=>(a.Id,a.Silver,a.Grain,a.People,a.Consumed))),
            "Daily checkpoint option changed economic results");
        Console.WriteLine($"PASS employment-world assertions={assertions} D330 no_duplicate D360 grants={jobs} D390 restored+direct");
    }
}
