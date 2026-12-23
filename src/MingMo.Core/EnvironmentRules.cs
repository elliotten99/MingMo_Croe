using System;
using MingMo.Core.People.Nature;
using MingMo.Core.Continuity;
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
        public long InfrastructureAssetUnits { get; set; }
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
        public bool QualificationTransport { get; set; }
        public int StartYear { get; set; } = 1640;
        public int StartMonth { get; set; } = 1;
        public Dictionary<string, BasinDefinition> Basins { get; set; } = new Dictionary<string, BasinDefinition>(StringComparer.Ordinal);
        public Dictionary<string, RegionEnvironmentDefinition> Regions { get; set; } = new Dictionary<string, RegionEnvironmentDefinition>(StringComparer.Ordinal);
        public NaturePolicy Policy { get; set; } = new NaturePolicy();
    }
    // A detached authoritative opening snapshot, never a second account writer.
    public sealed class PopulationSnapshot
    {
        internal List<Record> ArrivalProgress;
        internal Record HouseholdMonth;
        internal Record VitalMonth;
        internal Record ProductionMonth;
        public Dictionary<string,long> GroupIn { get; set; } = new Dictionary<string,long>(StringComparer.Ordinal);
        public Dictionary<string,long> GroupOut { get; set; } = new Dictionary<string,long>(StringComparer.Ordinal);
        public long People { get; set; }
        public long Grain { get; set; }
        public long Births { get; set; }
        public long Deaths { get; set; }
        public long MigrationIn { get; set; }
        public long MigrationOut { get; set; }
        public long PublicLaborDue { get; set; }
        public long BastFiber { get; set; }
        public long CareMedicine { get; set; }
        public long ServiceLaborDue { get; set; }
        public long Need { get; set; }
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
        public long RechargeLossRemainder { get; set; }
        public long RechargeGainRemainder { get; set; }
        public BasinWaterState Copy() { return (BasinWaterState)MemberwiseClone(); }
    }
    public sealed class RegionEnvironmentState
    {
        public long SoilWater { get; set; }
        public long FrozenWater { get; set; }
        public long FreezeRemainder { get; set; }
        public long InfrastructureDamage { get; set; }
        public long InfrastructureRepaired { get; set; }
        public long FloodExposureWater { get; set; }
        public long FloodDamageCreated { get; set; }
        public long ShockDamageCreated { get; set; }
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
        public int BastCycle { get; set; }
        public int BastStandYear { get; set; }
        public long BastEstablishedUnits { get; set; }
        public long BastWaterUsed { get; set; }
        public long BastWaterNeed { get; set; }
        public int BastWaterPercent { get; set; } = 100;
        public bool BastPriorExposureUnknown { get; set; } = true;
        public long BastProcessingWater { get; set; }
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
        public long PotentialRecharge { get; set; }
        public long RechargeForegone { get; set; }
        public long RechargeAdded { get; set; }
        public long FloodWater { get; set; }
        public long Recharge { get; set; }
        public long PressureLoss { get; set; }
        public long Evaporation { get; set; }
        public long Irrigation { get; set; }
        public long ProcessingUse { get; set; }
        public long Outflow { get; set; }
        public long Spill { get; set; }
        public long ClosingWater { get; set; }
        public BasinWaterLedger Copy() { return (BasinWaterLedger)MemberwiseClone(); }
    }
    public sealed class SoilWaterLedger
    {
        public long OpeningSoil { get; set; }
        public long OpeningFrozen { get; set; }
        public long Frozen { get; set; }
        public long Thawed { get; set; }
        public long Runoff { get; set; }
        public long ClosingFrozen { get; set; }
        public long Irrigation { get; set; }
        public long Evaporation { get; set; }
        public long PressureLoss { get; set; }
        public long ProcessingUse { get; set; }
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
        public long ProcessingUse { get; set; }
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
        public long ProcessingUse { get; set; }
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
        // Bound only while closing an opt-in window. The actual pending
        // receipts stay in the environment domain, separate from monthly rivers.
        internal long DailyTransit;
        internal WaterBudget DailyWindow;
        public WaterTotals Totals { get; set; } = new WaterTotals();
        public Dictionary<string, Record> ShockEvents { get; set; } = new Dictionary<string, Record>(StringComparer.Ordinal);
        public Dictionary<string, Record> Pressure { get; set; } = new Dictionary<string, Record>(StringComparer.Ordinal);
        public Dictionary<string, SocietyState> Society { get; set; } = new Dictionary<string, SocietyState>(StringComparer.Ordinal);
        public EnvironmentState Copy()
        {
            return new EnvironmentState { Schema = Schema, ContentKey = ContentKey, LastMonth = LastMonth, DailyTransit = DailyTransit,
                Basins = Basins.ToDictionary(p => p.Key, p => p.Value.Copy(), StringComparer.Ordinal),
                Regions = Regions.ToDictionary(p => p.Key, p => p.Value.Copy(), StringComparer.Ordinal),
                PendingFlows = PendingFlows.Select(x => x.Copy()).ToList(),
                Ledger = Ledger.ToDictionary(p => p.Key, p => p.Value.Copy(), StringComparer.Ordinal),
                Totals = Totals.Copy(), ShockEvents = ShockEvents.ToDictionary(p=>p.Key,p=>EnvironmentRules.CloneRecord(p.Value),StringComparer.Ordinal), Pressure = Pressure.ToDictionary(p=>p.Key,p=>EnvironmentRules.CloneRecord(p.Value),StringComparer.Ordinal), Society = Society.ToDictionary(p => p.Key, p => p.Value.Copy(), StringComparer.Ordinal) };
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
        public long MedicineUsed { get; set; }
        public long ServiceWorkers { get; set; }
        public long NonfarmWorkers { get; set; }
        public long MigrationPressure { get; set; }
        public long QualifiedWorkers { get; set; }
        public long QualifiedServiceWorkers { get; set; }
        public long ClericalServiceWorkers { get; set; }
        public Dictionary<string,long> ResidentGroups { get; set; } = new Dictionary<string,long>(StringComparer.Ordinal);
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
        internal static long ApplyRate(long amount, int bp, long previous, out long remainder)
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
                Nonnegative(cfg.SoilCapacity); Nonnegative(cfg.OpeningSoilWater);Nonnegative(cfg.InfrastructureAssetUnits);Require(cfg.InfrastructureAssetUnits<=cfg.WaterNeed,"Declared irrigation assets exceed functional local capacity");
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
            if(content.QualificationTransport)Append(b,"qualification_transport/1");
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
                Append(b, x.YieldPerHarvest); Append(b, x.NeedPerMonth); Append(b, x.WaterNeed); Append(b,x.InfrastructureAssetUnits); Append(b, x.SoilCapacity); Append(b, x.OpeningSoilWater); Append(b, x.SoilEvaporationBp);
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
                state.Pressure.Add(id,PopulationPressure.Initial(content.Regions[id].ReferencePeople));
                state.Regions.Add(id, new RegionEnvironmentState { SoilWater = cfg.OpeningSoilWater, CropOpeningSoil = cfg.OpeningSoilWater, AbleWorkers = cfg.ReferencePeople });
                if (cfg.Society != null) state.Society.Add(id, SocietyRules.InitialState(cfg.ReferencePeople, cfg.Society));
            }
            state.Totals.InitialWater = WaterInCustody(state); return state;
        }
        public static long WaterInCustody(EnvironmentState state)
        { return checked(state.Basins.Values.Sum(x => x.Water) + state.Regions.Values.Sum(x => checked(x.SoilWater+x.FrozenWater)) + state.PendingFlows.Sum(x => x.Amount) + state.DailyTransit); }
        public static void ValidateState(EnvironmentDefinition content, EnvironmentState state)
        {
            Require(state != null && state.Schema == "mingmo.environment/1" && state.ContentKey == DefinitionKey(content) && state.LastMonth >= 0, "Environment version or content mismatch");
            Require(state.Basins.Keys.OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(Keys(content.Basins)) && state.Regions.Keys.OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(Keys(content.Regions)), "Missing physical holders");
            Require(state.Society.Keys.OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(Keys(content.Regions).Where(x => content.Regions[x].Society != null)), "Missing social subsets");
            Require(state.Pressure.Keys.OrderBy(x=>x,StringComparer.Ordinal).SequenceEqual(Keys(content.Regions)),"Missing local pressure memory");
            foreach (var id in state.Pressure.Keys) Require(state.Pressure[id].S("schema")=="population-pressure/1"&&state.Pressure[id].N("month")==state.LastMonth,"Pressure clock diverged");
            foreach (var id in Keys(state.Basins))
            {
                var x = state.Basins[id]; Require(x.Water >= 0 && x.Water <= content.Basins[id].StorageCapacity, "Water storage exceeded");
                foreach (long rem in new[] { x.EvaporationRemainder, x.PressureRemainder, x.RechargeRemainder, x.RechargeLossRemainder, x.RechargeGainRemainder }) Require(rem >= 0 && rem < Bp, "Invalid water remainder");
            }
            foreach (var id in Keys(state.Regions))
            {
                var x = state.Regions[id]; var cfg = content.Regions[id];
                Require(x.SoilWater >= 0 && x.FrozenWater >= 0 && x.SoilWater+x.FrozenWater <= cfg.SoilCapacity && x.InfrastructureDamage<=cfg.InfrastructureAssetUnits && x.LastMonth == state.LastMonth && x.CropWaterSum >= 0 && x.CropWaterNeed >= x.CropWaterSum, "Invalid soil/crop state");
                foreach (long n in new[] { x.InfrastructureDamage, x.InfrastructureRepaired, x.FloodExposureWater, x.FloodDamageCreated, x.ShockDamageCreated, x.CropCycle, x.CropStartedMonth, x.LastHarvestMonth, x.CropOpeningSoil, x.CropMonths, x.HungerShortfall, x.PreviousNeed, x.WaterNeed, x.WaterUsed, x.Production, x.AbleWorkers }) Nonnegative(n);
                Require(x.BastCycle >= 0 && x.BastStandYear >= 0 && x.BastEstablishedUnits >= 0 && x.BastProcessingWater >= 0 && x.BastWaterNeed >= 0 && x.BastWaterUsed >= 0 && x.BastWaterUsed <= x.BastWaterNeed && x.BastWaterPercent >= 0 && x.BastWaterPercent <= 100, "Invalid bast stand or actual water");
                Require(x.WaterPercent >= 0 && x.WaterPercent <= 100 && x.FiberWaterPercent >= 0 && x.FiberWaterPercent <= 100 && x.FiberCycle >= 0 && x.FiberWaterNeed >= 0 && x.FiberWaterUsed >= 0 && x.FiberWaterUsed <= x.FiberWaterNeed, "Invalid water percent or fiber exposure");
                foreach (long rem in new[] { x.SoilEvaporationRemainder, x.PressureRemainder, x.FreezeRemainder }) Require(rem >= 0 && rem < Bp, "Invalid soil remainder");
                Require(x.ProductionRemainder >= 0 && x.ProductionRemainder < cfg.ReferencePeople*Bp*Bp && x.NeedRemainder >= 0 && x.NeedRemainder < cfg.ReferencePeople && x.BirthRemainder >= 0 && x.BirthRemainder < Bp*Bp && x.DeathRemainder >= 0 && x.DeathRemainder < Bp*Bp, "Invalid demographic remainder");
                if (cfg.Society != null) { SocietyRules.ValidateState(state.Society[id]); Require(state.Society[id].LastMonth == state.LastMonth, "Social clock diverged"); }
            }
            foreach(var shock in state.ShockEvents)
            {
                var e=shock.Value;Require(content.Regions.ContainsKey(e.S("region"))&&e.N("accepted_month")>0&&e.N("accepted_month")<=state.LastMonth&&e.N("exposure_bp")>=0&&e.N("exposure_bp")<=Bp&&e.N("damage_applied")>=0&&e.N("damage_applied")<=e.N("asset_capacity"),"Orphan or invalid applied infrastructure event");
                Require(shock.Key==Uri.EscapeDataString(e.S("source"))+"/"+Uri.EscapeDataString(e.S("region")),"Infrastructure event identity changed");
            }
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var f in state.PendingFlows)
                Require(f != null && content.Basins.ContainsKey(f.Origin) && f.Destination == content.Basins[f.Origin].Downstream && f.Amount > 0 && f.Amount <= content.Basins[f.Origin].DownstreamCapacity && f.DepartedMonth == state.LastMonth && f.DueMonth == state.LastMonth+1 && f.Id == f.Origin+"/"+f.DepartedMonth.ToString(CultureInfo.InvariantCulture) && ids.Add(f.Id), "Orphan or duplicate river flow");
            var t = state.Totals;
            foreach (long n in new[] { t.InitialWater, t.Recharge, t.Evaporation, t.PressureLoss, t.CropUse, t.ProcessingUse, t.Spill }) Nonnegative(n);
            Require((BigInteger)t.InitialWater+t.Recharge == (BigInteger)WaterInCustody(state)+t.Evaporation+t.PressureLoss+t.CropUse+t.ProcessingUse+t.Spill, "Saved water is not conserved");
        }
        internal static int Variation(long seed, string id, int month, int range)
        {
            using (var sha = SHA256.Create())
            {
                var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(seed.ToString(CultureInfo.InvariantCulture)+"|"+id+"|"+month.ToString(CultureInfo.InvariantCulture)+"|basin_recharge"));
                ulong value = 0; for (int i = 0; i < 8; ++i) value = (value << 8) | bytes[i];
                return (int)(value%(ulong)(2*range+1))-range;
            }
        }
        internal static List<EnvironmentalModifier> ActiveModifiers(EnvironmentDefinition content, IReadOnlyList<EnvironmentalModifier> modifiers, int month)
        {
            var unique = new Dictionary<string, EnvironmentalModifier>(StringComparer.Ordinal);
            foreach (var m in modifiers)
            {
                Require(m != null, "Missing physical modifier"); if (m.Channel != "water_loss_bp"&&m.Channel!="recharge_loss_bp"&&m.Channel!="recharge_gain_bp"&&m.Channel!="freeze_water_bp"&&m.Channel!="infrastructure_shock_bp") continue;
                Require(!string.IsNullOrWhiteSpace(m.Source) && m.Target != null && m.StartMonth > 0 && m.EndMonth >= m.StartMonth, "Orphan physical modifier"); Rate(m.Value);
                string target = m.Target;
                if(m.Channel=="recharge_loss_bp"||m.Channel=="recharge_gain_bp"){if(!target.StartsWith("basin/",StringComparison.Ordinal))target="basin/"+target;Require(content.Basins.ContainsKey(target.Substring(6)),"Recharge exposure needs a real basin");}
                else if(m.Channel=="freeze_water_bp"||m.Channel=="infrastructure_shock_bp"){if(!target.StartsWith("region/",StringComparison.Ordinal))target="region/"+target;Require(content.Regions.ContainsKey(target.Substring(7)),"Cold exposure needs a real regional soil holder");}
                else if (target.StartsWith("region/",StringComparison.Ordinal)) Require(content.Regions.ContainsKey(target.Substring(7)),"Unknown regional physical target");
                else if (target.StartsWith("basin/",StringComparison.Ordinal)) Require(content.Basins.ContainsKey(target.Substring(6)),"Unknown basin physical target");
                else { bool region = content.Regions.ContainsKey(target), basin = content.Basins.ContainsKey(target); Require(region != basin,"Physical target is missing or ambiguous; qualify region/ or basin/"); target = (region ? "region/" : "basin/")+target; }
                var key = m.Source.Length+":"+m.Source+target.Length+":"+target+"/"+m.Channel;
                if (unique.TryGetValue(key, out var old)) Require(old.Value == m.Value && old.StartMonth == m.StartMonth && old.EndMonth == m.EndMonth, "Conflicting physical source identity");
                else unique.Add(key, new EnvironmentalModifier { Source = m.Source, Target = target, Channel = m.Channel, Value = m.Value, StartMonth = m.StartMonth, EndMonth = m.EndMonth });
            }
            var active=unique.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Value).Where(x => x.StartMonth <= month && month <= x.EndMonth).ToList();
            Require(!active.GroupBy(x=>x.Source,StringComparer.Ordinal).Any(g=>g.Select(x=>x.Channel).Distinct(StringComparer.Ordinal).Count()>1),"One physical effect group cannot debit both recharge and held water");return active;
        }
        internal static Dictionary<string, long> Allocate(long available, Dictionary<string, long> requested)
        {
            var sum = requested.Values.Sum(); var result = new Dictionary<string, long>(StringComparer.Ordinal);
            long volume = Math.Min(available, sum), left = volume;
            foreach (var id in Keys(requested)) { long rem; long part = sum == 0 ? 0 : Quotient((BigInteger)volume*requested[id], sum, out rem); result.Add(id, part); left -= part; }
            foreach (var id in Keys(requested)) if (left > 0 && result[id] < requested[id]) { ++result[id]; --left; }
            return result;
        }
        private static Dictionary<string,long> PartitionWater(long amount,Dictionary<string,long> weights)
        {
            long total=weights.Values.Sum();var result=weights.ToDictionary(p=>p.Key,p=>0L,StringComparer.Ordinal);
            if(total==0){Require(amount==0,"Water demand has no active crop");return result;}
            var fractions=new Dictionary<string,long>(StringComparer.Ordinal);long left=amount;
            foreach(var id in Keys(weights)){long rem;result[id]=Quotient((BigInteger)amount*weights[id],total,out rem);fractions.Add(id,rem);left-=result[id];}
            foreach(var id in fractions.OrderByDescending(p=>p.Value).ThenBy(p=>p.Key,StringComparer.Ordinal).Select(p=>p.Key))if(left>0){result[id]++;left--;}
            return result;
        }
        public static EnvironmentPlan PlanMonth(EnvironmentDefinition content, EnvironmentState state,
            IReadOnlyDictionary<string, PopulationSnapshot> accounts, IReadOnlyList<EnvironmentalModifier> modifiers,
            int month, int day, int year, int monthOfYear, long seed,
            IReadOnlyDictionary<string, Record> land = null, IReadOnlyDictionary<string, long> nonfarm = null,
            IReadOnlyDictionary<string,long> processing = null, IReadOnlyDictionary<string,Record> recovery = null,
            IReadOnlyDictionary<string,long> waterCapacity = null, IReadOnlyDictionary<string,ShelterWorkPressure> shelter = null,
            IReadOnlyDictionary<string,Record> clericalTraining = null,
            IReadOnlyDictionary<string,(long Need,long Consumed)> dailyRations = null,
            IReadOnlyDictionary<string,Fact> priorLife = null, bool boundPriorCare = true, bool annual = false)
        {
            ValidateDefinition(content); ValidateState(content, state);
            bool dailyRationsPosted = dailyRations != null && dailyRations.Count > 0;
            if (dailyRationsPosted)
                Require(dailyRations.Count == content.Regions.Count && content.Regions.Keys.All(id =>
                    dailyRations.TryGetValue(id, out var ration) && ration.Need >= 0 &&
                    ration.Consumed >= 0 && ration.Consumed <= ration.Need),
                    "Daily ration settlement must cover every active region with a valid actual debit");
            Require(!content.QualificationTransport || clericalTraining==null || clericalTraining.Count==0,"General qualification transport does not authorize specialized training");
            Require(month == state.LastMonth+1 && day >= 0 && seed >= 0, "Environment requires a consecutive World month");
            var date = SeasonalWindow.Resolve(content.StartYear,content.StartMonth,month,annual);
            Require(year == date.Year && monthOfYear == date.Season, "Wrong authoritative calendar");
            Require(accounts != null && accounts.Keys.OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(Keys(content.Regions)) && modifiers != null, "Incomplete account snapshot");
            foreach (var a in accounts.Values) { Require(a != null, "Missing account"); foreach (long n in new[] { a.People, a.Grain, a.Births, a.Deaths, a.MigrationIn, a.MigrationOut, a.PublicLaborDue, a.BastFiber, a.CareMedicine, a.ServiceLaborDue }) Nonnegative(n); }
            if(waterCapacity!=null)foreach(var cap in waterCapacity)Require(content.Regions.ContainsKey(cap.Key)&&cap.Value>=0,"Unknown or negative classified water capacity");
            var active = ActiveModifiers(content, modifiers, month); var next = state.Copy();
            var plan = new EnvironmentPlan { State = next };
            bool posted = state.DailyWindow != null;
            var budget = state.DailyWindow?.Copy() ?? new WaterBudget { OpeningWater = WaterInCustody(state) };
            if (!posted)
            {
                foreach (var id in Keys(state.Basins)) budget.Basins.Add(id, new BasinWaterLedger { OpeningWater = state.Basins[id].Water });
                foreach (var id in Keys(state.Regions)) budget.Regions.Add(id, new SoilWaterLedger { OpeningSoil = state.Regions[id].SoilWater, OpeningFrozen=state.Regions[id].FrozenWater });
                foreach (var f in next.PendingFlows)
                {
                    next.Basins[f.Destination].Water = checked(next.Basins[f.Destination].Water+f.Amount); budget.Basins[f.Destination].Incoming += f.Amount;
                    plan.Facts.Add(new EnvironmentFact { Kind = "basin_water_arrived", Subject = f.Id, Month = month, Day = day, Values = new Dictionary<string, long> { ["amount"] = f.Amount } });
                }
            }
            next.PendingFlows.Clear(); var demands = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (var id in Keys(content.Regions))
            {
                var r = next.Regions[id]; var cfg = content.Regions[id]; r.BastProcessingWater = 0;r.InfrastructureRepaired=0;r.FloodExposureWater=0;r.FloodDamageCreated=0;r.ShockDamageCreated=0;
                if(recovery!=null&&recovery.TryGetValue(id,out var restoration)){long service=Math.Max(0,restoration.N("reconstruction_units"));r.InfrastructureRepaired=Math.Min(service,r.InfrastructureDamage);r.InfrastructureDamage-=r.InfrastructureRepaired;}
                foreach(var shock in active.Where(m=>m.Target=="region/"+id&&m.Channel=="infrastructure_shock_bp"))
                {
                    string eventKey=Uri.EscapeDataString(shock.Source)+"/"+Uri.EscapeDataString(id);
                    if(next.ShockEvents.ContainsKey(eventKey))continue;
                    long remaining=Math.Max(0,cfg.InfrastructureAssetUnits-r.InfrastructureDamage);
                    bool classifiedWater=waterCapacity!=null&&waterCapacity.ContainsKey(id);
                    long damaged=classifiedWater?0:checked((long)((BigInteger)remaining*shock.Value/Bp));r.InfrastructureDamage+=damaged;r.ShockDamageCreated+=damaged;
                    var received=new Record();received.Text["source"]=shock.Source;received.Text["region"]=id;received.Text["asset_kind"]="declared_irrigation_capacity";
                    received.Numbers["accepted_month"]=month;received.Numbers["exposure_bp"]=shock.Value;received.Numbers["asset_capacity"]=cfg.InfrastructureAssetUnits;received.Numbers["undamaged_before"]=remaining;received.Numbers["damage_applied"]=damaged;received.Numbers["infrastructure_after"]=r.InfrastructureDamage;
                    if(classifiedWater)received.Numbers["classified_water_owner"]=1;
                    next.ShockEvents.Add(eventKey,received);
                    plan.Facts.Add(new EnvironmentFact{Kind="infrastructure_shock_received",Subject=id,Month=month,Day=day,Sources=new List<string>{shock.Source},Values=new Dictionary<string,long>(received.Numbers,StringComparer.Ordinal)});
                }
                if (posted)
                {
                    // Frost, losses, release, arrivals and actual crop demand were
                    // settled on the World clock. Keep the quantities for yield.
                    if (waterCapacity != null && waterCapacity.TryGetValue(id, out var limit))
                        plan.Facts.Add(new EnvironmentFact { Kind="classified_water_capacity", Subject=id, Month=month, Day=day,
                            Values=new Dictionary<string,long>{{"capacity",limit},{"water_need",r.WaterNeed},{"legacy_damage_ignored",r.InfrastructureDamage}}});
                    continue;
                }
                bool cold=active.Any(m=>m.Target=="region/"+id&&m.Channel=="freeze_water_bp"&&m.Value>0);
                if(!cold&&r.FrozenWater>0){long thaw=Math.Max(1,(r.FrozenWater+3)/4);r.FrozenWater-=thaw;r.SoilWater+=thaw;budget.Regions[id].Thawed=thaw;}
                long rem; long evaporated = ApplyRate(r.SoilWater, cfg.SoilEvaporationBp, r.SoilEvaporationRemainder, out rem); r.SoilEvaporationRemainder = rem;
                r.SoilWater -= evaporated; budget.Evaporation += evaporated; budget.Regions[id].Evaporation = evaporated;
                r.WaterNeed = land != null && land.TryGetValue(id,out var rights) ? checked((long)((BigInteger)cfg.WaterNeed*rights.N("water_need_bp")/Bp)) : (cfg.GrowingMonths.Contains(monthOfYear) ? cfg.WaterNeed : 0);
                long demand=checked(r.WaterNeed+cfg.SoilCapacity-r.SoilWater-r.FrozenWater);
                if(waterCapacity!=null&&waterCapacity.TryGetValue(id,out var classifiedCapacity))
                {
                    demand=Math.Min(demand,classifiedCapacity);
                    plan.Facts.Add(new EnvironmentFact{Kind="classified_water_capacity",Subject=id,Month=month,Day=day,
                        Values=new Dictionary<string,long>{{"capacity",classifiedCapacity},{"water_need",r.WaterNeed},{"legacy_damage_ignored",r.InfrastructureDamage}}});
                }
                else if(r.InfrastructureDamage>0)demand=Math.Min(demand,Math.Max(0,cfg.WaterNeed-r.InfrastructureDamage));
                demands.Add(id,demand);
            }
            foreach (var id in Keys(content.Basins))
            {
                var cfg = content.Basins[id]; var b = next.Basins[id]; var row = budget.Basins[id]; long rem;
                var allSources=active.Where(x=>x.Target=="basin/"+id).ToList();
                var sources = allSources.Where(x=>x.Channel=="water_loss_bp").ToList();
                if (!posted)
                {
                    row.PotentialRecharge = ApplyRate(cfg.RechargeByMonth[monthOfYear-1], (int)Bp+Variation(seed, id, month, content.Policy.WeatherVariationBp), b.RechargeRemainder, out rem); b.RechargeRemainder = rem;
                    row.RechargeForegone=ApplyRate(row.PotentialRecharge,(int)Math.Min(Bp,allSources.Where(x=>x.Channel=="recharge_loss_bp").Sum(x=>(long)x.Value)),b.RechargeLossRemainder,out rem);b.RechargeLossRemainder=rem;
                    row.RechargeAdded=ApplyRate(row.PotentialRecharge,(int)Math.Min(Bp,allSources.Where(x=>x.Channel=="recharge_gain_bp").Sum(x=>(long)x.Value)),b.RechargeGainRemainder,out rem);b.RechargeGainRemainder=rem;
                    row.Recharge=row.PotentialRecharge-row.RechargeForegone+row.RechargeAdded;
                    b.Water = checked(b.Water+row.Recharge); budget.Recharge += row.Recharge;
                    row.PressureLoss = ApplyRate(b.Water, (int)Math.Min(Bp, sources.Sum(x => (long)x.Value)), b.PressureRemainder, out rem); b.PressureRemainder = rem;
                    b.Water -= row.PressureLoss; budget.PressureLoss += row.PressureLoss;
                    row.Evaporation = ApplyRate(b.Water, cfg.EvaporationBp, b.EvaporationRemainder, out rem); b.EvaporationRemainder = rem;
                    b.Water -= row.Evaporation; budget.Evaporation += row.Evaporation;
                    var wanted = Keys(content.Regions).Where(r => content.Regions[r].Basin == id).ToDictionary(r => r, r => demands[r], StringComparer.Ordinal);
                    var allocated = Allocate(Math.Min(b.Water, cfg.ReleaseCapacity), wanted);
                    row.Irrigation = allocated.Values.Sum(); b.Water -= row.Irrigation;
                    foreach (var pair in allocated) { next.Regions[pair.Key].SoilWater += pair.Value; budget.Regions[pair.Key].Irrigation += pair.Value; }
                }
                var processingWants = Keys(content.Regions).Where(rid => content.Regions[rid].Basin == id)
                    .ToDictionary(rid => rid, rid => processing != null && processing.TryGetValue(rid,out var request) ? PlantMaterials.ProcessingDemand(
                        Math.Min(request, accounts[rid].ProductionMonth?.N("prod_bast_prepared", request) ?? request), accounts[rid].BastFiber) : 0, StringComparer.Ordinal);
                var processingGranted=Allocate(b.Water,processingWants);
                row.ProcessingUse=processingGranted.Values.Sum();b.Water-=row.ProcessingUse;budget.ProcessingUse+=row.ProcessingUse;
                foreach(var grant in processingGranted)next.Regions[grant.Key].BastProcessingWater=grant.Value;
                if (!posted)
                {
                    row.Outflow = cfg.Downstream == null ? 0 : Math.Min(b.Water, cfg.DownstreamCapacity);
                    if (row.Outflow > 0) { b.Water -= row.Outflow; next.PendingFlows.Add(new RiverFlow { Id = id+"/"+month.ToString(CultureInfo.InvariantCulture), Origin = id, Destination = cfg.Downstream, Amount = row.Outflow, DepartedMonth = month, DueMonth = month+1 }); }
                    row.Spill = Math.Max(0, b.Water-cfg.StorageCapacity); b.Water -= row.Spill; budget.Spill += row.Spill;
                    row.FloodWater=Math.Min(row.Spill,row.RechargeAdded);
                }
                row.ClosingWater = b.Water;
                if(row.FloodWater>0)
                {
                    var exposed=Allocate(row.FloodWater,Keys(content.Regions).Where(rid=>content.Regions[rid].Basin==id).ToDictionary(rid=>rid,rid=>content.Regions[rid].SoilCapacity,StringComparer.Ordinal));
                    foreach(var exposure in exposed){var r=next.Regions[exposure.Key];r.FloodExposureWater=exposure.Value;r.FloodDamageCreated=waterCapacity!=null&&waterCapacity.ContainsKey(exposure.Key)?0:Math.Min(Math.Max(0,content.Regions[exposure.Key].InfrastructureAssetUnits-r.InfrastructureDamage),(exposure.Value+3)/4);r.InfrastructureDamage+=r.FloodDamageCreated;}
                }
                plan.Facts.Add(new EnvironmentFact { Kind = "basin_water_settled", Subject = id, Month = month, Day = day, Sources = allSources.Select(x => x.Source).Distinct(StringComparer.Ordinal).ToList(), Values = new Dictionary<string, long> { ["potential_recharge"] = row.PotentialRecharge, ["recharge_foregone"] = row.RechargeForegone, ["recharge_added"] = row.RechargeAdded, ["flood_water"] = row.FloodWater, ["recharge"] = row.Recharge, ["pressure_loss"] = row.PressureLoss, ["irrigation"] = row.Irrigation, ["processing_use"] = row.ProcessingUse, ["closing_water"] = row.ClosingWater } });
            }
            foreach (var id in Keys(content.Regions))
            {
                var cfg = content.Regions[id]; var r = next.Regions[id]; var a = accounts[id]; var soil = budget.Regions[id]; long rem;
                var sources = active.Where(x => x.Target == "region/"+id&&x.Channel=="water_loss_bp").ToList();
                var freezing=active.Where(x=>x.Target=="region/"+id&&x.Channel=="freeze_water_bp").ToList();
                long used = soil.CropUse;
                if (!posted)
                {
                    soil.PressureLoss = ApplyRate(r.SoilWater, (int)Math.Min(Bp, sources.Sum(x => (long)x.Value)), r.PressureRemainder, out rem); r.PressureRemainder = rem;
                    r.SoilWater -= soil.PressureLoss; budget.PressureLoss += soil.PressureLoss;
                    long freeze=ApplyRate(r.SoilWater,(int)Math.Min(Bp,freezing.Sum(x=>(long)x.Value)),r.FreezeRemainder,out rem);r.FreezeRemainder=rem;freeze=Math.Min(freeze,Math.Max(0,cfg.SoilCapacity-r.FrozenWater));r.SoilWater-=freeze;r.FrozenWater+=freeze;soil.Frozen=freeze;
                    long rootAccess=r.FrozenWater==0?r.WaterNeed:Quotient((BigInteger)r.WaterNeed*Math.Max(0,cfg.SoilCapacity-r.FrozenWater),Math.Max(1,cfg.SoilCapacity),out rem);
                    used = Math.Min(r.SoilWater, Math.Min(r.WaterNeed,rootAccess)); r.SoilWater -= used; soil.CropUse = used; budget.CropUse += used;
                    soil.Runoff=Math.Max(0,r.SoilWater+r.FrozenWater-cfg.SoilCapacity);r.SoilWater-=soil.Runoff;budget.Spill+=soil.Runoff;soil.ClosingSoil = r.SoilWater;soil.ClosingFrozen=r.FrozenWater;
                }
                if (month > 1 && r.LastHarvestMonth == month-1) { ++r.CropCycle; r.CropStartedMonth = month; r.CropOpeningSoil = soil.OpeningSoil; r.PriorCropExposureUnknown = false; r.CropWaterSum = 0; r.CropWaterNeed = 0; r.CropMonths = 0; }
                long grainWaterNeed=r.WaterNeed, grainWaterUsed=used, fiberNeed=0, fiberUsed=0, bastNeed=0, bastUsed=0;
                Record landRow=null;
                if(land!=null&&land.TryGetValue(id,out landRow))
                {
                    long area=landRow.N("land_units"), grain=landRow.N("grain_land_units"), fiber=landRow.N("fiber_land_units"), bast=landRow.N("bast_land_units"), activeGrain=landRow.N("grain_active_units"), activeFiber=landRow.N("fiber_active_units"), activeBast=landRow.N("bast_active_units");
                    Require(area>0&&grain>=0&&fiber>=0&&bast>=0&&grain+fiber+bast<=landRow.N("operating_units")&&landRow.N("operating_units")<=area&&activeGrain>=0&&activeGrain<=grain&&activeFiber>=0&&activeFiber<=fiber&&activeBast>=0&&activeBast<=bast,"Invalid same-batch land authority");
                    long reserved=a.ProductionMonth?.N("garden_taken")??0;
                    long plotNeed=a.ProductionMonth?.N("garden_need")??0,plotUse=a.ProductionMonth?.N("garden_used")??0;
                    Require(reserved>=0 && reserved<=activeGrain && plotUse>=0 && plotUse<=plotNeed && plotUse<=used &&
                        used-plotUse<=r.WaterNeed-plotNeed,"Invalid split of actual crop water");
                    var field = a.ProductionMonth;
                    if (field != null && field.Numbers.ContainsKey("grain_need"))
                    {
                        grainWaterNeed = field.N("grain_need"); grainWaterUsed = field.N("grain_used");
                        fiberNeed = field.N("cotton_need"); fiberUsed = field.N("cotton_used");
                        bastNeed = field.N("bast_need"); bastUsed = field.N("bast_used");
                        Require(grainWaterNeed + fiberNeed + bastNeed == r.WaterNeed - plotNeed &&
                            grainWaterUsed + fiberUsed + bastUsed == used - plotUse &&
                            grainWaterUsed <= grainWaterNeed && fiberUsed <= fiberNeed && bastUsed <= bastNeed,
                            "Daily crop shares do not reconcile");
                    }
                    else
                    {
                        var weights=new Dictionary<string,long>(StringComparer.Ordinal){{"grain",checked((activeGrain-reserved)*Bp)},{"cotton",checked(activeFiber*Bp)},{"bast",PlantMaterials.WaterWeight(landRow)}};
                        var needs=PartitionWater(r.WaterNeed-plotNeed,weights);var uses=Allocate(used-plotUse,needs);
                        grainWaterNeed=needs["grain"];grainWaterUsed=uses["grain"];fiberNeed=needs["cotton"];fiberUsed=uses["cotton"];bastNeed=needs["bast"];bastUsed=uses["bast"];
                    }
                    int bastCycle=checked((int)landRow.N("bast_cycle"));
                    if(bastCycle>0&&r.BastCycle!=bastCycle){r.BastCycle=bastCycle;r.BastWaterUsed=0;r.BastWaterNeed=0;r.BastPriorExposureUnknown=monthOfYear>landRow.N("bast_start_month");}
                    int standYear=checked((int)landRow.N("bast_season"));
                    if(standYear>0&&r.BastStandYear!=standYear){r.BastStandYear=standYear;r.BastEstablishedUnits=0;}
                    r.BastWaterUsed+=bastUsed;r.BastWaterNeed+=bastNeed;
                    r.BastWaterPercent=r.BastWaterNeed==0?100:(int)Quotient((BigInteger)r.BastWaterUsed*100,r.BastWaterNeed,out rem);
                    int cycle=checked((int)landRow.N("fiber_cycle"));
                    if(cycle>0&&r.FiberCycle!=cycle){r.FiberCycle=cycle;r.FiberWaterUsed=0;r.FiberWaterNeed=0;r.FiberPriorExposureUnknown=monthOfYear>landRow.N("fiber_start_month");}
                    r.FiberWaterUsed+=fiberUsed;r.FiberWaterNeed+=fiberNeed;
                    r.FiberWaterPercent=r.FiberWaterNeed==0?100:(int)Quotient((BigInteger)r.FiberWaterUsed*100,r.FiberWaterNeed,out rem);
                }
                if (cfg.GrowingMonths.Contains(monthOfYear)) { r.CropWaterSum += grainWaterUsed; r.CropWaterNeed += grainWaterNeed; ++r.CropMonths; }
                long cropBp = r.CropWaterNeed > 0 ? Quotient((BigInteger)r.CropWaterSum*Bp, r.CropWaterNeed, out rem) : Bp;
                long previousRatio = Math.Min(Bp, Quotient((BigInteger)r.HungerShortfall*Bp, Math.Max(1, r.PreviousNeed), out rem));
                long lost = Quotient((BigInteger)a.People*previousRatio*content.Policy.MaxHungerLaborLossBp+Bp*Bp-1, Bp*Bp, out rem);
                Record priorFood=null,priorSocial=null,completedRecovery=null;
                var previousRegion=state.Regions[id];
                if(previousRegion.LastMonth>0){priorFood=new Record();priorFood.Numbers["need"]=previousRegion.PreviousNeed;priorFood.Numbers["consumed"]=previousRegion.PreviousNeed-previousRegion.HungerShortfall;priorFood.Numbers["production"]=previousRegion.Production;}
                if(state.Society.TryGetValue(id,out var previousSociety)&&previousSociety.Ledger.TryGetValue((month-1).ToString(CultureInfo.InvariantCulture),out var priorAudit))priorSocial=Scalars(priorAudit);
                if(recovery!=null&&recovery.TryGetValue(id,out var actualRecovery)){completedRecovery=CloneRecord(actualRecovery);completedRecovery.Numbers["reconstruction_units"]=Math.Max(0,completedRecovery.N("reconstruction_units")-r.InfrastructureRepaired);}
                // The receipt preserves all completed public work. Only the part
                // reaching a remaining care case can improve resident health.
                if (completedRecovery != null && completedRecovery.N("care_units") > 0)
                    completedRecovery.Numbers["care_units"] = previousSociety == null ? 0 :
                        Math.Min(completedRecovery.N("care_units"), SocietyRules.WaitingAfterMovement(previousSociety, a));
                if (a.HouseholdMonth != null)
                {
                    // A public handover contributes to exactly one course.
                    // A dispensary issue may have preceded completion by months.
                    if (completedRecovery != null) completedRecovery.Numbers["care_units"] = 0;
                    if (priorSocial != null)
                    {
                        priorSocial.Numbers["care_completed"] = a.HouseholdMonth.N("treatment_prior_completed");
                        priorSocial.Numbers["medicine_used"] = a.HouseholdMonth.N("treatment_prior_medicated");
                    }
                }
                var actualResidents=new Account{People=a.People,Grain=a.Grain,Need=a.Need,Births=a.Births,Deaths=a.Deaths,MigrationIn=a.MigrationIn,MigrationOut=a.MigrationOut};
                Fact life = priorLife == null ? null : priorLife[id];
                var pressure=PopulationPressure.Advance(id,month,state.Pressure[id],actualResidents,priorFood,priorSocial,completedRecovery,life,boundPriorCare,a.VitalMonth);next.Pressure[id]=pressure.State;
                long persistentLoss=Quotient((BigInteger)a.People*pressure.NutritionWorkLossBp+Bp-1,Bp,out rem);lost=Math.Max(lost,persistentLoss);
                long medicineUsed=0,serviceWorkers=0;SocietyPlan currentSociety=null;
                long workers = Math.Max(0, a.People-lost), units = workers, reference = cfg.ReferencePeople, qualified = 0, qualifiedService = 0;
                if (cfg.Society != null)
                {
                    var society = SocietyRules.PlanMonth(id, month, cfg, next.Society[id], a, workers, completedRecovery==null?0:Math.Max(0,completedRecovery.N("care_units")), pressure.FrailtyBp, pressure.State.N("nutrition_debt_bp")<6000, pressure.State.N("nutrition_debt_bp")<2500&&pressure.State.N("recovery_months")>=2&&a.Grain>=a.Need,clericalTraining!=null&&clericalTraining.TryGetValue(id,out var completedClerical)?completedClerical:null);
                    if (a.VitalMonth != null)
                        SocietyRules.ProjectVitalAudit(society.Audit, a.VitalMonth);
                    currentSociety=society;
                    next.Society[id] = society.State; workers = society.ProductiveWorkers; units = society.ProductiveUnits; reference = society.ReferenceWorkers; qualified = society.QualifiedWorkers; qualifiedService = society.QualifiedServiceWorkers; medicineUsed=society.MedicineUsed;serviceWorkers=society.ServiceWorkers; pressure.Audit.Numbers["care_waiting"]=society.Audit.CareWaiting;
                    var values = society.Audit.Values();
                    if (a.HouseholdMonth != null)
                        foreach (var metric in a.HouseholdMonth.Numbers) values.Add(metric.Key, metric.Value);
                    plan.Facts.Add(new EnvironmentFact { Kind = "region_social_settled", Subject = id, Month = month, Day = day, Values = values });
                }
                else {serviceWorkers=Math.Min(workers,a.ServiceLaborDue);workers-=serviceWorkers;workers -= Math.Min(workers, a.PublicLaborDue); units = workers; }
                if(shelter!=null&&shelter.TryGetValue(id,out var housing))
                {
                    long beforeHousing=workers,housingLoss=AssetExposureRules.WorkLoss(housing,workers,a.People);
                    workers-=housingLoss;units=beforeHousing==0?0:Quotient((BigInteger)units*workers,beforeHousing,out rem);
                    pressure.Audit.Numbers["housing_work_loss"]=housingLoss;
                    var socialFact=plan.Facts.LastOrDefault(f=>f.Kind=="region_social_settled"&&f.Subject==id);
                    if(socialFact!=null){socialFact.Values["housing_work_loss"]=housingLoss;socialFact.Values["productive_after_housing"]=workers;}
                    plan.Facts.Add(new EnvironmentFact{Kind="housing_labor_settled",Subject=id,Month=month,Day=day,
                        Sources=housing.Basis.Length==0?new List<string>():new List<string>{housing.Basis},
                        Values=new Dictionary<string,long>{{"assessed",housing.Assessed?1:0},{"source_month",housing.SourceMonth},
                            {"unhoused_stayers",housing.UnhousedStayers},{"work_loss_bp",housing.WorkLossBp},
                            {"workers_before",beforeHousing},{"workers_lost",housingLoss},{"workers_after",workers}}});
                }
                long beforeAllocation=workers;
                long landWork=landRow==null?0:Math.Min(workers,Math.Max(0,landRow.N("land_labor_due")));
                landWork=ProductionClock.FieldWork(a.ProductionMonth,"prod_land_days",landWork);
                workers-=landWork;
                long bastEstablishmentWorkers=0;
                if(landRow!=null&&landRow.N("bast_land_units")>r.BastEstablishedUnits&&monthOfYear==landRow.N("bast_first_start_month"))
                {
                    long perLand=landRow.N("bast_establishment_labor_per_land");Require(perLand>0,"Unknown bast establishment labour");
                    long available=ProductionClock.FieldWork(a.ProductionMonth,"prod_establish_days",workers);
                    long establish=Math.Min(landRow.N("bast_land_units")-r.BastEstablishedUnits,available/perLand);
                    bastEstablishmentWorkers=checked(establish*perLand);workers-=bastEstablishmentWorkers;r.BastEstablishedUnits+=establish;
                }
                long industryWanted=nonfarm!=null&&nonfarm.TryGetValue(id,out var requested)?requested:0;Require(industryWanted>=0,"Negative industrial labour request");
                industryWanted=ProductionClock.Allocate(a.ProductionMonth,workers,industryWanted,landRow?.N("grain_land_units")??0,
                    id,day,month,plan.Facts,out long grainSeconds);
                long industrialWorkers=Math.Min(workers,industryWanted);workers-=industrialWorkers;
                bool timedField = a.ProductionMonth != null && a.ProductionMonth.Numbers.ContainsKey("prod_days");
                if (!timedField) units=beforeAllocation==0?0:Quotient((BigInteger)units*workers,beforeAllocation,out rem);
                long potential=cfg.YieldPerHarvest;
                if(landRow!=null)
                {
                    long area=ProductionClock.GrainArea(a.ProductionMonth,landRow.N("grain_land_units"));
                    potential=Quotient((BigInteger)potential*area,landRow.N("land_units"),out rem);
                }
                if(landRow!=null||industryWanted>0)plan.Facts.Add(new EnvironmentFact{Kind="industrial_labor",Subject=id,Month=month,Day=day,Values=new Dictionary<string,long>{{"workers",industrialWorkers},{"requested",industryWanted},{"land_labor_used",landWork},{"bast_establishment_workers",bastEstablishmentWorkers},{"bast_established_units",r.BastEstablishedUnits},{"agricultural_workers",workers}}});
                long produced = 0; bool harvest = cfg.HarvestMonths.Contains(monthOfYear);
                if (harvest)
                {
                    r.LastHarvestMonth = month;
                    BigInteger output = (BigInteger)potential * units * cfg.YieldByMonthBp[monthOfYear-1] * cropBp;
                    // Scale once at the output boundary. Rounding down to
                    // workers here would discard a partly worked harvest.
                    // Keep the existing numerator scale for saved fractions.
                    if (timedField)
                        output = beforeAllocation == 0 ? 0 : output * grainSeconds /
                            ((BigInteger)beforeAllocation * ProductionClock.PeriodSeconds);
                    if (a.ProductionMonth != null && a.ProductionMonth.Numbers.TryGetValue("soil_yield_bp", out long soilBp))
                        output = SoilClock.ApplyYield(output, soilBp);
                    produced = Quotient(output + r.ProductionRemainder, checked(Math.Max(1, reference)*Bp*Bp), out rem);
                    r.ProductionRemainder = rem;
                }
                long need, consumed;
                if (dailyRationsPosted)
                {
                    // These meals are already posted. A harvest at this cutoff
                    // can feed future days, not settle the preceding window.
                    var actual = dailyRations[id];
                    need = actual.Need;
                    consumed = actual.Consumed;
                }
                else
                {
                    need = Quotient((BigInteger)cfg.NeedPerMonth * a.People + r.NeedRemainder, cfg.ReferencePeople, out rem);
                    r.NeedRemainder = rem;
                    consumed = Math.Min(need, checked(a.Grain + produced));
                }
                long unmet = need - consumed;
                long currentRatio = Math.Min(Bp, Quotient((BigInteger)unmet*Bp, Math.Max(1, need), out rem));
                long births, deaths, estimatedDeaths, closingPeople;
                if (a.VitalMonth != null)
                {
                    births = a.VitalMonth.N("month_births");
                    estimatedDeaths = deaths = a.VitalMonth.N("month_deaths");
                    closingPeople = a.People;
                    plan.Facts.Add(new EnvironmentFact { Kind = "resident_exposure_settled", Subject = id,
                        Month = month, Day = day, Values = new Dictionary<string, long>(a.VitalMonth.Numbers, StringComparer.Ordinal) });
                }
                else
                {
                    births = Quotient((BigInteger)a.People*content.Policy.BirthRateBp*(Bp-previousRatio)+r.BirthRemainder, Bp*Bp, out rem);
                    r.BirthRemainder = rem;
                    estimatedDeaths = Quotient((BigInteger)a.People*(content.Policy.BaseDeathRateBp*Bp+content.Policy.HungerDeathRateBp*currentRatio)+r.DeathRemainder, Bp*Bp, out rem);
                    r.DeathRemainder = rem;
                    deaths = CensusClosure.CloseDeaths(a.People, births, estimatedDeaths);
                    closingPeople = checked(a.People+births-deaths);
                }
                long migration = Quotient((BigInteger)closingPeople*Math.Min(previousRatio, currentRatio)+Bp-1, Bp, out rem);
                // Synthetic search response after at least one ten-day period.
                // A full month of seeking exposes at most one tenth of residents.
                // Existing distress can overlap. Only Economy can route actual moves.
                if (a.HouseholdMonth != null && a.HouseholdMonth.N("house_move_days") >= 10)
                {
                    long seek = Quotient((BigInteger)closingPeople * a.HouseholdMonth.N("house_move_days"), 300, out rem);
                    migration = Math.Max(migration, Math.Min(seek, a.HouseholdMonth.N("house_work_limit")));
                }
                var result = new RegionEnvironmentPlan { Produced = produced, Consumed = consumed, Births = births, Deaths = deaths, Need = need, AbleWorkers = workers, NonfarmWorkers = industrialWorkers, MigrationPressure = Math.Min(closingPeople, Math.Max(migration,pressure.MigrationPressure)), MedicineUsed = medicineUsed, ServiceWorkers = serviceWorkers, QualifiedWorkers = qualified, QualifiedServiceWorkers = qualifiedService, WaterPercent = r.WaterNeed > 0 ? (int)Quotient((BigInteger)used*100, r.WaterNeed, out rem) : 100 };
                var mortality = new EnvironmentFact { Kind = "resident_mortality_settled", Subject = id,
                    Month = month, Day = day, Values = new Dictionary<string,long>
                    {
                        ["estimated_deaths"] = estimatedDeaths, ["actual_deaths"] = deaths,
                        ["pre_death_people"] = checked(closingPeople + deaths), ["post_death_people"] = closingPeople
                    }
                };
                if(cfg.Society!=null && cfg.Society.CompositionEnabled)
                {
                    var closedGroups = SocietyRules.CloseComposition(currentSociety, a,
                        a.VitalMonth == null ? births : 0, a.VitalMonth == null ? deaths : 0, cfg, out var losses);
                    if (a.VitalMonth != null)
                    {
                        currentSociety.Audit.OrdinaryAdultDeaths = a.VitalMonth.N("month_ordinary_deaths");
                        losses["clerical"] = a.VitalMonth.N("month_clerical_deaths");
                        losses["other_qualified"] = a.VitalMonth.N("month_qualified_deaths") - losses["clerical"];
                        losses["other_residents"] = deaths - a.VitalMonth.N("month_qualified_deaths");
                    }
                    result.ResidentGroups=content.QualificationTransport?QualificationTransportRules.Publish(closedGroups):closedGroups;
                    if (content.QualificationTransport) losses = QualificationTransportRules.Publish(losses);
                    foreach (var bucket in result.ResidentGroups)
                    {
                        mortality.Values.Add("pre_death/" + bucket.Key, checked(bucket.Value + losses[bucket.Key]));
                        mortality.Values.Add("deaths/" + bucket.Key, losses[bucket.Key]);
                        mortality.Values.Add("post_death/" + bucket.Key, bucket.Value);
                    }
                    result.QualifiedWorkers=currentSociety.State.Qualified;
                    result.QualifiedServiceWorkers=Math.Min(result.QualifiedServiceWorkers,result.QualifiedWorkers);
                    result.ClericalServiceWorkers=content.QualificationTransport?0:Math.Min(currentSociety.ClericalServiceWorkers,Math.Min(currentSociety.State.ClericalQualified,result.QualifiedServiceWorkers));
                    currentSociety.Audit.ClericalServiceWorkers=result.ClericalServiceWorkers;
                    var socialFact=plan.Facts.Last(f=>f.Kind=="region_social_settled"&&f.Subject==id);
                    foreach(var metric in currentSociety.Audit.Values())socialFact.Values[metric.Key]=metric.Value;
                    if(content.QualificationTransport)
                        plan.Facts.Add(new EnvironmentFact{Kind="resident_qualification_settled",Subject=id,Month=month,Day=day,Values=new Dictionary<string,long>{{"qualified",result.ResidentGroups["qualified"]},{"qualification_unknown",result.ResidentGroups["qualification_unknown"]},{"people",closingPeople}}});
                    else
                        plan.Facts.Add(new EnvironmentFact{Kind="resident_composition_settled",Subject=id,Month=month,Day=day,Values=new Dictionary<string,long>{{"clerical",result.ResidentGroups["clerical"]},{"other_qualified",result.ResidentGroups["other_qualified"]},{"other_residents",result.ResidentGroups["other_residents"]},{"people",closingPeople},{"clerical_service_workers",result.ClericalServiceWorkers}}});
                }
                if (deaths > 0 || result.ResidentGroups.Count > 0) plan.Facts.Add(mortality);
                pressure.Audit.Numbers["migration_pressure"]=result.MigrationPressure;pressure.Audit.Numbers["infrastructure_damage"]=r.InfrastructureDamage;pressure.Audit.Numbers["infrastructure_repaired"]=r.InfrastructureRepaired;pressure.Audit.Numbers["flood_damage_created"]=r.FloodDamageCreated;pressure.Audit.Numbers["shock_damage_created"]=r.ShockDamageCreated;pressure.Audit.Numbers["frozen_water"]=r.FrozenWater;pressure.Audit.Numbers["recovery_backlog"]=checked(pressure.Audit.N("livelihood_backlog")+r.InfrastructureDamage);
                plan.Facts.Add(new EnvironmentFact{Kind="group_pressure",Subject=id,Month=month,Day=day,
                    Sources=life==null?new List<string>():new[]{life.Basis}.Concat(life.Refs).ToList(),
                    Values=new Dictionary<string,long>(pressure.Audit.Numbers,StringComparer.Ordinal)});
                next.Pressure[id].Text["condition"]=pressure.Audit.S("condition");
                foreach(var metric in pressure.Audit.Numbers)next.Pressure[id].Numbers["report/"+metric.Key]=metric.Value;
                plan.Regions.Add(id, result); r.LastMonth = month; r.WaterUsed = used; r.WaterPercent = result.WaterPercent; r.Production = produced; r.AbleWorkers = workers; r.HungerShortfall = unmet; r.PreviousNeed = need;
                plan.Facts.Add(new EnvironmentFact { Kind = "region_environment_settled", Subject = id, Month = month, Day = day, Sources = sources.Concat(freezing).Select(x => x.Source).Distinct(StringComparer.Ordinal).ToList(), Values = new Dictionary<string, long> { ["water_need"] = r.WaterNeed, ["water_used"] = used, ["pressure_loss"] = soil.PressureLoss, ["production"] = produced, ["need"] = need, ["consumed"] = consumed, ["births"] = births, ["deaths"] = deaths, ["able_workers"] = workers, ["harvest"] = harvest ? 1 : 0, ["crop_started_month"] = r.CropStartedMonth, ["crop_water_need"] = r.CropWaterNeed, ["crop_water_used"] = r.CropWaterSum, ["hunger_shortfall"] = unmet, ["grain_period_water_need"] = grainWaterNeed, ["grain_period_water_used"] = grainWaterUsed, ["fiber_period_water_need"] = fiberNeed, ["fiber_period_water_used"] = fiberUsed, ["fiber_water_need"] = r.FiberWaterNeed, ["fiber_water_used"] = r.FiberWaterUsed, ["fiber_water_percent"] = r.FiberWaterPercent, ["bast_period_water_need"] = bastNeed, ["bast_period_water_used"] = bastUsed, ["bast_water_need"] = r.BastWaterNeed, ["bast_water_used"] = r.BastWaterUsed, ["bast_water_percent"] = r.BastWaterPercent, ["bast_established_units"] = r.BastEstablishedUnits, ["bast_processing_water"] = r.BastProcessingWater, ["frozen_water"] = r.FrozenWater, ["frozen_this_month"] = soil.Frozen, ["thawed_this_month"] = soil.Thawed, ["soil_runoff"] = soil.Runoff, ["infrastructure_damage"] = r.InfrastructureDamage, ["infrastructure_repaired"] = r.InfrastructureRepaired, ["flood_exposure_water"] = r.FloodExposureWater, ["flood_damage_created"] = r.FloodDamageCreated, ["shock_damage_created"] = r.ShockDamageCreated } });
            }
            budget.ClosingWater = WaterInCustody(next);
            Require((BigInteger)budget.OpeningWater+budget.Recharge == (BigInteger)budget.ClosingWater+budget.Evaporation+budget.PressureLoss+budget.CropUse+budget.ProcessingUse+budget.Spill, "Water settlement is not conserved");
            next.LastMonth = month; next.Ledger.Add(month.ToString(CultureInfo.InvariantCulture), budget);
            if (!posted)
            {
                next.Totals.Recharge += budget.Recharge; next.Totals.Evaporation += budget.Evaporation;
                next.Totals.PressureLoss += budget.PressureLoss; next.Totals.CropUse += budget.CropUse;
                next.Totals.Spill += budget.Spill;
            }
            next.Totals.ProcessingUse = checked(next.Totals.ProcessingUse + budget.ProcessingUse);
            ValidateState(content, next); return plan;
        }

        private static string Snake(string name)
        {
            var b = new StringBuilder(); for (int i = 0; i < name.Length; ++i) { if (i > 0 && char.IsUpper(name[i])) b.Append('_'); b.Append(char.ToLowerInvariant(name[i])); } return b.ToString();
        }
        internal static Record CloneRecord(Record x){var y=new Record();foreach(var n in x.Numbers)y.Numbers.Add(n.Key,n.Value);foreach(var t in x.Text)y.Text.Add(t.Key,t.Value);y.Refs.AddRange(x.Refs);return y;}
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
            if (value is TrainingCohort course && course.CurriculumDays > 0)
            {
                row.Numbers.Add(TeachingClock.Total, course.CurriculumDays);
                row.Numbers.Add(TeachingClock.Earned, course.AttendedDays);
                row.Numbers.Add(TeachingClock.Last, course.LastLessonDay);
            }
            if (value is DependentCohort dated)
            {
                if (dated.ArrivalOrder != null) row.Text.Add(DependentCohort.OrderField, dated.ArrivalOrder);
                CohortDate.Write(dated, row);
            }
            return row;
        }
        internal static T ReadScalars<T>(Record row) where T : new()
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
            if (result is TrainingCohort course && row.Numbers.ContainsKey(TeachingClock.Total))
            {
                TeachingClock.Needed(row);
                course.CurriculumDays = row.N(TeachingClock.Total);
                course.AttendedDays = row.N(TeachingClock.Earned);
                course.LastLessonDay = row.N(TeachingClock.Last);
            }
            if (result is DependentCohort dated)
            {
                dated.ArrivalOrder = row.S(DependentCohort.OrderField, null);
                CohortDate.Read(dated, row);
            }
            return result;
        }
        private static long Required(Record row, string key)
        { Require(row.Numbers.TryGetValue(key, out var n), "Missing explicit configuration: "+key); return n; }
        internal static EnvironmentDefinition Definition(Opening opening)
        {
            var def = new EnvironmentDefinition { StartYear = opening.StartYear, StartMonth = opening.StartMonth, QualificationTransport=QualificationTransportRules.Enabled(opening) };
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
                    NeedPerMonth = r.NeedPerMonth, WaterNeed = r.WaterNeed, InfrastructureAssetUnits = r.N("irrigation_asset_units",0), SoilCapacity = r.SoilCapacity, OpeningSoilWater = r.OpeningSoilWater,
                    SoilEvaporationBp = checked((int)r.SoilEvaporationBp), YieldByMonthBp = r.YieldByMonthBp.ToArray(), GrowingMonths = r.GrowingMonths.ToArray(), HarvestMonths = r.HarvestMonths.ToArray() };
                if (r.Numbers.ContainsKey("dependent_share_bp"))
                    cfg.Society = new SocietyProfile {CompositionEnabled=def.QualificationTransport||opening.Metadata.N("population_composition_enabled")==1,InitialClericalQualified=def.QualificationTransport?0:r.N("initial_clerical_qualified"), DependentShareBp = checked((int)Required(r,"dependent_share_bp")), MaturityMonths = checked((int)r.N("maturity_months",216)), CareNeedBp = checked((int)Required(r,"care_need_bp")),
                        CareSlots = Required(r,"care_slots"), MedicineCareSlots = r.N("medicine_care_slots",0), CareLaborPerSlot = checked((int)Required(r,"care_labor_per_slot")), TrainingSlots = Required(r,"training_slots"),
                        TrainingMonths = checked((int)Required(r,"training_months")), QualifiedServiceSlots = r.N("qualified_service_slots",0), StudentsPerTeacher = checked((int)Required(r,"students_per_teacher")),
                        InitialQualifiedBp = checked((int)Required(r,"initial_qualified_bp")), QualifiedYieldBonusBp = checked((int)Required(r,"qualified_yield_bonus_bp")),
                        CustomPriority = r.Text.TryGetValue("custom_priority",out var priority) ? priority : "" };
                if(cfg.Society!=null && cfg.Society.CompositionEnabled && !def.QualificationTransport)Require(r.Numbers.ContainsKey("initial_clerical_qualified"),"Composition opening must explicitly declare initial clerical residents: "+pair.Key);
                def.Regions.Add(pair.Key,cfg);
            }
            ValidateDefinition(def); return def;
        }
        private static DomainState Encode(EnvironmentState state)
        {
            var data = new DomainState(); data.Rows.Add("meta",Scalars(state)); data.Rows.Add("water_totals",Scalars(state.Totals));
            foreach(var p in state.ShockEvents)data.Rows.Add("shock/"+p.Key,CloneRecord(p.Value));
            foreach(var p in state.Pressure)data.Rows.Add("pressure/"+p.Key,CloneRecord(p.Value));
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
                if(p.Key.StartsWith("shock/",StringComparison.Ordinal))state.ShockEvents.Add(p.Key.Substring(6),CloneRecord(p.Value));
                else if(p.Key.StartsWith("pressure/",StringComparison.Ordinal))state.Pressure.Add(p.Key.Substring(9),CloneRecord(p.Value));
                else if (p.Key.StartsWith("basin/",StringComparison.Ordinal)) state.Basins.Add(p.Key.Substring(6),ReadScalars<BasinWaterState>(p.Value));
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
                return new PopulationSnapshot {GroupIn=QualificationTransportRules.Snapshot(a,true,cfg.QualificationTransport),GroupOut=QualificationTransportRules.Snapshot(a,false,cfg.QualificationTransport), People = a.People, Grain = a.Grain, Births = a.Births, Deaths = a.Deaths, MigrationIn = a.MigrationIn, MigrationOut = a.MigrationOut, PublicLaborDue = a.PublicLaborDue, BastFiber = a.BastFiber, CareMedicine = a.CareMedicine, ServiceLaborDue = a.ServiceLaborDue, Need = a.Need };
            },StringComparer.Ordinal);
            if (Game.ReadBaseline(input.Options) == Game.WorldBaseline)
                foreach (var pair in accounts)
                {
                    Require(input.Environment.Rows.TryGetValue("household/" + pair.Key, out var window),
                        "Missing household proposal for " + pair.Key);
                    bool InRange(string key, long max) => window.N(key, -1) >= 0 && window.N(key) <= max;
                    var remaining = (BigInteger)window.N("house_work_days") - window.N("house_canal_days") -
                        window.N("house_service_days") - window.N("house_initiative_days");
                    Require(window.N("house_month_days") == 30 && InRange("house_health_points", 300000) &&
                        InRange("house_training_days", 30) && InRange("house_formation_days", 30) &&
                        InRange("house_move_days", 30) && window.N("house_care_days", -1) >= 0 &&
                        window.N("house_canal_days", -1) >= 0 &&
                        window.N("house_service_days") >= 0 && window.N("house_initiative_days") >= 0 &&
                        remaining >= 0 && window.N("house_work_limit", -1) == remaining / 30,
                        "Incomplete daily household settlement");
                    Require(window.N("treatment_days") == 30 && window.N("treatment_worker_days", -1) >= 0 &&
                        window.N("treatment_worker_days") == window.N("house_care_days") &&
                        window.N("treatment_qualified_days", -1) >= 0 &&
                        window.N("treatment_qualified_days") <= window.N("treatment_worker_days") &&
                        window.N("treatment_completed", -1) >= window.N("treatment_assisted") &&
                        window.N("treatment_prior_medicated", -1) >= 0 &&
                        window.N("treatment_prior_medicated") <= window.N("treatment_prior_completed") &&
                        window.N("treatment_patient_days", -1) >= 0 &&
                        window.N("treatment_waiting", -1) >= 0, "Incomplete daily care settlement");
                    Require(window.N("teaching_days") == 30 && InRange("teaching_open_days", 30) &&
                        window.N("teaching_teacher_days", -1) >= 0 && window.N("teaching_student_days", -1) >= 0 &&
                        window.N("teaching_student_days") <= (BigInteger)window.N("teaching_teacher_days") *
                            input.Opening.Regions[pair.Key].N("students_per_teacher") &&
                        window.N("teaching_available_days") == (BigInteger)window.N("house_work_days") +
                            window.N("teaching_teacher_days") + window.N("teaching_student_days") + window.N("kin_days"),
                        "Incomplete joint attendance window");
                    pair.Value.HouseholdMonth = window;
                    Require(input.Environment.Rows.TryGetValue(VitalClock.Prefix + pair.Key, out var vital) &&
                        vital.N("month_days") == 30 && vital.N("month_births", -1) >= 0 &&
                        vital.N("month_deaths", -1) >= 0 && vital.N("month_exposed", -1) >= 0 &&
                        (BigInteger)vital.N("opening_people") + vital.N("month_births") - vital.N("month_deaths") +
                        vital.N("month_incoming") - vital.N("month_outgoing") == pair.Value.People,
                        "Missing completed daily vital settlement");
                    pair.Value.VitalMonth = vital;
                    if (input.Environment.Rows.TryGetValue("field/" + pair.Key, out var field))
                        pair.Value.ProductionMonth = field;
                }
            if(Game.IsEmploymentBaseline(input.Options))
            {
                foreach(var account in accounts.Values)account.ArrivalProgress=new List<Record>();
                foreach(var pair in input.State.Rows)
                    if(pair.Key.StartsWith(MigrationProgress.Staged,StringComparison.Ordinal))
                        accounts[pair.Value.S("destination")].ArrivalProgress.Add(pair.Value);
            }
            var modifiers = input.Modifiers.Select(m => new EnvironmentalModifier { Source = m.Source, Target = m.Target, Channel = m.Channel, Value = checked((int)m.Value), StartMonth = m.StartMonth, EndMonth = m.EndMonth }).ToList();
            var labor=new Dictionary<string,long>(StringComparer.Ordinal);
            if(input.PreviousFacts.TryGetValue("nonfarm",out var priorIndustry))foreach(var id in input.Opening.Regions.Keys)labor[id]=priorIndustry.Where(f=>f.Topic=="nonfarm_labor_requested"&&f.Subject==id).Select(f=>f.N("workers")).DefaultIfEmpty(0).Max();
            var processing=new Dictionary<string,long>(StringComparer.Ordinal);
            bool spinning=!input.Options.Parameters.TryGetValue("nonfarm",out var switches)||switches.N("bast_spinning_enabled",1)!=0;
            if(spinning&&input.PreviousFacts.TryGetValue("nonfarm",out var materialFacts))foreach(var id in input.Opening.Regions.Keys)processing[id]=materialFacts.Where(f=>f.Topic=="bast_processing_requested"&&f.Subject==id).Select(f=>f.N("water_units")).DefaultIfEmpty(0).Max();
            var state = Decode(input.State);
            bool dailyWater = WaterClock.Enabled(input.Options);
            if (dailyWater) WaterClock.Close(input, state);
            var recovery = new Dictionary<string,Record>(StringComparer.Ordinal);
            var careReceipts = new SortedDictionary<string, PublicCareReceipt>(StringComparer.Ordinal);
            if (input.PreviousFacts.TryGetValue("public", out var completedServices))
            {
                foreach (var id in input.Opening.Regions.Keys)
                {
                    var completed = completedServices.SingleOrDefault(f =>
                        f.Topic == "local_recovery_completed" && f.Subject == id);
                    if (completed == null) continue;
                    Require(completed.N("as_of") == input.Month - 1, "Public recovery is not a completed prior service");
                    if (completed.N("care_units") <= 0)
                    {
                        recovery[id] = completed;
                        continue;
                    }

                    SocietyAudit work = null;
                    if (state.Society.TryGetValue(id, out var society))
                        society.Ledger.TryGetValue((input.Month - 2).ToString(CultureInfo.InvariantCulture), out work);
                    var verified = PublicCareReceipt.Read(completed, id, input.Month, work);
                    if (verified == null)
                    {
                        var unverified = CloneRecord(completed);
                        unverified.Numbers["care_units"] = 0;
                        recovery[id] = unverified;
                        continue;
                    }

                    recovery[id] = completed;
                    careReceipts.Add(id, verified);
                }
            }
            var clericalTraining=new Dictionary<string,Record>(StringComparer.Ordinal);
            if(input.PreviousFacts.TryGetValue("public",out var skillFacts))foreach(var id in input.Opening.Regions.Keys)
            {
                var completed=skillFacts.SingleOrDefault(f=>f.Topic=="clerical_training_completed"&&f.Subject==id);
                if(completed!=null){Require(completed.N("as_of")==input.Month-1&&completed.Refs.Count>0&&!string.IsNullOrWhiteSpace(completed.Basis),"Clerical skill must cite a completed prior class");var proof=CloneRecord(completed);proof.Text["proof_id"]=completed.Basis;clericalTraining[id]=proof;}
            }
            Dictionary<string,Fact> priorLife = null;
            if (input.PreviousFacts.TryGetValue(CommittedGroupLife.EnvironmentInput, out var lifeFacts))
                priorLife = lifeFacts.ToDictionary(f => f.Subject, StringComparer.Ordinal);
            var waterLimits=AssetExposureRules.WaterLimits(input);var housing=AssetExposureRules.HousingPressure(input);
            var result = PlanMonth(cfg,state,accounts,modifiers,input.Month,input.Day,input.Year,input.MonthOfYear,input.Seed,input.Land.Count==0?null:input.Land,labor,processing,recovery,
                waterLimits.Count==0?null:waterLimits,housing.Count==0?null:housing,clericalTraining,
                input.DailyHouseholdRations,priorLife,Game.IsEmploymentBaseline(input.Options),dailyWater);
            var plan = new DomainPlan { State = Encode(result.State) };
            if (dailyWater) WaterClock.Carry(input.State, plan.State);
            foreach (var p in result.Regions) plan.Regions.Add(p.Key,new RegionSettlement { Produced = p.Value.Produced, Consumed = p.Value.Consumed, Births = p.Value.Births, Deaths = p.Value.Deaths, Need = p.Value.Need, AbleWorkers = p.Value.AbleWorkers, NonfarmWorkers = p.Value.NonfarmWorkers, MedicineUsed = p.Value.MedicineUsed, ServiceWorkers = p.Value.ServiceWorkers, MigrationPressure = p.Value.MigrationPressure, WaterPercent = p.Value.WaterPercent, QualifiedWorkers = p.Value.QualifiedWorkers, QualifiedServiceWorkers = p.Value.QualifiedServiceWorkers,ClericalServiceWorkers=p.Value.ClericalServiceWorkers,ResidentGroups=new SortedDictionary<string,long>(p.Value.ResidentGroups,StringComparer.Ordinal) });
            foreach (var f in result.Facts)
            {
                var fact = new Fact { Topic = f.Kind, Subject = f.Subject, Basis = string.Join(";",f.Sources) };
                foreach (var p in f.Values) fact.Numbers.Add(p.Key,p.Value); fact.Numbers["month"]=f.Month; fact.Numbers["day"]=f.Day; fact.Refs.AddRange(f.Sources); plan.Facts.Add(fact);
                if (f.Kind == "region_environment_settled" && input.DailyHouseholdRations.Count > 0)
                    fact.Text["ration_basis"] = "committed_daily_household_window";
                if (f.Kind == "region_social_settled" && careReceipts.TryGetValue(f.Subject, out var receipt))
                {
                    fact.Numbers["prior_public_care_completed"] = receipt.Completed;
                    fact.Numbers["prior_public_care_work_used"] = receipt.WorkUsed;
                    fact.Refs.Add(receipt.CompletionId);
                    fact.Refs.Add(receipt.WorkId);
                }
                if(f.Kind=="group_pressure")
                {
                    fact.Text["region"]=f.Subject;fact.Text["condition"]=result.State.Pressure[f.Subject].S("condition");
                    var values=CloneRecord(fact);values.Text["observation_key"]="group-pressure/"+f.Subject+"/"+f.Month.ToString(CultureInfo.InvariantCulture);
                    plan.Signals.Add(new Signal{Sender="region:"+f.Subject,Recipient="region:"+f.Subject,Topic="group_pressure",Lag=1,Values=values});
                }
            }
            if (Game.ReadBaseline(input.Options) == Game.WorldBaseline)
            {
                foreach (var summary in plan.Facts.Where(f => f.Topic == "resident_exposure_settled"))
                {
                    summary.Text["basis"] = "synthetic_household_pairs_daily_exposure";
                    summary.Text["cut"] = "before_boundary_transfers";
                    summary.Text["ration_assumption"] = summary.N("sole_food") == 1
                        ? "synthetic_no_other_food" : "aggregate_staple_only";
                }
                foreach (var fact in plan.Facts.Where(f => f.Topic == "resident_mortality_settled"))
                    fact.Text["support"] = "monthly_flow_totals_see_daily_exposures";
                foreach (var entry in input.Environment.Rows.Where(p => p.Key.StartsWith(VitalClock.Event, StringComparison.Ordinal)))
                {
                    var receipt = CloneRecord(entry.Value);
                    receipt.Numbers.Add("month", input.Month);
                    plan.Facts.Add(new Fact { Topic = "resident_vital_day", Subject = receipt.S("region"),
                        Basis = entry.Key, Numbers = receipt.Numbers });
                }
            }
            WageLivelihoodRules.Plan(input,plan);
            AssetExposureRules.Plan(input,plan);
            return plan;
        }
    }
}
