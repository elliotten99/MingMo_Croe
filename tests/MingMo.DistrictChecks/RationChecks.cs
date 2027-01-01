using System;
using System.IO;
using System.Linq;
using System.Numerics;
using MingMo.Core;

// V5 whole-world default diet and harvest policy. No writes to a world or
// a save. The negative control uses a detached World.State copy.
internal static class RationChecks
{
    static void Verify(bool ok,string key)
    {
        if (!ok) throw new InvalidDataException(key);
    }

    static long Take(Account a,Account b,string kind) =>
        (a.SectorStock.TryGetValue(kind,out long x)?x:0)-(b.SectorStock.TryGetValue(kind,out long y)?y:0);

    // Distinguish food held in private hands, relief, seed and travel from
    // the debit to general stores. The daily receipt is checked only at end.
    static (long need,long eaten) Meal(RegionSpec spec,string id,int day,WorldState start,
        WorldState before,WorldState noon,WorldState end,Fact receipt)
    {
        string k="D"+day+"/"+id;
        var a=start.Accounts[id]; var b=before.Accounts[id]; var c=noon.Accounts[id]; var d=end.Accounts[id];
        var frame=start.Domains["day_frame"].Rows;
        var local=end.Domains["day_frame"].Rows["local/"+id];
        long present=a.People-frame["local/"+id].N("crew_away");
        long scale=checked(30*spec.People);
        BigInteger points=(BigInteger)present*spec.NeedPerMonth+a.N("daily_household_remainder")
            +a.N("returning_meal_fraction")+a.N("passage_ration_points");
        long due=(long)BigInteger.DivRem(points,scale,out BigInteger remainder);
        Verify(present>=0 && b.N("daily_household_day")==day-1 && c.N("daily_household_day")==day &&
            b.Consumed==a.Consumed && a.People==b.People && c.People==a.People,k+" posting time");
        Verify(c.N("daily_household_remainder")==remainder && d.N("daily_household_remainder")==remainder
            && local.N("opened_people")==a.People && local.N("opening_grain")==a.Grain,k+" opening/portion carry");

        long wage(string site)=>before.Accounts[site].Grain-noon.Accounts[site].Grain;
        long paid=wage("wage:"+id+":textile_workers");
        long bought=0,privateMeal=0;
        foreach (var v in before.Accounts.Values.Where(x=>x.S("account_type")=="employment_beneficiary" &&
                     x.S("custody_region",x.Location)==id))
        {
            var after=noon.Accounts[v.Id];
            long purchase=after.N("acquired_day")==day && v.N("acquired_day")!=day?1:0;
            long passage=after.N("passage_consumed")-v.N("passage_consumed");
            bought+=purchase;
            privateMeal+=v.Grain+purchase-after.Grain-passage;
        }
        long fish=Take(b,c,"fish"),meat=Take(b,c,"livestock");
        long aid=b.N("v5/food_relief_grain")-c.N("v5/food_relief_grain");
        long garden=b.N("garden_stock")-c.N("garden_stock");
        long seed=c.N("sowing_held")-b.N("sowing_held")+c.N("garden_seed_used")-b.N("garden_seed_used");
        long ordinary=due-paid-privateMeal-fish-meat, available=a.Grain-bought;
        Verify(ordinary>=0 && paid>=0 && privateMeal>=0 && fish>=0 && meat>=0 && available>=0,k+" physical portions");
        long defer=0;
        if (frame.TryGetValue("kitchen/"+id,out var policy) && policy.N("starts")<=day &&
            day<=policy.N("through") && day<policy.N("crop_cut") && policy.N("limit_bp")>0 &&
            a.N("garden_stock")==0 && a.N("v5/food_relief_grain")==0 && available>=ordinary && available>0)
        {
            long until=policy.N("crop_cut");
            long horizon=ordinary+checked((long)(((BigInteger)(until-day)*a.People*spec.NeedPerMonth+remainder)/scale));
            if (horizon>available)
            {
                long rate=Math.Min(policy.N("limit_bp"),(horizon-available)*10000/horizon);
                long prior=rate>0 && a.N("pace_until")==until ? a.N("pace_carry") : 0;
                defer=Math.Min((ordinary*rate+prior)/10000,Math.Max(0,due-1));
            }
        }
        long publicMeal=Math.Min(available,ordinary)-defer;
        long fromGarden=Math.Min(a.N("garden_stock"),ordinary-publicMeal);
        long fromAid=Math.Min(a.N("v5/food_relief_grain"),ordinary-publicMeal-fromGarden);
        long eaten=publicMeal+fromGarden+fromAid+paid+privateMeal+fish+meat;
        Verify(garden==fromGarden && aid==fromAid && b.Grain-c.Grain==publicMeal+bought+seed &&
            local.N("grain_after_ration")==available-publicMeal,k+" staple debit");
        long passageUsed=before.FlowPools.Values.Where(p=>p.Kind=="migration" && p.Status=="in_transit" &&
            p.Origin==id).Sum(p=>p.Grain-noon.FlowPools[p.Id].Grain);
        long escort=c.N("escort_grain_eaten")-a.N("escort_grain_eaten");
        Verify(c.N("passage_consumed")-a.N("passage_consumed")==passageUsed &&
            c.Consumed-a.Consumed==eaten+passageUsed+escort &&
            d.Consumed-c.Consumed==d.ProvisionConsumed-c.ProvisionConsumed,k+" consumption count");
        long monthNeed=due+(day%30==1?0:a.N("daily_household_month_need"));
        long monthEaten=eaten+(day%30==1?0:a.N("daily_household_month_consumed"));
        Verify(receipt.N("day")==day && receipt.N("need")==due && receipt.N("consumed")==eaten &&
            receipt.N("shortfall")==due-eaten && receipt.N("regional_grain")==publicMeal &&
            local.N("need")==due && local.N("eaten")==eaten && d.N("daily_household_month_need")==monthNeed &&
            d.N("daily_household_month_consumed")==monthEaten,k+" receipts");
        return (due,eaten);
    }

    internal static void Run(World world,WorldOptions options,int through)
    {
        var opening=Geography.Create(options);
        var start=world.State;
        int first=world.Day+1;
        bool rejected=false;
        long need=0,eaten=0;
        for(int day=first;day<=through;day++)
        {
            long at=(day-1L)*World.SecondsPerDay+43200;
            world.AdvanceToSecond(at-1);
            var before=world.State;
            world.AdvanceToSecond(at);
            var noon=world.State;
            world.AdvanceTo(day);
            var end=world.State;
            foreach(var r in opening.Regions)
            {
                string id=r.Key;
                var receipt=world.ReadDailyHouseholdRation(id);
                var result=Meal(r.Value,id,day,start,before,noon,end,receipt);
                need+=result.need;
                eaten+=result.eaten;
                // Simulate an extra physical issue, with matching extra
                // consumption. Stock plus consumption still balances.
                var a=noon.Accounts[id];
                if(!rejected && a.Grain>0 && receipt.N("regional_grain")>0)
                {
                    long balanced=a.Grain+a.Consumed;
                    a.Grain--; a.Consumed++;
                    Verify(a.Grain+a.Consumed==balanced,"invalid negative control");
                    try { Meal(r.Value,id,day,start,before,noon,end,receipt); }
                    catch(InvalidDataException ex) when(ex.Message.EndsWith(" staple debit",StringComparison.Ordinal))
                    {
                        Console.WriteLine("PASS rejected balanced extra ration "+ex.Message);
                        rejected=true;
                    }
                    finally { a.Grain++; a.Consumed--; }
                    Verify(rejected,"undetected extra debit");
                }
            }
            foreach(var pool in start.FlowPools.Values.Where(p=>p.Kind=="migration" && p.Status=="in_transit" &&
                    end.FlowPools[p.Id].Status=="settled"))
            {
                string host=pool.Destination;
                var ticket=end.Domains["day_frame"].Rows["freight/"+pool.Id];
                var prior=start.Accounts[host];
                var current=end.Accounts[host];
                Verify(noon.Accounts[host].MigrationIn==prior.MigrationIn &&
                       current.MigrationIn-prior.MigrationIn==pool.People && ticket.N("arrived_day")==day,
                       "wrong migration handoff");
                Verify(ticket.N("passage_need_total")*ticket.N("passage_scale")+ticket.N("passage_carry")==
                    (day-ticket.N("sent_day"))*ticket.N("passage_group")*ticket.N("passage_rate") &&
                    ticket.N("passage_need_total")==ticket.N("passage_eaten_total")+ticket.N("passage_gap_total"),
                    "passenger demand");
                Console.WriteLine($"PASS D{day} {host} intake after noon {pool.People}, next points {current.N("passage_ration_points")}");
            }
            if(day%30==0 || day==through)
                Console.WriteLine($"PASS D{first}..{day} regions {opening.Regions.Count}, need {need}, consumed {eaten}");
            start=end;
        }
        Verify(rejected,"missing duplicate test");
    }
}
