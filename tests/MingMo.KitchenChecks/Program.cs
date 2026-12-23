using MingMo.Core;

const string Region="shuntian", Kitchen="kitchen/"+Region, Local="local/"+Region;
const long Day=World.SecondsPerDay;
void Need(bool condition,string why)
{
    if(!condition)throw new InvalidDataException(why);
}

World Start(bool whole=false,int? care=null,bool off=false,bool manual=false)
{
    var o=new WorldOptions {StartYear=1627};
    if(care.HasValue)o.Parameters["v5/member/"+Region+"/keeper/1"]=new Record {
        Text={["id"]="village-keeper"},Numbers={["care"]=care.Value}
    };
    if(off)o.Parameters["v5/autonomy"]=new Record {Numbers={["enabled"]=0}};
    if(manual)o.Parameters[World.RationPacing]=new Record {Numbers={["max_defer_bp"]=0}};
    return whole ? Game.OpenWorld(o) : Game.OpenNew(o,Game.WorldBaseline);
}

// A monthly fraction is not an executable saving. Compare both start
// dates with unchanged mouths, the meal carry and no other food.
var pantry=Start(true);
var forecast=typeof(World).GetMethod("PantryCapacity",
    System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
void CheckProjection(string site,int day,long cut,long next,long stock,long carry,long startNow,long delayed)
{
    var a=pantry.State.Accounts[site];
    a.Grain=stock;
    a.Numbers["daily_household_remainder"]=carry;
    long Preview(long after)=>(long)forecast.Invoke(pantry,new object[]{site,a,day,cut,after,3333L});
    Need(Preview(day)==startNow && Preview(next)==delayed && Preview(cut-1)==0,
        "pantry forecast lost the individual meal limit in "+site);
    Need(a.Grain==stock && a.N("daily_household_remainder")==carry,"forecast consumed real stock");
}
CheckProjection("southeast",56,120,66,80,4032,21,18);
CheckProjection("suzhou",66,150,75,107,0,29,30);
Console.WriteLine("PASS indivisible meals, delay in both directions, no retrospective stock");

foreach(bool whole in new[]{false,true})
{
    var natural=Start(whole);
    var stock=natural.Conservation();
    int saw=0;
    for(int d=1;d<=30;d++)
    {
        natural.AdvanceTo(d);
        var rows=natural.ReadWorldDay().Rows;
        if(!rows.TryGetValue(Kitchen,out var plan))continue;
        Need(rows[Local].N("review_day")==d && plan.N("known_day")==d &&
            plan.N("starts")==d+1 && plan.N("through")>d &&
            plan.N("gap")>0 && plan.N("available")>0 && plan.S("choice")=="stretch" &&
            plan.N("limit_bp")>0 && rows[Local].N("paced_grain")==0,
            "first decision lacked a closed local review, positive ceiling or future boundary");
        saw=d;
        break;
    }
    Need(saw>0,"no local response to a crop shortfall");
    // Under unchanged stocks a migration filing can still wait while
    // every feasible meal after the next local review is already too late.
    var first=natural.ReadWorldDay().Rows;
    var inland=first["local/central_plains"];
    Need(inland.N("advance_warning")==0 && inland.N("harvest_gap")>inland.N("harvest_need")/3 &&
        first.ContainsKey("kitchen/central_plains"),
        "pantry decisions incorrectly waited for the mobility application window");
    var early=first["kitchen/central_plains"];
    Need(early.N("known_day")==saw && early.N("starts")==saw+1 &&
        early.N("through")==first["review/central_plains"].N("through") &&
        early.N("gap")>early.N("wait_capacity") && early.N("wait_capacity")>0 &&
        inland.N("paced_grain")==0,"unexplained or retrospective early choice");
    Need(first["local/jianghuai"].N("harvest_gap")>0 && !first.ContainsKey("kitchen/jianghuai"),
        "later meals can still absorb this smaller deficit");
    Need(!first.ContainsKey("kitchen/steppe"),"single-unit meals cannot be split");
    var off=Start(whole,off:true);
    var directed=Start(whole,manual:true);
    var now=Start(whole,care:100);
    var later=Start(whole,care:0);
    foreach(var w in new[]{off,directed,now,later})w.AdvanceTo(saw);
    Need(!off.ReadWorldDay().Rows.ContainsKey(Kitchen) && !directed.ReadWorldDay().Rows.ContainsKey(Kitchen),
         "manual terms were preempted");
    var a=now.ReadWorldDay().Rows[Kitchen];
    var b=later.ReadWorldDay().Rows[Kitchen];
    Need(a.S("choice")=="eat" && b.S("choice")=="stretch" && a.S("actor")==b.S("actor") &&
         a.N("available")==b.N("available") && a.N("gap")==b.N("gap") &&
         a.N("limit_bp")==0 && b.N("limit_bp")>0,"personal responsibility did not change the common pantry decision");
    int held=0;
    for(int d=saw+1;d<=b.N("through");d++)
    {
        later.AdvanceToSecond((d-1)*Day+43199);
        var posting=later.ReadOpenDayRation(Region);
        if(posting.N("paced_grain")==0){later.AdvanceTo(d);continue;}
        long opening=later.State.Accounts[Region].Grain;
        Need(later.ReadDailyHouseholdRation(Region).N("day")==d-1 && posting.N("consumed_on_completion")>0,
             "forecast spent food, or an empty meal was imposed");
        var copy=Game.Restore(later.Save());
        later.AdvanceToSecond((d-1)*Day+43200);
        Need(later.ReadDailyHouseholdRation(Region).N("paced_grain")==posting.N("paced_grain") &&
             later.State.Accounts[Region].Grain==opening-posting.N("consumed_on_completion"),"meal not debited once at noon");
        copy.AdvanceTo(d); later.AdvanceTo(d); now.AdvanceTo(d);
        Need(copy.StateHash()==later.StateHash() && now.ReadWorldDay().Rows[Local].N("paced_grain")==0 &&
             now.State.Accounts[Region].Grain<later.State.Accounts[Region].Grain,"no physical consequence or reload diverged");
        held=d;
        break;
    }
    Need(held>saw,"no actual decision-backed deferral");
    // The same landed lot can be saved by one keeper or used by a
    // household that has chosen to stretch its common cereal store.
    var lots=Start(whole);
    bool used=false;
    for(int d=1; d<=30 && !used; d++)
    {
        lots.AdvanceTo(d);
        var frame=lots.ReadWorldDay().Rows;
        foreach(var line in frame.Where(kv=>kv.Key.StartsWith("kitchen/",StringComparison.Ordinal)))
        {
            string home=line.Key.Substring("kitchen/".Length);
            var diet=frame["diet/"+home];
            if(line.Value.S("choice")!="stretch" || line.Value.N("starts")!=d+1 ||
               diet.N("salted")==0 || diet.N("fresh")+diet.N("meat")!=0 ||
               lots.State.Accounts[home].Grain==0)continue;
            lots.AdvanceTo(d+1);
            var next=lots.ReadWorldDay().Rows;
            var meal=next["local/"+home];
            var eaten=next["diet/"+home].N("salted_eaten");
            Need(meal.N("need")>0 && eaten==Math.Min(diet.N("salted"),meal.N("need")) &&
                 eaten<=meal.N("eaten") && meal.N("paced_grain")<=meal.N("need")-meal.N("eaten"),
                 "elected to stretch grain but left usable preserved food idle");
            used=true;
            break;
        }
    }
    Need(used,"ordinary opening did not exercise the prepared reserve");
    natural.AdvanceTo(90);
    var final=natural.Conservation();
    var who=natural.ReadWorldDay().Rows["member/"+Region+"/keeper/1"];
    Need(who.N("deferred_units")>0 && who.N("reviews")>=2 && who.N("observed_meals")>0 &&
        final.N("consumed")+final.N("grain")-final.N("produced")==stock.N("grain") &&
        final.N("silver")==stock.N("silver"),"unbacked pantry, missing experience or invented resources");
    Console.WriteLine($"PASS whole={whole} review D{saw}, first meal held D{held}, keeper learned from {who.N("observed_meals")} meals");
}
