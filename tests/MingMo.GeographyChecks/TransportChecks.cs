using MingMo.Core;
using MingMo.Core.Continuity;
using MingMo.Core.Spatial;
using System.Text.Json;

internal static class TransportChecks
{
    private static void Check(bool condition, string error)
    {
        if (!condition) throw new InvalidOperationException(error);
    }

    private static string Render(DomainState view) =>
        JsonSerializer.Serialize(view.Rows, new JsonSerializerOptions { IncludeFields = true });

    internal static void Run()
    {
        // No private files are needed to exercise the public rejection path.
        foreach (int length in new[] { 0, 2709506 })
        {
            try
            {
                _ = new HistoricalTransport(new byte[length]);
                throw new InvalidOperationException("Accepted an unverified transport index");
            }
            catch (InvalidDataException) { }
        }
        var options = WholeWorld.Prepare(new WorldOptions { StartYear = 1627 });
        const string link = "road:suzhou:wuxi";
        options.Parameters.Add("v5/linkstop/geo", new Record {
            Text = { ["segment"] = link }, Numbers = { ["from"] = 100, ["until"] = 150 }
        });
        var world = Game.OpenNew(options, Game.WorldBaseline);
        string before = world.Save();
        var expected = new[] {
            ("苏州府", "suzhou", 6, 2, 3, 2, 3), ("松江府", "songjiang", 3, 1, 3, 0, 3),
            ("通州", "tongzhou", 4, 0, 0, 6, 0), ("南京/蘇州府/吳江", "wujiang", 4, 4, 0, 0, 0)
        };
        foreach (var (query, site, links, sides, entry, transit, exit) in expected)
        {
            var rows = world.ReadAdministrativeTransport(query).Rows;
            var header = rows["transport"];
            var ids = rows["site/" + site].Refs;
            Check(header.S("evidence") == "synthetic_atlas" && header.S("access") == "observer_only"
                  && header.S("atlas_sha256").Length == 64 && header.N("sites") == 1, query);
            Check(ids.Count == links && header.N("adjacent_segments") == links &&
                  ids.Count(id => rows[id].Refs.Count == 0) == sides, "lost side link " + site);
            var visits = rows.Where(x => x.Key.StartsWith("visit/", StringComparison.Ordinal)).Select(x => x.Value).ToList();
            Check(visits.Count == entry + transit + exit && header.N("visits") == visits.Count &&
                  header.N("directed_itineraries") == visits.Count &&
                  visits.Count(v => v.S("role") == "entry") == entry &&
                  visits.Count(v => v.S("role") == "transit") == transit &&
                  visits.Count(v => v.S("role") == "exit") == exit, "wrong role " + site);
            foreach (var visit in visits)
            {
                var steps = rows[visit.S("edge")].Refs;
                int i = (int)visit.N("position");
                Check(visit.S("site") == "site/" + site && steps.All(rows.ContainsKey) &&
                      (i == 0 ? visit.S("incoming") == "" : visit.S("incoming") == steps[i-1] && ids.Contains(steps[i-1])) &&
                      (i == steps.Count ? visit.S("outgoing") == "" : visit.S("outgoing") == steps[i] && ids.Contains(steps[i])),
                      "broken visit " + site);
            }
            Check(!rows.Values.Any(r => r.Numbers.ContainsKey("booked_at_close") ||
                  r.Numbers.ContainsKey("people") || r.Numbers.ContainsKey("free_at_close")), "exposed bookings or holders");
        }
        var two = world.ReadAdministrativeTransport("通州").Rows;
        Check(two["administration"].N("matches") == 2 && two["admin/mingshi.dili.40.0238"].S("atlas_site") == ""
              && two["admin/mingshi.dili.40.0009"].S("atlas_site") == "site/tongzhou", "merged Tongzhous");
        foreach (string term in new[] { "南京/揚州府/通州", "新店", "level:省级" })
        {
            var rows = world.ReadAdministrativeTransport(term).Rows;
            Check(rows["transport"].N("sites") == 0 && rows.Count == rows["administration"].N("matches") + 2,
                  "inferred an atlas connection for " + term);
        }
        Check(world.Save() == before, "observer changed the opening");
        world.AdvanceToSecond(100);
        string saved = world.Save();
        var cut = world.ReadAdministrativeTransport("苏州府");
        string snapshot = Render(cut);
        Check(cut.Rows["transport"].N("as_of") == 100 && cut.Rows["segment/" + link].N("closed") == 1
              && cut.Rows["segment/canal:suzhou:wuxi"].N("closed") == 0
              && cut.Rows["edge/suzhou>nanjing"].N("disrupted") == 1 &&
              cut.Rows["edge/nanjing>suzhou"].N("disrupted") == 1, "parallel modes or direction collapsed");
        cut.Rows["site/suzhou"].Refs.Clear();
        cut.Rows["edge/suzhou>nanjing"].Refs.Clear();
        cut.Rows["segment/" + link].Numbers.Clear();
        Check(saved == world.Save() && Render(world.ReadAdministrativeTransport("苏州府")) == snapshot &&
              Render(Game.Restore(saved).ReadAdministrativeTransport("苏州府")) == snapshot, "cut or restore drift");
        world.AdvanceToSecond(150);
        Check(world.ReadAdministrativeTransport("苏州府").Rows["segment/" + link].N("closed") == 0,
              "stale closure");
        Console.WriteLine("PASS administrative transport, mentions, parallel modes, transit, side links, live cut and restore");
    }
}
