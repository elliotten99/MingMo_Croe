using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    public static class Game
    {
        private static IEnumerable<DomainRule> Rules()
        {
            yield return new DomainRule("land","tenure/1",LandTenure.Initial,LandTenure.Plan) { ImplementationId=SourceIdentity.Sha256 };
            yield return new DomainRule("nonfarm","textiles/2",Nonfarm.Initial,Nonfarm.Plan) { ImplementationId=SourceIdentity.Sha256 };
            yield return new DomainRule("environment","environment/1",EnvironmentRules.Initial,EnvironmentRules.Plan) { ImplementationId=SourceIdentity.Sha256 };
            yield return new DomainRule("history","history/1",History.Initial,History.Plan) { ImplementationId=SourceIdentity.Sha256 };
            yield return new DomainRule("polities","polities/2",Polities.Initial,Polities.Plan) { ImplementationId=SourceIdentity.Sha256 };
            yield return new DomainRule("economy","economy/1",Economy.Initial,Economy.Plan) { ImplementationId=SourceIdentity.Sha256 };
            yield return new DomainRule("public","public/1",PublicWorks.Initial,PublicWorks.Plan) { ImplementationId=SourceIdentity.Sha256 };
        }

        public const string CurrentBaseline = "daily-livelihood-v1";
        // Explicit opt-in. The v1 opening and saved campaigns keep their
        // original population accounting, including absent departure tags.
        public const string QualificationBaseline = "daily-qualification-v2";
        public const string EmploymentBaseline = "daily-employment-v3";
        // Private all-region day engine. Existing worlds keep their original contracts.
        public const string WorldBaseline = "daily-world-v5";
        internal static bool IsEmploymentBaseline(WorldOptions options) =>
            ReadBaseline(options)==EmploymentBaseline || ReadBaseline(options)==WorldBaseline;
        public const string LegacyBaseline = "monthly-legacy";
        private const string BaselineKey = "world_baseline";

        internal static bool IsDailyBaseline(string profile) =>
            profile==CurrentBaseline || profile==QualificationBaseline || profile==EmploymentBaseline || profile==WorldBaseline;

        // Explicit options override a new-game baseline. Restore never calls
        // this method: a save is already the source of its effective options.
        public static WorldOptions PrepareNewOptions(WorldOptions requested,string versionedProfile=CurrentBaseline)
        {
            if(requested==null)throw new ArgumentNullException(nameof(requested));
            if(!IsDailyBaseline(versionedProfile) && versionedProfile!=LegacyBaseline)
                throw new ArgumentException("Unknown new-game baseline "+versionedProfile,nameof(versionedProfile));
            var options=WorldSave.Copy(requested);
            if(options.Parameters.TryGetValue(BaselineKey,out var previous) &&
               (previous==null || previous.S("version")!=versionedProfile))
                throw new ArgumentException("Requested options already belong to a different new-game baseline",nameof(requested));
            if(versionedProfile==LegacyBaseline)return options;

            options.Parameters[BaselineKey]=new Record { Text={ ["version"]=versionedProfile } };
            SetDefault(options,World.DailyHouseholdFoodOption,"enabled",1);
            if(versionedProfile==WorldBaseline)
            {
                SetDefault(options,World.DailyPhaseCheckpointOption,"enabled",1);
                // Itineraries belong to the V5 clock, independently of which
                // optional ledgers a host enables. Restore never takes this path.
                SetDefault(options,Spatial.Atlas.Option,"enabled",1);
                // Resolve only explicit administrative addresses at the opening cut.
                // Saving canonical IDs keeps the scenario, booking path and receipts identical.
                World.BindOpeningAddresses(options);
            }
            if(versionedProfile==QualificationBaseline || IsEmploymentBaseline(options))
            {
                // Detailed groups and general qualifications share one census.
                // An explicit zero in either mode is never rewritten.
                bool detailed=options.Parameters.TryGetValue("population_composition",out var composition) &&
                    composition?.N("enabled")==1;
                var transport=SetDefault(options,"qualification_transport","enabled",detailed?0:1);
                if(detailed && transport.N("enabled")==1)
                    throw new ArgumentException("Choose a single migration census.",nameof(requested));
            }
            var employment=SetDefault(options,"private_employment","enabled",1);
            var earned=SetDefault(options,"earned_livelihood","enabled",employment.N("enabled"));
            SetDefault(options,"earned_livelihood","worker_group_delivery_enabled",earned.N("enabled"));
            return options;
        }

        private static Record SetDefault(WorldOptions options,string domain,string name,long value)
        {
            if(!options.Parameters.TryGetValue(domain,out var flags))
                options.Parameters.Add(domain,flags=new Record());
            if(flags==null)throw new ArgumentException("Invalid profile options for "+domain,nameof(options));
            if(!flags.Numbers.ContainsKey(name))flags.Numbers.Add(name,value);
            return flags;
        }

        public static string ReadBaseline(WorldOptions options) =>
            options.Parameters.TryGetValue(BaselineKey,out var baseline) ? baseline.S("version") : LegacyBaseline;

        public static World OpenNew(WorldOptions options,string versionedProfile=CurrentBaseline) =>
            Open(PrepareNewOptions(options,versionedProfile));

        // Linked world entry point for a host or headless process. It has no
        // dependency on a fixture, operator, saved slot, or supplied calendar.
        public static World OpenWorld(WorldOptions requested) =>
            Open(Continuity.WholeWorld.Prepare(requested));

        // The compatibility constructor preserves exactly the supplied opening options.
        public static World Open(WorldOptions options)
        {
            return new World(Geography.Create(options),options,Rules());
        }

        // Explicit import only. The caller keeps the source archive and the
        // returned receipt alongside the newly saved world.
        public static World UpgradeGeography(string saved,out WorldOptions options) =>
            UpgradeGeography(saved,out options,out _);

        public static World UpgradeGeography(string saved,out WorldOptions options,out Record receipt)
        {
            var header=WorldSave.Decode(saved);
            options=header.Options;
            if(header.DayCheckpoint==null || ReadBaseline(options)!=WorldBaseline ||
               options.Parameters.Keys.Any(k=>k=="v5/districts" || k.StartsWith("v5/districts/",StringComparison.Ordinal)))
                throw new System.IO.InvalidDataException("Expected a pre-district V5 checkpoint from f4b80e8.");
            var opening=Geography.Create(options);
            var world=new World(opening,options,Rules());
            return world.UpgradeGeography(header,opening,out receipt);
        }

        public static World Restore(string save) => Restore(save,out _);

        public static World Restore(string save,out WorldOptions options)
        {
            var header=WorldSave.Decode(save);
            options=header.Options;
            return World.Load(header,Geography.Create(options),options,Rules());
        }
    }
}
