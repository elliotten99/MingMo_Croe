using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core.People.Agency
{
    // Groups are local observations. A latent defect is not information the
    // planner can exploit. After a failed trial this observer separates that item.
    public sealed class ToolGroup
    {
        public string Property { get; }
        public string Permission { get; }
        public bool Occupied { get; }
        public int UsesLeft { get; }
        public bool KnownBroken { get; }
        public bool Available { get; }
        public int Count { get; }
        internal long Capacity => (long)Count * UsesLeft;

        internal ToolGroup(string property, string permission, bool occupied, int usesLeft,
            bool broken, bool permitted, int count)
        {
            Property = property;
            Permission = permission;
            Occupied = occupied;
            UsesLeft = usesLeft;
            KnownBroken = broken;
            Available = permitted && !occupied && !broken && usesLeft > 0;
            Count = count;
        }
    }

    public sealed partial class PracticeWorld
    {
        private sealed class Item
        {
            internal string Id, Property, Permission;
            internal bool Sound, Occupied;
            internal int UsesLeft;
            internal readonly HashSet<Practice> Discovered = new HashSet<Practice>();
        }

        private readonly Dictionary<string, Item> tools = new Dictionary<string, Item>();

        // Legacy single-object sites replace the item named after its property.
        public void Tool(string property, bool sound = true, bool singleUse = false) =>
            Put(property, property, usesLeft: singleUse ? 1 : int.MaxValue, sound: sound);

        public void RemoveTool(string property) => tools.Remove(property);

        public void Put(string id, string property, string permission = "", bool occupied = false,
            int usesLeft = int.MaxValue, bool sound = true)
        {
            Practice.RequireName(id);
            Practice.RequireName(property);
            if (permission != "") Practice.RequireName(permission);
            if (usesLeft < 0) throw new ArgumentOutOfRangeException(nameof(usesLeft));
            tools[id] = new Item
            {
                Id = id, Property = property, Permission = permission, Occupied = occupied,
                UsesLeft = usesLeft, Sound = sound
            };
        }

        public void Occupy(string id, bool occupied) => tools[id].Occupied = occupied;
        public int Remaining(string id) => tools[id].UsesLeft;

        public IReadOnlyList<ToolGroup> Groups(Practice actor, string property)
        {
            if (actor.Place != Place) return Array.Empty<ToolGroup>();
            return tools.Values.Where(i => i.Property == property)
                .GroupBy(i => (i.Permission, i.Occupied, i.UsesLeft, Broken: i.Discovered.Contains(actor)))
                .Select(g => new ToolGroup(property, g.Key.Permission, g.Key.Occupied, g.Key.UsesLeft,
                    g.Key.Broken, actor.Allowed(g.Key.Permission), g.Count())).ToArray();
        }

        internal ToolGroup Unambiguous(Practice actor, string property)
        {
            var options = Groups(actor, property).Where(g => g.Available).Take(2).ToArray();
            return options.Length == 1 ? options[0] : null;
        }

        // Physical identity is needed only now. Stable allocation within one
        // interchangeable group never resolves a choice between methods or rights.
        private Item Bind(Practice actor, ToolGroup group) =>
            tools.Values.Where(i => i.Property == group.Property && i.Permission == group.Permission &&
                i.UsesLeft == group.UsesLeft && !i.Occupied && !i.Discovered.Contains(actor) &&
                actor.Allowed(i.Permission)).OrderBy(i => i.Id, StringComparer.Ordinal).FirstOrDefault();
    }
}
