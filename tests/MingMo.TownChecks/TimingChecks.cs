using System;
using System.Linq;
using MingMo.People.Agency.Living;

static class TimingChecks
{
    public static void Run(Action<bool, string> check)
    {
        var day = new[] { (0L, 20L) };
        check(Timing.Windows(0, 2, 4, 10, 10, day).SequenceEqual(new[] { (5L, 8L) }),
            "expiry at the sample misses it, completion at the sample counts");
        check(Timing.Windows(0, 2, 4, 8, 10, day).SequenceEqual(new[] { (4L, 6L) }),
            "expiry at the end of a required interval covers its last second");
        check(Timing.Windows(0, 2, 4, 8, 12, day).Single() == (6L, 6L) &&
              Timing.Windows(0, 2, 4, 8, 13, day).Count == 0,
            "a single effect must span the entire interval");
        check(Timing.Windows(6, 2, 4, 10, 10, day, 9).Single() == (6L, 7L) &&
              Timing.Windows(0, 2, 4, 10, 10, day, 6).Count == 0,
            "the known close limits completion independently of the time of use");

        var split = new[] { (12L, 16L), (0L, 3L), (6L, 8L), (2L, 5L), (8L, 10L) };
        check(Timing.Windows(1, 4, null, 18, 19, split)
                .SequenceEqual(new[] { (1L, 1L), (6L, 6L), (12L, 12L) }),
            "contiguous time is usable across adjacent records, gaps stay separate");
        check(Timing.Windows(1, 5, null, 18, 19, split.Reverse()).Count == 0,
            "one step cannot borrow seconds across known occupations");

        var free = new[] { (0L, 5L), (8L, 13L), (14L, 16L) };
        var route = new[] { 2L, 3L, 2L };
        check(Timing.Starts(0, route, 1, 16, 16, free.Reverse())
                .SequenceEqual(new[] { (0L, 3L), (8L, 8L) }),
            "prepare early or share a later slot, then wait to finish at the sample");
        check(Timing.Starts(9, route, 1, 16, 16, free).Count == 0 &&
              Timing.Starts(0, route, 1, 16, 16, free, 15).Count == 0,
            "missing either a preparation or the final window prevents the route");
        check(Timing.Starts(0, route, 2, 16, 18, day).Single() == (0L, 9L),
            "only the final step needs to finish late enough for continuous coverage");

        const long end = long.MaxValue;
        var horizon = new[] { (0L, end) };
        check(Timing.Windows(0, 1, 1, end, end, horizon).Single() == (end - 1, end - 1) &&
              Timing.Windows(0, end, end, end, end, horizon).Single() == (0L, 0L) &&
              Timing.Starts(0, new[] { end, 1L }, null, end, end, horizon).Count == 0,
            "neither expiry nor total duration needs to fit in a signed second count");
    }
}
