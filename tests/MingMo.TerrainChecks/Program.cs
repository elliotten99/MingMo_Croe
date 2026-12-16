using MingMo.Core.Spatial;
using static MingMo.Core.Spatial.TerrainGrid;

static void Check(bool ok, string context)
{
    if (!ok) throw new Exception(context);
}

static void Reject(Action action)
{
    try { action(); }
    catch (ArgumentOutOfRangeException) { return; }
    throw new Exception("Invalid coordinates accepted");
}

foreach (var (lon, lat) in new[] { (9499999,1500000), (13500000,1500000),
    (9500000,1499999), (9500000,5000000), (int.MinValue,1500000), (9500000,int.MaxValue) })
{
    Reject(() => Read(lon,lat));
    Reject(() => Neighbors(lon,lat));
}

foreach (var (lon, lat, bp, low, high, mean) in new[] {
    (11640000,3990000,10000,11,108,51), (11775000,3900000,2967,1,47,13),
    (9700000,3200000,10000,3524,4860,4268), (13499999,4999999,10000,115,1661,543) })
{
    var row = Read(lon,lat);
    Check(row.N("land_bp") == bp && row.N("min_m") == low && row.N("max_m") == high
        && row.N("mean_m") == mean, row.S("cell"));
}
Check(Read(13000000,2000000).Numbers.Count == 1, "ocean");
Read(9500000,1500000).Text.Clear();
Check(Read(9500000,1500000).S("cell") == "q00000", "independent records");
Check(Neighbors(9525000,1525000).SequenceEqual(new[] {"q00162","q00321","q00160","q00001"}), "order");

var ids = new HashSet<string>();
for (int y = 0; y < 140; y++)
for (int x = 0; x < 160; x++)
{
    int lon = 9500000 + x * 25000, lat = 1500000 + y * 25000;
    var row = Read(lon,lat);
    string id = row.S("cell");
    Check(ids.Add(id) && Read(lon + 24999, lat + 24999).S("cell") == id, id);
    long bp = row.N("land_bp",-1);
    Check(bp >= 0 && bp <= 10000 && row.Numbers.Count == (bp == 0 ? 1 : 5), id);
    if (bp != 0)
        Check(row.N("min_m") <= row.N("mean_m") && row.N("mean_m") <= row.N("max_m")
            && row.N("relief_m") == row.N("max_m") - row.N("min_m"), id);
    var adjacent = Neighbors(lon,lat);
    Check(adjacent.Count == 4 - (x == 0 || x == 159 ? 1 : 0) - (y == 0 || y == 139 ? 1 : 0), id);
    if (x > 0) Check(adjacent.Contains(Read(lon - 1,lat).S("cell")), id);
    if (y > 0) Check(adjacent.Contains(Read(lon,lat - 1).S("cell")), id);
}
Console.WriteLine($"Verified {ids.Count} terrain cells");
