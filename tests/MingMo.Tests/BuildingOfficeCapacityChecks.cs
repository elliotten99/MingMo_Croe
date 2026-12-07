using System;
using MingMo.Core;

namespace MingMo.Tests
{
    internal static class BuildingOfficeCapacityChecks
    {
        private const string Region="lingnan";
        private static DomainPlan Office(MonthInput input)
        {
            var plan=PublicWorks.Plan(input);
            if(input.Accounts[Region].QualifiedServiceWorkers!=1)
                throw new Exception("Six trained officers have only one usable place to work");
            plan.OfficeHoursUsed[Region]=1;
            return plan;
        }

        private static DomainPlan Market(MonthInput input)
        {
            var plan=Economy.Plan(input);
            if(input.Accounts[Region].QualifiedServiceWorkers!=0)
                throw new Exception("Last service slot was offered twice");
            plan.OfficeHoursUsed[Region]=input.Options.Parameters["building_assets"].N("test_overclaim");
            return plan;
        }

        private static World Open(bool overclaim)
        {
            var options=new WorldOptions{StartYear=1627,HistoryEnabled=false};
            var selected=new Record();selected.Numbers["enabled"]=1;
            selected.Numbers["test_overclaim"]=overclaim?1:0;
            options.Parameters["building_assets"]=selected;
            var opening=Geography.Create(options);
            var district=opening.Regions[Region];const string prefix="asset/public_service/";
            district.Numbers[prefix+"opening"]=1;district.Numbers[prefix+"capacity_per_unit"]=1;
            district.Text[prefix+"unit"]="building";district.Text[prefix+"capacity_unit"]="service_slot";
            district.Text[prefix+"basis"]="fixture/building-office-seat";
            return new World(opening,options,new[]{
                new DomainRule("environment","fixture",EnvironmentRules.Initial,EnvironmentRules.Plan),
                new DomainRule("public","fixture",PublicWorks.Initial,Office),
                new DomainRule("economy","fixture",Economy.Initial,Market),
                new DomainRule("polities","fixture",Polities.Initial,Polities.Plan),
                new DomainRule("history","fixture",History.Initial,History.Plan)});
        }

        public static void Run()
        {
            HousingOfferChecks.Run();
            ShelterCertificateChecks.Run();
            var world=Open(false);world.AdvanceTo(30);
            var state=world.State;var month=state.Batches[1];
            if(state.Accounts[Region].QualifiedServiceWorkers<=1 || month.OfficeHoursUsed[Region]!=1 ||
                month.EconomyOfficeHoursUsed[Region]!=0)
                throw new Exception("The regional office and market exceeded their shared capacity");

            var bad=Open(true);string before=bad.StateHash();
            try{bad.AdvanceTo(30);}
            catch(InvalidOperationException ex) when(ex.Message=="Market office exceeds remaining certified hours")
            {
                if(bad.Day==0 && bad.StateHash()==before)return;
                throw new Exception("Rejected market overclaim changed the closed world");
            }
            throw new Exception("A fabricated second service slot was accepted");
        }
    }
}
