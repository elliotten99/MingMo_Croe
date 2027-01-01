#if LEGACY
using MingMo.Core;
using static Check;

if (args.Length is <1 or >2 || SourceIdentity.Sha256!=Source) throw new Exception("Expected f4b80e8 Release");
Directory.SetCurrentDirectory(args[0]);

static void Capture(string name, World w)
{
    string saved=w.Save();
    var old=Game.Restore(saved,out var options);
    Require(old.StateHash()==w.StateHash() && old.Save()==saved, name+" legacy reload");
    File.WriteAllText(name+".sav",saved);
    File.WriteAllLines(name+".ref",new[]{old.StateHash(),old.DayPhaseToken(),Snapshot(old,options)});
    Console.WriteLine($"SOURCE {name} at {old.ElapsedSeconds}, {old.StateHash()}");
}

var options=Game.PrepareNewOptions(new WorldOptions{StartYear=1636},Game.WorldBaseline);
var historical=Game.Open(options);
historical.AdvanceTo(1);
Capture("1636",historical);
historical.CommitDayPhase(2,"P1",historical.DayPhaseToken());
Capture("1636-P1",historical);
historical.CommitDayPhase(2,"P2",historical.DayPhaseToken());
Capture("1636-P2",historical);
historical.AdvanceToSecond(2*86400+43217);
Capture("1636-open",historical);

var debt=Game.PrepareNewOptions(new WorldOptions{StartYear=1627},Game.WorldBaseline);
debt.Parameters["v5/debt/old"]=new Record{
  Text={["from"]="suzhou",["to"]="songjiang",["claim"]="old",["route"]="suzhou>songjiang"},
  Numbers={["due_day"]=1,["start_second"]=100,["silver"]=3}};
var obligation=Game.Open(debt);
obligation.AdvanceToSecond(3400);
Require(obligation.Conservation().N("old_debt_custody")==3,"native obligation");
Capture("obligation",obligation);

static IEnumerable<DomainRule> Rules()
{
            yield return new DomainRule("land","tenure/1",LandTenure.Initial,LandTenure.Plan) { ImplementationId=SourceIdentity.Sha256 };
            yield return new DomainRule("nonfarm","textiles/2",Nonfarm.Initial,Nonfarm.Plan) { ImplementationId=SourceIdentity.Sha256 };
            yield return new DomainRule("environment","environment/1",EnvironmentRules.Initial,EnvironmentRules.Plan) { ImplementationId=SourceIdentity.Sha256 };
            yield return new DomainRule("history","history/1",History.Initial,History.Plan) { ImplementationId=SourceIdentity.Sha256 };
            yield return new DomainRule("polities","polities/2",Polities.Initial,Polities.Plan) { ImplementationId=SourceIdentity.Sha256 };
            yield return new DomainRule("economy","economy/1",Economy.Initial,Economy.Plan) { ImplementationId=SourceIdentity.Sha256 };
            yield return new DomainRule("public","public/1",PublicWorks.Initial,PublicWorks.Plan) { ImplementationId=SourceIdentity.Sha256 };
}
// These are real, loadable custom worlds. In particular the replaced
// label deliberately matches the newer build, which must not accept it.
foreach (string sample in new[]{"label","rule","district","subpolicy"})
{
    var opt=Game.PrepareNewOptions(new WorldOptions{StartYear=1636},Game.WorldBaseline);
    var opening=Geography.Create(opt);
    var rules=Rules().ToArray();
    Require(opening.Polities["later_jin"].Label=="清","unexpected prior 1636");
    if(sample=="label") opening.Polities["later_jin"].Label="后金";
    if(sample=="rule") rules.Single(x=>x.Id=="economy").Version+="/custom";
    if(sample=="district" || sample=="subpolicy")
        opt.Parameters.Add(sample=="district" ? "v5/districts":"v5/districts/custom",new Record{Numbers={["enabled"]=1}});
    var w=new World(opening,opt,rules);
    w.AdvanceToSecond(4242);
    string saved=w.Save();
    Require(World.Load(saved,opening,opt,rules).StateHash()==w.StateHash(),sample+" custom reload");
    File.WriteAllText(sample+".sav",saved);
}
var world=Game.OpenWorld(new WorldOptions{StartYear=1627,Seed=0});
foreach (int t in new[]{2592000,2635217,10368000,10411217,12441599,12441600})
{
    // Optional cached cuts are still verified by the real prior assembly.
    if(args.Length==2 && t<=10411217)
        world=Game.Restore(File.ReadAllText(Path.Combine(args[1],"whole-"+t+".sav")));
    else world.AdvanceToSecond(t);
    Require(world.ElapsedSeconds==t,"wrong original cursor");
    Capture("whole-"+t,world);
    if(t==10411217)world=Game.Restore(world.Save());
}
#endif
