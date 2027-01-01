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
        void CheckClose(int day)
        {
            world.AdvanceTo(day);
            var state=world.State;
            var batch=state.Batches[day/30];
            MarketChecks.Ledger(state,batch,"district_dispatch",batch.PostedFlows);
            MarketChecks.Ledger(state,batch,"district_intake",batch.SettledFlows);
        }
        foreach(int day in new[] { 60, 90, 120 }) CheckClose(day);
        world.AdvanceTo(143);
        world=Game.Restore(world.Save());
        RationChecks.Run(world,options,145);
        CheckClose(150);
    },
    ["route"]=RouteChecks.Run
};
foreach (var name in args.Length==0 ? checks.Keys.ToArray() : args) checks[name]();
