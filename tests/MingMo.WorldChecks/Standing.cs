using MingMo.Core;
using MingMo.Core.Continuity;

internal static partial class WorldChecks
{
    private static void Standing()
    {
        var options=WholeWorld.Prepare(new WorldOptions{StartYear=1627});
        var w=New(options);
        var opening=Geography.Create(options);
        foreach(long at in new long[]{0,DayLength,DayLength+15*3600+87,30*DayLength,32*DayLength+5})
        {
            w.AdvanceToSecond(at);
            var h=w.StateHash();
            var state=w.State;
            var snapshot=w.ReadWorldTime().Rows;
            int Count(string prefix)=>snapshot.Keys.Count(k=>k.StartsWith(prefix,StringComparison.Ordinal));
            Check(opening.Regions.Count>0 && Count("stock/")==opening.Regions.Count &&
                  Count("society/")==opening.Regions.Count && Count("asset/")==state.Assets.Count &&
                  state.Assets.Count==4*opening.Regions.Count,"missing stocks, social register or assets");
            Check(Count("balance/")==opening.PrivateHolders.Count,"private accounts missing");
            foreach(var id in opening.Regions.Keys)
            {
                var s=snapshot["stock/"+id];
                var a=state.Accounts[id];
                Check(s.N("snapshot_at")==at && s.N("grain")==a.Grain && s.N("silver")==a.Silver &&
                    s.N("food_consumed")==a.Consumed && s.N("food_equivalent_produced")==a.Produced,"stocks changed between cuts");
                foreach(var raw in a.SectorStock)Check(s.N("raw/"+raw.Key)==raw.Value,"raw balance mismatch");
                Check(snapshot["society/"+id].N("snapshot_at")==at/DayLength*DayLength,"census reads ahead");
                if(state.Month>0)
                    Check(snapshot["district_office/"+id].N("snapshot_at")==state.Month*30L*DayLength,"public cut reads ahead");
            }
            foreach(var entry in state.Assets)
            {
                var asset=snapshot["asset/"+entry.Key];
                Check(asset.N("snapshot_at")==at && asset.N("usable_capacity")==entry.Value.UsableCapacity &&
                    asset.N("damaged")==entry.Value.Damaged,"asset mismatch");
            }
            foreach(var row in snapshot.Values){row.Numbers.Clear();row.Text.Clear();row.Refs.Clear();}
            Check(h==w.StateHash() && w.ReadWorldTime().Rows["clock"].N("now")==at,"inspection mutated the world");
        }
    }
}
