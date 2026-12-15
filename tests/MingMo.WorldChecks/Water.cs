using MingMo.Core;

internal static partial class WorldChecks
{
    private static void NaturalDay()
    {
        var world=New();
        long used=0,sent=0;
        var pending=new Dictionary<string,long>();
        for(int day=1;day<=61;day++)
        {
            world.AdvanceTo(day);
            var snapshot=world.State;
            var frame=snapshot.Domains["day_frame"];
            foreach(var id in snapshot.Jurisdictions.Keys)
            {
                var local=frame.Rows["local/"+id];
                Check(local.Numbers.ContainsKey("water_sent"),"missing physical delivery at "+day);
                Check(local.N("water_arrived")==pending.GetValueOrDefault(id),"early or missing water at "+day+"/"+id);
                pending[id]=local.N("water_sent");
                Check(local.N("water_used")+local.N("water_shortfall")==local.N("water_need"),"crop water budget");
                Check(local.N("water_released")==local.N("water_loss")+local.N("water_sent"),"canal loss");
                sent+=local.N("water_sent");
                used+=local.N("water_used");
            }
        }
        Check(sent>0 && used>0,"no real water demand");
    }
}
