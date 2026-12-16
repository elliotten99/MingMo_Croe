using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace MingMo.Core.Continuity
{
    // World supplies one day's realized inflow, potential evaporation, gate limits
    // and crop demand. Held is protected stock within Water, never extra supply.
    public sealed class WaterSource
    {
        public string Id = "";
        public long Water, Held, Capacity, StorageCapacity, Recharge, Evaporation, PressureLoss;
    }

    public sealed class WaterField
    {
        public string Id = "";
        // Soil and SoilCapacity both exclude water currently locked as ice.
        public long Soil, SoilCapacity, Need, Evaporation;
        public long PressureLoss, Freeze, RootLimit = long.MaxValue;
    }

    public sealed class WaterRequest
    {
        // Exactly one destination. Amount is gross demand at the head gate.
        public string Id = "", Source = "", Field = "", Downstream = "";
        public bool Authorized;
        public long Amount, Priority, TravelDays = 1;
        // One daily capacity and fixed external loss per connection, even for
        // multiple claimants. RepairDay is the effective acceptance date, 0 if none.
        public long Capacity, Loss, RepairDay, RepairedCapacity, RepairedLoss;
    }

    public sealed class WaterDay
    {
        public SortedDictionary<string, Record> Sources { get; } = new SortedDictionary<string, Record>(StringComparer.Ordinal);
        public SortedDictionary<string, Record> Fields { get; } = new SortedDictionary<string, Record>(StringComparer.Ordinal);
        public SortedDictionary<string, Record> Requests { get; } = new SortedDictionary<string, Record>(StringComparer.Ordinal);
        public List<Record> Transit { get; } = new List<Record>();
        public WaterBudget Budget { get; } = new WaterBudget();
    }

    public static class DailyWater
    {
        public static WaterDay Plan(int day, IEnumerable<WaterSource> sources, IEnumerable<WaterField> fields,
            IEnumerable<WaterRequest> requests, IEnumerable<Record> transit)
        {
            Require(day > 0, "Invalid World day");
            var reaches = Ordered(sources, s => s.Id);
            var plots = Ordered(fields, f => f.Id);
            var draws = Ordered(requests, r => r.Id);
            var result = new WaterDay();
            var budget = result.Budget;
            checked
            {
                foreach (var s in reaches)
                {
                    Require(s.Water >= 0 && s.Water <= s.StorageCapacity && s.Held >= 0 &&
                        s.Capacity >= 0 && s.Recharge >= 0 && s.Evaporation >= 0 && s.PressureLoss >= 0, "Invalid basin quantities");
                    budget.OpeningWater += s.Water;
                    budget.Recharge += s.Recharge;
                    budget.Basins.Add(s.Id, new BasinWaterLedger
                    {
                        OpeningWater = s.Water, PotentialRecharge = s.Recharge, Recharge = s.Recharge
                    });
                }
                foreach (var f in plots)
                {
                    Require(f.Soil >= 0 && f.Soil <= f.SoilCapacity && f.Need >= 0 && f.Evaporation >= 0 &&
                        f.PressureLoss >= 0 && f.Freeze >= 0 && f.RootLimit >= 0,
                        "Invalid field quantities");
                    budget.OpeningWater += f.Soil;
                    budget.Regions.Add(f.Id, new SoilWaterLedger { OpeningSoil = f.Soil });
                }

                Receive(day, transit, result);
                foreach (var s in reaches)
                {
                    var b = budget.Basins[s.Id];
                    long available = s.Water + b.Incoming + s.Recharge;
                    b.PressureLoss = Math.Min(available, s.PressureLoss);
                    available -= b.PressureLoss;
                    budget.PressureLoss += b.PressureLoss;
                    b.Evaporation = Math.Min(available, s.Evaporation);
                    b.ClosingWater = available - b.Evaporation;
                    budget.Evaporation += b.Evaporation;
                    result.Sources.Add(s.Id, new Record { Numbers =
                    {
                        ["arrived"] = b.Incoming, ["held"] = Math.Min(s.Held, b.ClosingWater),
                        ["capacity"] = s.Capacity, ["released"] = 0
                    }});
                }

                Dispatch(day, draws, result);
                foreach (var s in reaches)
                {
                    var row = result.Sources[s.Id];
                    var b = budget.Basins[s.Id];
                    b.Spill = Math.Max(0, b.ClosingWater - s.StorageCapacity);
                    b.ClosingWater -= b.Spill;
                    budget.Spill += b.Spill;
                    budget.ClosingWater += b.ClosingWater;
                    row.Numbers["held"] = Math.Min(s.Held, b.ClosingWater);
                    row.Numbers["hold_shortfall"] = s.Held - row.N("held");
                    row.Numbers["water"] = b.ClosingWater;
                    row.Numbers["spill"] = b.Spill;
                    row.Numbers["loss"] = b.PressureLoss;
                }
                foreach (var f in plots)
                {
                    var soil = budget.Regions[f.Id];
                    // Opening soil evaporates first. Delivered water can satisfy
                    // today's need, then refill storage, then leave as runoff.
                    soil.Evaporation = Math.Min(f.Soil, f.Evaporation);
                    long available = f.Soil - soil.Evaporation + soil.Irrigation;
                    soil.PressureLoss = Math.Min(f.PressureLoss, available);
                    available -= soil.PressureLoss;
                    budget.PressureLoss += soil.PressureLoss;
                    soil.Frozen = Math.Min(f.Freeze, Math.Min(available, f.SoilCapacity));
                    soil.ClosingFrozen = soil.Frozen;
                    available -= soil.Frozen;
                    soil.CropUse = Math.Min(Math.Min(f.Need, f.RootLimit), available);
                    soil.ClosingSoil = Math.Min(f.SoilCapacity - soil.Frozen, available - soil.CropUse);
                    soil.Runoff = available - soil.CropUse - soil.ClosingSoil;
                    budget.Evaporation += soil.Evaporation;
                    budget.CropUse += soil.CropUse;
                    budget.Spill += soil.Runoff;
                    budget.ClosingWater += soil.ClosingSoil + soil.ClosingFrozen;
                    result.Fields.Add(f.Id, new Record { Numbers =
                    {
                        ["available"] = available,
                        ["arrived"] = soil.Irrigation, ["used"] = soil.CropUse, ["soil"] = soil.ClosingSoil,
                        ["need"] = f.Need, ["shortfall"] = f.Need - soil.CropUse, ["runoff"] = soil.Runoff
                    }});
                }
                budget.ClosingWater += result.Transit.Sum(t => t.N("amount"));
                if ((BigInteger)budget.OpeningWater + budget.Recharge != (BigInteger)budget.ClosingWater +
                    budget.Evaporation + budget.CropUse + budget.PressureLoss + budget.Spill)
                    throw new InvalidOperationException("Unbalanced daily water");
            }
            return result;
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new ArgumentException(message);
        }

        private static T[] Ordered<T>(IEnumerable<T> input, Func<T, string> id) where T : class
        {
            var items = input.ToArray();
            Require(items.All(x => x != null && !string.IsNullOrWhiteSpace(id(x))), "Missing water identity");
            var sorted = items.OrderBy(id, StringComparer.Ordinal).ToArray();
            for (int i = 1; i < sorted.Length; i++)
                Require(id(sorted[i - 1]) != id(sorted[i]), "Duplicate water identity");
            return sorted;
        }

        private static void ValidateRoute(WaterBudget budget, string source, string field, string downstream)
        {
            Require(budget.Basins.ContainsKey(source) &&
                (downstream == "" ? budget.Regions.ContainsKey(field)
                    : field == "" && downstream != source && budget.Basins.ContainsKey(downstream)),
                "Unknown or ambiguous water connection");
        }

        private static void Receive(int day, IEnumerable<Record> transit, WaterDay result)
        {
            var budget = result.Budget;
            var seen = new HashSet<(long, string)>();
            foreach (var flow in transit.OrderBy(t => t?.N("departed_day"))
                         .ThenBy(t => t?.S("request"), StringComparer.Ordinal))
            {
                Require(flow != null, "Missing pending flow");
                string field = flow.S("field"), downstream = flow.S("downstream");
                ValidateRoute(budget, flow.S("source"), field, downstream);
                long amount = flow.N("amount"), departed = flow.N("departed_day"), due = flow.N("due_day");
                Require(amount > 0 && departed > 0 && departed < day && due >= day && due <= int.MaxValue &&
                    !string.IsNullOrWhiteSpace(flow.S("request")) && seen.Add((departed, flow.S("request"))),
                    "Invalid, stale or duplicate pending flow");
                checked
                {
                    budget.OpeningWater += amount;
                    if (due > day) result.Transit.Add(EnvironmentRules.CloneRecord(flow));
                    else if (downstream != "") budget.Basins[downstream].Incoming += amount;
                    else budget.Regions[field].Irrigation += amount;
                }
            }
        }

        private sealed class Channel
        {
            public WaterRequest Terms;
            public long CapacityLeft, LossLeft;
        }

        private static void Dispatch(int day, WaterRequest[] requests, WaterDay result)
        {
            var channels = new Dictionary<(string, string, string), Channel>();
            // Senior grants first, then ordinal request ID. The input was sorted
            // before the stable priority sort, independent of caller enumeration.
            foreach (var r in requests.OrderByDescending(x => x.Priority))
            {
                ValidateRoute(result.Budget, r.Source, r.Field, r.Downstream);
                Require(r.Amount >= 0 && r.Capacity >= 0 && r.Loss >= 0 && r.RepairDay >= 0 &&
                    r.RepairedCapacity >= 0 && r.RepairedLoss >= 0 &&
                    r.TravelDays > 0 && r.TravelDays <= int.MaxValue - day, "Invalid water request");
                var key = (r.Source, r.Field, r.Downstream);
                bool repaired = r.RepairDay != 0 && r.RepairDay <= day;
                if (!channels.TryGetValue(key, out var channel))
                {
                    channel = new Channel { Terms = r, CapacityLeft = repaired ? r.RepairedCapacity : r.Capacity,
                        LossLeft = repaired ? r.RepairedLoss : r.Loss };
                    channels.Add(key, channel);
                }
                else
                {
                    var a = channel.Terms;
                    Require(a.Capacity == r.Capacity && a.Loss == r.Loss && a.TravelDays == r.TravelDays &&
                        a.RepairDay == r.RepairDay && a.RepairedCapacity == r.RepairedCapacity &&
                        a.RepairedLoss == r.RepairedLoss, "Conflicting terms on one water connection");
                }

                var b = result.Budget.Basins[r.Source];
                var source = result.Sources[r.Source];
                long stock = b.ClosingWater - source.N("held");
                long capacity = Math.Min(source.N("capacity") - source.N("released"), channel.CapacityLeft);
                long release = r.Authorized ? Math.Min(r.Amount, Math.Min(stock, capacity)) : 0;
                long loss = Math.Min(release, channel.LossLeft);
                long sent = release - loss;
                string reason = !r.Authorized ? "authority" : release == r.Amount ? "fulfilled" :
                    capacity < stock ? "capacity" : "stock";
                checked
                {
                    source.Numbers["released"] += release;
                    b.ClosingWater -= release;
                    channel.CapacityLeft -= release;
                    channel.LossLeft -= loss;
                    // Net dispatch is an internal transfer. Only the actual loss
                    // belongs in PressureLoss, once, at departure.
                    b.PressureLoss += loss;
                    result.Budget.PressureLoss += loss;
                    if (r.Downstream != "") b.Outflow += sent;
                    else b.Irrigation += sent;
                }
                long due = sent > 0 ? day + r.TravelDays : 0;
                result.Requests.Add(r.Id, new Record
                {
                    Text = { ["source"] = r.Source, ["field"] = r.Field, ["downstream"] = r.Downstream,
                        ["reason"] = reason },
                    Numbers = { ["requested"] = r.Amount, ["released"] = release, ["loss"] = loss,
                        ["sent"] = sent, ["due_day"] = due, ["repaired"] = repaired ? 1 : 0 }
                });
                if (sent > 0) result.Transit.Add(new Record
                {
                    Text = { ["request"] = r.Id, ["source"] = r.Source, ["field"] = r.Field,
                        ["downstream"] = r.Downstream },
                    Numbers = { ["amount"] = sent, ["departed_day"] = day, ["due_day"] = due }
                });
            }
        }
    }
}
