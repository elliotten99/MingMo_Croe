using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MingMo.Core
{
    // Endogenous public assessments of committed local conditions. This module
    // owns no people, balances, mortality, migration, control or recovery work.
    public static class HistoryCrisis
    {
        public const string Version = "history-crisis/1";
        const string Prefix = "history_crisis/";

        public static Record DefaultPolicy()
        {
            var r = new Record();
            r.Text["evidence_class"] = "model_parameter"; r.Text["version"] = Version;
            r.Text["calibration"] = "synthetic_thresholds_not_historical_measurements";
            r.Numbers["monitor_enabled"] = 1; r.Numbers["water_gap_bp"] = 1500;
            r.Numbers["food_gap_bp"] = 1000; r.Numbers["migration_out_bp"] = 100;
            r.Numbers["persistent_periods"] = 2; r.Numbers["recovery_periods"] = 2;
            r.Numbers["publish_every_periods"] = 2; r.Numbers["lag_months"] = 1;
            return r;
        }

        public static void Configure(Opening opening)
        {
            foreach (var p in DefaultPolicy().Numbers)
                if (!opening.Metadata.Numbers.ContainsKey(Prefix + p.Key)) opening.Metadata.Numbers[Prefix + p.Key] = p.Value;
            opening.Metadata.Text[Prefix + "version"] = Version;
            opening.Metadata.Text[Prefix + "classification"] = "model_parameter;runtime_assessments_are_runtime_derived";
            Policy(opening, null);
        }

        static Record Policy(Opening opening, WorldOptions options)
        {
            var result = DefaultPolicy();
            foreach (string key in result.Numbers.Keys.ToArray())
                if (opening.Metadata.Numbers.TryGetValue(Prefix + key, out var value)) result.Numbers[key] = value;
            if (options != null && options.Parameters.TryGetValue("history_crisis", out var selected))
            {
                foreach (var p in selected.Numbers)
                {
                    if (!result.Numbers.ContainsKey(p.Key)) throw new ArgumentException("Unknown crisis parameter: " + p.Key);
                    result.Numbers[p.Key] = p.Value;
                }
            }
            foreach (var p in result.Numbers)
            {
                long maximum = p.Key == "monitor_enabled" ? 1 : p.Key.EndsWith("_bp", StringComparison.Ordinal) ? 10000 : 24;
                if (p.Value < (p.Key == "monitor_enabled" ? 0 : 1) || p.Value > maximum) throw new ArgumentException("Invalid crisis parameter: " + p.Key);
            }
            return result;
        }

        public static bool Enabled(MonthInput input)
        { return Policy(input.Opening, input.Options).N("monitor_enabled") == 1; }

        public static void Initial(Opening opening, DomainState state)
        {
            foreach (string region in opening.Regions.Keys)
            {
                var r = state.Row("crisis/" + region);
                r.Text["stage"] = "unobserved"; r.Text["version"] = Version;
                r.Text["evidence_class"] = "runtime_derived";
                r.Numbers["last_source_period"] = 0; r.Numbers["last_migration_in"] = 0; r.Numbers["last_migration_out"] = 0;
                r.Numbers["pressure_periods"] = 0; r.Numbers["healthy_periods"] = 0; r.Numbers["episode"] = 0;
            }
        }

        static bool Number(Record r, string key, out long value)
        { value = 0; return r != null && r.Numbers.TryGetValue(key, out value) && value >= 0; }
        static long Gap(long shortfall, long need)
        { return need > 0 ? Math.Min(10000, checked(shortfall * 10000) / need) : 0; }

        public static void Plan(MonthInput input, DomainPlan plan)
        {
            var policy = Policy(input.Opening, input.Options);
            // --no-history disables calendar inputs, not this ordinary-world
            // feedback. The dedicated switch supports a real cut-signal control.
            if (policy.N("monitor_enabled") == 0) return;
            foreach (var pair in input.Opening.Regions)
            {
                string id = pair.Key;
                if (!input.Accounts.TryGetValue(id, out var account)) continue;
                input.Environment.Rows.TryGetValue("region/" + id, out var nature);
                if (!Number(nature, "last_month", out var period) || period <= 0) continue;
                if (period >= input.Month) throw new ArgumentException("Crisis assessment requires a committed prior natural period.");
                var row = plan.State.Row("crisis/" + id);
                if (row.S("version") != Version) throw new ArgumentException("Unsupported crisis state.");
                if (period < row.N("last_source_period")) throw new ArgumentException("Crisis observations cannot rewind.");
                if (period == row.N("last_source_period")) continue;
                if (account.MigrationIn < row.N("last_migration_in") || account.MigrationOut < row.N("last_migration_out"))
                    throw new ArgumentException("Crisis migration counters cannot rewind.");
                long incoming = account.MigrationIn - row.N("last_migration_in"), outgoing = account.MigrationOut - row.N("last_migration_out");
                bool waterKnown = Number(nature, "water_need", out var waterNeed) && Number(nature, "water_used", out _);
                long waterUsed = waterKnown ? nature.N("water_used") : 0;
                bool foodKnown = Number(nature, "hunger_shortfall", out var hunger);
                long waterGap = waterKnown ? Gap(Math.Max(0, waterNeed - waterUsed), waterNeed) : 0;
                long foodGap = foodKnown ? Gap(hunger, account.Need) : 0;
                bool water = waterKnown && waterGap >= policy.N("water_gap_bp");
                bool food = foodKnown && foodGap >= policy.N("food_gap_bp");
                bool buffer = account.Need > 0 && account.Grain < account.Need;
                bool displacement = outgoing > incoming && Gap(outgoing - incoming, Math.Max(1, account.People)) >= policy.N("migration_out_bp");
                bool institution = account.PublicBacklog > 0 && account.QualifiedServiceWorkers == 0 && account.People > 0;
                int constraints = (water ? 1 : 0) + (food ? 1 : 0) + (buffer ? 1 : 0) + (displacement ? 1 : 0) + (institution ? 1 : 0);
                bool pressure = constraints >= 2;
                string before = row.S("stage", "unobserved");
                long stressed = pressure ? row.N("pressure_periods") + 1 : 0;
                bool canRecover = waterKnown && foodKnown && !food && !buffer && !displacement && !institution;
                long healthy = canRecover ? row.N("healthy_periods") + 1 : 0;
                string stage;
                if (pressure && stressed >= policy.N("persistent_periods")) stage = before == "crisis" || before == "persistent" ? "persistent" : "crisis";
                else if (before == "crisis" || before == "persistent" || before == "recovering")
                    stage = canRecover ? healthy >= policy.N("recovery_periods") ? "recovered" : "recovering" : "persistent";
                else if (constraints > 0) stage = "watch";
                else if (before == "watch") stage = healthy >= policy.N("recovery_periods") ? "recovered" : "recovering";
                else stage = "stable";
                if ((before == "stable" || before == "unobserved" || before == "recovered") && stage == "watch") row.Numbers["episode"] = row.N("episode") + 1;
                row.Text["stage"] = stage; row.Numbers["pressure_periods"] = stressed; row.Numbers["healthy_periods"] = healthy;
                row.Numbers["last_source_period"] = period; row.Numbers["last_migration_in"] = account.MigrationIn; row.Numbers["last_migration_out"] = account.MigrationOut;
                row.Numbers["constraint_count"] = constraints;
                if (foodKnown) row.Numbers["food_gap_bp"] = foodGap; else row.Numbers.Remove("food_gap_bp");
                if (waterKnown) row.Numbers["water_gap_bp"] = waterGap; else row.Numbers.Remove("water_gap_bp");
                row.Numbers["observed_migration_in"] = incoming; row.Numbers["observed_migration_out"] = outgoing;
                row.Text["food_observation_status"] = foodKnown ? "known" : "unknown";
                row.Text["water_observation_status"] = waterKnown ? "known" : "unknown";
                row.Text["rule"] = Version; row.Text["evidence_class"] = "runtime_derived";
                var values = new Record(); values.Text["region"] = id; values.Text["stage"] = stage;
                values.Text["classification"] = "runtime_derived"; values.Text["rule"] = Version;
                values.Text["water_observation_status"] = waterKnown ? "known" : "unknown";
                values.Text["food_observation_status"] = foodKnown ? "known" : "unknown";
                values.Numbers["source_period"] = period; values.Numbers["publication_period"] = input.Month;
                values.Numbers["as_of"] = checked(period * 30); values.Numbers["observed_at"] = input.Day;
                values.Numbers["episode"] = row.N("episode"); values.Numbers["constraint_count"] = constraints;
                values.Numbers["pressure_periods"] = stressed; values.Numbers["healthy_periods"] = healthy;
                if (foodKnown) values.Numbers["food_gap_bp"] = foodGap;
                if (waterKnown) values.Numbers["water_gap_bp"] = waterGap;
                values.Numbers["outbound_migration_pressure"] = displacement ? 1 : 0;
                values.Numbers["institution_strain"] = institution ? 1 : 0;
                values.Text["runtime_cause"] = "environment/region/" + id + "/period/" + period.ToString(CultureInfo.InvariantCulture);
                if (input.PreviousFacts.TryGetValue("public", out var publicFacts))
                    foreach (var fact in publicFacts.Where(f => f.Subject == id && f.Topic == "local_recovery_completed"))
                    { if (!String.IsNullOrEmpty(fact.Basis)) values.Refs.Add(fact.Basis); values.Numbers["completed_recovery_observations"] = values.N("completed_recovery_observations") + 1; }
                bool changed = stage != before;
                bool publish = stage != "stable" && (changed || input.Month - row.N("last_signal_period", -24) >= policy.N("publish_every_periods"));
                if (changed || stage == "crisis" || stage == "persistent" || values.Refs.Count > 0)
                {
                    var fact = new Fact { Topic = "regional_crisis_evaluated", Subject = id, Basis = values.S("runtime_cause") };
                    fact.Text["stage"] = stage; fact.Text["previous_stage"] = before; fact.Text["evidence_class"] = "runtime_derived";
                    fact.Text["rule"] = Version; fact.Numbers["source_period"] = period; fact.Numbers["constraint_count"] = constraints;
                    fact.Refs.AddRange(values.Refs); plan.Facts.Add(fact);
                }
                if (!publish) continue;
                row.Numbers["last_signal_period"] = input.Month;
                string topic = stage == "recovering" || stage == "recovered" ? "regional_recovery_assessment" : "regional_crisis_assessment";
                var local = Clone(values); local.Text["audience"] = "local";
                if (waterKnown) { local.Numbers["water_need"] = waterNeed; local.Numbers["water_used"] = waterUsed; }
                if (foodKnown) local.Numbers["hunger_shortfall"] = hunger;
                local.Numbers["public_backlog"] = account.PublicBacklog; local.Numbers["qualified_service_workers"] = account.QualifiedServiceWorkers;
                Emit(plan, input, id, "region:" + id, topic, local, policy);
                var authorities = new SortedSet<string>(pair.Value.AuthorityContacts.Where(pid => input.Opening.Polities.TryGetValue(pid, out var p) && p.Active), StringComparer.Ordinal);
                if (input.Jurisdictions.TryGetValue(id, out var j)) { authorities.Add(j.Controller); authorities.Add(j.Collector); }
                foreach (string pid in authorities.Where(input.Opening.Polities.ContainsKey))
                { var v = Clone(values); v.Text["audience"] = "authority"; Emit(plan, input, id, "polity:" + pid, topic, v, policy); }
                foreach (string neighbor in pair.Value.MarketContacts.Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal))
                {
                    if (neighbor == id || !input.Opening.Regions.ContainsKey(neighbor)) continue;
                    var v = new Record(); v.Text["region"] = id; v.Text["stage"] = stage; v.Text["audience"] = "neighbor";
                    v.Text["classification"] = "runtime_derived"; v.Text["rule"] = Version; v.Text["runtime_cause"] = values.S("runtime_cause");
                    v.Numbers["source_period"] = period; v.Numbers["publication_period"] = input.Month;
                    v.Numbers["outbound_migration_pressure"] = displacement ? 1 : 0;
                    Emit(plan, input, id, "region:" + neighbor, topic, v, policy);
                }
            }
        }

        static Record Clone(Record source)
        {
            var r = new Record(); foreach (var p in source.Text) r.Text.Add(p.Key, p.Value);
            foreach (var p in source.Numbers) r.Numbers.Add(p.Key, p.Value); r.Refs.AddRange(source.Refs); return r;
        }

        static void Emit(DomainPlan plan, MonthInput input, string region, string recipient, string topic, Record values, Record policy)
        {
            values.Text["observation_key"] = "crisis/" + region + "/" + values.N("source_period").ToString(CultureInfo.InvariantCulture) + "/" + values.S("stage");
            plan.Signals.Add(new Signal { Sender = "region:" + region, Recipient = recipient, Topic = topic,
                Lag = checked((int)policy.N("lag_months")), Values = values });
        }
    }
}
