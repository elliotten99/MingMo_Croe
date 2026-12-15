using MingMo.Core;

// A controlled dispatch, not a routing override. Shut only the competing
// first legs during the posting cut. The direct leg still observes its own
// closures and the carrier may still wait, refuse or run out of places.
internal static class DirectPost
{
    internal static void ExcludeDetours(Opening map, WorldOptions options, string from, string to, params int[] days)
    {
        if (!map.Routes.Values.Any(r => r.Origin==from && r.Destination==to))
            throw new ArgumentException("Missing direct postal corridor");
        foreach (var route in map.Routes.Values.Where(r => r.Origin==from && r.Destination!=to))
            foreach (int day in days)
            {
                long cut = checked(day * (long)World.SecondsPerDay);
                options.Parameters.Add($"v5/closure/post/{day}/{route.Id}",new Record {
                    Text={["corridor"]=route.Corridor},
                    Numbers={["from"]=cut-World.SecondsPerDay+1,["until"]=cut+1}
                });
            }
    }
}
