using MingMo.Core;

internal static partial class Program
{
    delegate long AllocateField(Record window, long workers, long requested, long area, string id,
        int day, int month, List<EnvironmentFact> facts, out long grainSeconds);

    static void PartialStage()
    {
        var allocate = Clock<AllocateField>("Allocate");
        foreach (int fraction in new[] { 2, 4 })
        foreach (long finalFiber in new[] { 40, 14, 0 })
        {
            var plot = new Sample(5);
            plot.Local.Grain = 0;
            long area = plot.Spec.N("land_units");
            long planted = area / fraction;
            long crew = (6 * planted + area - 1) / area;
            plot.Row.Numbers["prod_cycle_intensity"] = 6;
            plot.Row.Numbers["prod_cycle_limit"] = crew;
            plot.Row.Numbers["prod_cycle_area"] = planted;
            plot.Row.Text["prod_stage"] = "growing";
            for (int d = 1; d <= 30; d++)
            {
                if (d == 30) plot.Local.Fiber = finalFiber;
                plot.Step(20, standing: planted);
            }
            var row = plot.Row;
            long grant = allocate(row, 20 - row.N("prod_land_days") / 30, 40, area, plot.Spec.Id,
                30, 1, new List<EnvironmentFact>(), out long intensity);
            Check(intensity == 6L * 30 * 8 * 3600 && grant <= row.N("prod_industry_days") / 30 &&
                row.N("prod_industry") == Math.Min(finalFiber, 14) && row.N("prod_farm") == crew &&
                row.N("prod_farm_short_days") == 0,
                $"partial stand lost intensity to shop slots: planted={planted} fiber={finalFiber} intensity={intensity}");
        }
        Console.WriteLine("PASS measured stands retain intensity through workshop competition and settlement");
    }

    static void StageCapacity()
    {
        PartialStage();
        const int shift = 8 * 3600;
        Sample Hungry(long? earlier)
        {
            var s = new Sample(5);
            s.Local.Grain = 0;
            if (earlier.HasValue)
            {
                s.Row.Numbers["prod_cycle_limit"] = earlier.Value;
                s.Row.Numbers["prod_cycle_area"] = s.Spec.N("land_units");
                s.Row.Text["prod_stage"] = "growing";
            }
            return s;
        }

        // Same stock, request and workers. A prior missed stage cannot be
        // repaired by displacing fresh spinning for the rest of this crop.
        var unknown = Hungry(null);
        var missed = Hungry(0);
        var narrow = Hungry(3);
        for (int d = 1; d <= 30; d++)
        {
            var first = unknown.Step(10);
            var lost = missed.Step(10);
            var partial = narrow.Step(10);
            long free = 10 - first.N("prod_prep");
            Check(first.N("prod_farm") == free && first.N("prod_target") > free,
                "an unobserved stage was treated as a loss");
            Check(lost.N("prod_grain_gap") == first.N("prod_grain_gap") &&
                lost.N("prod_target") == 0 && lost.N("prod_farm") == 0 && lost.N("prod_industry") == free,
                "the earlier zero stage still denied feasible workshop work");
            Check(partial.N("prod_target") == 3 && partial.N("prod_farm") == 3 &&
                partial.N("prod_industry") == free - 3 && partial.N("prod_target_seconds") == 3 * shift,
                "workshop and crop did not share the remaining useful capacity");
        }
        long slots = missed.Row.N("prod_industry");
        Check(unknown.Result.YarnProduced == 0 && missed.Result.YarnProduced == slots &&
            missed.Result.FiberUsed == slots && narrow.Result.YarnProduced == slots - 3 &&
            narrow.Result.FiberUsed == slots - 3 && narrow.Row.N("prod_farm_days") == 90,
            "released shifts did not turn held fiber into finished yarn");
        Check(missed.Step(10).N("prod_farm") > 0 && !missed.Row.Numbers.ContainsKey("prod_cycle_limit"),
            "a failed harvest blocked the new crop");

        var interrupted = Hungry(3);
        var before = interrupted.Step(10, lost: shift);
        Check(before.N("prod_farm") == 3 && before.N("prod_farm_days") == 0 && before.N("prod_industry") == 6,
            "anticipated weather or reassigned the interrupted workers");
        Check(interrupted.Step(10).N("prod_farm") == 4 && interrupted.Row.N("prod_industry") == 5,
            "a closed interruption did not change the remaining pace");

        // With the same choice rule and enough food for the protected
        // interval, only a shift cutting into the pace competes with grain.
        var covered = Hungry(3);
        var exposed = Hungry(4);
        covered.Local.Grain = exposed.Local.Grain = 1000;
        covered.Local.Fiber = exposed.Local.Fiber = 6;
        int choices = 0;
        bool Tend(string id, string task, long used) { choices++; return true; }
        Check(covered.Step(10, preferField: Tend).N("prod_industry") == 6 && choices == 0 &&
            exposed.Step(10, preferField: Tend).N("prod_industry") == 5 && choices == 1,
            "a fresh spin shift was displaced without competing for useful field work");

        // No feasible alternative. Earlier work may buffer later interruptions,
        // but no more than the outstanding work can still help this crop.
        var buffer = Hungry(1);
        buffer.Local.Fiber = 0;
        var firstDay = buffer.Step(11, lost: 1);
        Check(firstDay.N("prod_farm") == 10 && firstDay.N("prod_industry") == 0,
            "spare workers did not defend the crop");
        buffer.Step(11);
        buffer.Step(11);
        var finish = buffer.Step(11);
        Check(finish.N("prod_farm") == 1 && finish.N("prod_stage_left_seconds") == 10 &&
            finish.N("prod_farm_days") == 30 && finish.N("prod_farm_remainder") == shift - 10,
            "work lost to weather or partial final shift rounded away");
        Check(buffer.Step(11).N("prod_farm") == 0 && buffer.Row.N("prod_industry") == 0,
            "continued beyond the usable stage or invented a workshop input");
        Console.WriteLine($"PASS crop stage limits, different fibers consumed 0/{slots-3}/{slots}, partial work and reset");
    }
}
