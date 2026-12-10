using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace MingMo.Core
{
    // Derived value input, never a population or asset account.
    public sealed class ShelterWorkPressure
    {
        public long UnhousedStayers,WorkLossBp;
        public int SourceMonth;
        public bool Assessed;
        public string Basis="";
    }
    public static class AssetExposureRules
    {
        const long Bp=10000;
        static void Need(bool ok,string why){if(!ok)throw new ArgumentException("AssetExposure: "+why);}
        static long Required(Record r,string key)
        {Need(r.Numbers.ContainsKey(key),"missing explicit synthetic parameter "+key);return r.N(key);}
        static long Rate(Record r,string key)
        {long n=Required(r,key);Need(n>=0&&n<=Bp,"invalid rate "+key);return n;}
        public static bool Enabled(MonthInput input)
        {return input.Options.Parameters.TryGetValue("building_assets",out var mode)&&mode.N("enabled")==1;}
        static string Prefix(string family){return "asset/"+family+"/";}

        // Initial protective conditions only: no asset allocation, unpaid work,
        // historical quantity, or earthquake magnitude is inferred here.
        public static void ConfigureProfiles(Opening opening)
        {
            foreach(var r in opening.Regions.Values)
            foreach(string family in new[]{"housing","granary","public_service","waterworks"})
            {
                string p=Prefix(family);
                long strength=family=="granary"?500:family=="public_service"?250:0;
                long maintenance=family=="granary"||family=="public_service"?250:0;
                var fields=new Dictionary<string,long>{{"exposure_bp",10000},{"strength_bp",strength},
                    {"maintenance_bp",maintenance},{"destroy_resistance_bp",family=="waterworks"?8000:6000},
                    {"damaged_resistance_bp",strength/2}};
                foreach(var f in fields)if(!r.Numbers.ContainsKey(p+f.Key))r.Numbers.Add(p+f.Key,f.Value);
                if(!r.Text.ContainsKey(p+"exposure_basis"))r.Text[p+"exposure_basis"]="synthetic_initial_condition;not_historical_counts_or_paid_maintenance";
            }
            foreach(var r in opening.Regions.Values)
                if(!r.Text.ContainsKey("asset/waterworks/capacity_unit"))r.Text["asset/waterworks/capacity_unit"]="water_units_per_period";
            // housing/work_loss_bp belongs to the opening author; no hidden default.
        }
        static ulong Draw(long seed,string key,string region,string family,string lane)
        {
            using(var sha=SHA256.Create())
            {
                byte[] b=sha.ComputeHash(Encoding.UTF8.GetBytes(seed.ToString(CultureInfo.InvariantCulture)+"|"+
                    key.Length+":"+key+"|"+region.Length+":"+region+"|"+family.Length+":"+family+"|"+lane));
                ulong n=0;for(int i=0;i<8;i++)n=(n<<8)|b[i];return n;
            }
        }
        static long Round(BigInteger numerator,long denominator,long seed,string key,string region,string family,string lane)
        {
            Need(numerator>=0&&denominator>0,"negative exposure arithmetic");
            BigInteger rem;long whole=checked((long)BigInteger.DivRem(numerator,denominator,out rem));
            // One regional/event/family draw, no loop over buildings or residents.
            if(rem>0&&Draw(seed,key,region,family,lane)%(ulong)denominator<(ulong)rem)whole=checked(whole+1);
            return whole;
        }
        static void ValidateStock(AssetStock a)
        {
            Need(a!=null&&!string.IsNullOrWhiteSpace(a.Region)&&!string.IsNullOrWhiteSpace(a.Family)&&!string.IsNullOrWhiteSpace(a.Unit),"unidentified physical stock");
            Need(a.Sound>=0&&a.Damaged>=0&&a.Destroyed>=0&&a.Opening>=0&&a.CapacityPerUnit>=0&&a.DamagedCapacityBp>=0&&a.DamagedCapacityBp<=Bp,"negative stock or invalid capacity");
            Need(a.CapacityPerUnit==0||!string.IsNullOrWhiteSpace(a.CapacityUnit),"missing service capacity dimension");
            if(a.Family=="waterworks"&&(a.Opening>0||a.Sound>0||a.Damaged>0||a.Destroyed>0))Need(!string.IsNullOrWhiteSpace(a.Segment),"waterworks needs its declared representative segment");
        }
        public static Fact Calculate(AssetStock a,RegionSpec r,long intensity,long seed,string eventKey,
            string channel,string source,int month,long soundBudget=-1,long damagedBudget=-1)
        {
            ValidateStock(a);Need(r.Id==a.Region,"profile region mismatch");
            Need(intensity>=0&&intensity<=Bp&&!string.IsNullOrWhiteSpace(eventKey),"invalid physical source");
            string p=Prefix(a.Family);long exposure=Rate(r,p+"exposure_bp"),strength=Rate(r,p+"strength_bp"),maintenance=Rate(r,p+"maintenance_bp"),
                destroyResistance=Rate(r,p+"destroy_resistance_bp"),damagedResistance=Rate(r,p+"damaged_resistance_bp");
            Need(destroyResistance>=strength&&damagedResistance<=destroyResistance,"inconsistent resistance ordering");
            long sound=soundBudget<0?a.Sound:soundBudget,damaged=damagedBudget<0?a.Damaged:damagedBudget;
            Need(sound>=0&&sound<=a.Sound&&damaged>=0&&damaged<=a.Damaged,"budget exceeds frozen stock");
            long damageRate=Math.Max(0,intensity-Math.Min(Bp,strength+maintenance));
            long destroyRate=Math.Max(0,intensity-Math.Min(Bp,destroyResistance+maintenance));
            long oldDamageRate=Math.Max(0,intensity-Math.Min(Bp,damagedResistance+maintenance));
            long affected=Math.Min(sound,Round((BigInteger)sound*exposure*damageRate,Bp*Bp,seed,eventKey,a.Region,a.Family,"sound"));
            long destroyed=damageRate==0?0:Math.Min(affected,Round((BigInteger)affected*destroyRate,damageRate,seed,eventKey,a.Region,a.Family,"destroy_split"));
            long progressed=Math.Min(damaged,Round((BigInteger)damaged*exposure*oldDamageRate,Bp*Bp,seed,eventKey,a.Region,a.Family,"damaged"));
            var f=new Fact{Topic="asset_exposure",Subject=a.Region,Basis=eventKey+"/"+a.Family};
            f.Text["family"]=a.Family;f.Text["channel"]=channel;f.Text["source"]=source;f.Text["unit"]=a.Unit;f.Text["segment"]=a.Segment;
            f.Text["numeric_basis"]="synthetic_exposure_and_resistance";
            f.Numbers["as_of"]=month;f.Numbers["exposure_bp"]=exposure;f.Numbers["intensity_bp"]=intensity;f.Numbers["strength_bp"]=strength;f.Numbers["maintenance_bp"]=maintenance;
            f.Numbers["frozen_sound"]=a.Sound;f.Numbers["frozen_damaged"]=a.Damaged;
            f.Numbers["damage_units"]=affected-destroyed;f.Numbers["destroy_units"]=destroyed;f.Numbers["damaged_destroy_units"]=progressed;f.Refs.Add(eventKey);return f;
        }
        public static SortedDictionary<string,long> WaterLimits(MonthInput input)
        {
            var limits=new SortedDictionary<string,long>(StringComparer.Ordinal);if(!Enabled(input))return limits;
            foreach(var pair in input.Assets.Where(x=>x.Value.Family=="waterworks"))
            {
                var a=pair.Value;ValidateStock(a);Need(pair.Key==a.Region+"/waterworks","mixed waterworks segment groups");
                if(a.Opening==0&&a.Sound==0&&a.Damaged==0&&a.Destroyed==0&&a.UnderConstruction==0)continue;
                Need(input.Opening.Regions[a.Region].S("asset/waterworks/capacity_unit")=="water_units_per_period","unknown water capacity dimension");
                Need(a.CapacityUnit=="water_units_per_period","water stock capacity is not a water quantity");
                limits.Add(a.Region,a.UsableCapacity);
            }
            return limits;
        }
        public static SortedDictionary<string,ShelterWorkPressure> HousingPressure(MonthInput input)
        {
            var result=new SortedDictionary<string,ShelterWorkPressure>(StringComparer.Ordinal);if(!Enabled(input))return result;
            foreach(var pair in input.Assets.Where(x=>x.Value.Family=="housing"))
            {
                var a=pair.Value;ValidateStock(a);Need(a.CapacityUnit=="resident_place","housing capacity is not residential places");var people=input.Accounts[a.Region];
                long rate=Rate(input.Opening.Regions[a.Region],"asset/housing/work_loss_bp");
                var pressure=new ShelterWorkPressure{WorkLossBp=rate};result.Add(a.Region,pressure);
                if(!input.PreviousFacts.TryGetValue("economy",out var prior))continue;
                var f=prior.SingleOrDefault(x=>x.Topic=="regional_shelter_balance"&&x.Subject==a.Region&&x.N("as_of")==input.Month-1);
                if(f==null)continue;
                long oldOut=Required(f,"cumulative_migration_out"),oldDeaths=Required(f,"cumulative_deaths"),unhoused=Required(f,"unsheltered");
                Need(oldOut>=0&&oldDeaths>=0&&oldOut<=people.MigrationOut&&oldDeaths<=people.Deaths&&unhoused>=0,"shelter source is not an earlier resident snapshot");
                long exits=(long)BigInteger.Min(unhoused,(BigInteger)people.MigrationOut-oldOut+people.Deaths-oldDeaths);
                long stayers=unhoused-exits;pressure.UnhousedStayers=Math.Min(stayers,Math.Min(people.People,Math.Max(0,people.People-a.UsableCapacity)));
                pressure.SourceMonth=input.Month-1;pressure.Assessed=true;pressure.Basis=f.Basis;
            }
            return result;
        }
        public static long WorkLoss(ShelterWorkPressure pressure,long workers,long people)
        {
            Need(workers>=0&&people>=0,"negative real labor pool");if(pressure==null||!pressure.Assessed||workers==0||people==0)return 0;
            Need(pressure.UnhousedStayers>=0&&pressure.UnhousedStayers<=people&&pressure.WorkLossBp>=0&&pressure.WorkLossBp<=Bp,"invalid shelter effect");
            return Math.Min(workers,checked((long)((BigInteger)workers*pressure.UnhousedStayers*pressure.WorkLossBp/((BigInteger)Math.Max(1,people)*Bp))));
        }
        public static void Plan(MonthInput input,DomainPlan environment)
        {
            if(!Enabled(input))return;
            var events=new List<Tuple<string,string,string,string,long>>();
            foreach(var m in input.Modifiers.Where(x=>x.Channel=="infrastructure_shock_bp"&&x.Value>0&&x.StartMonth<=input.Month&&input.Month<=x.EndMonth))
            {
                Need(!string.IsNullOrWhiteSpace(m.Key)&&!string.IsNullOrWhiteSpace(m.Source),"unregistered physical modifier");
                string rid=m.Target.StartsWith("region/",StringComparison.Ordinal)?m.Target.Substring(7):m.Target;Need(input.Opening.Regions.ContainsKey(rid),"unknown physical region");
                events.Add(Tuple.Create(m.Key,rid,m.Channel,m.Source,m.Value));
            }
            foreach(var f in environment.Facts.Where(x=>x.Topic=="region_environment_settled"&&x.N("flood_exposure_water")>0))
            {
                long need=input.Opening.Regions[f.Subject].WaterNeed;
                long intensity=need==0?0:(long)BigInteger.Min(Bp,(BigInteger)f.N("flood_exposure_water")*Bp/need);
                events.Add(Tuple.Create("flood/"+input.Month.ToString(CultureInfo.InvariantCulture)+"/"+f.Subject,f.Subject,"flood","flood",intensity));
            }
            var sound=input.Assets.ToDictionary(x=>x.Key,x=>x.Value.Sound,StringComparer.Ordinal);
            var damaged=input.Assets.ToDictionary(x=>x.Key,x=>x.Value.Damaged,StringComparer.Ordinal);
            var unique=new Dictionary<string,Tuple<string,string,string,string,long>>(StringComparer.Ordinal);
            foreach(var e in events)
            {if(unique.TryGetValue(e.Item1,out var old))Need(old.Item2==e.Item2&&old.Item3==e.Item3&&old.Item4==e.Item4&&old.Item5==e.Item5,"conflicting exposure identity");else unique.Add(e.Item1,e);}
            foreach(var e in unique.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>x.Value))
            foreach(var p in input.Assets.Where(x=>x.Value.Region==e.Item2))
            {
                var a=p.Value;Need(p.Key==a.Region+"/"+a.Family,"asset key mismatch");
                if(input.AssetExposures.ContainsKey(BuildingAssets.ExposureKey(a.Region,a.Family,e.Item1)))continue;
                var f=Calculate(a,input.Opening.Regions[a.Region],e.Item5,input.Seed,e.Item1,e.Item3,e.Item4,input.Month,sound[p.Key],damaged[p.Key]);
                if(e.Item3=="flood"){f.Refs.Clear();f.Refs.Add("region_environment_settled/"+a.Region+"/"+input.Month.ToString(CultureInfo.InvariantCulture));}
                sound[p.Key]-=checked(f.N("damage_units")+f.N("destroy_units"));damaged[p.Key]-=f.N("damaged_destroy_units");environment.Facts.Add(f);
            }
        }
    }
}
