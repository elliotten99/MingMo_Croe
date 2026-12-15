using System.Reflection;
using MingMo.Core;
using MingMo.Core.Continuity;

const string Id = "middle_yangtze", Bench = "trade/craft/bench/" + Id;
const string Teacher = "member/" + Id + "/weaver/1", Pupil = "member/" + Id + "/weaver/2";
const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
void Check(bool ok, string reason)
{
    if (!ok) throw new InvalidOperationException(reason);
}

// Controlled cut of a fully prepared weave. Only certified workers can be
// posted and the single piece must have one, and only one, output grade.
Record Trial(int workers, int guide, int pair, int rusty)
{
    var opening = new Opening();
    var region = new RegionSpec { Id = Id, People = 160 };
    region.Numbers["textile_frames"] = 1;
    opening.Regions.Add(Id, region);
    var input = new MonthInput { Month=6, MonthOfYear=6, Day=180, Opening=opening, State=Nonfarm.Initial(opening) };
    input.Options.Parameters["world_baseline"] = new Record { Text = { ["version"]=Game.WorldBaseline } };
    input.Accounts[Id] = new Account { Id=Id, Location=Id, People=160, NonfarmWorkers=workers, Yarn=1 };
    var old = input.State.Rows[Id];
    old.Numbers["v5/yarn/cotton"] = old.Numbers["v5/weaving_experience"] = 1;
    var shop = input.Environment.Row("production/"+Id);
    shop.Numbers["prod_ready/weave"] = shop.Numbers["prod_ready/finish"] = 1;
    shop.Numbers["prod_ready/guide"] = guide;
    shop.Numbers["craft_pair"] = pair;
    shop.Numbers["craft_rusty"] = rusty;
    var plan = Nonfarm.Plan(input);
    var work = plan.Industry[Id];
    var row = plan.State.Rows[Id];
    Check(work.WorkersUsed == 2 + row.N("v5/guidance_labor") && work.YarnUsed == 1 &&
        work.ClothProduced == 1 && row.N("v5/woven/coarse")+row.N("v5/woven/fine") == 1,
        "double counted a shift or piece");
    return row;
}
Check(Trial(3,1,1,0).N("v5/guidance_labor")==1 && Trial(2,1,1,0).N("v5/guidance_labor")==0 &&
    Trial(3,0,1,0).N("v5/guidance_labor")==0 && Trial(3,1,0,0).N("v5/guidance_labor")==0,
    "guide without a spare worker, a finished shift or mutual agreement");
Check(Trial(2,0,0,1).N("v5/woven/coarse")==1 && Trial(2,0,0,0).N("v5/woven/fine")==1,
    "lost practice did not change the trial");
Console.WriteLine("PASS single yarn, single grade, distinct guide seat and rework");

var world = Game.OpenNew(new WorldOptions(), Game.WorldBaseline);
world.AdvanceTo(150);
var first = world.ReadWorldDay().Rows;
Check(first[Teacher].S("finish_solo_lot")==Id+"/150" && first[Pupil].N("finish_skill")==0 &&
    !first.ContainsKey(Bench+"/learn"), "taught before any prior piece");

// Hold the same actual opening stock and completion fixed, changing one
// resident's preference in a detached proposal only.
var choose = typeof(World).GetMethod("ChooseFinish", Private)
    .CreateDelegate<Action<int,DomainState,string,string,Record>>(world);
var supply = world.State.Domains["nonfarm"].Rows[Id];
DomainState Ballot(long instructorRisk, long studentRisk)
{
    var copy = world.ReadWorldDay();
    copy.Rows[Teacher].Numbers["risk_basis"] = instructorRisk;
    copy.Rows[Pupil].Numbers["risk_basis"] = studentRisk;
    choose(151, copy, Id, Bench, supply);
    return copy;
}
var mutual = Ballot(1,2).Rows;
var unwilling = Ballot(2,2).Rows;
var reluctant = Ballot(1,100).Rows;
Check(mutual[Bench].S("pupil")==Pupil && unwilling[Bench].S("pupil")=="" &&
    unwilling[Bench+"/guide"].S("choice")=="retain" && reluctant[Bench].S("pupil")=="" &&
    reluctant[Bench+"/learn"].S("choice")=="retain", "a reluctant party could not refuse");
Console.WriteLine("PASS prior independent lot and separate refusals");
world.AdvanceTo(151);
var pair = world.ReadWorldDay().Rows;
Check(pair[Bench].S("source")==Id+"/150" && pair[Bench].N("known_day")==150 &&
    pair[Bench+"/guide"].S("actor")==Teacher && pair[Bench+"/learn"].S("actor")==Pupil &&
    pair[Pupil].N("lessons")==0 && pair["local/"+Id].N("prod_wip/01/guide")==1,
    "intent became knowledge or used the future");
world.AdvanceToSecond(180L*World.SecondsPerDay-1);
var replay = Game.Restore(world.Save());
world.AdvanceTo(180);
replay.AdvanceTo(180);
Check(replay.StateHash()==world.StateHash(), "cutoff replay changed the lesson");
var s = world.State;
var rows = s.Domains[World.DayFrame].Rows;
var craft = rows[Bench];
var work = s.Batches[6].Industry[Id];
var slot = rows["local/"+Id];
long seconds = 30L * World.ProductiveSeconds(World.SecondsPerDay);
Check(work.YarnUsed==1 && work.ClothProduced==1 && work.WorkersUsed==3 &&
    new[]{"guide","weave","finish"}.All(k=>slot.N("prod_ready/"+k)==1) &&
    rows[Teacher].N("guide_seconds")==seconds && rows[Pupil].N("finish_seconds")==seconds &&
    rows[Pupil].S("lesson_source")==Id+"/150" && rows[Pupil].S("lesson_batch")==s.Batches[6].Id &&
    rows[Pupil].N("finish_skill")==1 && rows[Pupil].N("finish_solo")==0 &&
    craft.S("worked")==Pupil && craft.S("guided_by")==Teacher && craft.S("made")==Id+"/180",
    "lesson did not reconcile to the posted work");
Console.WriteLine("PASS ordinary V5 D150 solo, D151 paired start, D180 replay, one piece and three workers");
var next = world.ReadWorldDay();
next.Rows[Teacher].Numbers["care_basis"] = 100;
choose(181, next, Id, Bench, supply);
Check(next.Rows[Bench].S("solo")==Pupil && next.Rows[Bench].N("rusty")==0 &&
    !next.Rows.ContainsKey(Bench+"/guide"), "trained hand failed to take over alone");
world.AdvanceTo(360);
var idle = world.ReadWorldDay().Rows;
Check(idle[Pupil].N("finish_lapsed")==360 && idle[Pupil].N("finish_skill")==0 &&
    idle[Pupil].N("finish_rusty")==1 && idle[Pupil].S("lesson_source")==Id+"/150",
    "idle worker kept the skill or lost the historical receipt");
Console.WriteLine("PASS detached takeover choice, D360 lost practice with provenance retained");
