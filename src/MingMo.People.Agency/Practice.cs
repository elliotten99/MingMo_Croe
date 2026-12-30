using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core.People.Agency
{
    public sealed class Concern
    {
        internal Concern(string trigger, string purpose, Practice undertakenBy = null)
        {
            UndertakenBy = undertakenBy;
            Trigger = trigger;
            Purpose = purpose;
        }

        internal Practice UndertakenBy { get; }
        public string Trigger { get; }
        public string Purpose { get; }
    }

    internal sealed class Technique
    {
        internal readonly string Method, Requires, Produces, Property, Permission;
        internal readonly int Minutes;

        internal Technique(string method, string requires, string produces, string property,
            int minutes, string permission)
        {
            Method = method;
            Requires = requires;
            Produces = produces;
            Property = property;
            Minutes = minutes;
            Permission = permission;
        }
    }

    // Only the first step is an intent. The remaining time is a forecast, not a reservation.
    public sealed class WorkPlan
    {
        internal readonly Practice Actor;
        internal readonly PracticeWorld Site;
        internal readonly Concern Need;
        internal readonly Technique Step;
        internal readonly string TriggerSource, InputSource;
        internal bool Tried;

        internal WorkPlan(Practice actor, PracticeWorld site, Concern need, Technique step,
            int minutes, bool usedPreference)
        {
            Actor = actor;
            Site = site;
            Need = need;
            TriggerSource = site.Source(need.Trigger);
            InputSource = site.Source(step.Requires);
            Step = step;
            Minutes = minutes;
            UsedPreference = usedPreference;
        }

        public string Method => Step.Method;
        public int StepMinutes => Step.Minutes;
        public int Minutes { get; }
        public bool UsedPreference { get; }
    }

    public sealed class WorkResult
    {
        internal WorkResult(WorkPlan plan, bool attempted, bool success, bool complete)
        {
            Method = plan.Method;
            Minutes = attempted ? plan.StepMinutes : 0;
            Success = success;
            Complete = complete;
        }

        public string Method { get; }
        public int Minutes { get; }
        public bool Success { get; }
        public bool Complete { get; }
    }

    public sealed class Practice
    {
        private readonly List<Concern> cares = new List<Concern>();
        private readonly Dictionary<string, Technique> methods = new Dictionary<string, Technique>();
        private readonly HashSet<string> permissions = new HashSet<string>();

        public Practice(string person)
        {
            RequireName(person);
            Person = person;
        }

        public string Person { get; }
        public string Place { get; set; }

        internal static void RequireName(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("Missing identifier");
        }

        public void Care(string trigger, string purpose)
        {
            RequireName(trigger);
            RequireName(purpose);
            if (!cares.Any(c => c.Trigger == trigger && c.Purpose == purpose))
                cares.Add(new Concern(trigger, purpose));
        }

        public void Learn(string method, string requires, string produces, string property,
            int minutes, string permission = "")
        {
            RequireName(method);
            RequireName(requires);
            RequireName(produces);
            RequireName(property);
            if (minutes <= 0) throw new ArgumentOutOfRangeException(nameof(minutes));
            if (permission != "") RequireName(permission);
            methods[method] = new Technique(method, requires, produces, property, minutes, permission);
        }

        public void Permit(string permission) => permissions.Add(permission);
        public void Revoke(string permission) => permissions.Remove(permission);

        internal bool CanUse(PracticeWorld world, Technique step) =>
            Place == world.Place && methods[step.Method] == step &&
            (step.Permission == "" || permissions.Contains(step.Permission)) &&
            world.VisibleTo(this, step.Property);

        // This obligation stays with the caller for the life of the agreement.
        // Accepting it does not permanently add a new personal concern.
        internal Concern Undertake(string trigger, string purpose)
        {
            RequireName(trigger);
            RequireName(purpose);
            return new Concern(trigger, purpose, this);
        }

        internal bool Open(PracticeWorld world, Concern need) =>
            Place == world.Place && (cares.Contains(need) || need?.UndertakenBy == this) &&
            world.Has(need.Trigger) && !world.Has(need.Purpose);

        public IReadOnlyList<Concern> Notice(PracticeWorld world) =>
            cares.Where(c => Open(world, c)).ToArray();

        public WorkPlan Plan(PracticeWorld world, Concern concern, string preferred = "", string continuation = "")
        {
            if (!Open(world, concern)) return null;
            var known = methods.Values.Where(step => CanUse(world, step)).ToArray();
            var pending = new HashSet<string>();
            var consumed = new HashSet<string>();

            // Trace useful effects back to present conditions. A missing intermediate
            // can be produced on site, but a circular explanation cannot start work.
            IEnumerable<(Technique step, int minutes)> Routes(string effect, int later)
            {
                if (!pending.Add(effect)) yield break;
                foreach (var step in known)
                {
                    if (step.Produces != effect || step.Minutes > int.MaxValue - later) continue;
                    bool single = world.SingleUse(step.Property);
                    if (single && !consumed.Add(step.Property)) continue;
                    int total = later + step.Minutes;
                    if (world.Has(step.Requires)) yield return (step, total);
                    else
                        foreach (var route in Routes(step.Requires, total)) yield return route;
                    if (single) consumed.Remove(step.Property);
                }
                pending.Remove(effect);
            }

            // Neither enumeration order nor route length decides between alternatives.
            var routes = Routes(concern.Purpose, 0).ToArray();
            // Prefer a continuation only when it consumes this person's actual
            // intermediate result, still present and usable in a complete route.
            if (continuation.Length > 0)
            {
                var connected = routes.Where(r => world.Source(r.step.Requires) == continuation).ToArray();
                if (connected.Length > 0) routes = connected;
            }
            bool choice = routes.Length > 1;
            if (choice) routes = routes.Where(r => r.step.Method == preferred).ToArray();
            if (routes.Length != 1) return null;
            return new WorkPlan(this, world, concern, routes[0].step, routes[0].minutes, choice);
        }
    }

    // Local physical fixture for offline practice. Hidden defects are learned only by
    // the person who actually tried the item. Replacing it creates fresh evidence.
    public sealed class PracticeWorld
    {
        private sealed class Item
        {
            internal bool Sound, SingleUse;
            internal readonly HashSet<Practice> Discovered = new HashSet<Practice>();
        }

        private readonly Dictionary<string, Item> tools = new Dictionary<string, Item>();
        private static long nextSite;
        private readonly long siteId = System.Threading.Interlocked.Increment(ref nextSite);
        private long nextObservation;
        private readonly Dictionary<string, string> facts = new Dictionary<string, string>();

        public PracticeWorld(string place, params string[] facts)
        {
            Practice.RequireName(place);
            Place = place;
            foreach (var fact in facts) Set(fact, true);
        }

        public string Place { get; }
        public bool Has(string fact) => facts.ContainsKey(fact);
        public string Source(string trigger) => facts.TryGetValue(trigger, out var id) ? id : "";

        public void Set(string fact, bool present, string source = null)
        {
            Practice.RequireName(fact);
            if (!present) facts.Remove(fact);
            else if (!Has(fact))
            {
                if (source != null) Practice.RequireName(source);
                facts.Add(fact, source ?? FormattableString.Invariant($"practice/{siteId}/{++nextObservation}"));
            }
        }

        public void Tool(string property, bool sound = true, bool singleUse = false)
        {
            Practice.RequireName(property);
            tools[property] = new Item { Sound = sound, SingleUse = singleUse };
        }

        public void RemoveTool(string property) => tools.Remove(property);
        internal bool SingleUse(string property) => tools[property].SingleUse;
        internal bool VisibleTo(Practice actor, string property) =>
            tools.TryGetValue(property, out var item) && !item.Discovered.Contains(actor);

        public WorkResult Try(Practice person, WorkPlan plan)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            if (plan.Tried || plan.Actor != person || plan.Site != this)
                return new WorkResult(plan, false, false, false);

            plan.Tried = true;
            var step = plan.Step;
            if (!person.Open(this, plan.Need) || !person.CanUse(this, step) ||
                Source(plan.Need.Trigger) != plan.TriggerSource ||
                Source(step.Requires) != plan.InputSource || Has(step.Produces))
                return new WorkResult(plan, false, false, false);

            var item = tools[step.Property];
            if (item.SingleUse) tools.Remove(step.Property);
            if (!item.Sound)
            {
                item.Discovered.Add(person);
                return new WorkResult(plan, true, false, false);
            }
            Set(step.Produces, true);
            return new WorkResult(plan, true, true, Has(plan.Need.Purpose));
        }
    }
}
