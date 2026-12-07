using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MingMo.Core;

namespace MingMo.Tests
{
    // Synthetic contract fixtures, not a second simulator or historical census.
    public static class HistoryChecks
    {
        static void Check(bool condition, string message)
        { if (!condition) throw new InvalidOperationException("History: " + message); }

        static void Refuses(Action action, string message)
        {
            bool refused = false;
            try { action(); } catch (ArgumentException) { refused = true; }
            Check(refused, message);
        }

        static Opening Opening(int year = 1640, int month = 1)
        {
            var opening = new Opening { StartYear = year, StartMonth = month, HistoryTemplates = History.DefaultTemplates() };
            opening.Regions.Add("jianghuai", new RegionSpec { Id = "jianghuai", Basin = "huai_lower", GrowingMonths = new List<int> { 3, 4, 5, 6, 7, 8, 9 } });
            opening.Regions.Add("shuntian", new RegionSpec { Id = "shuntian", Controller = "ming" });
            opening.Regions.Add("lingnan", new RegionSpec { Id = "lingnan", GrowingMonths = new List<int> { 4, 5, 6, 7, 8, 9 } });
            opening.Basins.Add("huai_lower", new BasinSpec { Id = "huai_lower" });
            OpeningEvidence.Apply(opening);
            return opening;
        }

        static MonthInput Input(Opening opening = null, int month = 1, DomainState state = null)
        {
            opening = opening ?? Opening();
            int offset = opening.StartMonth - 1 + month - 1;
            var input = new MonthInput { Opening = opening, State = state ?? History.Initial(opening),
                Month = month, Day = month * 30, Year = opening.StartYear + offset / 12, MonthOfYear = offset % 12 + 1,
                Options = new WorldOptions { Shock = true, HistoryEnabled = true } };
            var crisis = new Record(); crisis.Numbers["monitor_enabled"] = 0;
            input.Options.Parameters["history_crisis"] = crisis;
            var observation = input.Environment.Row("region/jianghuai");
            observation.Numbers["water_need"] = 40; observation.Numbers["water_used"] = 30;
            observation.Numbers["production"] = 6; observation.Numbers["hunger_shortfall"] = 4;
            observation.Numbers["last_month"] = Math.Max(0, month - 1);
            input.Accounts.Add("jianghuai", new Account { Id = "jianghuai", People = 100, Grain = 10, Need = 20 });
            input.Jurisdictions.Add("shuntian", new Jurisdiction { Region = "shuntian", Controller = "ming", LegalPolity = "ming" });
            return input;
        }

        static string StateText(DomainState state)
        {
            return String.Join("\n", state.Rows.Select(p => p.Key + ":" +
                String.Join(";", p.Value.Numbers.Select(n => n.Key + "=" + n.Value.ToString(CultureInfo.InvariantCulture))) + "|" +
                String.Join(";", p.Value.Text.Select(t => t.Key + "=" + t.Value)) + "|" + String.Join(",", p.Value.Refs)));
        }

        static void PressureAndSources()
        {
            var input = Input(); string before = StateText(input.State);
            var result = History.Plan(input);
            Check(result.Modifiers.Count == 1, "one finite local crop pressure");
            var modifier = result.Modifiers.Single();
            Check(modifier.Target == "huai_lower" && modifier.Channel == "recharge_loss_bp" && modifier.Value == 2500, "only synthetic basin recharge loss proposed");
            Check(modifier.StartMonth == 3 && modifier.EndMonth == 9 && modifier.StartMonth > input.Month, "future finite season");
            Check(result.Flows.Count == 0 && result.Jurisdictions.Count == 0 && result.Regions.Count == 0, "no custody/control/food writer");
            Check(StateText(input.State) == before && input.Accounts["jianghuai"].Grain == 10, "inputs unchanged");
            var templates = History.DefaultTemplates();
            Check(templates["jianghuai.drought.v1"].S("classification") == "synthetic_magnitude", "magnitude explicitly synthetic");
            Check(templates["beijing.1644.v1"].S("reference_calendar") == "ming_lunisolar", "no guessed Gregorian conversion");
            templates["jianghuai.drought.v1"].Numbers["value_bp"] = 0;
            Check(History.DefaultTemplates()["jianghuai.drought.v1"].N("value_bp") == 2500, "independent default copies");
        }

        static void IdempotenceAndWindows()
        {
            var first = History.Plan(Input());
            var second = History.Plan(Input(month: 2, state: first.State));
            Check(second.Modifiers.Count == 0, "source is not applied every month");
            var repeated = History.Plan(Input(month: 2, state: second.State));
            Check(repeated.Modifiers.Count == 0 && repeated.Signals.Count == 0 && repeated.Facts.Count == 0, "repeat is empty");
            Check(StateText(repeated.State) == StateText(second.State), "repeat state equal");
            var nextYear = History.Plan(Input(month: 13, state: second.State));
            Check(nextYear.Modifiers.Single().StartMonth == 15, "next year has its own crop instance");
            var midyear = History.Plan(Input(Opening(1640, 6)));
            Check(midyear.Modifiers.Single().StartMonth == 2 && midyear.Modifiers.Single().EndMonth == 4, "no backfill before midyear opening");
            Check(History.Plan(Input(Opening(1627))).Modifiers.Count == 0, "before source window");
            Check(History.Plan(Input(Opening(1627), 157)).Modifiers.Single().StartMonth == 159, "old save enters source window");
            Check(History.Plan(Input(Opening(1642))).Modifiers.Count == 0, "source window terminates");
            var split = Opening(); split.Regions["jianghuai"].GrowingMonths = new List<int> { 3, 4, 8, 9 };
            Check(History.Plan(Input(split)).Modifiers.Select(m => m.StartMonth).SequenceEqual(new[] { 3, 8 }), "no invented loss between crop windows");
        }

        static void SameSourceAndNegativeInputs()
        {
            var opening = Opening(); opening.HistoryTemplates["alias"] = History.DefaultTemplates()["jianghuai.drought.v1"];
            OpeningEvidence.Apply(opening);
            Check(History.Plan(Input(opening)).Modifiers.Count == 1, "equivalent same source is not stacked");
            opening.HistoryTemplates["alias"].Numbers["value_bp"] = 3000;
            Refuses(() => { OpeningEvidence.Apply(opening); History.Plan(Input(opening)); }, "conflicting equivalent source refused");
            var bad = Opening(); bad.HistoryTemplates["jianghuai.drought.v1"].Text.Remove("source_scope");
            Refuses(() => History.Initial(bad), "missing provenance refused");
            bad = Opening(); bad.Regions["jianghuai"].GrowingMonths.Clear();
            Refuses(() => History.Plan(Input(bad)), "missing crop calendar refused");
            var badMoment = Input(); badMoment.Year++;
            Refuses(() => History.Plan(badMoment), "calendar mismatch refused");
            var later = History.Plan(Input(month: 2));
            Refuses(() => History.Plan(Input(month: 1, state: later.State)), "rewind refused");
            var future = Input(); future.Environment.Row("region/jianghuai").Numbers["last_month"] = 2;
            Refuses(() => History.Plan(future), "future observations refused");
        }

        static void ConditionsAndKnowledge()
        {
            var hungry = History.Plan(Input());
            var signal = hungry.Signals.Single();
            Check(signal.Topic == "historical_condition_report" && signal.Lag > 0, "bounded delayed aggregate observation");
            Check(signal.Sender == "region:jianghuai" && signal.Recipient == "polity:ming", "canonical local source/recipient");
            Check(signal.Values.S("proposal") == "civil_supply_review" && signal.Values.N("grain") == 10, "actual stocks not forecast");
            Check(signal.Values.S("historical_causation_claimed") == "false", "shortage is not attributed solely to a historical label");
            Check(signal.Values.N("source_month") == 1 && signal.Values.S("observation_key").Length > 0, "observation has reproducible period provenance");
            var bufferedInput = Input(); bufferedInput.Environment.Row("region/jianghuai").Numbers["hunger_shortfall"] = 0;
            var buffered = History.Plan(bufferedInput);
            Check(buffered.Modifiers.Single().Value == hungry.Modifiers.Single().Value, "same physical exposure");
            Check(buffered.Signals.Single().Values.S("proposal") == "monitor_water_supply", "water pressure can be buffered without famine");
            var healthyInput = Input(); healthyInput.Environment.Row("region/jianghuai").Numbers["hunger_shortfall"] = 0;
            healthyInput.Environment.Row("region/jianghuai").Numbers["water_used"] = 40;
            Check(History.Plan(healthyInput).Signals.Count == 0, "healthy period creates no need");
            var unknownInput = Input(); unknownInput.Environment = new DomainState();
            var unknown = History.Plan(unknownInput);
            Check(unknown.Signals.Count == 0, "unknown is not a zero-water disaster");
            var audit = unknown.State.Rows.Values.Single(r => r.S("reason") == "observations_unavailable");
            Check(audit.S("observed_water_used_status") == "unverified" && !audit.Numbers.ContainsKey("observed_water_used"), "typed unknown retained");
            var offInput = Input(); offInput.Options.Shock = false;
            Check(History.Plan(offInput).Modifiers.Count == 0 && History.Plan(offInput).Signals.Count == 1, "actual conditions may exist without historical shock");
            offInput.Options.HistoryEnabled = false;
            Check(History.Plan(offInput).Signals.Count == 0, "history-off does not create conditional proposals");
        }

        static void ComparisonAndLateOpening()
        {
            var opening = Opening(1640);
            var start = History.Plan(Input(opening, 49));
            Check(start.State.Rows["evaluation/beijing.1644.v1"].S("status") == "deferred", "old save keeps unchanged actual control");
            var end = History.Plan(Input(opening, 60, start.State));
            Check(end.State.Rows["evaluation/beijing.1644.v1"].S("status") == "diverged", "missing transfer can diverge after the window");
            Check(start.Signals.Count == 0 && end.Signals.Count == 0, "audit comparison is not a prophecy to an actor");
            var actual = Input(opening, 49); actual.Jurisdictions["shuntian"].Controller = "later_jin";
            var result = History.Plan(actual);
            Check(result.State.Rows["evaluation/beijing.1644.v1"].S("comparison_result") == "different_successor_observed", "actual successor deviation explicit");
            Check(actual.Jurisdictions["shuntian"].LegalPolity == "ming" && result.Jurisdictions.Count == 0, "no legal/control overwrite");
            var notice = result.Signals.Single().Values;
            foreach (string field in new[] { "historical_successor", "reference_calendar", "reference_date", "comparison_result", "missing" })
                Check(!notice.Text.ContainsKey(field) && !notice.Numbers.ContainsKey(field), "future/audit field absent from actor report: " + field);
            Check(notice.S("actual_controller") == "later_jin" && notice.S("control_change_proposed") == "false", "only actual local observation sent");
            Check(History.Plan(Input(opening, 50, result.State)).Signals.Count == 0, "same observed transfer not announced twice");
            var late = Opening(1644, 12); late.Regions["shuntian"].Controller = "later_jin";
            var lateState = History.Initial(late);
            Check(lateState.Rows["evaluation/beijing.1644.v1"].S("disposition") == "baseline", "late new save loads established baseline");
            Check(History.Plan(Input(late, state: lateState)).Signals.Count == 0, "opening fact is not a new runtime transfer");
        }

        static void ReplayAndCulture()
        {
            string[] results = new string[2];
            var original = CultureInfo.CurrentCulture;
            try
            {
                for (int pass = 0; pass < 2; pass++)
                {
                    CultureInfo.CurrentCulture = new CultureInfo(pass == 0 ? "en-US" : "tr-TR");
                    var opening = Opening(); var state = History.Initial(opening);
                    for (int month = 1; month <= 24; month++) state = History.Plan(Input(opening, month, state)).State;
                    results[pass] = StateText(state);
                }
            }
            finally { CultureInfo.CurrentCulture = original; }
            Check(results[0] == results[1], "equal period replay is independent of process culture");
        }

        static void SourceConflicts()
        {
            var missing = Opening(); missing.HistoryTemplates["jianghuai.drought.v1"].Refs.Clear();
            Refuses(() => OpeningEvidence.Apply(missing), "missing source cannot become a historical input");
            var broken = Opening(); broken.HistoryTemplates["jianghuai.drought.v1"].Refs[0] = "source/does-not-exist";
            Refuses(() => OpeningEvidence.Apply(broken), "bad source reference refused");
            var place = Opening(); place.HistoryTemplates["jianghuai.drought.v1"].Text["target"] = "shuntian";
            Refuses(() => OpeningEvidence.Apply(place), "documented Jianghuai scope cannot silently become Beijing");
            var date = Opening(); date.HistoryTemplates["jianghuai.drought.v1"].Numbers["start_year"] = 1639;
            Refuses(() => OpeningEvidence.Apply(date), "historical pressure cannot leave its documented window");
            var units = Opening(); units.HistoryTemplates["jianghuai.drought.v1"].Text["unit"] = "grain";
            Refuses(() => OpeningEvidence.Apply(units), "physical bp cannot be relabeled as grain");
            var magnitude = Opening(); magnitude.HistoryTemplates["jianghuai.drought.v1"].Text["evidence_class"] = "primary";
            Refuses(() => OpeningEvidence.Apply(magnitude), "synthetic pressure is not an observed historical magnitude");
            var legacyClass = Opening(); legacyClass.HistoryTemplates["jianghuai.distress.v1"].Text["evidence_class"] = "source_structure";
            Refuses(() => OpeningEvidence.Apply(legacyClass), "nonstandard evidence class cannot bypass the seven catalogue categories");
            var altered = Opening(); altered.HistoryTemplates["jianghuai.drought.v1"].Numbers["value_bp"] = 2600;
            Refuses(() => History.Initial(altered), "post-freeze input edit refused until explicit opening rebuild");
            var valid = Opening();
            Check(valid.Evidence.Keys.Count(k => k.StartsWith("responsibility/", StringComparison.Ordinal)) == 20, "twenty stable responsibilities retain explicit coverage state");
            Check(valid.Evidence["input_gap/earthquake"].S("evidence_class") == "unverified", "unverified earthquake is not a scheduled outcome");
            var localQuake = OpeningEvidence.Query(valid, "lingnan", 1641, "history");
            Check(localQuake.Any(r => r.S("id") == "jieyang_1641_earthquake") &&
                localQuake.Single(r => r.S("kind") == "binding").S("configured_input_ids").Contains("input/jieyang.1641.infrastructure.v1"),
                "regional history query returns the actual scoped configured input and canonical source");
            Check(valid.Evidence["parameter/history_crisis/food_gap_bp"].Refs.Count == 0, "runtime-rule thresholds need no invented historical reference");
            var synthetic = Opening(); synthetic.HistoryTemplates.Clear();
            synthetic.HistoryTemplates["unit/cold"] = History.SyntheticPressure("jianghuai", "jianghuai", "freeze_water_bp", "unit/one-weather-source", 1640, 1, 1640, 3, 1000);
            OpeningEvidence.Apply(synthetic);
            var cold = History.Plan(Input(synthetic));
            Check(cold.Modifiers.Single().Channel == "freeze_water_bp" && cold.Modifiers.Single().StartMonth == 2 && cold.Modifiers.Single().EndMonth == 3, "explicit synthetic winter exposure has a finite future window");
            synthetic.HistoryTemplates["unit/double"] = History.SyntheticPressure("jianghuai", "huai_lower", "recharge_gain_bp", "unit/one-weather-source", 1640, 1, 1640, 3, 1000);
            Refuses(() => OpeningEvidence.Apply(synthetic), "same source cannot create cold plus rain damage in one overlapping window");
        }

        static void ScopedEarthquake()
        {
            var opening = Opening(); opening.HistoryTemplates.Remove("jianghuai.drought.v1");
            opening.HistoryTemplates.Remove("jianghuai.distress.v1"); opening.HistoryTemplates.Remove("beijing.1644.v1");
            OpeningEvidence.Apply(opening);
            Check(opening.Evidence["source/jieyang_1641_earthquake"].S("evidence_class") == "secondary", "quake date is a secondary reconstruction");
            Check(opening.Evidence["input_gap/earthquake"].S("status").StartsWith("scoped_input_present", StringComparison.Ordinal), "one scoped quake does not fill nationwide historical gaps");
            var before = History.Plan(Input(opening, 21)); Check(before.Modifiers.Count == 0 && before.Signals.Count == 0, "no premature earthquake or prophecy");
            var october = History.Plan(Input(opening, 22, before.State)); var m = october.Modifiers.Single();
            Check(m.StartMonth == 23 && m.EndMonth == 23 && m.Target == "lingnan" && m.Channel == "infrastructure_shock_bp", "October proposes only actual November physical exposure");
            Check(m.Value == 500 && october.Signals.Count == 0, "local synthetic share times vulnerability is not a reported magnitude or actor forecast");
            var november = History.Plan(Input(opening, 23, october.State));
            Check(november.Modifiers.Count == 0 && History.Plan(Input(opening, 23, november.State)).Modifiers.Count == 0, "one event window cannot recur at cutoff or repeated month");
            var cut = Input(opening, 22); cut.Options.Shock = false; Check(History.Plan(cut).Modifiers.Count == 0, "ordinary no-script world has no calendar earthquake");
            var bad = Opening(); bad.HistoryTemplates["jieyang.1641.infrastructure.v1"].Text["locality"] = "全岭南";
            Refuses(() => OpeningEvidence.Apply(bad), "Jieyang sample cannot stand for all Lingnan");
            bad = Opening(); bad.HistoryTemplates["jieyang.1641.infrastructure.v1"].Numbers["start_month"] = 10;
            Refuses(() => OpeningEvidence.Apply(bad), "Gregorian November alignment cannot silently shift");
        }

        static void SingleInputControl()
        {
            var input = Input(); var cut = new Record(); cut.Numbers["enabled"] = 0;
            input.Options.Parameters["history_input/jianghuai.drought.v1"] = cut;
            var r = History.Plan(input);
            Check(r.Modifiers.Count == 0 && r.Signals.Any(s => s.Topic == "historical_condition_report"), "single drought cut preserves independently observed social line");
            Check(input.Opening.Evidence.ContainsKey("input/jianghuai.drought.v1"), "disabled template remains in source directory");
            var quake = Input(month:22); quake.Options.Parameters["history_input/jieyang.1641.infrastructure.v1"] = cut;
            Check(!History.Plan(quake).Modifiers.Any(m => m.Channel == "infrastructure_shock_bp"), "earthquake cut does not remove other source templates");
            var unknown = Input(); unknown.Options.Parameters["history_input/missing"] = cut;
            Refuses(() => History.Plan(unknown), "unknown input ID refused");
            var invalid = Input(); var bad = new Record(); bad.Numbers["enabled"] = 2;
            invalid.Options.Parameters["history_input/jianghuai.drought.v1"] = bad;
            Refuses(() => History.Plan(invalid), "unknown switch value refused");
            bad.Numbers["enabled"] = 0; bad.Numbers["extra"] = 1;
            Refuses(() => History.Plan(invalid), "unknown switch field refused");
        }

        static MonthInput CrisisInput(Opening opening, int month, DomainState state = null, bool healthy = false)
        {
            var i = Input(opening, month, state); i.Options.HistoryEnabled = false; i.Options.Shock = false;
            i.Options.Parameters["history_crisis"].Numbers["monitor_enabled"] = 1;
            if (healthy)
            { i.Accounts["jianghuai"].Grain = 100; i.Environment.Row("region/jianghuai").Numbers["water_used"] = 40; i.Environment.Row("region/jianghuai").Numbers["hunger_shortfall"] = 0; }
            return i;
        }

        static void OrdinaryCrisisAndRecovery()
        {
            var opening = Opening(); opening.Regions["jianghuai"].AuthorityContacts.Add("ming");
            opening.Regions["jianghuai"].MarketContacts.Add("shuntian");
            opening.Polities.Add("ming", new PolitySpec { Id = "ming", Seat = "shuntian", Active = true });
            OpeningEvidence.Apply(opening);
            var firstInput = CrisisInput(opening, 2); string before = StateText(firstInput.State);
            var watch = History.Plan(firstInput);
            Check(watch.State.Rows["crisis/jianghuai"].S("stage") == "watch", "ordinary no-history world observes real combined water/food constraints");
            Check(StateText(firstInput.State) == before && firstInput.Accounts["jianghuai"].Grain == 10, "assessment does not write input state or balances");
            Check(watch.Modifiers.Count == 0 && watch.Regions.Count == 0 && watch.Flows.Count == 0 && watch.Jurisdictions.Count == 0, "endogenous assessment cannot manufacture loss, displacement or control");
            var notices = watch.Signals.Where(s => s.Topic == "regional_crisis_assessment").ToList();
            Check(notices.Count == 3 && notices.All(s => s.Lag > 0), "local, authority and neighbor have bounded delayed information");
            var neighbor = notices.Single(s => s.Values.S("audience") == "neighbor").Values;
            Check(!neighbor.Numbers.ContainsKey("grain") && !neighbor.Numbers.ContainsKey("hunger_shortfall") && !neighbor.Numbers.ContainsKey("water_used"), "neighbor has no private/full local balance");
            Check(neighbor.N("source_period") == 1 && neighbor.S("classification") == "runtime_derived", "observed period differs from publication and is not a historical prophecy");
            var crisis = History.Plan(CrisisInput(opening, 3, watch.State));
            Check(crisis.State.Rows["crisis/jianghuai"].S("stage") == "crisis", "several real constraints must persist");
            var persistent = History.Plan(CrisisInput(opening, 4, crisis.State));
            Check(persistent.State.Rows["crisis/jianghuai"].S("stage") == "persistent", "continued pressure has memory");
            var unknown = CrisisInput(opening, 5, persistent.State, true);
            unknown.Environment.Row("region/jianghuai").Numbers.Remove("water_used");
            unknown.Environment.Row("region/jianghuai").Numbers.Remove("hunger_shortfall");
            var unverified = History.Plan(unknown);
            Check(unverified.State.Rows["crisis/jianghuai"].S("stage") == "persistent" && !unverified.State.Rows["crisis/jianghuai"].Numbers.ContainsKey("water_gap_bp"), "missing observation cannot assert recovery or zero exposure");
            var recoveringInput = CrisisInput(opening, 5, persistent.State, true);
            var completed = new Fact { Topic = "local_recovery_completed", Subject = "jianghuai", Basis = "unit/committed-public-completion/4" };
            recoveringInput.PreviousFacts["public"] = new List<Fact> { completed };
            var recovering = History.Plan(recoveringInput);
            Check(recovering.State.Rows["crisis/jianghuai"].S("stage") == "recovering" && recovering.Signals.Any(s => s.Topic == "regional_recovery_assessment" && s.Values.Refs.Contains(completed.Basis)), "only already completed public work is traced, never treated as automatic recovery");
            var recovered = History.Plan(CrisisInput(opening, 6, recovering.State, true));
            Check(recovered.State.Rows["crisis/jianghuai"].S("stage") == "recovered", "actual sufficient resources permit delayed recovery");
            var duplicate = History.Plan(CrisisInput(opening, 6, recovered.State, true));
            Check(duplicate.Signals.Count == 0 && duplicate.Facts.Count == 0, "repeated cutoff cannot republish or settle twice");
            var cut = CrisisInput(opening, 2); cut.Options.Parameters["history_crisis"].Numbers["monitor_enabled"] = 0;
            Check(!History.Plan(cut).Signals.Any(s => s.Topic.StartsWith("regional_", StringComparison.Ordinal)), "cutting assessment leaves facts alone and removes only that signal line");
            var healthy = History.Plan(CrisisInput(opening, 2, healthy: true));
            Check(healthy.State.Rows["crisis/jianghuai"].S("stage") == "stable" && healthy.Signals.Count == 0, "unrelated healthy conditions do not become a scripted crisis");
        }

#if !HISTORY_STANDALONE || HISTORY_WORLD
        static void AggregateWorld()
        {
            bool crossRegionDifference = false;
            foreach (long seed in new long[] { 0, 1, 29 })
            foreach (string profile in new[] { "standard", "jianghuai_limited_water", "jianghuai_shallow_storage" })
            {
                var cutOptions = new WorldOptions { Seed = seed, Profile = profile, Shock = true };
                var cutDrought = new Record(); cutDrought.Numbers["enabled"] = 0;
                cutOptions.Parameters["history_input/jianghuai.drought.v1"] = cutDrought;
                var off = Game.Open(cutOptions);
                var on = Game.Open(new WorldOptions { Seed = seed, Profile = profile, Shock = true });
                off.AdvanceTo(390); on.AdvanceTo(390);
                var a = off.State; var b = on.State;
                long offProduction = a.Accounts["jianghuai"].Produced, onProduction = b.Accounts["jianghuai"].Produced;
                foreach (var holder in new[] { a, b })
                {
                    var basinRows = holder.Domains["environment"].Rows.Where(p => p.Key.StartsWith("water_basin/", StringComparison.Ordinal) && p.Key.EndsWith("/huai_lower", StringComparison.Ordinal)).ToList();
                    var soilRows = holder.Domains["environment"].Rows.Where(p => p.Key.StartsWith("water_soil/", StringComparison.Ordinal) && p.Key.EndsWith("/jianghuai", StringComparison.Ordinal)).ToList();
                    Check(basinRows.Count == 13 && soilRows.Count == 13 && basinRows.All(p => p.Value.Numbers.ContainsKey("recharge") && p.Value.Numbers.ContainsKey("recharge_foregone")) &&
                        soilRows.All(p => p.Value.Numbers.ContainsKey("crop_use")), "all thirteen physical ledger periods have actual quantities, never missing-as-zero");
                }
                long offRecharge = a.Domains["environment"].Rows.Where(p => p.Key.StartsWith("water_basin/", StringComparison.Ordinal) && p.Key.EndsWith("/huai_lower", StringComparison.Ordinal)).Sum(p => p.Value.N("recharge"));
                long onRecharge = b.Domains["environment"].Rows.Where(p => p.Key.StartsWith("water_basin/", StringComparison.Ordinal) && p.Key.EndsWith("/huai_lower", StringComparison.Ordinal)).Sum(p => p.Value.N("recharge"));
                long foregone = b.Domains["environment"].Rows.Where(p => p.Key.StartsWith("water_basin/", StringComparison.Ordinal) && p.Key.EndsWith("/huai_lower", StringComparison.Ordinal)).Sum(p => p.Value.N("recharge_foregone"));
                long offCropUse = a.Domains["environment"].Rows.Where(p => p.Key.StartsWith("water_soil/", StringComparison.Ordinal) && p.Key.EndsWith("/jianghuai", StringComparison.Ordinal)).Sum(p => p.Value.N("crop_use"));
                long onCropUse = b.Domains["environment"].Rows.Where(p => p.Key.StartsWith("water_soil/", StringComparison.Ordinal) && p.Key.EndsWith("/jianghuai", StringComparison.Ordinal)).Sum(p => p.Value.N("crop_use"));
                Check(offRecharge > onRecharge && foregone == offRecharge - onRecharge, "single drought input genuinely removes new basin recharge; no direct soil or grain deduction");
                if (profile == "jianghuai_shallow_storage")
                    Check(offCropUse > onCropUse && offProduction > onProduction, "explicit shallow-storage boundary transmits finite recharge loss through real crop water use to harvest");
                else Check(offProduction == onProduction, "standard and original release-limited profiles retain their observed harvest buffering");
                Console.WriteLine("HistoryWorld water seed=" + seed + " profile=" + profile + " recharge=" + offRecharge + "/" + onRecharge +
                    " foregone=" + foregone + " crop_use=" + offCropUse + "/" + onCropUse);
                foreach (var row in b.Domains["environment"].Rows.Where(p => p.Key.StartsWith("water/", StringComparison.Ordinal)))
                {
                    var n = row.Value;
                    Check(new[] { "opening_water", "recharge", "closing_water", "evaporation", "pressure_loss", "processing_use", "crop_use", "spill" }
                        .All(n.Numbers.ContainsKey), "water ledger values are present, not missing-as-zero");
                    long exits = n.N("evaporation") + n.N("pressure_loss") + n.N("crop_use") + n.N("spill");
                    foreach (string exit in new[] { "processing_use", "structural_water_loss" })
                        if (n.Numbers.TryGetValue(exit, out var actual))
                        { Check(actual >= 0, "physical water exit cannot be negative"); exits = checked(exits + actual); }
                    Check(n.N("opening_water") + n.N("recharge") == n.N("closing_water") + exits,
                        "actual water ledger includes crop, processing, physical loss and spill");
                }
                var settled = a.FlowPools.Values.FirstOrDefault(f => f.Kind == "trade" && f.Status == "settled" && f.Grain > 0);
                Check(settled != null, "autonomous actual aggregate trade occurs without named execution");
                Check(settled.Origin != settled.Destination && settled.DueMonth > settled.StartMonth &&
                    settled.SettledMonth >= settled.DueMonth && a.Batches[settled.StartMonth].PostedFlows.Contains(settled.Id) &&
                    a.Batches[settled.SettledMonth].SettledFlows.Contains(settled.Id), "trade has real posted and settled batch references");
                var payment = a.FlowPools.Values.SingleOrDefault(f => f.Kind == "payment" && f.Basis == settled.Id);
                Check(payment != null && payment.Status == "settled" && payment.Origin == settled.Destination &&
                    payment.Destination == settled.Origin && payment.Silver == settled.Silver && payment.UnderlyingGrain == settled.Grain,
                    "actual exchange has a later reciprocal settled cash pool");
                if (seed == 0 && profile == "jianghuai_limited_water")
                    Console.WriteLine("HistoryWorld actual trade=" + settled.Id + " grain=" + settled.Grain + " silver=" + settled.Silver +
                        " periods=" + settled.StartMonth + "/" + settled.DueMonth + "/" + settled.SettledMonth +
                        " cash_periods=" + payment.StartMonth + "/" + payment.DueMonth + "/" + payment.SettledMonth);
                if (profile == "jianghuai_shallow_storage")
                {
                    var changed = a.FlowPools.Values.Where(f => f.Kind == "trade" && f.Origin == "jianghuai" && f.Status == "settled")
                        .FirstOrDefault(f => f.Grain > b.FlowPools.Values.Where(g => g.Kind == f.Kind && g.Origin == f.Origin &&
                            g.Destination == f.Destination && g.StartMonth == f.StartMonth && g.Status == "settled").Sum(g => g.Grain));
                    if (changed != null)
                    {
                        crossRegionDifference = true;
                        Check(changed.SettledMonth >= changed.DueMonth && changed.DueMonth > changed.StartMonth,
                            "actual aggregate exchange has departure, due and settled periods");
                        Console.WriteLine("HistoryWorld flow seed=" + seed + " " + changed.Origin + "->" + changed.Destination +
                            " grain=" + changed.Grain + " periods=" + changed.StartMonth + "/" + changed.DueMonth + "/" + changed.SettledMonth);
                    }
                }
                Console.WriteLine("HistoryWorld seed=" + seed + " profile=" + profile + " off/on production=" + offProduction + "/" + onProduction);
            }
            // Capacity, existing commitments and buffers may absorb the entire
            // production difference. Do not require a downstream crisis or
            // manufacture a changed shipment to make the comparison pass.
            Console.WriteLine("HistoryWorld changed settled Jianghuai export observed=" + crossRegionDifference);
            var options = new WorldOptions { Profile = "jianghuai_limited_water", Shock = true };
            var whole = Game.Open(options); whole.AdvanceTo(390);
            var resumed = Game.Open(options); resumed.AdvanceTo(181);
            resumed = Game.Restore(resumed.Save()); resumed.AdvanceTo(390);
            Check(whole.StateHash() == resumed.StateHash(), "history + actual aggregate pools survive intermediate restore");

            var observer = Game.Open(options); Observation sample = null;
            for (int month = 1; month <= 12 && sample == null; month++)
            {
                observer.AdvanceTo(month * 30);
                sample = observer.State.SignalPools.Values.FirstOrDefault(s => s.Topic == "regional_crisis_assessment" && s.Status == "pending");
            }
            Check(sample != null && sample.DueMonth > sample.SourceMonth, "real delayed condition-statistic pool exists");
            Check(!observer.View(sample.Recipient).Any(s => s.Id == sample.Id), "not known before due");
            observer.AdvanceTo(sample.DueMonth * 30);
            Check(observer.View(sample.Recipient).Any(s => s.Id == sample.Id && s.ReceivedMonth == sample.DueMonth), "known only after real due cutoff");
            Console.WriteLine("HistoryWorld knowledge " + sample.Id + " periods=" + sample.SourceMonth + "/" + sample.DueMonth);

            var old = Game.Open(new WorldOptions { StartYear = 1640 }); old.AdvanceTo(1440);
            string before = old.State.Jurisdictions["shuntian"].Controller;
            old.AdvanceTo(1470);
            var oldAudit = old.State.Domains["history"].Rows["evaluation/beijing.1644.v1"];
            Check(oldAudit.S("disposition") != "baseline" && oldAudit.S("actual_controller") == before,
                "old save compares its own actual prior control rather than late-opening content");
            var late = Game.Open(new WorldOptions { StartYear = 1644 });
            Check(late.State.Domains["history"].Rows["evaluation/beijing.1644.v1"].S("disposition") == "baseline", "late opening has its own established baseline");
            late.AdvanceTo(30);
            Check(!late.State.SignalPools.Values.Any(s => s.Topic == "historical_comparison_report"), "late opening is not fabricated into a runtime transfer");
        }
#endif

        public static void Run()
        {
            PressureAndSources(); IdempotenceAndWindows(); SameSourceAndNegativeInputs();
            ConditionsAndKnowledge(); ComparisonAndLateOpening(); ReplayAndCulture();
            SourceConflicts(); ScopedEarthquake(); SingleInputControl(); OrdinaryCrisisAndRecovery();
            Console.WriteLine("HistoryChecks: 10 groups passed");
#if !HISTORY_STANDALONE || HISTORY_WORLD
            AggregateWorld();
            Console.WriteLine("HistoryChecks: aggregate-world group passed");
#endif
        }

#if HISTORY_STANDALONE
        public static int Main() { Run(); return 0; }
#endif
    }
}
