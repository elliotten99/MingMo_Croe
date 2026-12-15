using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core.Continuity
{
    public enum ClothTier { Input, Coarse, Fine }

    public sealed class ClothItem
    {
        public string Id { get; }
        public ClothTier Tier { get; }
        public string LegacyKey { get; }
        public string BaseItem { get; }
        public string Region { get; }
        public string Locality { get; }
        public string SourceId { get; }
        public int Bulk { get; }

        public ClothItem(string id, ClothTier tier, string legacyKey = null, string baseItem = null,
            string region = null, string locality = null, string sourceId = null, int bulk = 1)
        {
            if (string.IsNullOrEmpty(id) || id[0] < 'a' || id[0] > 'z' ||
                id.Any(c => !(c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || c == '_')) ||
                !Enum.IsDefined(typeof(ClothTier), tier) || bulk < 1)
                throw new ArgumentException("Invalid cloth item: " + id);
            Id = id;
            Tier = tier;
            LegacyKey = legacyKey;
            BaseItem = baseItem;
            Region = region;
            Locality = locality;
            SourceId = sourceId;
            Bulk = bulk;
        }
    }

    /// <summary>Typed synthetic textile catalog. Only generics can receive
    /// a legacy import. A consumption ladder may include several grades.</summary>
    public static class ClothCatalog
    {
        // Compatibility fixture only. A regional catalog lists possible
        // variants, never an opening entitlement or a history of production.
        public static IReadOnlyList<ClothItem> Initial { get; } = ForSites(new[] { "songjiang" });

        public static IReadOnlyList<ClothItem> ForSites(IEnumerable<string> regions)
        {
            var items = new List<ClothItem>
            {
                new ClothItem("fiber", ClothTier.Input, "fiber"),
                new ClothItem("yarn", ClothTier.Input, "yarn"),
                new ClothItem("cloth_coarse", ClothTier.Coarse, "cloth"),
                new ClothItem("cloth_fine", ClothTier.Fine),
            };
            foreach (string region in regions.OrderBy(id => id,StringComparer.Ordinal))
                items.Add(new ClothItem(region + "_fine_cloth", ClothTier.Fine, null, "cloth_fine", region, "synthetic_probe"));
            return items.AsReadOnly();
        }

        public static void Validate(IEnumerable<ClothItem> items, int maxItems, int maxVariants,
            bool historical, IEnumerable<string> consumers = null, IEnumerable<string> regions = null,
            IEnumerable<string> verifiedSources = null)
        {
            var table = items.ToDictionary(i => i.Id, StringComparer.Ordinal);
            if (table.Count > maxItems || table.Values.Count(i => i.BaseItem != null) > maxVariants)
                throw new ArgumentException("Textile catalog exceeds item or variant limit");
            var sites = new HashSet<string>(regions ?? Initial.Where(i => i.BaseItem != null).Select(i => i.Region), StringComparer.Ordinal);
            var evidence = new HashSet<string>(verifiedSources ?? Array.Empty<string>(), StringComparer.Ordinal);
            var legacy = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in table.Values)
            {
                if ((historical || row.SourceId != null) &&
                    (string.IsNullOrWhiteSpace(row.SourceId) || !evidence.Contains(row.SourceId)))
                    throw new ArgumentException("Unbound source for " + row.Id);
                if (row.LegacyKey != null && (!legacy.Add(row.LegacyKey) || row.BaseItem != null ||
                    !(row.LegacyKey == "fiber" && row.Id == "fiber" && row.Tier == ClothTier.Input ||
                      row.LegacyKey == "yarn" && row.Id == "yarn" && row.Tier == ClothTier.Input ||
                      row.LegacyKey == "cloth" && row.Tier == ClothTier.Coarse)))
                    throw new ArgumentException("Invalid legacy import for " + row.Id);
                if (row.BaseItem != null && (row.Tier == ClothTier.Input ||
                    !table.TryGetValue(row.BaseItem, out var parent) || parent.BaseItem != null ||
                    parent.Tier != row.Tier || !sites.Contains(row.Region) || string.IsNullOrWhiteSpace(row.Locality)))
                    throw new ArgumentException("Invalid variant or production site for " + row.Id);
            }
            if (legacy.Count != 3) throw new ArgumentException("Missing legacy import key");
            foreach (var tier in new[] { ClothTier.Coarse, ClothTier.Fine })
                if (table.Values.Count(i => i.Tier == tier && i.BaseItem == null) != 1)
                    throw new ArgumentException("Expected one generic for " + tier);
            foreach (var id in consumers ?? Array.Empty<string>())
                if (!table.TryGetValue(id, out var item) || item.Tier == ClothTier.Input)
                    throw new ArgumentException("Invalid consumer substitution: " + id);
        }
    }
}
