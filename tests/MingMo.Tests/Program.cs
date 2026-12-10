using System;

namespace MingMo.Tests
{
    internal static class Program
    {
        static int Main(string[] args)
        {
            void Check(string name, Action run) { run(); Console.WriteLine("PASS "+name); }
            try
            {
                if(args.Length==1&&args[0]=="--bounded-purchasing")
                {
                    Check("bounded-purchasing",EconomyChecks.BoundedPurchasing);
                    return 0;
                }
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
                Check("resident-group-settlement",ResidentGroupChecks.Run);
                Check("temporary-corridor-closure",CorridorWindowChecks.Run);
                Check("population-composition",PopulationCompositionChecks.Run);
                Check("office-duty",RegionalOfficeDutyChecks.Run);
                Check("regional-clerical-group",RegionalClericalGroupChecks.Run);
                Check("regional-employment",RegionalEmploymentChecks.Run);
                Check("local-institutions",LocalInstitutionsChecks.Run);
                Check("local-shelter",LocalShelterChecks.Run);
                Check("repair-settlement",RepairSettlementChecks.Run);
                Check("housing-procurement",HousingProcurementChecks.Run);
                Check("repair-reissue",RepairReissueChecks.Run);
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
