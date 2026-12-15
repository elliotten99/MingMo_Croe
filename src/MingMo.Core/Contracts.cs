using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    // All commodity, water, labour and population quantities are integral units.
    // Ordered maps and explicit provenance give equal inputs common replay identities.
    public class Record
    {
        public SortedDictionary<string, long> Numbers = new SortedDictionary<string, long>(StringComparer.Ordinal);
        public SortedDictionary<string, string> Text = new SortedDictionary<string, string>(StringComparer.Ordinal);
        public List<string> Refs = new List<string>();
        public long N(string key, long fallback = 0) { return Numbers.TryGetValue(key, out var n) ? n : fallback; }
        public string S(string key, string fallback = "") { return Text.TryGetValue(key, out var s) ? s : fallback; }
    }

    public sealed class DomainState
    {
        public SortedDictionary<string, Record> Rows = new SortedDictionary<string, Record>(StringComparer.Ordinal);
        public Record Row(string key)
        {
            if (!Rows.TryGetValue(key, out var row)) Rows.Add(key, row = new Record());
            return row;
        }
    }

    public sealed class RegionSpec : Record
    {
        public string Id="", Label="", Polity="", LegalPolity="", Controller="", Basin="";
        public long Fiber, BastFiber, Yarn, Cloth;
        public SortedDictionary<string,long> SectorStock=new SortedDictionary<string,long>(StringComparer.Ordinal);
        public long People, Grain, Silver, YieldPerMonth, NeedPerMonth;
        public long WaterNeed, SoilCapacity, OpeningSoilWater, SoilEvaporationBp;
        public int CropCycleMonths=1, SaleReserveMonths=1;
        public List<int> GrowingMonths=new List<int>(), HarvestMonths=new List<int>();
        public List<int> YieldByMonthBp=new List<int>();
        public List<string> Claimants=new List<string>(), MarketContacts=new List<string>(), AuthorityContacts=new List<string>();
    }

    public sealed class PolitySpec : Record
    {
        public string Id="", Label="", Seat="", Predecessor="";
        public long TreasurySilver;
        public bool Active=true;
    }

    public sealed class BasinSpec : Record
    {
        public string Id="", Downstream="";
        public long OpeningWater, StorageCapacity, ReleaseCapacity, EvaporationBp;
        public List<long> RechargeByMonth=new List<long>();
    }

    public sealed class RouteSpec : Record
    {
        public string Id="", Origin="", Destination="", Corridor="";
        public long Capacity;
        public int TravelDays;
        // A mapped path is physical geography. Its reference quota is provenance only.
        internal bool Listed => N("route_metres")>0 || Capacity>0;
    }

    public sealed class PrivateHolder
    {
        public string Id="", Region="", Role="";
        public long OpeningSilver;
    }

    public sealed class CreditAccount
    {
        public string Id="", Lender="", Borrower="", Purpose="", Request="";
        public int OpenedMonth, DueMonth, TermMonths;
        public long Principal, Repaid, InRepayment;
        public long WorkingBalance, WorkingSpent, WorkingReleased;
    }

    public sealed class RentAccount
    {
        public string Id="", Region="", Payer="", Payee="";
        public int DueMonth;
        public long Assessed, Paid, InPayment;
    }

    public sealed class IndustrySettlement
    {
        public long FiberProduced, FiberUsed, BastFiberProduced, BastFiberUsed;
        public long YarnProduced, YarnUsed, ClothProduced, ClothUsed, WorkersUsed;
        public long SectorWorkers, FoodDelivered;
        public SortedDictionary<string,long> SectorProduced=new SortedDictionary<string,long>(StringComparer.Ordinal);
        public SortedDictionary<string,long> SectorUsed=new SortedDictionary<string,long>(StringComparer.Ordinal);
        public SortedDictionary<string,long> FoodInputs=new SortedDictionary<string,long>(StringComparer.Ordinal);
    }

    public sealed class Opening
    {
        public string Version="", Profile="standard";
        public long Seed;
        public int StartYear=1640, StartMonth=1;
        public SortedDictionary<string,RegionSpec> Regions=new SortedDictionary<string,RegionSpec>(StringComparer.Ordinal);
        public SortedDictionary<string,PolitySpec> Polities=new SortedDictionary<string,PolitySpec>(StringComparer.Ordinal);
        public SortedDictionary<string,BasinSpec> Basins=new SortedDictionary<string,BasinSpec>(StringComparer.Ordinal);
        public SortedDictionary<string,RouteSpec> Routes=new SortedDictionary<string,RouteSpec>(StringComparer.Ordinal);
        public SortedDictionary<string,Record> HistoryTemplates=new SortedDictionary<string,Record>(StringComparer.Ordinal);
        public SortedDictionary<string,PrivateHolder> PrivateHolders=new SortedDictionary<string,PrivateHolder>(StringComparer.Ordinal);
        public SortedDictionary<string,Record> Evidence=new SortedDictionary<string,Record>(StringComparer.Ordinal);
        public Record NaturePolicy=new Record(), Metadata=new Record();
    }

    public sealed class WorldOptions
    {
        public long Seed;
        public int StartYear=1640;
        public string Profile="standard";
        public bool Shock=false, Relief=true, Details=false, HistoryEnabled=true;
        public List<string> BlockedRoutes=new List<string>();
        public SortedDictionary<string,Record> Parameters=new SortedDictionary<string,Record>(StringComparer.Ordinal);
    }

    public sealed class Account : Record
    {
        internal Account ForDay()
        {
            var copy=(Account)MemberwiseClone();
            copy.Numbers=new SortedDictionary<string,long>(Numbers,StringComparer.Ordinal);
            copy.Text=new SortedDictionary<string,string>(Text,StringComparer.Ordinal);
            copy.Refs=new List<string>(Refs);
            copy.SectorStock=new SortedDictionary<string,long>(SectorStock,StringComparer.Ordinal);
            return copy;
        }
        public string Id="", Location="", Polity="";
        public long People, Grain, Silver, Produced, Consumed, Births, Deaths, MigrationIn, MigrationOut;
        public long Need, LastYield, Shortfall, AbleWorkers, MigrationPressure, WaterPercent=100;
        public long QualifiedWorkers, QualifiedServiceWorkers, ClericalServiceWorkers;
        public long ProvisionConsumed, IndustryFoodProduced, CareMedicine, MedicineConsumed, ServiceLaborDue, ServiceWorkers;
        public SortedDictionary<string,long> SectorStock=new SortedDictionary<string,long>(StringComparer.Ordinal);
        public long NonfarmWorkers, JudicialHoursUsed, Fiber,BastFiber,Yarn,Cloth,TaxRemitted,WorkingCapital;
        public long FiberProduced,FiberUsed,BastFiberProduced,BastFiberUsed,YarnProduced,YarnUsed,ClothProduced,ClothUsed;
        public long CivilCapacityBonus, PublicLaborDue, PublicWorks, PublicBacklog;
    }

    public sealed class RegionSettlement
    {
        // Census after births and deaths, before this cutoff's physical transfers.
        public SortedDictionary<string,long> ResidentGroups=new SortedDictionary<string,long>(StringComparer.Ordinal);
        public long NonfarmWorkers, MedicineUsed, ServiceWorkers;
        public long QualifiedWorkers, QualifiedServiceWorkers, ClericalServiceWorkers;
        public long Produced, Consumed, Births, Deaths, Need, AbleWorkers, MigrationPressure, WaterPercent=100;
    }

    public sealed class Jurisdiction
    {
        public string Region="", LegalPolity="", Controller="", Collector="", Basis="";
        public int ControllerSince, CollectorSince;
    }

    public sealed class Policy
    {
        public string Kind="", Region="", Polity="", Purpose="", Basis="";
        public long Limit;
        public int StartMonth, EndMonth;
    }

    public class ProvisionOrder
    {
        public string Polity="", Region="", Target="", Posture="", Basis="", RenewalOf="";
        public long Grain, Silver;
        public int TermMonths=1;
        public bool PledgeRenewal;
    }

    public sealed class ProvisionSettlement : ProvisionOrder
    {
        public string Id="", Treasury="";
    }

    public sealed class ServiceAccount
    {
        public string Id="", Polity="", Region="", Target="", Posture="", RenewalOf="", RenewedBy="", Status="funded";
        public long FundedGrain, FundedSilver, ScheduledWork, Worked, Unstaffed, UnrenewedUnits;
        public int StartMonth, FirstWorkMonth, ThroughMonth, RenewalDueMonth, ArrivedMonth;
        public string TransitPool="";
    }

    public sealed class Modifier
    {
        public string Key="", Target="", Channel="", Source="";
        public long Value;
        public int StartMonth, EndMonth;
    }

    public sealed class Signal
    {
        public string Sender="", Recipient="", Topic="";
        public int Lag=1;
        public Record Values=new Record();
    }

    public sealed class Observation
    {
        public string Id="", Source="", Recipient="", Topic="", BatchId="", Status="";
        public int SourceMonth, DueMonth, ReceivedMonth;
        public Record Values=new Record();
    }

    public class FlowProposal
    {
        public string Kind="", Origin="", Destination="", Purpose="", Basis="";
        public string Authorization="";
        public long Fiber;
        public int Priority=30;
        public long Grain, Silver, People;
        public List<string> Route=new List<string>();
    }

    public sealed class FlowPool : FlowProposal
    {
        // Exclusive subsets of People attached only by physical clearing.
        public SortedDictionary<string,long> PeopleGroups=new SortedDictionary<string,long>(StringComparer.Ordinal);
        public string Id="", BatchId="", Status="in_transit";
        public int StartMonth, DueMonth, SettledMonth;
        public long Load, UnderlyingGrain, UnderlyingFiber;
        public SortedDictionary<string,long> WorkingCapitalUses=new SortedDictionary<string,long>(StringComparer.Ordinal);
        public List<string> ReturnRoute=new List<string>();
    }

    public sealed class Fact : Record
    {
        public string Topic="", Subject="", Basis="";
    }

    public sealed class DomainPlan
    {
        public SortedDictionary<string,Record> Land=new SortedDictionary<string,Record>(StringComparer.Ordinal);
        public SortedDictionary<string,long> ClericalHoursUsed=new SortedDictionary<string,long>(StringComparer.Ordinal);
        public SortedDictionary<string,long> OfficeHoursUsed=new SortedDictionary<string,long>(StringComparer.Ordinal);
        public SortedDictionary<string,IndustrySettlement> Industry=new SortedDictionary<string,IndustrySettlement>(StringComparer.Ordinal);
        public DomainState State=new DomainState();
        public SortedDictionary<string,RegionSettlement> Regions=new SortedDictionary<string,RegionSettlement>(StringComparer.Ordinal);
        public SortedDictionary<string,Jurisdiction> Jurisdictions=new SortedDictionary<string,Jurisdiction>(StringComparer.Ordinal);
        public SortedDictionary<string,long> CapacityBonus=new SortedDictionary<string,long>(StringComparer.Ordinal);
        public SortedDictionary<string,long> AdminBonus=new SortedDictionary<string,long>(StringComparer.Ordinal);
        public List<ProvisionOrder> Provisions=new List<ProvisionOrder>();
        public List<FlowProposal> Flows=new List<FlowProposal>();
        public List<Signal> Signals=new List<Signal>();
        public List<Policy> Policies=new List<Policy>();
        public List<Modifier> Modifiers=new List<Modifier>();
        public List<Fact> Facts=new List<Fact>();
    }

    // Physical counts for one declared regional family; capacity is a separate service unit.
    public sealed class AssetStock
    {
        public string Region="", Family="", Unit="", CapacityUnit="", Segment="", Basis="";
        public long Opening, Sound, Damaged, Destroyed, Repairing, Rebuilding, NewBuilding;
        public long RepairsCompleted, RebuildsCompleted, NewCompleted, CapacityPerUnit, DamagedCapacityBp;
        public long ExistingStructures => checked(Sound+Damaged+Repairing);
        public long RecordedSites => checked(Opening+NewCompleted);
        public long GrossNewCompletions => checked(NewCompleted+RebuildsCompleted);
        public long UnderConstruction => checked(Repairing+Rebuilding+NewBuilding);
        public long UsableCapacity => checked(Sound*CapacityPerUnit+
            (long)((System.Numerics.BigInteger)Damaged*CapacityPerUnit*DamagedCapacityBp/10000));
    }

    public sealed class AssetProject
    {
        public string Id="", Region="", Family="", Operation="", Controller="";
        public int StartMonth, ValidUntil;
        public long Units;
    }

    public sealed class MonthInput
    {
        internal Dictionary<string,Record> CivilAgenda;
        public SortedDictionary<string,long> AssetExposures=new SortedDictionary<string,long>(StringComparer.Ordinal);
        public SortedDictionary<string,AssetStock> Assets=new SortedDictionary<string,AssetStock>(StringComparer.Ordinal);
        // Aggregate ration actually committed on the World day clock. Only
        // populated for the environment when day-based household food is enabled.
        public SortedDictionary<string,(long Need,long Consumed)> DailyHouseholdRations=
            new SortedDictionary<string,(long Need,long Consumed)>(StringComparer.Ordinal);
        public int Day, Month, Year, MonthOfYear;
        public long Seed;
        public Opening Opening=new Opening();
        public SortedDictionary<string,Record> Land=new SortedDictionary<string,Record>(StringComparer.Ordinal);
        public SortedDictionary<string,long> AwardDebits=new SortedDictionary<string,long>(StringComparer.Ordinal);
        public SortedDictionary<string,List<Fact>> PreviousFacts=new SortedDictionary<string,List<Fact>>(StringComparer.Ordinal);
        public SortedDictionary<string,CreditAccount> Credits=new SortedDictionary<string,CreditAccount>(StringComparer.Ordinal);
        public SortedDictionary<string,RentAccount> RentClaims=new SortedDictionary<string,RentAccount>(StringComparer.Ordinal);
        public WorldOptions Options=new WorldOptions();
        public DomainState State=new DomainState(), Environment=new DomainState();
        public SortedDictionary<string,Account> Accounts=new SortedDictionary<string,Account>(StringComparer.Ordinal);
        public SortedDictionary<string,Jurisdiction> Jurisdictions=new SortedDictionary<string,Jurisdiction>(StringComparer.Ordinal);
        public SortedDictionary<string,Observation> Known=new SortedDictionary<string,Observation>(StringComparer.Ordinal);
        public SortedDictionary<string,long> RouteRoom=new SortedDictionary<string,long>(StringComparer.Ordinal);
        public List<FlowPool> Pools=new List<FlowPool>();
        public List<Policy> Policies=new List<Policy>();
        public List<Modifier> Modifiers=new List<Modifier>();
        public IEnumerable<Observation> Observations(string recipient, string topic)
        { return Known.Values.Where(o=>o.Recipient==recipient && o.Topic==topic); }
    }

    public sealed class DomainRule
    {
        public string Id="", Version="", ImplementationId="";
        public bool PublishesPopulationReceipts;
        public Func<Opening,DomainState> Initial;
        public Func<MonthInput,DomainPlan> Plan;
        public DomainRule() {}
        public DomainRule(string id,string version,Func<Opening,DomainState> initial,Func<MonthInput,DomainPlan> plan)
        { Id=id; Version=version; Initial=initial; Plan=plan; }
    }

    public sealed class Batch
    {
        public string Id="", InputHash="", PreviousBatch="";
        public SortedDictionary<string,Record> Land=new SortedDictionary<string,Record>(StringComparer.Ordinal);
        public SortedDictionary<string,IndustrySettlement> Industry=new SortedDictionary<string,IndustrySettlement>(StringComparer.Ordinal);
        public SortedDictionary<string,long> ClericalHoursUsed=new SortedDictionary<string,long>(StringComparer.Ordinal);
        public SortedDictionary<string,long> OfficeHoursUsed=new SortedDictionary<string,long>(StringComparer.Ordinal);
        public SortedDictionary<string,long> EconomyClericalHoursUsed=new SortedDictionary<string,long>(StringComparer.Ordinal);
        public SortedDictionary<string,long> EconomyOfficeHoursUsed=new SortedDictionary<string,long>(StringComparer.Ordinal);
        public int Month, Year, MonthOfYear, CutoffExclusive;
        public SortedDictionary<string,Account> OpeningBalances=new SortedDictionary<string,Account>(StringComparer.Ordinal);
        public SortedDictionary<string,RegionSettlement> Regions=new SortedDictionary<string,RegionSettlement>(StringComparer.Ordinal);
        public SortedDictionary<string,List<Fact>> Facts=new SortedDictionary<string,List<Fact>>(StringComparer.Ordinal);
        public List<ProvisionSettlement> Provisions=new List<ProvisionSettlement>();
        public SortedDictionary<string,long> ServiceWorked=new SortedDictionary<string,long>(StringComparer.Ordinal);
        public List<string> PostedFlows=new List<string>(), SettledFlows=new List<string>(), ReachedStatistics=new List<string>();
        public List<Policy> Policies=new List<Policy>();
    }

    public class Intervention
    {
        public int Day;
        public string Key="", PoolId="";
    }

    // Optional counterfactual input, recorded after restoring a real checkpoint.
    // A housing reservation here is unavailable capacity, not an occupied home.
    public sealed class AdmissionExperiment : Intervention
    {
        public string Kind="", Target="";
        public int ThroughMonth;
        public long Places;
    }

    public sealed class WorldState
    {
        // A day may write accounts and replace domain rows. Prior batches,
        // received documents, titles and in-flight claims stay immutable.
        internal WorldState ForDay()
        {
            var copy=(WorldState)MemberwiseClone();
            copy.Accounts=new SortedDictionary<string,Account>(StringComparer.Ordinal);
            foreach(var pair in Accounts)copy.Accounts.Add(pair.Key,pair.Value.ForDay());
            copy.Domains=new SortedDictionary<string,DomainState>(Domains,StringComparer.Ordinal);
            return copy;
        }
        public SortedDictionary<string,AssetStock> Assets=new SortedDictionary<string,AssetStock>(StringComparer.Ordinal);
        public SortedDictionary<string,AssetProject> AssetProjects=new SortedDictionary<string,AssetProject>(StringComparer.Ordinal);
        public SortedDictionary<string,long> AssetExposures=new SortedDictionary<string,long>(StringComparer.Ordinal);
        public SortedDictionary<string,long> AssetFundingUsed=new SortedDictionary<string,long>(StringComparer.Ordinal);
        public int Day, Month;
        public List<Intervention> Interventions=new List<Intervention>();
        public SortedDictionary<string,ServiceAccount> ServiceAccounts=new SortedDictionary<string,ServiceAccount>(StringComparer.Ordinal);
        public SortedDictionary<string,CreditAccount> Credits=new SortedDictionary<string,CreditAccount>(StringComparer.Ordinal);
        public SortedDictionary<string,RentAccount> RentClaims=new SortedDictionary<string,RentAccount>(StringComparer.Ordinal);
        public SortedDictionary<string,long> FiberOfferSold=new SortedDictionary<string,long>(StringComparer.Ordinal);
        public SortedDictionary<string,long> AwardSettled=new SortedDictionary<string,long>(StringComparer.Ordinal);
        public SortedDictionary<string,long> AwardDebits=new SortedDictionary<string,long>(StringComparer.Ordinal);
        public SortedDictionary<string,Account> Accounts=new SortedDictionary<string,Account>(StringComparer.Ordinal);
        public SortedDictionary<string,FlowPool> FlowPools=new SortedDictionary<string,FlowPool>(StringComparer.Ordinal);
        public SortedDictionary<string,Observation> SignalPools=new SortedDictionary<string,Observation>(StringComparer.Ordinal);
        public SortedDictionary<string,Observation> Known=new SortedDictionary<string,Observation>(StringComparer.Ordinal);
        public SortedDictionary<string,Jurisdiction> Jurisdictions=new SortedDictionary<string,Jurisdiction>(StringComparer.Ordinal);
        public SortedDictionary<string,DomainState> Domains=new SortedDictionary<string,DomainState>(StringComparer.Ordinal);
        public SortedDictionary<int,Batch> Batches=new SortedDictionary<int,Batch>();
        public SortedDictionary<string,long> CapacityBonus=new SortedDictionary<string,long>(StringComparer.Ordinal);
        public SortedDictionary<string,long> AdminBonus=new SortedDictionary<string,long>(StringComparer.Ordinal);
        public List<Policy> Policies=new List<Policy>();
        public List<Modifier> Modifiers=new List<Modifier>();
    }
}
