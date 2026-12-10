internal static class Program
{
    public static void Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--wage-cutoff")
        {
            WageCutoffChecks.Run();
            return;
        }
        if (args.Length == 1 && args[0] == "--rules")
        {
            RulesChecks.Run();
            EarningsChecks.Run();
            return;
        }
        if (args.Length > 0 && args[0] == "--factors")
        {
            ProductionWorld.Run(args);
            return;
        }
        if (args.Length > 0 && args[0] == "--earnings")
        {
            EarningsWorld.Run(args);
            return;
        }
        if (args.Length > 0 && args[0] == "--world")
        {
            WageWorld.Run(args);
            return;
        }
        throw new ArgumentException("Use --rules, --wage-cutoff, or --world");
    }
}
