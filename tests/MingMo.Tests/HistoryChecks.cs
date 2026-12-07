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
            opening.Regions.Add("jianghuai", new RegionSpec { Id = "jianghuai", GrowingMonths = new List<int> { 3, 4, 5, 6, 7, 8, 9 } });
            opening.Regions.Add("shuntian", new RegionSpec { Id = "shuntian", Controller = "ming" });
            return opening;
        }

        static MonthInput Input(Opening opening = null, int month = 1, DomainState state = null)
        {
            opening = opening ?? Opening();
            int offset = opening.StartMonth - 1 + month - 1;
            var input = new MonthInput { Opening = opening, State = state ?? History.Initial(opening),
                Month = month, Day = month * 30, Year = opening.StartYear + offset / 12, MonthOfYear = offset % 12 + 1,
                Options = new WorldOptions { Shock = true, HistoryEnabled = true } };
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
            Check(modifier.Target == "jianghuai" && modifier.Channel == "water_loss_bp" && modifier.Value == 2500, "only synthetic water loss proposed");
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
            Check(History.Plan(Input(opening)).Modifiers.Count == 1, "equivalent same source is not stacked");
            opening.HistoryTemplates["alias"].Numbers["value_bp"] = 3000;
            Refuses(() => History.Plan(Input(opening)), "conflicting equivalent source refused");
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

#if !HISTORY_STANDALONE || HISTORY_WORLD
        static void AggregateWorld()
        {
            bool crossRegionDifference = false;
            foreach (long seed in new long[] { 0, 1, 29 })
            foreach (string profile in new[] { "standard", "jianghuai_limited_water" })
            {
                var off = Game.Open(new WorldOptions { Seed = seed, Profile = profile, Shock = false });
                var on = Game.Open(new WorldOptions { Seed = seed, Profile = profile, Shock = true });
                off.AdvanceTo(390); on.AdvanceTo(390);
                var a = off.State; var b = on.State;
                long offProduction = a.Accounts["jianghuai"].Produced, onProduction = b.Accounts["jianghuai"].Produced;
                Check(profile == "standard" ? offProduction == onProduction : offProduction > onProduction,
                    "standard buffering / limited-water real yield contrast");
                foreach (var row in b.Domains["environment"].Rows.Where(p => p.Key.StartsWith("water/", StringComparison.Ordinal)))
                {
                    var n = row.Value;
                    Check(new[] { "opening_water", "recharge", "closing_water", "evaporation", "pressure_loss", "crop_use", "spill" }
                        .All(n.Numbers.ContainsKey), "water ledger values are present, not missing-as-zero");
                    Check(n.N("opening_water") + n.N("recharge") == n.N("closing_water") + n.N("evaporation") +
                        n.N("pressure_loss") + n.N("crop_use") + n.N("spill"), "actual water ledger equation");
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
                if (profile == "jianghuai_limited_water")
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
                sample = observer.State.SignalPools.Values.FirstOrDefault(s => s.Topic == "historical_condition_report" && s.Status == "pending");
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
            Console.WriteLine("HistoryChecks: 6 groups passed");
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
