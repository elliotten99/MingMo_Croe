using System;
using System.IO;
using System.Linq;
using MingMo.Core.Continuity;
using MingMo.Core.People.Nature;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // A verified grant or cloth handover supports at most its own number
        // of places in the NEXT window. Actual shifts still need today's
        // matching public labour. There is no new issue of money or cloth.
        private static long TreatmentAid(WorldState closed, string id, Record old)
        {
            if (closed.Day % 30 != 0) return old.N("aid_capacity");
            if (closed.Month < 2 || !closed.Batches[closed.Month].Facts.TryGetValue("public", out var facts))
                return 0;
            var completed = facts.SingleOrDefault(f => f.Topic == "local_recovery_completed" && f.Subject == id);
            if (completed == null || completed.N("care_units") == 0) return 0;
            string key = "social_ledger/" + id + "/" + Number(closed.Month - 1);
            if (!closed.Domains["environment"].Rows.TryGetValue(key, out var ledger)) return 0;
            var work = EnvironmentRules.ReadScalars<SocietyAudit>(ledger);
            return PublicCareReceipt.Read(completed, id, closed.Month + 1, work)?.Completed ?? 0;
        }

        private void PlanTreatmentDay(int day, WorldState closed, DomainState plan)
        {
            var environment = closed.Domains["environment"];
            foreach (var p in opening.Regions)
            {
                string id = p.Key, key = TreatmentClock.Prefix + id;
                var old = day == 1 ? new Record() : closed.Domains[DayFrame].Rows[key];
                var local = plan.Rows["local/" + id];
                var family = environment.Rows["social/" + id];
                long adults = family.N("observed_people") - family.N("dependents");
                var health = PlanHealthDay(day, id, closed, plan, adults);
                var row = TreatmentClock.Plan(day, p.Value, old, local, adults,
                    environment.Rows["pressure/" + id].N("frailty_bp"), closed.Accounts[id].CareMedicine,
                    TreatmentAid(closed, id, old), health);
                CloseHealthDay(id, closed, plan, row);
                local.Numbers["house_care_offered"] = local.N("house_care_hold");
                local.Numbers["house_care_hold"] = row.N("workers");
                local.Numbers["house_work_cap"] = row.N("work_cap");
                local.Numbers["treatment_pending"] = row.N("waiting");
                local.Numbers["treatment_unserved"] = row.N("unserved");
                plan.Rows.Add(key, row);
            }
        }

        private void ApplyTreatmentDay(int day, WorldState closed, DomainState plan)
        {
            foreach (string id in opening.Regions.Keys)
            {
                var row = plan.Rows[TreatmentClock.Prefix + id];
                var account = state.Accounts[id];
                long debit = row.N("issued");
                if (closed.Day + 1 != day || row.N("day") != day || state == closed ||
                    account.CareMedicine != row.N("stock") || debit < 0 || debit > account.CareMedicine ||
                    debit > row.N("qualified_workers") || account.MedicineConsumed != closed.Accounts[id].MedicineConsumed)
                    throw new InvalidOperationException("Invalid treatment issue");
                account.CareMedicine -= debit;
                account.MedicineConsumed = checked(account.MedicineConsumed + debit);
            }
        }

        private void SyncTreatmentDay(WorldState closed, DomainState frame)
        {
            foreach (string id in opening.Regions.Keys)
            {
                var row = frame.Rows[TreatmentClock.Prefix + id];
                var a = state.Accounts[id];
                var prior = closed.Accounts[id];
                var local = frame.Rows["local/" + id];
                local.Numbers["treatment_pending"] = row.N("waiting");
                local.Numbers["treatment_unserved"] = row.N("unserved");
                local.Numbers["treatment_seen_departures"] = a.MigrationOut;
                if (a.MedicineConsumed - prior.MedicineConsumed != row.N("issued"))
                    throw new InvalidOperationException("Medicine charged outside the scheduled shift");
            }
        }

        private void ProjectTreatmentMonth(string domain, MonthInput input, DomainState plan)
        {
            if (!UsesWorldDay || domain != "environment") return;
            foreach (string id in opening.Regions.Keys)
            {
                var row = plan.Rows[TreatmentClock.Prefix + id];
                var summary = input.Environment.Rows["household/" + id];
                if (row.N("day") != input.Day || row.N("month_days") != 30 ||
                    row.N("month_worker_days") != summary.N("house_care_days") ||
                    row.N("month_qualified_days") > row.N("month_worker_days") ||
                    row.N("month_medicated") + row.N("month_assisted") > row.N("month_completed") ||
                    row.N("month_progress_open") + row.N("month_served") + row.N("month_received_shifts") != row.N("progress") +
                        row.N("month_withdrawn") + row.N("month_completed") * TreatmentClock.Shifts ||
                    row.N("month_opening") + row.N("month_admitted") + row.N("month_received") !=
                        row.N("waiting") + row.N("month_completed") + row.N("month_exits"))
                    throw new InvalidOperationException("Incomplete treatment interval");
                foreach (var p in row.Numbers.Where(q => q.Key.StartsWith("month_", StringComparison.Ordinal)))
                    summary.Numbers["treatment_" + p.Key.Substring(6)] = p.Value;
                summary.Numbers["treatment_waiting"] = row.N("waiting");
                summary.Numbers["treatment_unserved"] = row.N("unserved");
                summary.Numbers["treatment_progress"] = row.N("progress");
                summary.Numbers["treatment_prior_completed"] = row.N("prior_completed");
                summary.Numbers["treatment_prior_medicated"] = row.N("prior_medicated");
            }
        }

        private void ValidateTreatmentDay(DomainState frame)
        {
            if (state.Day == 0) return;
            foreach (string id in opening.Regions.Keys)
            {
                var local = frame.Rows["local/" + id];
                if (!frame.Rows.TryGetValue(TreatmentClock.Prefix + id, out var row) || row.N("day") != state.Day ||
                    row.N("waiting") != local.N("treatment_pending") || row.N("waiting") > state.Accounts[id].People ||
                    row.N("waiting") != TreatmentClock.Cases(row).Sum(c => c.Count) ||
                    row.N("unserved") != local.N("treatment_unserved") || row.N("unserved") < 0 ||
                    row.N("unserved") > row.N("waiting") ||
                    row.N("progress") != TreatmentClock.Cases(row).Sum(c => c.Count * c.Done) ||
                    row.N("served") > opening.Regions[id].N("care_slots") ||
                    row.N("workers") != local.N("house_care_hold") || row.N("qualified_workers") > row.N("eligible") ||
                    row.N("aid") > row.N("aid_capacity") || row.N("issued") > row.N("stock") ||
                    row.N("month_days") != (state.Day - 1) % 30 + 1 ||
                    row.N("opening") + row.N("admitted") + row.N("received") != row.N("exits") + row.N("waiting") + row.N("completed"))
                    throw new InvalidDataException("Invalid service queue");
            }
        }

        private void ReadTreatmentTime(DomainState view)
        {
            var closed = LatestClose.Domains[DayFrame];
            bool started = secondInDay >= TreatmentClock.Start, finished = secondInDay >= TreatmentClock.End;
            foreach (string id in opening.Regions.Keys)
            {
                string key = TreatmentClock.Prefix + id;
                var row = view.Row(key);
                var old = Day == 0 ? new Record() : closed.Rows[key];
                var current = started ? reservedDay.Rows[key] : null;
                long duration = TreatmentClock.End - TreatmentClock.Start;
                long served = current?.N("served") ?? 0;
                long elapsed = served == 0 ? 0 : Math.Min(duration, secondInDay - TreatmentClock.Start);
                long completed = finished ? current.N("completed") : 0;
                row.Numbers["waiting"] = old.N("waiting") - completed;
                row.Numbers["remaining_stock"] = state.Accounts[id].CareMedicine;
                row.Numbers["issued"] = current?.N("issued") ?? 0;
                row.Numbers["active"] = finished ? 0 : served;
                row.Numbers["workers"] = started && !finished ? current.N("workers") : 0;
                row.Numbers["aid"] = current?.N("aid") ?? 0;
                row.Numbers["qualified_workers"] = started && !finished ? current.N("qualified_workers") : 0;
                row.Numbers["medicated"] = finished ? current.N("medicated") : 0;
                row.Numbers["shift_elapsed"] = elapsed;
                row.Numbers["completed"] = completed;
                long last = finished ? current.N("last_service_day") : old.N("last_service_day");
                if (last > 0) row.Numbers["last_service_at"] = CloseAt(last - 1) + TreatmentClock.End;
                long issue = started ? current.N("last_issue_day") : old.N("last_issue_day");
                if (issue > 0) row.Numbers["last_issue_at"] = CloseAt(issue - 1) + TreatmentClock.Start;
                long qualified = finished ? current.N("last_qualified_day") : old.N("last_qualified_day");
                if (qualified > 0) row.Numbers["last_qualified_at"] = CloseAt(qualified - 1) + TreatmentClock.End;
                long done = finished ? current.N("last_completion_day") : old.N("last_completion_day");
                if (done > 0) row.Numbers["last_completion_at"] = CloseAt(done - 1) + TreatmentClock.End;
                long waitingForSeat = 0;
                foreach (var cohort in TreatmentClock.Cases(old))
                {
                    long attending = current?.N("shift/" + cohort.Key) ?? 0;
                    if (cohort.Done == 0) waitingForSeat += cohort.Count - attending;
                    void Publish(string suffix, long quantity, long progress)
                    {
                        if (quantity == 0) return;
                        var visit = view.Row(key + "/" + cohort.Key + suffix);
                        visit.Numbers["people"] = quantity;
                        visit.Numbers["queued_at"] = CloseAt(cohort.Day);
                        long earned = cohort.Done * duration + progress;
                        visit.Numbers["service_seconds"] = earned;
                        visit.Numbers["remaining"] = duration * TreatmentClock.Shifts - earned;
                        visit.Numbers["away_seconds"] = CloseAt(cohort.Away);
                        visit.Numbers["waiting_seconds"] = ElapsedSeconds - CloseAt(cohort.Day) - earned - CloseAt(cohort.Away);
                        visit.Text["state"] = visit.N("remaining") == 0 ? "completed" :
                            suffix == "/shift" && !finished ? "active" :
                            suffix == "/held" && started ? "unserved" : "waiting";
                    }
                    Publish("/shift", attending, elapsed);
                    Publish("/held", cohort.Count - attending, 0);
                }
                row.Numbers["awaiting_first_shift"] = waitingForSeat;
                row.Numbers["in_course"] = row.N("waiting") - waitingForSeat;
                row.Numbers["unserved"] = started ? old.N("waiting") - served : old.N("unserved");
            }
        }
    }
}
