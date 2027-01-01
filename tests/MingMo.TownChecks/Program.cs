using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

int passed = 0;
void Check(bool ok, string reason)
{
    if (!ok) throw new Exception(reason);
    passed++;
}
AffordanceChecks.Run(Check);
ContentionMoreChecks.Run(Check);
SpeechFollowupChecks.Run(Check);
ResidentDays.Run(Check);
HistoryChecks.Run(Check);
Concessions.Run(Check);
PresenceSpeechChecks.Run(Check);
RoleChecks.Run(Check);
ReturnChecks.Run(Check);
MonthChecks.Run(Check);
PromiseChecks.Run(Check);
AliasChecks.Run(Check);
WindowChecks.Run(Check);
ContinuityChecks.Run(Check);
TimingChecks.Run(Check);
ScheduleChecks.Run(Check);
WaitingChecks.Run(Check);
JointChecks.Run(Check);
SeriesChecks.Run(Check);
SharedInputChecks.Run(Check);
MethodChecks.Run(Check);
SearchChecks.Run(Check);
DemandChecks.Run(Check);
CommonTailChecks.Run(Check);
RepeatChecks.Run(Check);
TimberChecks.Run(Check);
OverlapChecks.Run(Check);
SeparateChecks.Run(Check);
ChoiceChecks.Run(Check);
RouteChoiceChecks.Run(Check);
ExchangeChecks.Run(Check);
BodyChecks.Run(Check);
NeedChecks.Run(Check);
passed += LightUseChecks.Run();
MutualAidChecks.Run(Check);
ApprenticeshipChecks.Run(Check);
LivingBudgetChecks.Run(Check);
PaidWorkChecks.Run(Check);
SeekingChecks.Run(Check);
ReconsiderChecks.Run(Check);
ReturnToNeedChecks.Run(Check);
ResponseChecks.Run(Check);
InquiryChecks.Run(Check);
TestimonyChecks.Run(Check);
WitnessChecks.Run(Check);
ProbeChecks.Run(Check);
CommitmentChecks.Run(Check);
HouseholdChecks.Run(Check);
JointResponseChecks.Run(Check);
SustainChecks.Run(Check);
CareReplyChecks.Run(Check);
JointInputChecks.Run(Check);
DiscriminationChecks.Run(Check);
TownSaveChecks.Run(Check);
ProvisionChecks.Run(Check);
ContentionChecks.Run(Check);
CustomChecks.Run(Check);
PracticeChecks.Run(Check);
WorkshopChecks.Run(Check);
ReviewChecks.Run(Check);
UndertakingChecks.Run(Check);
ConversationMemoryChecks.Run(Check);
LivingTogetherChecks.Run(Check);
FirstContactChecks.Run(Check);
Console.WriteLine($"PASS {passed} local checks");

const long day = World.SecondsPerDay;
static (World Clock, TownAudit Audit) Start(TownOpening seed)
{
    var world = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
    return (world, world.OpenTown(seed));
}

static TownOpening Workshop(bool known = true, bool care = true, bool allowed = true, bool blind = false,
    bool held = false, bool notified = false, bool trust = false, bool damage = false, bool masked = false)
{
    var seed = new TownOpening();
    var worker = new Background(1, "apprentice");
    if (care) worker.Care("retain");
    worker.Experienced("retain", "loss", 0);
    worker.ExpectTime(0, 900);
    worker.ExpectTime(day, day + 900);
    seed.Put(10, 1, "loss", 1);
    seed.Put(10, 1, "loose", 0);
    seed.Put(10, 1, "strips", 0);
    seed.Put(10, 1, "tight", 0);
    seed.Put(11, 1, "strips", 6);
    var loosen = new Operation(31, "松结", 120).Require(10,"loose",0,0).Change(10,"loose",1);
    var insert = new Operation(32, "穿篾", 240).Require(10,"loose",1)
        .Change(11,"strips",-2).Change(10,"strips",2);
    var press = new Operation(33, "压紧", 120).Require(10,"strips",2).Change(10,"tight",1);
    var test = new Operation(34, "试筛", 120).Require(10,"tight",1).Change(10,"loss",-1);
    foreach (var op in new[]{test, insert, press, loosen})
    {
        if (known || op != insert) worker.Learned(op);
        seed.Define(op, 1, op == insert ? Authority.Use : Authority.Unrestricted);
    }
    if (allowed) seed.Allow(1, 32, 0, 1000);
    worker.Language.Recognize("竹筛",10);
    worker.Language.Learn("试筛", true, true, 120);
    worker.Language.Remember(2,"试筛",trust);
    seed.Add(worker, "person:worker", 1, blind: blind, masked: masked ? new[]{1} : Array.Empty<int>());
    seed.Add(new Background(2, "visitor"), "person:visitor", 1, player:true);
    seed.Add(new Background(3, "neighbor"), "person:neighbor", 2);
    seed.Look(0,1,10);
    seed.Look(0,1,11);
    seed.Look(0,2,10);
    if (held) seed.Occupy(1,360,day,notified);
    if (damage) seed.Change(200,11,"strips",0);
    return seed;
}

{
    var (w,a) = Start(Workshop());
    var page = w.ReadTownPage();
    Check(w.ElapsedSeconds == 0 && a.Proposals.Count == 0 && page.Count == 4, "observation at opening");
    w.AdvanceToSecond(360);
    Check(a.Quantity(11,"strips") == 4 && a.Quantity(10,"strips") == 2 &&
        a.Quantity(10,"loss") == 1 && a.Worked(1) == 360 && a.Receipts.Count == 2, "unfinished transfer");
    var slip = a.Receipts.Single(r => r.Operation == 32);
    Check(a.Retry(slip.Attempt,1,32) == slip && a.Quantity(11,"strips") == 4 && a.Worked(1) == 360,
        "replayed segment must retain its receipt");
    bool conflict = false;
    try { a.Retry(slip.Attempt,1,33); } catch (InvalidOperationException) { conflict = true; }
    Check(conflict, "conflicting key");
    var count = a.Proposals.Count;
    Check(w.ReadTownPage().Contains("10/strips=2") && !page.Contains("10/strips=2") &&
        !w.ReadTownPage().Any(x => x.Contains("11/")) && a.Witness(3).Count == 0 &&
        a.Proposals.Count == count && w.ElapsedSeconds == 360 && a.Spoken.Count == 0, "local view, no action");
    Console.WriteLine($"t={w.ElapsedSeconds} loose={a.Quantity(11,"strips")} in-place={a.Quantity(10,"strips")} work={a.Worked(1)} verified={a.Quantity(10,"loss")==0}");
    w.AdvanceToSecond(600);
    Check(a.Worked(1)==600 && a.Quantity(10,"loss")==0 && a.Receipts.Count==4, "actual test");
    var restored = World.RestoreTown(w.Save(), out var copy);
    Check(restored.TownInMemory && restored.StateHash() == w.StateHash(), "resident clock restored");
    Check(copy.Worked(1) == 600 && copy.Receipts.Count == 4 && copy.Quantity(10,"loss") == 0,
        "completed work is neither lost nor charged twice");
}
{
    var (w,a) = Start(Workshop(held:true));
    w.AdvanceTo(1);
    Check(a.Worked(1)==360 && a.Quantity(10,"tight")==0 && a.Quantity(11,"strips")==4,
        "real hold stops work without teaching the previous actor");
    w.AdvanceWithReceipts(day+240);
    Check(a.Quantity(10,"loss")==0 && a.Worked(1)==600 && a.Quantity(11,"strips")==4 &&
        a.Receipts.Single(r=>r.Operation==33 && r.Outcome==Result.Done).From==day &&
        a.Receipts.Single(r=>r.Operation==33 && r.Outcome==Result.Blocked).Until==360, "resume from physical state");
    Console.WriteLine($"t={w.ElapsedSeconds} work={a.Worked(1)} residual={a.Quantity(11,"strips")} verified={a.Quantity(10,"loss")==0}");
    var (known,b) = Start(Workshop(held:true,notified:true));
    known.AdvanceToSecond(1);
    Check(a.Proposals.First(x=>x.Actor==1).Intent.Step?.Id==31 &&
        b.Proposals.First(x=>x.Actor==1).Intent.Step==null, "personally received time limit");
}
foreach (var s in new[]{Workshop(known:false),Workshop(care:false),Workshop(blind:true)})
{
    var (w,a) = Start(s);
    w.AdvanceToSecond(600);
    Check(a.Receipts.Count==0 && a.Worked(1)==0, "no supplied task");
}
{
    var (w,a) = Start(Workshop(allowed:false));
    w.AdvanceToSecond(360);
    Check(a.Receipts.Last().Outcome==Result.UnauthorizedUse && a.Quantity(10,"strips")==2,
        "unauthorized use can happen");
    var (damaged,b) = Start(Workshop(damage:true));
    damaged.AdvanceToSecond(600);
    Check(b.Worked(1)==200 && b.Quantity(10,"strips")==0 && b.Quantity(10,"loose")==1 &&
        b.Receipts.Last().Outcome==Result.Blocked, "lost condition interrupts the remaining interval");
}
foreach (var trust in new[]{false,true})
{
    var (w,a) = Start(Workshop(trust:trust));
    w.AdvanceToSecond(360);
    Check(w.Ask(8,2,1,10,"竹筛","试筛") && w.Ask(8,2,1,10,"竹筛","试筛") &&
        !w.Ask(8,2,1,10,"竹筛","穿篾") && !w.Ask(9,1,2,10,"竹筛","试筛"), "player only, once");
    w.AdvanceToSecond(361);
    Check(!a.Spoken.Single().Complete && a.Witness(1).Last()=="竹筛，" && a.Witness(3).Count==0, "first fragment");
    w.AdvanceToSecond(366);
    Check(a.Spoken.Count==2 && a.Spoken.Last().Kind==(trust ? Saying.Accept : Saying.Refuse)
        && a.Kept.Count==0 && a.Receipts.Last().Outcome==Result.Interrupted, "own reply breaks work");
    w.AdvanceToSecond(603);
    Check(a.Worked(1)==600 && a.Kept.Count==(trust ? 1 : 0) && a.Quantity(10,"loss")==0,
        "refusal and real achievement stay distinct");
}
{
    var (w,a) = Start(Workshop());
    Check(w.Ask(1,2,1,10,"竹筛","试筛"),"begin");
    w.AdvanceToSecond(1);
    Check(w.Withdraw(1,2),"stop unsaid words");
    w.AdvanceToSecond(15);
    Check(!a.Spoken.Single().Complete && a.Spoken.Single().Parts.Count==1, "no retroactive reply");
    var (other,b) = Start(Workshop(masked:true));
    other.Ask(1,2,1,10,"竹筛","试筛");
    other.AdvanceToSecond(15);
    Check(b.Spoken.Single().Complete && !b.Witness(1).Contains("试筛，"),"missed middle, no reply");
}

// One participant cannot make a third hand or assume that somebody else
// has conceded the use of a shared space.
foreach (bool reverse in new[]{false,true})
{
    var t = new TownOpening();
    t.Put(12,1,"open",0);
    var enter = new Operation(5,"push",5).Change(12,"open",1);
    t.Define(enter,1);
    foreach (int id in reverse ? new[]{9,4} : new[]{4,9})
    {
        var p = new Background(id,"walker");
        p.Care("pass");
        p.Experienced("pass","open",1);
        p.ExpectTime(0,10);
        p.Learned(enter);
        t.Add(p,"person:"+id,1);
        t.Look(0,id,12);
    }
    var (w,a)=Start(t);
    w.AdvanceToSecond(10);
    Check(a.Quantity(12,"open")==0 && a.Worked(4)==5 && a.Worked(9)==5 &&
        a.Receipts.Count==2 && a.Receipts.All(r=>r.Outcome==Result.Contested), "symmetric failed attempts");
}
foreach (bool grant in new[]{true,false})
{
    var t = new TownOpening();
    var p = new Background(9,"clerk");
    p.Care("valid");
    p.Experienced("valid","attested",1);
    p.ExpectTime(0,10);
    var issue = new Operation(2,"sign",6).Change(9,"attested",1);
    p.Learned(issue);
    t.Add(p,"person:clerk",1);
    t.Put(9,1,"attested",0);
    t.Define(issue,1,Authority.Issue);
    t.Allow(9,2,0,grant ? 7 : 6);
    t.Look(0,9,9);
    var (w,a)=Start(t);
    w.AdvanceToSecond(6);
    Check(a.Worked(9)==6 && a.Quantity(9,"attested")==(grant?1:0) &&
        a.Proposals.Single().Intent.Step.Id==2,"withdrawal at effect time cannot rewrite intention");
}
{
    var t=new TownOpening();
    var p=new Background(7,"weaver");
    var basket=new Provision(7,1,"meal",2,1);
    basket.Need(1,40,2);
    basket.Claim(9,1);
    p.DependOn(50,basket,"feed");
    p.Care("feed");
    p.ExpectTime(0,40);
    var grind=new Operation(1,"grind",10).Change(50,"grain",-1).Change(50,"meal",1);
    p.Learned(grind);
    t.Add(p,"person:weaver",1);
    t.Put(50,1,"meal",2);
    t.Put(50,1,"grain",3);
    t.Look(0,7,50);
    t.Define(grind,1);
    var (w,a)=Start(t);
    w.AdvanceToSecond(40);
    Check(a.Worked(7)==10 && a.Quantity(50,"grain")==2 && a.Quantity(50,"meal")==3 &&
        a.Proposals.First().Intent.Concerns.Single().Target==3,"anticipated need did not spend a receivable");
}
foreach(bool exhausted in new[]{false,true})
{
    var t = new TownOpening();
    var p = new Background(1,"patient");
    p.Care("relief");
    p.Experienced("relief","thirst",0);
    p.ExpectTime(0,60);
    var fetch = new Operation(1,"draw",4).Change(8,"well",-1).Change(7,"cup",1);
    var drink = new Operation(2,"drink",4).Change(7,"cup",-1).Change(7,"thirst",-1);
    p.Learned(fetch);
    p.Learned(drink);
    t.Add(p,"person:patient",1,body:new Body(exhausted ? 6 : 10,15,5,2,10,2,1,1));
    t.Put(8,1,"well",2);
    t.Put(7,1,"cup",0);
    t.Put(7,1,"thirst",1);
    t.Look(0,1,7);
    t.Look(0,1,8);
    t.Define(fetch,1);
    t.Define(drink,1,drinker:1,intake:1);
    var (w,a)=Start(t);
    w.AdvanceToSecond(4);
    Check(a.Quantity(7,"cup")==1 && a.Quantity(7,"thirst")==1,"fetched but not consumed");
    w.AdvanceToSecond(8);
    Check(a.Quantity(7,"thirst")==(exhausted?1:0) && a.Worked(1)==(exhausted?4:8) &&
        a.Condition(1).Reserve==(exhausted?4:8),"only actual intake restores reserve");
}
Console.WriteLine($"PASS {passed} checks including World clock and dialogue");
