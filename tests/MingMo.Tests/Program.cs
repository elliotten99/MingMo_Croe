using System;

namespace MingMo.Tests
{
    internal static class Program
    {
        static int Main()
        {
            void Check(string name, Action run) { run(); Console.WriteLine("PASS "+name); }
            try
            {
                Check("environment",EnvironmentChecks.Run);
                Check("environment-dynamics",EnvironmentDynamicsChecks.Run);
                Check("environment-recovery",EnvironmentRecoveryChecks.Run);
                Check("nature-feedback",NatureFeedbackChecks.Run);
                Check("economy",EconomyChecks.Run);
                Check("polities",PolitiesChecks.Run);
                Check("cabinet-opportunities",CabinetOpportunityChecks.RunQuick);
                Check("history",HistoryChecks.Run);
                Check("public",PublicWorksChecks.Run);
                Check("regional-office",RegionalOfficeChecks.Run);
                Check("local-institutions",LocalInstitutionsChecks.Run);
                Check("local-shelter",LocalShelterChecks.Run);
                Check("repair-settlement",RepairSettlementChecks.Run);
                Check("building-exposure",AssetExposureChecks.Run);
                Check("building-stock",BuildingAssetChecks.RunQuick);
                Check("building-works",BuildingWorksChecks.Run);
                Check("building-shared-slots",BuildingOfficeCapacityChecks.Run);
                Check("building-livelihood",BuildingLivelihoodChecks.Run);
                Check("shelter-service",ShelterServiceChecks.Run);
                Check("nonfarm",NonfarmChecks.Run);
                Check("land",LandChecks.Run);
                Check("credit",CreditChecks.Run);
                Check("justice",JusticeChecks.Run);
                Check("opening-evidence",OpeningEvidenceChecks.Run);
                Check("world",WorldChecks.Run);
                Check("depth-world",DepthWorldChecks.Run);
                Check("regional-world",RegionalWorldChecks.Run);
                return 0;
            }
            catch(Exception e) { Console.Error.WriteLine(e.ToString());return 1; }
        }
    }
}
