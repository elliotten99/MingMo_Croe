// Private diagnostic. Report independently dated closing balances from one
// run, without materialising a second copy of its growing historical archive.
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using MingMo.Core;
using MingMo.Core.Continuity;

CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
int through=args.Length>0?int.Parse(args[0]):731;
int year=args.Length>1?int.Parse(args[1]):1627;
long seed=args.Length>2?long.Parse(args[2]):0;
var check=args.Length>3 && args[3]!="-"?args[3].Split(',').Select(int.Parse).ToHashSet():new HashSet<int>();
string scenario=args.Length>4?args[4]:"normal";
string[] variants=args.Skip(5).ToArray();
if(through<1 || variants.Except(new[]{"fixed-reserve","assets","no-relief","no-trade","whole","no-introductions","garden","pace","opening-days","sowing"}).Any() ||
    variants.Length!=variants.Distinct().Count() || check.Any(d=>d<1||d>through))
    throw new ArgumentException("days [year seed restore-days|- normal|pressure|buffer|recovery|carry-BP] [fixed-reserve] [assets] [whole] [garden] [pace] [opening-days] [sowing] [no-introductions] [no-relief] [no-trade]");
var options=new WorldOptions{StartYear=year,Seed=seed,Relief=!variants.Contains("no-relief")};
if(variants.Contains("fixed-reserve"))options.Parameters.Add("v5/grain/horizon",new Record{Numbers={["enabled"]=0}});
if(variants.Contains("opening-days"))options.Parameters.Add("v5/atlas",new Record{Numbers={["enabled"]=0}});
if(variants.Contains("sowing"))options.Parameters.Add("v5/sowing",new Record{Numbers={["enabled"]=1}});
if(variants.Contains("pace"))options.Parameters.Add(World.RationPacing,new Record{Numbers={["max_defer_bp"]=3333}});
if(variants.Contains("garden"))options.Parameters.Add("v5/garden/jianghuai",new Record{Numbers={["enabled"]=1}});
if(variants.Contains("no-introductions"))options.Parameters.Add(World.MarketIntroductions,new Record{Numbers={["enabled"]=0}});
if(variants.Contains("assets"))options.Parameters.Add("building_assets",new Record{Numbers={["enabled"]=1}});
if(variants.Contains("no-trade"))options.Parameters.Add("economy",new Record{Numbers={["trade_enabled"]=0}});
if(scenario.StartsWith("carry-",StringComparison.Ordinal))
{
    options.Parameters.Add("v5/opening/carry",new Record{Numbers={["yield_bp"]=long.Parse(scenario.Substring(6))},
        Text={["basis"]="synthetic_prior_cycle"}});
}
else if(scenario!="normal")
{
    if(scenario is not ("pressure" or "buffer" or "recovery") || year!=1627)throw new ArgumentException("Unsupported panel arm");
    options.Shock=true;
    options.Parameters["panel/huai_v1"]=new Record {Numbers={["stored"]=scenario=="buffer"?81:0,["through_year"]=scenario=="recovery"?1627:1628}};
}
if(variants.Contains("whole"))options=WholeWorld.Prepare(options);
var world=Game.OpenNew(options,Game.WorldBaseline);
var opening=Geography.Create(Game.PrepareNewOptions(options,Game.WorldBaseline));
var field=typeof(World).GetField("state",BindingFlags.Instance|BindingFlags.NonPublic) ?? throw new MissingFieldException();
var initial=world.Conservation();
var watch=Stopwatch.StartNew();
int day=0;
void Write(object value)=>Console.WriteLine(JsonSerializer.Serialize(value));
long People(Record r)=>checked(r.N("people")+r.N("deaths")-r.N("births"));
// Provisioning is separately reported as a subset of total consumption.
long Food(Record r)=>checked(r.N("grain")+r.N("consumed")-r.N("produced"));
long Saved(World instance)
{
    string before=instance.StateHash();
    string save=instance.Save();
    var copy=Game.Restore(save);
    if(copy.ElapsedSeconds!=instance.ElapsedSeconds || copy.StateHash()!=before || instance.StateHash()!=before)
        throw new InvalidDataException("A checkpoint changed the committed timeline");
    world=copy;
    return save.Length;
}

Write(new {kind="configuration",source=SourceIdentity.Sha256,through,year,seed,scenario,variants,check=check.Order(),opening=initial.Numbers,
    columns="people grain silver births deaths in out produced consumed workforce unfed tax farm industry lack_water care_gap predicted_need gap miss_days search arrived_grain grant_cash restricted_food actual_gap missed_meals idle_days field_person_days deferred_grain unmet_milli_person_days".Split(' ')});
var daily=opening.Regions.Keys.ToDictionary(k=>k,k=>new long[6]);
try
{
    while(day<through)
    {
        checked { day++; }
        bool restore=check.Contains(day);
        long bytes=0;
        if(restore)
        {
            world.AdvanceToSecond((day-1L)*World.SecondsPerDay+14*3600+729);
            bytes=Saved(world);
        }
        world.AdvanceTo(day);
        var state=(WorldState)field.GetValue(world);
        var row=state.Domains[World.DayFrame].Rows;
        var clock=row["clock"];
        if(state.Day!=day || state.Month!=day/30 || world.ElapsedSeconds!=day*86400L || world.OpenDayPhase!=0 ||
            clock.N("day")!=day || clock.S("chain").Length!=64)throw new InvalidDataException("Nonconsecutive time");
        long staffed=0,unable=0;
        foreach(string id in opening.Regions.Keys)
        {
            var local=row["local/"+id];
            var balance=state.Accounts[id];
            var sums=daily[id];
            checked
            {
                long need=local.N("need"), eaten=local.N("eaten");
                sums[0]+=need-eaten;
                if(need>0 && eaten==0)sums[1]++;
                if(local.N("house_work_cap")==0 && balance.People>0)sums[2]++;
                sums[3]+=local.N("prod_farm");
                sums[4]+=local.N("paced_grain");
                if(need>0)sums[5]+=local.N("opened_people")*1000*(need-eaten)/need;
            }
            long total=local.N("canal_today")+local.N("public_today")+local.N("service_today")+
                local.N("prod_prep")+local.N("prod_farm")+local.N("prod_industry")+local.N("diet_workers")+
                local.N("tender_workers")+local.N("garden_workers")+local.N("moving_today")+local.N("warning_today")+local.N("carrier_workers");
            if(balance.People!=local.N("closed_people") || balance.Grain!=local.N("closing_grain") ||
                local.N("day")!=day || Math.Min(balance.People,Math.Min(balance.Grain,balance.Silver))<0 ||
                local.N("eaten")<0 || local.N("eaten")>local.N("need") || total>local.N("house_work_cap"))
                throw new InvalidDataException("Inconsistent household or labour at "+id);
            if(balance.People>0 && local.N("house_work_cap")==0)unable++;
            staffed+=total;
        }
        if(day%30!=0 && day!=through && !restore)continue;
        var view=world.ReadWorldTime().Rows;
        if(view["clock"].N("now")!=world.ElapsedSeconds ||
            view.Keys.Count(k=>k.StartsWith("labour/",StringComparison.Ordinal))!=opening.Regions.Count)
            throw new InvalidDataException("Incomplete clock view");
        var totals=world.Conservation();
        if(People(totals)!=People(initial) || Food(totals)!=Food(initial) || totals.N("silver")!=initial.N("silver"))
            throw new InvalidDataException($"Totals disagree, population {People(totals)-People(initial)}, grain {Food(totals)-Food(initial)}, silver {totals.N("silver")-initial.N("silver")}");
        var active=state.FlowPools.Values.Where(x=>x.Status=="in_transit").ToArray();
        var date=HistoricalCalendar.Read(opening,day*86400L);
        var regions=opening.Regions.Keys.ToDictionary(id=>id,id=>{
            var p=state.Accounts[id];var l=row["local/"+id];
            return new long[]{p.People,p.Grain,p.Silver,p.Births,p.Deaths,p.MigrationIn,p.MigrationOut,
                p.Produced,p.Consumed,l.N("house_work_cap"),l.N("house_no_food_streak"),p.TaxRemitted,
                l.N("prod_farm"),l.N("prod_industry"),l.N("water_shortfall"),l.N("house_care_gap"),
                l.N("harvest_need"),l.N("harvest_gap"),l.N("house_missed_days"),l.N("house_move_days"),
                row.TryGetValue("granary/"+id,out var q)?q.N("purchased"):0,p.N("v5/food_relief_silver"),p.N("v5/food_relief_grain")}.Concat(daily[id]).ToArray();
        });
        Write(new {kind="checkpoint",day,business=state.Month,date=date.Gregorian?.ToString("yyyy-MM-dd"),
            local=clock.N("local_reviews"),general=clock.N("general_reviews"),chain=clock.S("chain"),
            people=totals.N("people"),births=totals.N("births"),deaths=totals.N("deaths"),grain=totals.N("grain"),
            silver=totals.N("silver"),produced=totals.N("produced"),consumed=totals.N("consumed"),provisions=totals.N("provision_consumed"),
            in_transit=active.Sum(p=>p.People),unresolved=active.Length,active_staff=staffed,
            no_capacity=unable,nonempty=regions.Count(x=>x.Value[0]>0),messages=state.SignalPools.Count,
            offices=state.Jurisdictions.Values.Select(j=>j.Controller).Distinct().Count(),regions,restore_bytes=bytes,
            heap=GC.GetTotalMemory(false),seconds=watch.Elapsed.TotalSeconds});
    }
    Write(new {kind="finished",day,state_sha256=world.StateHash(),seconds=watch.Elapsed.TotalSeconds});
}
catch(Exception e)
{
    Write(new{kind="failed",day,committed=world.Day,elapsed=world.ElapsedSeconds,error=e.Message});
    throw;
}
