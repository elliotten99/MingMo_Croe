using MingMo.Core;

var checks = new Dictionary<string,Action> {
    ["openings"]=OpeningDistrictChecks.Run,
    ["periodic"]=PeriodicChecks.Run,
    ["checkpoint"]=CheckpointChecks.Run,
    ["dynamic"]=DynamicChecks.Run,
    ["market"]=MarketChecks.Run,
    ["ration"]=() => {
        var world=Game.OpenWorld(new WorldOptions { StartYear=1627 });
        var options=WorldSave.ReadOptions(world.Save());
        RationChecks.Run(world,options,32);
        world.AdvanceTo(143);
        RationChecks.Run(Game.Restore(world.Save()),options,145);
    },
    ["route"]=RouteChecks.Run
};
foreach (var name in args.Length==0 ? checks.Keys.ToArray() : args) checks[name]();
