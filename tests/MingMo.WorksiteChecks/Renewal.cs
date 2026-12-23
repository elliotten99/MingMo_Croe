using MingMo.Core;
using MingMo.Core.Continuity;

internal static partial class Program
{
    static void Renewal()
    {
        var options = new WorldOptions { StartYear = 1627, Shock = false };
        var opening = Geography.Create(Game.PrepareNewOptions(options, Game.WorldBaseline));
        var world = Game.OpenNew(options, Game.WorldBaseline);
        int audited = 0, longer = 0, surplus = 0;
        foreach (int day in new[] { 1, 121, 179, 211, 269, 291, 335 })
        {
            world.AdvanceTo(day);
            var rows = world.ReadWorldDay().Rows;
            foreach (var (id,r) in opening.Regions)
            {
                var row = rows["local/" + id];
                long last = r.HarvestMonths.Where(m => 30*m < day).DefaultIfEmpty().Max()*30;
                Check(row.N("prod_last_cut")==last, $"missing actual harvest history {day}/{id}");
                if (!row.Numbers.ContainsKey("prod_crop_required_seconds")) continue;
                long cut = row.N("harvest_cut"), next = row.N("prod_next_cut");
                Check(next>cut && next%30==0, "crop plan lacks following physical cut");
                long daily = row.N("opened_people") * r.NeedPerMonth;
                long need = (daily*(next-day)+row.N("meal_carry"))/(30*r.People)-row.N("harvest_need");
                long supply = row.N("grain_after_ration")+row.N("garden_after_ration")+row.N("relief_after_ration");
                long gap = Math.Max(0,need-Math.Max(0,supply-row.N("harvest_need")));
                Check(row.N("prod_bridge_need")==need && row.N("prod_grain_gap")==gap,
                    $"following crop was planned from a sales floor or unposted supply {day}/{id}");
                long reserve = (daily*Math.Min((next-cut)/30,r.SaleReserveMonths)+r.People-1)/r.People;
                long free = Math.Max(0,supply-row.N("harvest_need"));
                Check(row.N("prod_protected_gap")==Math.Max(0,Math.Min(need,reserve)-free) &&
                    row.N("prod_protected_gap")<=gap, "last yield raised protected demand "+id);
                if (last>0 && row.N("prod_last_yield")>reserve && free>0) surplus++;
                if (next-cut > 30*r.SaleReserveMonths && gap > 0) longer++;
                audited++;
            }
        }
        Check(audited > 0 && longer > 0 && surplus > 0, "no extended production deadline");
        Console.WriteLine($"PASS crop windows {audited} extended deficits {longer}");
    }
}
