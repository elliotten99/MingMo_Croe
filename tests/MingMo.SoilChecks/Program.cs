using MingMo.Core;

internal static class Program
{
    const string Field = "southeast";
    const int Hour = 3600, Day = World.SecondsPerDay;

    static void Check(bool value, string reason)
    {
        if (!value) throw new InvalidOperationException(reason);
    }

    static World Open(int? enabled = null, Record weather = null)
    {
        var options = new WorldOptions();
        if (enabled.HasValue) options.Parameters.Add("v5/soil", new Record { Numbers = { ["enabled"] = enabled.Value } });
        if (weather != null) options.Parameters.Add("v5/weather/local", weather);
        return Game.OpenNew(options, Game.WorldBaseline);
    }

    static Record Storm(long from, long until, int rate, string id = Field) => new()
    {
        Text = { ["region"] = id, ["kind"] = rate == 0 ? "gale" : "rain" },
        Numbers = { ["from"] = from, ["until"] = until, ["rain_per_hour"] = rate }
    };

    static Record Soil(World w, string id = Field)
    {
        Check(w.ReadWorldTime().Rows.TryGetValue("soil/" + id, out var soil),
            "missing regional nutrient stock " + id);
        return soil;
    }

    static void FieldTime()
    {
        var w = Open(weather: Storm(8 * Hour + 1, 17 * Hour, 0));
        var control = Open();
        w.AdvanceToSecond(8 * Hour);
        var start = Soil(w);
        Check(start.N("stock") == start.N("capacity") && start.N("capacity") > 0, "invalid initial stock");
        w.AdvanceToSecond(8 * Hour + 1);
        control.AdvanceToSecond(8 * Hour + 1);
        var prefix = Soil(w);
        Check(prefix.Numbers.SequenceEqual(Soil(control).Numbers), "anticipated the rest of the storm");
        Check(prefix.N("work_seconds") > 0 && prefix.N("work_remainder") == prefix.N("work_seconds"),
            "discarded sub-shift effort");
        w.AdvanceTo(1);
        control.AdvanceTo(1);
        Check(Soil(w).N("stock") > Soil(control).N("stock") &&
            Soil(w).N("work_seconds") == prefix.N("work_seconds") && Soil(w).N("fallow_area") == 0,
            "charged unworked field time or called it fallow");
        w.AdvanceTo(2);
        var next = Soil(w);
        Check(next.N("cultivated_total") * World.ProductiveSeconds(Day) + next.N("work_remainder") ==
            prefix.N("work_seconds") + next.N("work_seconds"), "next day lost the fractional shift");
        Console.WriteLine("PASS one second of field work and no credit for storm-idled land");
    }

    static void Seasons()
    {
        var current = Open();
        var plain = Open(0);
        Check(!plain.ReadWorldTime().Rows.ContainsKey("soil/" + Field), "counterfactual still has soil");
        current.AdvanceToSecond(120L * Day - 1);
        var prior = Soil(current);
        Check(prior.N("removed_total") == 0 && prior.N("cycle_bp") == 10000,
            "debited anticipated crop or degraded its original basis");
        string token = current.DayPhaseToken();
        var copy = Game.Restore(current.Save());
        current.AdvanceTo(120);
        copy.CommitDayPhase(120, "P2", token);
        copy.CommitDayPhase(120, "P2", token);
        Check(current.StateHash() == copy.StateHash(), "resuming harvest or retrying P2 changed stock");
        plain.AdvanceTo(120);
        var crop = Soil(current);
        var produced = current.State.Batches[4].Regions[Field].Produced;
        Check(produced > 0 && plain.State.Batches[4].Regions[Field].Produced == produced,
            "within-season soil loss changed crop already in progress");
        Check(crop.N("grain") == produced && crop.N("removed") == produced * 100 &&
            crop.N("stock") == prior.N("stock") - crop.N("removed"),
            "harvest did not remove exactly the posted crop");
        current.AdvanceTo(121);
        plain.AdvanceTo(121);
        long target = current.ReadWorldDay().Rows["local/" + Field].N("prod_target");
        long baseline = plain.ReadWorldDay().Rows["local/" + Field].N("prod_target");
        long Required(World w)
        {
            var row=w.ReadWorldDay().Rows["local/"+Field];
            long actual=row.N("prod_target_seconds");
            int duration=World.ProductiveSeconds(Day);
            Check((actual+duration-1)/duration==row.N("prod_target"),
                "whole assignment is not rounded from bounded required work");
            return row.N("prod_crop_required_seconds");
        }
        long seconds=Required(current), controlSeconds=Required(plain);
        Check(Soil(current).N("cycle_bp") == crop.N("yield_bp") && crop.N("yield_bp") < 10000 &&
            seconds>controlSeconds && target>=baseline, "next crop or local assignment ignored nutrient balance");
        current.AdvanceTo(210);
        plain.AdvanceTo(210);
        var state = current.State;
        var next = state.Batches[7];
        var other = plain.State.Batches[7];
        var evidence = next.Facts["environment"].Single(f => f.Topic == "field_work" && f.Subject == Field);
        Check(evidence.N("soil_yield_bp") == crop.N("yield_bp") &&
            next.Regions[Field].Produced < other.Regions[Field].Produced, "next harvest ignored changed soil");
        Check(!plain.ReadWorldDay().Rows["local/" + Field].Numbers.ContainsKey("soil_next_bp") &&
            !other.Facts["environment"].Any(f => f.Numbers.Keys.Any(k => k.StartsWith("soil_yield"))),
            "soil conditions leaked into the control path");
        foreach (var batch in state.Batches.Values)
        foreach (var row in batch.Facts["environment"].Where(f => f.Topic == "field_work"))
        {
            long capacity = row.N("soil_capacity");
            Check(capacity == batch.Land[row.Subject].N("land_units") * 10000 &&
                row.N("soil_yield_bp") >= 5000 && row.N("soil_yield_bp") <= 10000 &&
                row.N("soil_before_removal") >= 0 && row.N("soil_before_removal") <= capacity &&
                capacity + row.N("soil_restored_total") == row.N("soil_before_removal") +
                    row.N("soil_cultivated_total") + row.N("soil_eroded_total") + row.N("soil_removed_total"),
                "unbalanced regional budget " + row.Subject);
        }
        Console.WriteLine($"PASS harvest {produced} in both branches, next basis {crop.N("yield_bp")}, " +
            $"work {seconds}s vs {controlSeconds}s, target {target} vs disabled {baseline}, yield {next.Regions[Field].Produced} vs disabled {other.Regions[Field].Produced}, " +
            $"{next.Regions.Count * state.Batches.Count} closed soil budgets");
    }

    static void Rest()
    {
        const string idle = "suzhou";
        var prior = Open(weather: Storm(18 * Hour, 20 * Hour, 240, idle));
        var later = Open(weather: Storm(Day + 18 * Hour, Day + 20 * Hour, 240, idle));
        prior.AdvanceToSecond(21 * Hour - 1);
        var before = Soil(prior, idle);
        Check(before.N("eroded_total") == 0 && before.N("stock") == before.N("capacity"),
            "premature flood damage");
        prior.AdvanceToSecond(21 * Hour);
        var hit = Soil(prior, idle);
        Check(hit.N("new_flood") > 0 && hit.N("restored") == 0 && hit.N("eroded") == hit.N("new_flood") * 100 &&
            hit.N("fallow_area") == hit.N("area"), "failed to charge a new flood in idle season");
        var replay = Game.Restore(prior.Save());
        prior.AdvanceToSecond(22 * Hour);
        Check(Soil(prior, idle).N("restored") == hit.N("area") * 10 / 24,
            "fallow recovered before time elapsed or credited the whole day");
        prior.AdvanceTo(2);
        later.AdvanceTo(2);
        var early = Soil(prior, idle);
        var late = Soil(later, idle);
        Check(early.N("eroded_total") == hit.N("eroded") && early.N("eroded") == 0 &&
            late.N("eroded_total") == early.N("eroded_total") && early.N("stock") > late.N("stock"),
            "same spill charged twice or delayed spill instantly recovered");
        prior.AdvanceTo(3);
        replay.AdvanceTo(3);
        Check(prior.StateHash() == replay.StateHash() && Soil(prior, idle).N("stock") == hit.N("capacity"),
            "interrupted fallow diverged or stock exceeded capacity");
        prior.AdvanceTo(31);
        Check(Soil(prior, idle).N("eroded_total") == hit.N("eroded") &&
            Soil(prior, "xian").N("eroded_total") == 0, "monthly damage duplicated or reached a remote basin");
        Console.WriteLine($"PASS exposure {hit.N("new_flood")}, depleted {hit.N("eroded")} once, " +
            $"early vs delayed rain {early.N("stock")}/{late.N("stock")}");
    }

    static void Options()
    {
        foreach (string profile in new[] { Game.CurrentBaseline, Game.LegacyBaseline,
            Game.QualificationBaseline, Game.EmploymentBaseline })
            Check(!Game.OpenNew(new WorldOptions(), profile).State.Domains.ContainsKey(World.DayFrame),
                "introduced daily soil into " + profile);
        try { Open(2); }
        catch (ArgumentException) { return; }
        throw new InvalidOperationException("accepted invalid soil switch");
    }

    static void Main()
    {
        Options();
        FieldTime();
        Rest();
        Seasons();
    }
}
