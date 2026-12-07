using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MingMo.Core
{
    // Pure proposals. The World owns water settlement, custody, control and the
    // delayed aggregate observation pool. No Unity, native plugin or Python.
    public static class History
    {
        public const string Version = "history/1";
        const string Climate = "https://cp.copernicus.org/articles/20/2287/2024/";
        const string Beijing = "https://www.dpm.org.cn/research_talk/252316.html";

        public static SortedDictionary<string, Record> DefaultTemplates()
        {
            var templates = new SortedDictionary<string, Record>(StringComparer.Ordinal);
            var drought = Template("external_pressure", "jianghuai", 1640, 1641, Climate,
                "chen2024.chongzhen_drought", "Jianghuai regional exposure, 1640–1641",
                "No fixed county/month loss percentage is supported.");
            drought.Text["classification"] = "synthetic_magnitude";
            drought.Text["effect_group"] = "chen2024.jianghuai_drought";
            drought.Text["channel"] = "water_loss_bp";
            drought.Numbers["value_bp"] = 2500;
            templates.Add("jianghuai.drought.v1", drought);
            var distress = Template("conditional_social", "jianghuai", 1640, 1641, Climate,
                "chen2024.chongzhen_drought", "Inspect actual local water and food conditions",
                "No automatic famine, migration or political collapse.");
            templates.Add("jianghuai.distress.v1", distress);
            var comparison = Template("comparison", "shuntian", 1644, 1644, Beijing,
                "palace_museum.beijing1644", "Historical Beijing outcome comparison only",
                "No date-based control, succession or universal recognition.");
            comparison.Text["reference_calendar"] = "ming_lunisolar";
            comparison.Text["window_classification"] = "synthetic_coarse_model_month_inspection";
            comparison.Text["original_controller"] = "ming";
            comparison.Text["historical_successor"] = "northwest";
            comparison.Numbers["reference_year"] = 1644;
            comparison.Numbers["reference_month"] = 3;
            comparison.Numbers["reference_day"] = 19;
            templates.Add("beijing.1644.v1", comparison);
            return templates;
        }

        static Record Template(string mode, string region, int first, int final, string url,
            string source, string scope, string unsupported)
        {
            var r = new Record();
            r.Text["mode"] = mode; r.Text["target"] = region;
            r.Text["recipient"] = "polity:ming"; r.Text["source_url"] = url;
            r.Text["source_scope"] = scope; r.Text["does_not_support"] = unsupported;
            r.Text["classification"] = "historical_window_conditional_rule";
            r.Text["lag_classification"] = "synthetic_aggregate_months";
            r.Numbers["start_year"] = first; r.Numbers["start_month"] = 1;
            r.Numbers["end_year"] = final; r.Numbers["end_month"] = 12;
            r.Numbers["lag_months"] = 1; r.Refs.Add(source);
            return r;
        }

        static Record Copy(Record source)
        {
            var r = new Record();
            foreach (var p in source.Numbers) r.Numbers.Add(p.Key, p.Value);
            foreach (var p in source.Text) r.Text.Add(p.Key, p.Value);
            r.Refs.AddRange(source.Refs); return r;
        }

        static DomainState Copy(DomainState source)
        {
            var s = new DomainState();
            foreach (var p in source.Rows) s.Rows.Add(p.Key, Copy(p.Value));
            return s;
        }

        static long Required(Record r, string name, long minimum, long maximum = long.MaxValue)
        {
            if (!r.Numbers.TryGetValue(name, out var n) || n < minimum || n > maximum)
                throw new ArgumentException("Missing or invalid history number: " + name);
            return n;
        }

        static string RequiredText(Record r, string name)
        {
            if (!r.Text.TryGetValue(name, out var value) || String.IsNullOrEmpty(value))
                throw new ArgumentException("Missing history text: " + name);
            return value;
        }

        static long Serial(int year, int month) { return checked((long)year * 12 + month - 1); }
        static long Boundary(Record t, string prefix)
        {
            return Serial(checked((int)Required(t, prefix + "_year", 1, int.MaxValue)),
                (int)Required(t, prefix + "_month", 1, 12));
        }

        static void Validate(Opening o)
        {
            if (o == null || o.StartYear < 1 || o.StartMonth < 1 || o.StartMonth > 12)
                throw new ArgumentException("Invalid historical opening calendar.");
            foreach (var p in o.HistoryTemplates)
            {
                var t = p.Value;
                if (String.IsNullOrEmpty(p.Key) || t == null) throw new ArgumentException("Invalid history template.");
                string mode = RequiredText(t, "mode"); RequiredText(t, "target");
                RequiredText(t, "source_url"); RequiredText(t, "source_scope");
                RequiredText(t, "does_not_support"); RequiredText(t, "classification");
                if (t.Refs.Count == 0 || t.Refs.Any(String.IsNullOrEmpty)) throw new ArgumentException("History source required.");
                if (Boundary(t, "start") > Boundary(t, "end")) throw new ArgumentException("Reversed history window.");
                if (mode == "external_pressure")
                {
                    if (RequiredText(t, "channel") != "water_loss_bp" || t.S("classification") != "synthetic_magnitude")
                        throw new ArgumentException("History may only propose an explicitly synthetic water-loss magnitude.");
                    Required(t, "value_bp", 0, 10000); RequiredText(t, "effect_group");
                }
                else if (mode == "conditional_social" || mode == "comparison")
                {
                    RequiredText(t, "recipient"); Required(t, "lag_months", 1, int.MaxValue);
                    if (mode == "comparison")
                    { RequiredText(t, "original_controller"); RequiredText(t, "historical_successor"); RequiredText(t, "reference_calendar"); }
                }
                else throw new ArgumentException("Unknown historical mode.");
            }
        }

        public static DomainState Initial(Opening opening)
        {
            Validate(opening);
            var state = new DomainState(); var meta = state.Row("meta");
            meta.Text["version"] = Version; meta.Numbers["last_month"] = 0;
            meta.Numbers["opening_year"] = opening.StartYear; meta.Numbers["opening_month"] = opening.StartMonth;
            foreach (var p in opening.HistoryTemplates)
            {
                var t = p.Value;
                if (t.S("mode") != "comparison" || Serial(opening.StartYear, opening.StartMonth) < Boundary(t, "end")) continue;
                var row = state.Row("evaluation/" + p.Key);
                row.Text["status"] = "observed"; row.Text["reason"] = "opening_baseline_not_runtime_event";
                row.Text["disposition"] = "baseline"; row.Text["comparison_result"] = "opening_baseline";
                if (opening.Regions.TryGetValue(t.S("target"), out var region)) row.Text["actual_controller"] = region.Controller;
                row.Refs.AddRange(t.Refs);
            }
            return state;
        }

        static Record Audit(DomainPlan plan, string key, string template, Record t, MonthInput input,
            string status, string reason)
        {
            var row = new Record(); row.Text["template_id"] = template;
            row.Text["region"] = t.S("target"); row.Text["mode"] = t.S("mode");
            row.Text["status"] = status; row.Text["reason"] = reason;
            row.Numbers["month"] = input.Month; row.Numbers["year"] = input.Year;
            row.Numbers["calendar_month"] = input.MonthOfYear; row.Refs.AddRange(t.Refs);
            plan.State.Rows["evaluation/" + key] = row;
            var fact = new Fact { Topic = "historical_evaluation", Subject = t.S("target"), Basis = key };
            fact.Text = row.Text; fact.Numbers = row.Numbers; fact.Refs = row.Refs;
            plan.Facts.Add(fact); return row;
        }

        public static DomainPlan Plan(MonthInput input)
        {
            if (input == null) throw new ArgumentNullException(nameof(input));
            Validate(input.Opening);
            if (input.Month < 1 || input.Day < 0 || input.Seed < 0 || input.Year < 1 || input.MonthOfYear < 1 || input.MonthOfYear > 12)
                throw new ArgumentException("Invalid history period.");
            if (!input.State.Rows.TryGetValue("meta", out var meta) || meta.S("version") != Version)
                throw new ArgumentException("Unsupported historical state.");
            long last = Required(meta, "last_month", 0);
            if (input.Month < last) throw new ArgumentException("History cannot rewind.");
            var plan = new DomainPlan { State = Copy(input.State) };
            if (input.Month == last) return plan;
            long opening = Serial((int)Required(meta, "opening_year", 1, int.MaxValue), (int)Required(meta, "opening_month", 1, 12));
            long now = Serial(input.Year, input.MonthOfYear);
            if (now - opening + 1 != input.Month || opening != Serial(input.Opening.StartYear, input.Opening.StartMonth))
                throw new ArgumentException("History calendar differs from this save's opening.");
            foreach (var p in input.Opening.HistoryTemplates)
            {
                string id = p.Key; var t = p.Value; string target = t.S("target"), mode = t.S("mode");
                if (now < Boundary(t, "start")) continue;
                if (!input.Opening.Regions.TryGetValue(target, out var cfg))
                { if (!plan.State.Rows.ContainsKey("evaluation/" + id)) Audit(plan, id, id, t, input, "diverged", "region_not_in_content"); continue; }
                if (mode == "external_pressure") Pressure(plan, input, p.Key, t, cfg, opening, now);
                else if (mode == "conditional_social") Condition(plan, input, p.Key, t, now);
                else Compare(plan, input, p.Key, t, now);
            }
            plan.State.Row("meta").Numbers["last_month"] = input.Month;
            return plan;
        }

        static void Pressure(DomainPlan plan, MonthInput input, string id, Record t, RegionSpec cfg, long opening, long now)
        {
            if (now > Boundary(t, "end")) return;
            if (!input.Options.HistoryEnabled || !input.Options.Shock)
            { Audit(plan, id + "/" + input.Year, id, t, input, "observed", "external_pressure_disabled"); return; }
            var months = cfg.GrowingMonths.OrderBy(m => m).ToList();
            if (months.Count == 0 || months.Distinct().Count() != months.Count || months.Any(m => m < 1 || m > 12))
                throw new ArgumentException("Explicit local growing months required.");
            var groups = new List<List<int>>();
            foreach (int m in months)
            { if (groups.Count == 0 || m != groups.Last().Last() + 1) groups.Add(new List<int>()); groups.Last().Add(m); }
            foreach (var group in groups)
            {
                string key = "pressure/" + t.S("effect_group") + "/" + t.S("target") + "/" + input.Year.ToString(CultureInfo.InvariantCulture) + "/" + group.First() + "-" + group.Last();
                if (plan.State.Rows.TryGetValue("evaluation/" + key, out var previous))
                { if (previous.N("value_bp") != t.N("value_bp")) throw new ArgumentException("Conflicting same-source pressure."); continue; }
                var remaining = group.Where(m => m > input.MonthOfYear && Serial(input.Year, m) >= Boundary(t, "start") && Serial(input.Year, m) <= Boundary(t, "end")).ToList();
                if (remaining.Count == 0) continue;
                var modifier = new Modifier { Key = key, Target = t.S("target"), Channel = "water_loss_bp", Source = key,
                    Value = t.N("value_bp"), StartMonth = checked((int)(Serial(input.Year, remaining.First()) - opening + 1)),
                    EndMonth = checked((int)(Serial(input.Year, remaining.Last()) - opening + 1)) };
                plan.Modifiers.Add(modifier);
                var row = Audit(plan, key, id, t, input, "applied", "finite_future_crop_exposure");
                row.Text["magnitude_classification"] = "synthetic"; row.Numbers["value_bp"] = modifier.Value;
                row.Numbers["start_month"] = modifier.StartMonth; row.Numbers["end_month"] = modifier.EndMonth;
            }
        }

        static void Evidence(Record values, Record source, string field)
        {
            if (source != null && source.Numbers.TryGetValue(field, out var number) && number >= 0)
                values.Numbers[field] = number;
            else values.Text[field + "_status"] = "unverified";
        }

        static void Condition(DomainPlan plan, MonthInput input, string id, Record t, long now)
        {
            if (!input.Options.HistoryEnabled || now > Boundary(t, "end")) return;
            input.Environment.Rows.TryGetValue("region/" + t.S("target"), out var observed);
            if (observed != null && observed.Numbers.TryGetValue("last_month", out var sourceMonth) && sourceMonth > input.Month)
                throw new ArgumentException("Future historical observation.");
            var values = new Record();
            foreach (string name in new[] { "water_need", "water_used", "production", "hunger_shortfall", "last_month" }) Evidence(values, observed, name);
            if (input.Accounts.TryGetValue(t.S("target"), out var account))
            { values.Numbers["people"] = account.People; values.Numbers["grain"] = account.Grain; values.Numbers["need"] = account.Need; }
            else foreach (string field in new[] { "people", "grain", "need" }) values.Text[field + "_status"] = "unverified";
            bool known = new[] { "water_need", "water_used", "hunger_shortfall" }.All(values.Numbers.ContainsKey);
            bool pressure = known && values.N("water_used") < values.N("water_need"), distress = known && values.N("hunger_shortfall") > 0;
            string signature = String.Join(";", values.Numbers.Select(p => p.Key + "=" + p.Value.ToString(CultureInfo.InvariantCulture))) + "|" + String.Join(";", values.Text.Select(p => p.Key + "=" + p.Value));
            string signatureKey = "signature/" + id;
            if (plan.State.Rows.TryGetValue(signatureKey, out var old) && old.S("value") == signature) return;
            plan.State.Row(signatureKey).Text["value"] = signature;
            string reason = !known ? "observations_unavailable" : distress ? "actual_civil_supply_need" : pressure ? "water_pressure_buffered" : "no_current_distress";
            string key = id + "/" + input.Month.ToString(CultureInfo.InvariantCulture);
            var audit = Audit(plan, key, id, t, input, known ? "observed" : "deferred", reason);
            foreach (var n in values.Numbers) audit.Numbers["observed_" + n.Key] = n.Value;
            foreach (var s in values.Text) audit.Text["observed_" + s.Key] = s.Value;
            if (!known || (!pressure && !distress)) return;
            values.Text["proposal"] = distress ? "civil_supply_review" : "monitor_water_supply";
            values.Text["reason"] = reason; values.Text["historical_causation_claimed"] = "false";
            Signal(plan, input, id, t, key, "historical_condition_report", values);
        }

        static void Signal(DomainPlan plan, MonthInput input, string id, Record t, string key, string topic, Record values)
        {
            values.Text["observation_key"] = key; values.Text["template_id"] = id;
            values.Text["region"] = t.S("target"); values.Text["status"] = "observed";
            values.Numbers["as_of"] = input.Day; values.Numbers["source_month"] = input.Month;
            values.Refs.AddRange(t.Refs);
            plan.Signals.Add(new Signal { Sender = "region:" + t.S("target"), Recipient = t.S("recipient"),
                Topic = topic, Lag = checked((int)t.N("lag_months")), Values = values });
        }

        static void Compare(DomainPlan plan, MonthInput input, string id, Record t, long now)
        {
            if (plan.State.Rows.TryGetValue("evaluation/" + id, out var old) &&
                (old.S("disposition") == "baseline" || old.S("status") == "observed" || old.S("status") == "diverged")) return;
            input.Jurisdictions.TryGetValue(t.S("target"), out var jurisdiction);
            string controller = jurisdiction == null ? "" : jurisdiction.Controller ?? "";
            bool changed = controller.Length > 0 && controller != t.S("original_controller");
            string status = changed ? "observed" : now >= Boundary(t, "end") ? "diverged" : "deferred";
            if (old != null && old.S("status") == status && old.S("actual_controller") == controller) return;
            var row = Audit(plan, id, id, t, input, status, changed ? "actual_control_changed_independently" :
                now >= Boundary(t, "end") ? "window_closed_without_observed_transfer" : "actual_transfer_not_observed");
            row.Text["actual_controller"] = controller; row.Text["disposition"] = "comparison_only";
            row.Text["historical_successor"] = t.S("historical_successor");
            row.Text["actual_change_date_status"] = "unverified";
            row.Text["comparison_result"] = changed ? controller == t.S("historical_successor") ? "same_successor_observed" : "different_successor_observed" :
                controller.Length == 0 ? "unknown_actual_controller" : now >= Boundary(t, "end") ? "diverged" : "pending_independent_transfer";
            if (!changed) return;
            // Never give an actor a future reference date, expected successor or
            // missing historical prerequisites. Those belong only to the audit.
            var values = new Record(); values.Text["actual_controller"] = controller;
            values.Text["reason"] = "local_actual_control_observed";
            values.Text["control_change_proposed"] = "false"; values.Text["legal_succession_proposed"] = "false";
            Signal(plan, input, id, t, id + "/" + input.Month, "historical_comparison_report", values);
        }
    }
}
