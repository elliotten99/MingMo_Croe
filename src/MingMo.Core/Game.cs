using System.Collections.Generic;

namespace MingMo.Core
{
    public static class Game
    {
        private static IEnumerable<DomainRule> Rules()
        {
            yield return new DomainRule("land","tenure/1",LandTenure.Initial,LandTenure.Plan) { ImplementationId=SourceIdentity.Sha256 };
            yield return new DomainRule("nonfarm","textiles/1",Nonfarm.Initial,Nonfarm.Plan) { ImplementationId=SourceIdentity.Sha256 };
            yield return new DomainRule("environment","environment/1",EnvironmentRules.Initial,EnvironmentRules.Plan) { ImplementationId=SourceIdentity.Sha256 };
            yield return new DomainRule("history","history/1",History.Initial,History.Plan) { ImplementationId=SourceIdentity.Sha256 };
            yield return new DomainRule("polities","polities/1",Polities.Initial,Polities.Plan) { ImplementationId=SourceIdentity.Sha256 };
            yield return new DomainRule("economy","economy/1",Economy.Initial,Economy.Plan) { ImplementationId=SourceIdentity.Sha256 };
            yield return new DomainRule("public","public/1",PublicWorks.Initial,PublicWorks.Plan) { ImplementationId=SourceIdentity.Sha256 };
        }

        public static World Open(WorldOptions options)
        {
            return new World(Geography.Create(options),options,Rules());
        }

        public static World Restore(string save)
        {
            WorldOptions options=WorldSave.ReadOptions(save);
            return World.Load(save,Geography.Create(options),options,Rules());
        }
    }
}
