using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace MingMo.Core
{
    // Quantities are synthetic water, grain and resident units. No Unity dependency.
    public sealed class BasinDefinition
    {
        public long OpeningWater { get; set; }
        public long StorageCapacity { get; set; }
        public long[] RechargeByMonth { get; set; } = new long[12];
        public int EvaporationBp { get; set; }
        public long ReleaseCapacity { get; set; }
        public string Downstream { get; set; }
        public long DownstreamCapacity { get; set; }
    }
    public sealed class RegionEnvironmentDefinition
    {
        public long ReferencePeople { get; set; }
        public string Basin { get; set; } = "";
        public long YieldPerHarvest { get; set; }
        public long NeedPerMonth { get; set; }
        public long WaterNeed { get; set; }
        public long SoilCapacity { get; set; }
        public long OpeningSoilWater { get; set; }
        public int SoilEvaporationBp { get; set; }
        public int[] YieldByMonthBp { get; set; } = new int[12];
        public int[] GrowingMonths { get; set; } = new int[0];
        public int[] HarvestMonths { get; set; } = new int[0];
        public SocietyProfile Society { get; set; }
    }
    public sealed class NaturePolicy
    {
        public int MaxHungerLaborLossBp { get; set; } = 4000;
        public int BirthRateBp { get; set; } = 19;
        public int BaseDeathRateBp { get; set; } = 11;
        public int HungerDeathRateBp { get; set; } = 65;
        public int WeatherVariationBp { get; set; } = 500;
    }
    public sealed class EnvironmentDefinition
    {
        public int StartYear { get; set; } = 1640;
        public int StartMonth { get; set; } = 1;
        public Dictionary<string, BasinDefinition> Basins { get; set; } = new Dictionary<string, BasinDefinition>(StringComparer.Ordinal);
        public Dictionary<string, RegionEnvironmentDefinition> Regions { get; set; } = new Dictionary<string, RegionEnvironmentDefinition>(StringComparer.Ordinal);
        public NaturePolicy Policy { get; set; } = new NaturePolicy();
    }
    // A detached authoritative opening snapshot, never a second account writer.
    public sealed class PopulationSnapshot
    {
        public long People { get; set; }
        public long Grain { get; set; }
        public long Births { get; set; }
        public long Deaths { get; set; }
        public long MigrationIn { get; set; }
        public long MigrationOut { get; set; }
        public long PublicLaborDue { get; set; }
    }
    public sealed class EnvironmentalModifier
    {
        public string Source { get; set; } = "";
        public string Target { get; set; } = "";
        public string Channel { get; set; } = "water_loss_bp";
        public int Value { get; set; }
        public int StartMonth { get; set; }
        public int EndMonth { get; set; }
    }
    public sealed class BasinWaterState
    {
        public long Water { get; set; }
        public long EvaporationRemainder { get; set; }
        public long PressureRemainder { get; set; }
        public long RechargeRemainder { get; set; }
        public BasinWaterState Copy() { return (BasinWaterState)MemberwiseClone(); }
    }
    public sealed class RegionEnvironmentState
    {
        public long SoilWater { get; set; }
        public long SoilEvaporationRemainder { get; set; }
        public long PressureRemainder { get; set; }
        public int CropCycle { get; set; }
        public int CropStartedMonth { get; set; } = 1;
        public int LastHarvestMonth { get; set; }
        public long CropOpeningSoil { get; set; }
        public bool PriorCropExposureUnknown { get; set; } = true;
        public int FiberCycle { get; set; }
        public long FiberWaterUsed { get; set; }
        public long FiberWaterNeed { get; set; }
        public int FiberWaterPercent { get; set; } = 100;
        public bool FiberPriorExposureUnknown { get; set; } = true;
        public long CropWaterSum { get; set; }
        public long CropWaterNeed { get; set; }
        public int CropMonths { get; set; }
        public long ProductionRemainder { get; set; }
        public long NeedRemainder { get; set; }
        public long BirthRemainder { get; set; }
        public long DeathRemainder { get; set; }
        public long HungerShortfall { get; set; }
        public long PreviousNeed { get; set; }
        public int LastMonth { get; set; }
        public long WaterNeed { get; set; }
        public long WaterUsed { get; set; }
        public int WaterPercent { get; set; } = 100;
        public long Production { get; set; }
        public long AbleWorkers { get; set; }
        public RegionEnvironmentState Copy() { return (RegionEnvironmentState)MemberwiseClone(); }
    }
    public sealed class RiverFlow
    {
        public string Id { get; set; } = "";
        public string Origin { get; set; } = "";
        public string Destination { get; set; } = "";
        public long Amount { get; set; }
        public int DepartedMonth { get; set; }
        public int DueMonth { get; set; }
        public RiverFlow Copy() { return (RiverFlow)MemberwiseClone(); }
    }
    public sealed class BasinWaterLedger
    {
        public long OpeningWater { get; set; }
        public long Incoming { get; set; }
        public long Recharge { get; set; }
        public long PressureLoss { get; set; }
        public long Evaporation { get; set; }
        public long Irrigation { get; set; }
        public long Outflow { get; set; }
        public long Spill { get; set; }
        public long ClosingWater { get; set; }
        public BasinWaterLedger Copy() { return (BasinWaterLedger)MemberwiseClone(); }
    }
    public sealed class SoilWaterLedger
    {
        public long OpeningSoil { get; set; }
        public long Irrigation { get; set; }
        public long Evaporation { get; set; }
        public long PressureLoss { get; set; }
        public long CropUse { get; set; }
        public long ClosingSoil { get; set; }
        public SoilWaterLedger Copy() { return (SoilWaterLedger)MemberwiseClone(); }
    }
    public sealed class WaterBudget
    {
        public long OpeningWater { get; set; }
        public long Recharge { get; set; }
        public long Evaporation { get; set; }
        public long PressureLoss { get; set; }
        public long CropUse { get; set; }
        public long Spill { get; set; }
        public long ClosingWater { get; set; }
        public Dictionary<string, BasinWaterLedger> Basins { get; set; } = new Dictionary<string, BasinWaterLedger>(StringComparer.Ordinal);
        public Dictionary<string, SoilWaterLedger> Regions { get; set; } = new Dictionary<string, SoilWaterLedger>(StringComparer.Ordinal);
        public WaterBudget Copy()
        {
            var x = (WaterBudget)MemberwiseClone();
            x.Basins = Basins.ToDictionary(p => p.Key, p => p.Value.Copy(), StringComparer.Ordinal);
            x.Regions = Regions.ToDictionary(p => p.Key, p => p.Value.Copy(), StringComparer.Ordinal);
            return x;
        }
    }
    public sealed class WaterTotals
    {
        public long InitialWater { get; set; }
        public long Recharge { get; set; }
        public long Evaporation { get; set; }
        public long PressureLoss { get; set; }
        public long CropUse { get; set; }
        public long Spill { get; set; }
        public WaterTotals Copy() { return (WaterTotals)MemberwiseClone(); }
    }
    public sealed class EnvironmentState
    {
        public string Schema { get; set; } = "mingmo.environment/1";
        public string ContentKey { get; set; } = "";
        public int LastMonth { get; set; }
        public Dictionary<string, BasinWaterState> Basins { get; set; } = new Dictionary<string, BasinWaterState>(StringComparer.Ordinal);
        public Dictionary<string, RegionEnvironmentState> Regions { get; set; } = new Dictionary<string, RegionEnvironmentState>(StringComparer.Ordinal);
        public List<RiverFlow> PendingFlows { get; set; } = new List<RiverFlow>();
        public Dictionary<string, WaterBudget> Ledger { get; set; } = new Dictionary<string, WaterBudget>(StringComparer.Ordinal);
        public WaterTotals Totals { get; set; } = new WaterTotals();
        public Dictionary<string, SocietyState> Society { get; set; } = new Dictionary<string, SocietyState>(StringComparer.Ordinal);
        public EnvironmentState Copy()
        {
            return new EnvironmentState { Schema = Schema, ContentKey = ContentKey, LastMonth = LastMonth,
                Basins = Basins.ToDictionary(p => p.Key, p => p.Value.Copy(), StringComparer.Ordinal),
                Regions = Regions.ToDictionary(p => p.Key, p => p.Value.Copy(), StringComparer.Ordinal),
                PendingFlows = PendingFlows.Select(x => x.Copy()).ToList(),
                Ledger = Ledger.ToDictionary(p => p.Key, p => p.Value.Copy(), StringComparer.Ordinal),
                Totals = Totals.Copy(), Society = Society.ToDictionary(p => p.Key, p => p.Value.Copy(), StringComparer.Ordinal) };
        }
    }
    public sealed class RegionEnvironmentPlan
    {
        public long Produced { get; set; }
        public long Consumed { get; set; }
        public long Births { get; set; }
        public long Deaths { get; set; }
        public long Need { get; set; }
        public long AbleWorkers { get; set; }
        public long NonfarmWorkers { get; set; }
        public long MigrationPressure { get; set; }
        public long QualifiedWorkers { get; set; }
        public long QualifiedServiceWorkers { get; set; }
        public int WaterPercent { get; set; }
    }
    public sealed class EnvironmentFact
    {
        public string Kind { get; set; } = "";
        public string Subject { get; set; } = "";
        public int Month { get; set; }
        public int Day { get; set; }
        public Dictionary<string, long> Values { get; set; } = new Dictionary<string, long>(StringComparer.Ordinal);
        public List<string> Sources { get; set; } = new List<string>();
    }
    public sealed class EnvironmentPlan
    {
        public EnvironmentState State { get; set; } = new EnvironmentState();
        public Dictionary<string, RegionEnvironmentPlan> Regions { get; set; } = new Dictionary<string, RegionEnvironmentPlan>(StringComparer.Ordinal);
        public List<EnvironmentFact> Facts { get; set; } = new List<EnvironmentFact>();
    }

    public static class EnvironmentRules
    {
        private const long Bp = 10000;
        private static IEnumerable<string> Keys<T>(IDictionary<string, T> values) { return values.Keys.OrderBy(x => x, StringComparer.Ordinal); }
        private static void Require(bool condition, string message) { if (!condition) throw new ArgumentException(message); }
        private static long Nonnegative(long value) { Require(value >= 0, "Negative physical quantity"); return value; }
        private static void Rate(int value) { Require(value >= 0 && value <= Bp, "Invalid basis points"); }
        internal static long Quotient(BigInteger numerator, long denominator, out long remainder)
        {
            Require(denominator > 0 && numerator >= 0, "Invalid fixed point quantity");
            BigInteger rem;
            var result = BigInteger.DivRem(numerator, denominator, out rem);
            remainder = checked((long)rem);
            return checked((long)result);
        }
        private static long ApplyRate(long amount, int bp, long previous, out long remainder)
        { return Quotient((BigInteger)amount * bp + previous, Bp, out remainder); }
        private static void Months(int[] months)
        { Require(months != null && months.All(x => x >= 1 && x <= 12) && months.Distinct().Count() == months.Length, "Invalid crop calendar"); }
        public static void ValidateDefinition(EnvironmentDefinition content)
        {
            Require(content != null && content.Basins != null && content.Regions != null && content.Basins.Count > 0 && content.Regions.Count > 0, "Missing geography");
            Require(content.StartYear > 0 && content.StartMonth >= 1 && content.StartMonth <= 12 && content.Policy != null, "Invalid opening calendar");
            foreach (var cfg in content.Regions.Values)
            {
                Require(cfg != null && cfg.ReferencePeople > 0 && cfg.ReferencePeople <= 1000000000 && content.Basins.ContainsKey(cfg.Basin), "Invalid reference residents or basin");
                Nonnegative(cfg.YieldPerHarvest); Nonnegative(cfg.NeedPerMonth); Nonnegative(cfg.WaterNeed);
                Nonnegative(cfg.SoilCapacity); Nonnegative(cfg.OpeningSoilWater);
                Require(cfg.OpeningSoilWater <= cfg.SoilCapacity, "Excessive opening soil water");
                Rate(cfg.SoilEvaporationBp); Months(cfg.GrowingMonths); Months(cfg.HarvestMonths);
                Require(cfg.YieldByMonthBp != null && cfg.YieldByMonthBp.Length == 12 && cfg.YieldByMonthBp.All(x => x >= 0), "Invalid seasonal yield");
                if (cfg.Society != null) SocietyRules.ValidateProfile(cfg.Society);
            }
            foreach (var id in Keys(content.Basins))
            {
                var cfg = content.Basins[id];
                Require(cfg != null, "Missing basin definition");
                Nonnegative(cfg.OpeningWater); Nonnegative(cfg.StorageCapacity); Nonnegative(cfg.ReleaseCapacity); Nonnegative(cfg.DownstreamCapacity);
                Require(cfg.OpeningWater <= cfg.StorageCapacity && cfg.RechargeByMonth != null && cfg.RechargeByMonth.Length == 12 && cfg.RechargeByMonth.All(x => x >= 0), "Invalid water source");
                Rate(cfg.EvaporationBp);
                Require(cfg.Downstream == null || (cfg.Downstream != id && content.Basins.ContainsKey(cfg.Downstream)), "Orphan river edge");
                var visited = new HashSet<string>(StringComparer.Ordinal); var cursor = id;
                while (cursor != null) { Require(visited.Add(cursor), "Cyclic river graph"); cursor = content.Basins[cursor].Downstream; }
            }
            Rate(content.Policy.MaxHungerLaborLossBp); Rate(content.Policy.BirthRateBp); Rate(content.Policy.BaseDeathRateBp);
            Rate(content.Policy.HungerDeathRateBp); Rate(content.Policy.WeatherVariationBp);
        }
        private static void Append(StringBuilder b, object value)
        {
            string text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? "<null>";
            b.Append(text.Length).Append(':').Append(text).Append(';');
        }
        public static string DefinitionKey(EnvironmentDefinition content)
        {
            ValidateDefinition(content); var b = new StringBuilder();
            Append(b, content.StartYear); Append(b, content.StartMonth);
            var p = content.Policy;
            foreach (var x in new[] { p.MaxHungerLaborLossBp, p.BirthRateBp, p.BaseDeathRateBp, p.HungerDeathRateBp, p.WeatherVariationBp }) Append(b, x);
            foreach (var id in Keys(content.Basins))
            {
                var x = content.Basins[id]; Append(b, id); Append(b, x.OpeningWater); Append(b, x.StorageCapacity);
                foreach (var n in x.RechargeByMonth) Append(b, n);
                Append(b, x.EvaporationBp); Append(b, x.ReleaseCapacity); Append(b, x.Downstream); Append(b, x.DownstreamCapacity);
            }
            foreach (var id in Keys(content.Regions))
            {
                var x = content.Regions[id]; Append(b, id); Append(b, x.ReferencePeople); Append(b, x.Basin);
                Append(b, x.YieldPerHarvest); Append(b, x.NeedPerMonth); Append(b, x.WaterNeed); Append(b, x.SoilCapacity); Append(b, x.OpeningSoilWater); Append(b, x.SoilEvaporationBp);
                foreach (var n in x.YieldByMonthBp) Append(b, n);
                Append(b, "growing"); foreach (var n in x.GrowingMonths.OrderBy(n => n)) Append(b, n);
                Append(b, "harvest"); foreach (var n in x.HarvestMonths.OrderBy(n => n)) Append(b, n);
                Append(b, x.Society == null ? "none" : SocietyRules.ProfileKey(x.Society));
            }
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(b.ToString()))).Replace("-", "").ToLowerInvariant();
        }
        public static EnvironmentState InitialState(EnvironmentDefinition content)
        {
            ValidateDefinition(content); var state = new EnvironmentState { ContentKey = DefinitionKey(content) };
            foreach (var id in Keys(content.Basins)) state.Basins.Add(id, new BasinWaterState { Water = content.Basins[id].OpeningWater });
            foreach (var id in Keys(content.Regions))
            {
                var cfg = content.Regions[id];
                state.Regions.Add(id, new RegionEnvironmentState { SoilWater = cfg.OpeningSoilWater, CropOpeningSoil = cfg.OpeningSoilWater, AbleWorkers = cfg.ReferencePeople });
                if (cfg.Society != null) state.Society.Add(id, SocietyRules.InitialState(cfg.ReferencePeople, cfg.Society));
            }
            state.Totals.InitialWater = WaterInCustody(state); return state;
        }
        public static long WaterInCustody(EnvironmentState state)
        { return checked(state.Basins.Values.Sum(x => x.Water) + state.Regions.Values.Sum(x => x.SoilWater) + state.PendingFlows.Sum(x => x.Amount)); }
        public static void ValidateState(EnvironmentDefinition content, EnvironmentState state)
        {
            Require(state != null && state.Schema == "mingmo.environment/1" && state.ContentKey == DefinitionKey(content) && state.LastMonth >= 0, "Environment version or content mismatch");
            Require(state.Basins.Keys.OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(Keys(content.Basins)) && state.Regions.Keys.OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(Keys(content.Regions)), "Missing physical holders");
            Require(state.Society.Keys.OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(Keys(content.Regions).Where(x => content.Regions[x].Society != null)), "Missing social subsets");
            foreach (var id in Keys(state.Basins))
            {
                var x = state.Basins[id]; Require(x.Water >= 0 && x.Water <= content.Basins[id].StorageCapacity, "Water storage exceeded");
                foreach (long rem in new[] { x.EvaporationRemainder, x.PressureRemainder, x.RechargeRemainder }) Require(rem >= 0 && rem < Bp, "Invalid water remainder");
            }
            foreach (var id in Keys(state.Regions))
            {
                var x = state.Regions[id]; var cfg = content.Regions[id];
                Require(x.SoilWater >= 0 && x.SoilWater <= cfg.SoilCapacity && x.LastMonth == state.LastMonth && x.CropWaterSum >= 0 && x.CropWaterNeed >= x.CropWaterSum, "Invalid soil/crop state");
                foreach (long n in new[] { x.CropCycle, x.CropStartedMonth, x.LastHarvestMonth, x.CropOpeningSoil, x.CropMonths, x.HungerShortfall, x.PreviousNeed, x.WaterNeed, x.WaterUsed, x.Production, x.AbleWorkers }) Nonnegative(n);
                Require(x.WaterPercent >= 0 && x.WaterPercent <= 100 && x.FiberWaterPercent >= 0 && x.FiberWaterPercent <= 100 && x.FiberCycle >= 0 && x.FiberWaterNeed >= 0 && x.FiberWaterUsed >= 0 && x.FiberWaterUsed <= x.FiberWaterNeed, "Invalid water percent or fiber exposure");
                foreach (long rem in new[] { x.SoilEvaporationRemainder, x.PressureRemainder }) Require(rem >= 0 && rem < Bp, "Invalid soil remainder");
                Require(x.ProductionRemainder >= 0 && x.ProductionRemainder < cfg.ReferencePeople*Bp*Bp && x.NeedRemainder >= 0 && x.NeedRemainder < cfg.ReferencePeople && x.BirthRemainder >= 0 && x.BirthRemainder < Bp*Bp && x.DeathRemainder >= 0 && x.DeathRemainder < Bp*Bp, "Invalid demographic remainder");
                if (cfg.Society != null) { SocietyRules.ValidateState(state.Society[id]); Require(state.Society[id].LastMonth == state.LastMonth, "Social clock diverged"); }
            }
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var f in state.PendingFlows)
                Require(f != null && content.Basins.ContainsKey(f.Origin) && f.Destination == content.Basins[f.Origin].Downstream && f.Amount > 0 && f.Amount <= content.Basins[f.Origin].DownstreamCapacity && f.DepartedMonth == state.LastMonth && f.DueMonth == state.LastMonth+1 && f.Id == f.Origin+"/"+f.DepartedMonth.ToString(CultureInfo.InvariantCulture) && ids.Add(f.Id), "Orphan or duplicate river flow");
            var t = state.Totals;
            foreach (long n in new[] { t.InitialWater, t.Recharge, t.Evaporation, t.PressureLoss, t.CropUse, t.Spill }) Nonnegative(n);
            Require((BigInteger)t.InitialWater+t.Recharge == (BigInteger)WaterInCustody(state)+t.Evaporation+t.PressureLoss+t.CropUse+t.Spill, "Saved water is not conserved");
        }
        private static int Variation(long seed, string id, int month, int range)
        {
            using (var sha = SHA256.Create())
            {
                var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(seed.ToString(CultureInfo.InvariantCulture)+"|"+id+"|"+month.ToString(CultureInfo.InvariantCulture)+"|basin_recharge"));
                ulong value = 0; for (int i = 0; i < 8; ++i) value = (value << 8) | bytes[i];
                return (int)(value%(ulong)(2*range+1))-range;
            }
        }
        private static List<EnvironmentalModifier> ActiveModifiers(EnvironmentDefinition content, IReadOnlyList<EnvironmentalModifier> modifiers, int month)
        {
            var unique = new Dictionary<string, EnvironmentalModifier>(StringComparer.Ordinal);
            foreach (var m in modifiers)
            {
                Require(m != null, "Missing physical modifier"); if (m.Channel != "water_loss_bp") continue;
                Require(!string.IsNullOrWhiteSpace(m.Source) && m.Target != null && m.StartMonth > 0 && m.EndMonth >= m.StartMonth, "Orphan physical modifier"); Rate(m.Value);
                string target = m.Target;
                if (target.StartsWith("region/",StringComparison.Ordinal)) Require(content.Regions.ContainsKey(target.Substring(7)),"Unknown regional physical target");
                else if (target.StartsWith("basin/",StringComparison.Ordinal)) Require(content.Basins.ContainsKey(target.Substring(6)),"Unknown basin physical target");
                else { bool region = content.Regions.ContainsKey(target), basin = content.Basins.ContainsKey(target); Require(region != basin,"Physical target is missing or ambiguous; qualify region/ or basin/"); target = (region ? "region/" : "basin/")+target; }
                var key = m.Source.Length+":"+m.Source+target.Length+":"+target;
                if (unique.TryGetValue(key, out var old)) Require(old.Value == m.Value && old.StartMonth == m.StartMonth && old.EndMonth == m.EndMonth, "Conflicting physical source identity");
                else unique.Add(key, new EnvironmentalModifier { Source = m.Source, Target = target, Channel = m.Channel, Value = m.Value, StartMonth = m.StartMonth, EndMonth = m.EndMonth });
            }
            return unique.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Value).Where(x => x.StartMonth <= month && month <= x.EndMonth).ToList();
        }
        private static Dictionary<string, long> Allocate(long available, Dictionary<string, long> requested)
        {
            var sum = requested.Values.Sum(); var result = new Dictionary<string, long>(StringComparer.Ordinal);
            long volume = Math.Min(available, sum), left = volume;
            foreach (var id in Keys(requested)) { long rem; long part = sum == 0 ? 0 : Quotient((BigInteger)volume*requested[id], sum, out rem); result.Add(id, part); left -= part; }
            foreach (var id in Keys(requested)) if (left > 0 && result[id] < requested[id]) { ++result[id]; --left; }
            return result;
        }
        public static EnvironmentPlan PlanMonth(EnvironmentDefinition content, EnvironmentState state,
            IReadOnlyDictionary<string, PopulationSnapshot> accounts, IReadOnlyList<EnvironmentalModifier> modifiers,
            int month, int day, int year, int monthOfYear, long seed,
            IReadOnlyDictionary<string, Record> land = null, IReadOnlyDictionary<string, long> nonfarm = null)
        {
            ValidateDefinition(content); ValidateState(content, state);
            Require(month == state.LastMonth+1 && day >= 0 && seed >= 0, "Environment requires a consecutive World month");
            int offset = checked(content.StartMonth+month-2);
            Require(year == content.StartYear+offset/12 && monthOfYear == offset%12+1, "Wrong authoritative calendar");
            Require(accounts != null && accounts.Keys.OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(Keys(content.Regions)) && modifiers != null, "Incomplete account snapshot");
            foreach (var a in accounts.Values) { Require(a != null, "Missing account"); foreach (long n in new[] { a.People, a.Grain, a.Births, a.Deaths, a.MigrationIn, a.MigrationOut, a.PublicLaborDue }) Nonnegative(n); }
            var active = ActiveModifiers(content, modifiers, month); var next = state.Copy();
            var plan = new EnvironmentPlan { State = next }; var budget = new WaterBudget { OpeningWater = WaterInCustody(state) };
            foreach (var id in Keys(state.Basins)) budget.Basins.Add(id, new BasinWaterLedger { OpeningWater = state.Basins[id].Water });
            foreach (var id in Keys(state.Regions)) budget.Regions.Add(id, new SoilWaterLedger { OpeningSoil = state.Regions[id].SoilWater });
            foreach (var f in next.PendingFlows)
            {
                next.Basins[f.Destination].Water = checked(next.Basins[f.Destination].Water+f.Amount); budget.Basins[f.Destination].Incoming += f.Amount;
                plan.Facts.Add(new EnvironmentFact { Kind = "basin_water_arrived", Subject = f.Id, Month = month, Day = day, Values = new Dictionary<string, long> { ["amount"] = f.Amount } });
            }
            next.PendingFlows.Clear(); var demands = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (var id in Keys(content.Regions))
            {
                var r = next.Regions[id]; var cfg = content.Regions[id];
                long rem; long evaporated = ApplyRate(r.SoilWater, cfg.SoilEvaporationBp, r.SoilEvaporationRemainder, out rem); r.SoilEvaporationRemainder = rem;
                r.SoilWater -= evaporated; budget.Evaporation += evaporated; budget.Regions[id].Evaporation = evaporated;
                r.WaterNeed = land != null && land.TryGetValue(id,out var rights) ? checked((long)((BigInteger)cfg.WaterNeed*rights.N("water_need_bp")/Bp)) : (cfg.GrowingMonths.Contains(monthOfYear) ? cfg.WaterNeed : 0);
                demands.Add(id, checked(r.WaterNeed+cfg.SoilCapacity-r.SoilWater));
            }
            foreach (var id in Keys(content.Basins))
            {
                var cfg = content.Basins[id]; var b = next.Basins[id]; var row = budget.Basins[id]; long rem;
                var sources = active.Where(x => x.Target == "basin/"+id).ToList();
                row.Recharge = ApplyRate(cfg.RechargeByMonth[monthOfYear-1], (int)Bp+Variation(seed, id, month, content.Policy.WeatherVariationBp), b.RechargeRemainder, out rem); b.RechargeRemainder = rem;
                b.Water = checked(b.Water+row.Recharge); budget.Recharge += row.Recharge;
                row.PressureLoss = ApplyRate(b.Water, (int)Math.Min(Bp, sources.Sum(x => (long)x.Value)), b.PressureRemainder, out rem); b.PressureRemainder = rem;
                b.Water -= row.PressureLoss; budget.PressureLoss += row.PressureLoss;
                row.Evaporation = ApplyRate(b.Water, cfg.EvaporationBp, b.EvaporationRemainder, out rem); b.EvaporationRemainder = rem;
                b.Water -= row.Evaporation; budget.Evaporation += row.Evaporation;
                var wanted = Keys(content.Regions).Where(r => content.Regions[r].Basin == id).ToDictionary(r => r, r => demands[r], StringComparer.Ordinal);
                var allocated = Allocate(Math.Min(b.Water, cfg.ReleaseCapacity), wanted);
                row.Irrigation = allocated.Values.Sum(); b.Water -= row.Irrigation;
                foreach (var pair in allocated) { next.Regions[pair.Key].SoilWater += pair.Value; budget.Regions[pair.Key].Irrigation += pair.Value; }
                row.Outflow = cfg.Downstream == null ? 0 : Math.Min(b.Water, cfg.DownstreamCapacity);
                if (row.Outflow > 0) { b.Water -= row.Outflow; next.PendingFlows.Add(new RiverFlow { Id = id+"/"+month.ToString(CultureInfo.InvariantCulture), Origin = id, Destination = cfg.Downstream, Amount = row.Outflow, DepartedMonth = month, DueMonth = month+1 }); }
                row.Spill = Math.Max(0, b.Water-cfg.StorageCapacity); b.Water -= row.Spill; budget.Spill += row.Spill; row.ClosingWater = b.Water;
                plan.Facts.Add(new EnvironmentFact { Kind = "basin_water_settled", Subject = id, Month = month, Day = day, Sources = sources.Select(x => x.Source).ToList(), Values = new Dictionary<string, long> { ["recharge"] = row.Recharge, ["pressure_loss"] = row.PressureLoss, ["irrigation"] = row.Irrigation, ["closing_water"] = row.ClosingWater } });
            }
            foreach (var id in Keys(content.Regions))
            {
                var cfg = content.Regions[id]; var r = next.Regions[id]; var a = accounts[id]; var soil = budget.Regions[id]; long rem;
                var sources = active.Where(x => x.Target == "region/"+id).ToList();
                soil.PressureLoss = ApplyRate(r.SoilWater, (int)Math.Min(Bp, sources.Sum(x => (long)x.Value)), r.PressureRemainder, out rem); r.PressureRemainder = rem;
                r.SoilWater -= soil.PressureLoss; budget.PressureLoss += soil.PressureLoss;
                long used = Math.Min(r.SoilWater, r.WaterNeed); r.SoilWater -= used; soil.CropUse = used; budget.CropUse += used; soil.ClosingSoil = r.SoilWater;
                if (month > 1 && r.LastHarvestMonth == month-1) { ++r.CropCycle; r.CropStartedMonth = month; r.CropOpeningSoil = soil.OpeningSoil; r.PriorCropExposureUnknown = false; r.CropWaterSum = 0; r.CropWaterNeed = 0; r.CropMonths = 0; }
                long grainWaterNeed=r.WaterNeed, grainWaterUsed=used, fiberNeed=0, fiberUsed=0;
                Record landRow=null;
                if(land!=null&&land.TryGetValue(id,out landRow))
                {
                    long area=landRow.N("land_units"), grain=landRow.N("grain_land_units"), fiber=landRow.N("fiber_land_units"), activeGrain=landRow.N("grain_active_units"), activeFiber=landRow.N("fiber_active_units");
                    Require(area>0&&grain>=0&&fiber>=0&&grain+fiber<=landRow.N("operating_units")&&landRow.N("operating_units")<=area&&activeGrain>=0&&activeGrain<=grain&&activeFiber>=0&&activeFiber<=fiber,"Invalid same-batch land authority");
                    long activeArea=activeGrain+activeFiber;
                    grainWaterNeed=activeArea==0?0:Quotient((BigInteger)r.WaterNeed*activeGrain,activeArea,out rem);
                    grainWaterUsed=activeArea==0?0:Quotient((BigInteger)used*activeGrain,activeArea,out rem);
                    fiberNeed=r.WaterNeed-grainWaterNeed;fiberUsed=used-grainWaterUsed;
                    int cycle=checked((int)landRow.N("fiber_cycle"));
                    if(cycle>0&&r.FiberCycle!=cycle){r.FiberCycle=cycle;r.FiberWaterUsed=0;r.FiberWaterNeed=0;r.FiberPriorExposureUnknown=monthOfYear>landRow.N("fiber_start_month");}
                    r.FiberWaterUsed+=fiberUsed;r.FiberWaterNeed+=fiberNeed;
                    r.FiberWaterPercent=r.FiberWaterNeed==0?100:(int)Quotient((BigInteger)r.FiberWaterUsed*100,r.FiberWaterNeed,out rem);
                }
                if (cfg.GrowingMonths.Contains(monthOfYear)) { r.CropWaterSum += grainWaterUsed; r.CropWaterNeed += grainWaterNeed; ++r.CropMonths; }
                long cropBp = r.CropWaterNeed > 0 ? Quotient((BigInteger)r.CropWaterSum*Bp, r.CropWaterNeed, out rem) : Bp;
                long previousRatio = Math.Min(Bp, Quotient((BigInteger)r.HungerShortfall*Bp, Math.Max(1, r.PreviousNeed), out rem));
                long lost = Quotient((BigInteger)a.People*previousRatio*content.Policy.MaxHungerLaborLossBp+Bp*Bp-1, Bp*Bp, out rem);
                long workers = Math.Max(0, a.People-lost), units = workers, reference = cfg.ReferencePeople, qualified = 0, qualifiedService = 0;
                if (cfg.Society != null)
                {
                    var society = SocietyRules.PlanMonth(id, month, cfg, next.Society[id], a, workers);
                    next.Society[id] = society.State; workers = society.ProductiveWorkers; units = society.ProductiveUnits; reference = society.ReferenceWorkers; qualified = society.QualifiedWorkers; qualifiedService = society.QualifiedServiceWorkers;
                    plan.Facts.Add(new EnvironmentFact { Kind = "region_social_settled", Subject = id, Month = month, Day = day, Values = society.Audit.Values() });
                }
                else { workers -= Math.Min(workers, a.PublicLaborDue); units = workers; }
                long beforeAllocation=workers;
                long landWork=landRow==null?0:Math.Min(workers,Math.Max(0,landRow.N("land_labor_due")));workers-=landWork;
                long industryWanted=nonfarm!=null&&nonfarm.TryGetValue(id,out var requested)?requested:0;Require(industryWanted>=0,"Negative industrial labour request");
                long industrialWorkers=Math.Min(workers,industryWanted);workers-=industrialWorkers;
                units=beforeAllocation==0?0:Quotient((BigInteger)units*workers,beforeAllocation,out rem);
                long potential=cfg.YieldPerHarvest;
                if(landRow!=null)potential=Quotient((BigInteger)potential*landRow.N("grain_land_units"),landRow.N("land_units"),out rem);
                if(landRow!=null||industryWanted>0)plan.Facts.Add(new EnvironmentFact{Kind="industrial_labor",Subject=id,Month=month,Day=day,Values=new Dictionary<string,long>{{"workers",industrialWorkers},{"requested",industryWanted},{"land_labor_used",landWork},{"agricultural_workers",workers}}});
                long produced = 0; bool harvest = cfg.HarvestMonths.Contains(monthOfYear);
                if (harvest) { r.LastHarvestMonth = month; produced = Quotient((BigInteger)potential*units*cfg.YieldByMonthBp[monthOfYear-1]*cropBp+r.ProductionRemainder, checked(Math.Max(1, reference)*Bp*Bp), out rem); r.ProductionRemainder = rem; }
                long need = Quotient((BigInteger)cfg.NeedPerMonth*a.People+r.NeedRemainder, cfg.ReferencePeople, out rem); r.NeedRemainder = rem;
                long consumed = Math.Min(need, checked(a.Grain+produced)), unmet = need-consumed;
                long currentRatio = Math.Min(Bp, Quotient((BigInteger)unmet*Bp, Math.Max(1, need), out rem));
                long births = Quotient((BigInteger)a.People*content.Policy.BirthRateBp*(Bp-previousRatio)+r.BirthRemainder, Bp*Bp, out rem); r.BirthRemainder = rem;
                long deaths = Quotient((BigInteger)a.People*(content.Policy.BaseDeathRateBp*Bp+content.Policy.HungerDeathRateBp*currentRatio)+r.DeathRemainder, Bp*Bp, out rem); r.DeathRemainder = rem; deaths = Math.Min(checked(a.People+births), deaths);
                long closingPeople = checked(a.People+births-deaths);
                long migration = Quotient((BigInteger)closingPeople*Math.Min(previousRatio, currentRatio)+Bp-1, Bp, out rem);
                var result = new RegionEnvironmentPlan { Produced = produced, Consumed = consumed, Births = births, Deaths = deaths, Need = need, AbleWorkers = workers, NonfarmWorkers = industrialWorkers, MigrationPressure = Math.Min(closingPeople, migration), QualifiedWorkers = qualified, QualifiedServiceWorkers = qualifiedService, WaterPercent = r.WaterNeed > 0 ? (int)Quotient((BigInteger)used*100, r.WaterNeed, out rem) : 100 };
                plan.Regions.Add(id, result); r.LastMonth = month; r.WaterUsed = used; r.WaterPercent = result.WaterPercent; r.Production = produced; r.AbleWorkers = workers; r.HungerShortfall = unmet; r.PreviousNeed = need;
                plan.Facts.Add(new EnvironmentFact { Kind = "region_environment_settled", Subject = id, Month = month, Day = day, Sources = sources.Select(x => x.Source).ToList(), Values = new Dictionary<string, long> { ["water_need"] = r.WaterNeed, ["water_used"] = used, ["pressure_loss"] = soil.PressureLoss, ["production"] = produced, ["consumed"] = consumed, ["births"] = births, ["deaths"] = deaths, ["able_workers"] = workers, ["harvest"] = harvest ? 1 : 0, ["crop_started_month"] = r.CropStartedMonth, ["crop_water_need"] = r.CropWaterNeed, ["crop_water_used"] = r.CropWaterSum, ["hunger_shortfall"] = unmet, ["grain_period_water_need"] = grainWaterNeed, ["grain_period_water_used"] = grainWaterUsed, ["fiber_period_water_need"] = fiberNeed, ["fiber_period_water_used"] = fiberUsed, ["fiber_water_need"] = r.FiberWaterNeed, ["fiber_water_used"] = r.FiberWaterUsed, ["fiber_water_percent"] = r.FiberWaterPercent } });
            }
            budget.ClosingWater = WaterInCustody(next);
            Require((BigInteger)budget.OpeningWater+budget.Recharge == (BigInteger)budget.ClosingWater+budget.Evaporation+budget.PressureLoss+budget.CropUse+budget.Spill, "Water settlement is not conserved");
            next.LastMonth = month; next.Ledger.Add(month.ToString(CultureInfo.InvariantCulture), budget);
            next.Totals.Recharge += budget.Recharge; next.Totals.Evaporation += budget.Evaporation; next.Totals.PressureLoss += budget.PressureLoss; next.Totals.CropUse += budget.CropUse; next.Totals.Spill += budget.Spill;
            ValidateState(content, next); return plan;
        }

        private static string Snake(string name)
        {
            var b = new StringBuilder(); for (int i = 0; i < name.Length; ++i) { if (i > 0 && char.IsUpper(name[i])) b.Append('_'); b.Append(char.ToLowerInvariant(name[i])); } return b.ToString();
        }
        internal static Record Scalars(object value)
        {
            var row = new Record();
            foreach (var p in value.GetType().GetProperties().OrderBy(p => p.Name, StringComparer.Ordinal))
            {
                var type = p.PropertyType; string key = Snake(p.Name);
                if (type == typeof(long) || type == typeof(int)) row.Numbers.Add(key, Convert.ToInt64(p.GetValue(value), CultureInfo.InvariantCulture));
                else if (type == typeof(bool)) row.Numbers.Add(key, (bool)p.GetValue(value) ? 1 : 0);
                else if (type == typeof(string)) row.Text.Add(key, (string)p.GetValue(value) ?? "");
            }
            return row;
        }
        private static T ReadScalars<T>(Record row) where T : new()
        {
            Require(row != null, "Missing environment state row"); var result = new T();
            foreach (var p in typeof(T).GetProperties())
            {
                var type = p.PropertyType; string key = Snake(p.Name);
                if (type == typeof(long) || type == typeof(int) || type == typeof(bool))
                {
                    Require(row.Numbers.TryGetValue(key, out var n), "Missing saved physical quantity: "+key);
                    if (type == typeof(long)) p.SetValue(result, n);
                    else if (type == typeof(int)) p.SetValue(result, checked((int)n));
                    else { Require(n == 0 || n == 1, "Invalid saved physical flag"); p.SetValue(result, n == 1); }
                }
                else if (type == typeof(string)) { Require(row.Text.TryGetValue(key, out var text), "Missing saved physical text: "+key); p.SetValue(result, text); }
            }
            return result;
        }
        private static long Required(Record row, string key)
        { Require(row.Numbers.TryGetValue(key, out var n), "Missing explicit configuration: "+key); return n; }
        private static EnvironmentDefinition Definition(Opening opening)
        {
            var def = new EnvironmentDefinition { StartYear = opening.StartYear, StartMonth = opening.StartMonth };
            var p = opening.NaturePolicy;
            def.Policy = new NaturePolicy { MaxHungerLaborLossBp = checked((int)Required(p,"max_hunger_labor_loss_bp")),
                BirthRateBp = checked((int)Required(p,"birth_rate_bp")), BaseDeathRateBp = checked((int)Required(p,"base_death_rate_bp")),
                HungerDeathRateBp = checked((int)Required(p,"hunger_death_rate_bp")), WeatherVariationBp = checked((int)p.N("weather_variation_bp",500)) };
            foreach (var pair in opening.Basins)
            {
                var b = pair.Value;
                def.Basins.Add(pair.Key,new BasinDefinition { OpeningWater = b.OpeningWater, StorageCapacity = b.StorageCapacity,
                    RechargeByMonth = b.RechargeByMonth.ToArray(), EvaporationBp = checked((int)b.EvaporationBp), ReleaseCapacity = b.ReleaseCapacity,
                    Downstream = string.IsNullOrEmpty(b.Downstream) ? null : b.Downstream, DownstreamCapacity = Required(b,"downstream_capacity") });
            }
            foreach (var pair in opening.Regions)
            {
                var r = pair.Value;
                var cfg = new RegionEnvironmentDefinition { ReferencePeople = r.People, Basin = r.Basin, YieldPerHarvest = r.YieldPerMonth,
                    NeedPerMonth = r.NeedPerMonth, WaterNeed = r.WaterNeed, SoilCapacity = r.SoilCapacity, OpeningSoilWater = r.OpeningSoilWater,
                    SoilEvaporationBp = checked((int)r.SoilEvaporationBp), YieldByMonthBp = r.YieldByMonthBp.ToArray(), GrowingMonths = r.GrowingMonths.ToArray(), HarvestMonths = r.HarvestMonths.ToArray() };
                if (r.Numbers.ContainsKey("dependent_share_bp"))
                    cfg.Society = new SocietyProfile { DependentShareBp = checked((int)Required(r,"dependent_share_bp")), MaturityMonths = checked((int)r.N("maturity_months",216)), CareNeedBp = checked((int)Required(r,"care_need_bp")),
                        CareSlots = Required(r,"care_slots"), CareLaborPerSlot = checked((int)Required(r,"care_labor_per_slot")), TrainingSlots = Required(r,"training_slots"),
                        TrainingMonths = checked((int)Required(r,"training_months")), QualifiedServiceSlots = r.N("qualified_service_slots",0), StudentsPerTeacher = checked((int)Required(r,"students_per_teacher")),
                        InitialQualifiedBp = checked((int)Required(r,"initial_qualified_bp")), QualifiedYieldBonusBp = checked((int)Required(r,"qualified_yield_bonus_bp")),
                        CustomPriority = r.Text.TryGetValue("custom_priority",out var priority) ? priority : "" };
                def.Regions.Add(pair.Key,cfg);
            }
            ValidateDefinition(def); return def;
        }
        private static DomainState Encode(EnvironmentState state)
        {
            var data = new DomainState(); data.Rows.Add("meta",Scalars(state)); data.Rows.Add("water_totals",Scalars(state.Totals));
            foreach (var p in state.Basins) data.Rows.Add("basin/"+p.Key,Scalars(p.Value));
            foreach (var p in state.Regions) data.Rows.Add("region/"+p.Key,Scalars(p.Value));
            foreach (var f in state.PendingFlows) data.Rows.Add("flow/"+f.Id,Scalars(f));
            foreach (var p in state.Ledger)
            {
                data.Rows.Add("water/"+p.Key,Scalars(p.Value));
                foreach (var b in p.Value.Basins) { var row = Scalars(b.Value); row.Text.Add("month",p.Key); row.Text.Add("basin",b.Key); data.Rows.Add("water_basin/"+p.Key+"/"+b.Key,row); }
                foreach (var r in p.Value.Regions) { var row = Scalars(r.Value); row.Text.Add("month",p.Key); row.Text.Add("region",r.Key); data.Rows.Add("water_soil/"+p.Key+"/"+r.Key,row); }
            }
            foreach (var p in state.Society)
            {
                data.Rows.Add("social/"+p.Key,Scalars(p.Value));
                for (int i = 0; i < p.Value.DependentCohorts.Count; ++i) { var row = Scalars(p.Value.DependentCohorts[i]); row.Text.Add("region",p.Key); data.Rows.Add("social_age/"+p.Key+"/"+i.ToString("D10",CultureInfo.InvariantCulture),row); }
                for (int i = 0; i < p.Value.Training.Count; ++i) { var row = Scalars(p.Value.Training[i]); row.Text.Add("region",p.Key); data.Rows.Add("social_training/"+p.Key+"/"+i.ToString("D10",CultureInfo.InvariantCulture),row); }
                for (int i = 0; i < p.Value.PendingQualifications.Count; ++i) { var row = Scalars(p.Value.PendingQualifications[i]); row.Text.Add("region",p.Key); data.Rows.Add("social_pending/"+p.Key+"/"+i.ToString("D10",CultureInfo.InvariantCulture),row); }
                foreach (var l in p.Value.Ledger) { var row = Scalars(l.Value); row.Text.Add("region",p.Key); row.Text.Add("month",l.Key); data.Rows.Add("social_ledger/"+p.Key+"/"+l.Key,row); }
            }
            return data;
        }
        private static EnvironmentState Decode(DomainState data)
        {
            Require(data != null && data.Rows.ContainsKey("meta") && data.Rows.ContainsKey("water_totals"),"Missing environment state");
            var state = ReadScalars<EnvironmentState>(data.Rows["meta"]); state.Totals = ReadScalars<WaterTotals>(data.Rows["water_totals"]);
            foreach (var p in data.Rows)
            {
                if (p.Key.StartsWith("basin/",StringComparison.Ordinal)) state.Basins.Add(p.Key.Substring(6),ReadScalars<BasinWaterState>(p.Value));
                else if (p.Key.StartsWith("region/",StringComparison.Ordinal)) state.Regions.Add(p.Key.Substring(7),ReadScalars<RegionEnvironmentState>(p.Value));
                else if (p.Key.StartsWith("flow/",StringComparison.Ordinal)) { var f = ReadScalars<RiverFlow>(p.Value); Require(p.Key == "flow/"+f.Id,"Mismatched river flow reference"); state.PendingFlows.Add(f); }
                else if (p.Key.StartsWith("water/",StringComparison.Ordinal)) state.Ledger.Add(p.Key.Substring(6),ReadScalars<WaterBudget>(p.Value));
                else if (p.Key.StartsWith("social/",StringComparison.Ordinal)) state.Society.Add(p.Key.Substring(7),ReadScalars<SocietyState>(p.Value));
            }
            foreach (var p in data.Rows)
            {
                if (p.Key.StartsWith("water_basin/",StringComparison.Ordinal)) { string m = p.Value.S("month"), id = p.Value.S("basin"); Require(state.Ledger.ContainsKey(m),"Orphan water ledger"); state.Ledger[m].Basins.Add(id,ReadScalars<BasinWaterLedger>(p.Value)); }
                else if (p.Key.StartsWith("water_soil/",StringComparison.Ordinal)) { string m = p.Value.S("month"), id = p.Value.S("region"); Require(state.Ledger.ContainsKey(m),"Orphan soil ledger"); state.Ledger[m].Regions.Add(id,ReadScalars<SoilWaterLedger>(p.Value)); }
                else if (p.Key.StartsWith("social_age/",StringComparison.Ordinal)) { string id = p.Value.S("region"); Require(state.Society.ContainsKey(id),"Orphan dependent cohort"); state.Society[id].DependentCohorts.Add(ReadScalars<DependentCohort>(p.Value)); }
                else if (p.Key.StartsWith("social_training/",StringComparison.Ordinal)) { string id = p.Value.S("region"); Require(state.Society.ContainsKey(id),"Orphan training cohort"); state.Society[id].Training.Add(ReadScalars<TrainingCohort>(p.Value)); }
                else if (p.Key.StartsWith("social_pending/",StringComparison.Ordinal)) { string id = p.Value.S("region"); Require(state.Society.ContainsKey(id),"Orphan pending qualification"); state.Society[id].PendingQualifications.Add(ReadScalars<PendingQualification>(p.Value)); }
                else if (p.Key.StartsWith("social_ledger/",StringComparison.Ordinal)) { string id = p.Value.S("region"), m = p.Value.S("month"); Require(state.Society.ContainsKey(id),"Orphan social ledger"); state.Society[id].Ledger.Add(m,ReadScalars<SocietyAudit>(p.Value)); }
            }
            return state;
        }
        public static DomainState Initial(Opening opening) { return Encode(InitialState(Definition(opening))); }
        public static DomainPlan Plan(MonthInput input)
        {
            Require(input != null,"Missing monthly snapshot"); var cfg = Definition(input.Opening);
            var accounts = input.Opening.Regions.Keys.ToDictionary(id => id, id => {
                Require(input.Accounts.TryGetValue(id,out var a),"Missing real regional account");
                return new PopulationSnapshot { People = a.People, Grain = a.Grain, Births = a.Births, Deaths = a.Deaths, MigrationIn = a.MigrationIn, MigrationOut = a.MigrationOut, PublicLaborDue = a.PublicLaborDue };
            },StringComparer.Ordinal);
            var modifiers = input.Modifiers.Select(m => new EnvironmentalModifier { Source = m.Source, Target = m.Target, Channel = m.Channel, Value = checked((int)m.Value), StartMonth = m.StartMonth, EndMonth = m.EndMonth }).ToList();
            var labor=new Dictionary<string,long>(StringComparer.Ordinal);
            if(input.PreviousFacts.TryGetValue("nonfarm",out var priorIndustry))foreach(var id in input.Opening.Regions.Keys)labor[id]=priorIndustry.Where(f=>f.Topic=="nonfarm_labor_requested"&&f.Subject==id).Select(f=>f.N("workers")).DefaultIfEmpty(0).Max();
            var result = PlanMonth(cfg,Decode(input.State),accounts,modifiers,input.Month,input.Day,input.Year,input.MonthOfYear,input.Seed,input.Land.Count==0?null:input.Land,labor);
            var plan = new DomainPlan { State = Encode(result.State) };
            foreach (var p in result.Regions) plan.Regions.Add(p.Key,new RegionSettlement { Produced = p.Value.Produced, Consumed = p.Value.Consumed, Births = p.Value.Births, Deaths = p.Value.Deaths, Need = p.Value.Need, AbleWorkers = p.Value.AbleWorkers, NonfarmWorkers = p.Value.NonfarmWorkers, MigrationPressure = p.Value.MigrationPressure, WaterPercent = p.Value.WaterPercent, QualifiedWorkers = p.Value.QualifiedWorkers, QualifiedServiceWorkers = p.Value.QualifiedServiceWorkers });
            foreach (var f in result.Facts)
            {
                var fact = new Fact { Topic = f.Kind, Subject = f.Subject, Basis = string.Join(";",f.Sources) };
                foreach (var p in f.Values) fact.Numbers.Add(p.Key,p.Value); fact.Numbers.Add("month",f.Month); fact.Numbers.Add("day",f.Day); fact.Refs.AddRange(f.Sources); plan.Facts.Add(fact);
            }
            return plan;
        }
    }
}
