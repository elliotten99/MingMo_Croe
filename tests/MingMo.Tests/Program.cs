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
                Check("economy",EconomyChecks.Run);
                Check("polities",PolitiesChecks.Run);
                Check("history",HistoryChecks.Run);
                Check("public",PublicWorksChecks.Run);
                Check("world",WorldChecks.Run);
                return 0;
            }
            catch(Exception e) { Console.Error.WriteLine(e.ToString());return 1; }
        }
    }
}
