using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string CorridorWindowPrefix = "corridor_closure/";
        private readonly List<(string Key,long First,long Last,string[] Edges)> corridorWindows =
            new List<(string,long,long,string[])>();

        // The saved options define one inclusive interval per physical corridor.
        // Directions without a common corridor identifier are separate resources.
        private void ReadCorridorWindows()
        {
            foreach (var entry in options.Parameters.Where(p => p.Key.StartsWith(CorridorWindowPrefix,StringComparison.Ordinal)))
            {
                string corridor = entry.Key.Substring(CorridorWindowPrefix.Length);
                var edge = opening.Routes.FirstOrDefault(p =>
                    (string.IsNullOrEmpty(p.Value.Corridor) ? p.Key : p.Value.Corridor) == corridor);
                var window = entry.Value;
                if (edge.Key == null || window == null || window.Numbers.Count != 2 ||
                    !window.Numbers.TryGetValue("first_month",out var first) ||
                    !window.Numbers.TryGetValue("last_month",out var last) ||
                    first < 1 || last < first || last > int.MaxValue / 30)
                    throw new ArgumentException("Invalid corridor or monthly closure interval: "+entry.Key);
                corridorWindows.Add((entry.Key,first,last,corridorEdges[edge.Key]));
            }
        }

        private void SelectCorridorAccess(int month)
        {
            if (corridorWindows.Count == 0) return;
            var current = new HashSet<string>(options.BlockedRoutes,StringComparer.Ordinal);
            foreach (var window in corridorWindows)
                if (window.First <= month && month <= window.Last)
                    current.UnionWith(window.Edges);
            if (blocked.SetEquals(current)) return;
            blocked.Clear();
            blocked.UnionWith(current);
            administrativeTravel.Clear();
        }

        private void ProjectCorridorAccess(WorldOptions local)
        {
            if (corridorWindows.Count == 0) return;
            if(atlas==null)local.BlockedRoutes = blocked.OrderBy(id => id,StringComparer.Ordinal).ToList();
            foreach (var window in corridorWindows) local.Parameters.Remove(window.Key);
        }
    }
}
