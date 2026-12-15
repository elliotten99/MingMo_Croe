using MingMo.Core;

internal static partial class WorldChecks
{
    // First differing batch in the frozen build vs the build with a single
    // additional source comment. Ordered facts, not just their sums, matter.
    private static void PriorOrder()
    {
        var w=Game.OpenNew(new WorldOptions(),Game.LegacyBaseline);
        w.AdvanceTo(180);
        var facts=w.State.Batches[6].Facts["economy"];
        Check(facts[1].Basis=="batch/4/4ab98fcbc7dd5c6d8546b9f2" &&
              facts[1].S("partner")=="middle_yangtze" && facts[2].S("partner")=="lingnan",
              "Archive event order or basis changed with build identity: "+facts[1].Basis+" "+facts[1].S("partner"));
    }
}
