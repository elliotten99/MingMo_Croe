using System;
using System.IO;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private bool mutualEnabled;

        private void PlanMutualDay(int day, WorldState closed, DomainState plan)
        {
            if (!mutualEnabled) return;
            var prior = closed.Domains[DayFrame];
            // Only an actual handoff or at least two people working the
            // same local duty count as introductions. No travel, self-care,
            // unpaid offer or remote assignment confers local standing.
            var kin = WithPrefix(prior, KinClock.Case).Where(p => closed.Day > 0 &&
                p.Value.N("last_handoff") == closed.Day).ToLookup(p => p.Value.S("region"));
            var crew = WithPrefix(prior, DutyLine).Where(p => p.Value.N("worked_today") >= 2 &&
                p.Value.N("day") == closed.Day && p.Value.S("region") == p.Value.S("target"))
                .ToLookup(p => p.Value.S("region"));
            var reports = day % 30 == 1 && closed.Month > 0 &&
                closed.Batches[closed.Month].Facts.TryGetValue("public", out var facts)
                ? facts.Where(f => f.Topic == MutualClock.Topic).ToDictionary(f => f.Subject, StringComparer.Ordinal) : null;
            foreach (string id in opening.Regions.Keys)
            {
                string key = MutualClock.Prefix + id;
                var old = day == 1 ? new Record() : prior.Rows[key];
                var local = plan.Rows["local/" + id];
                long free = local.N("house_work_cap") - local.N("public_today") - local.N("service_today") -
                    local.N("canal_today") - local.N("diet_workers");
                long homes = closed.Domains["environment"].Rows["social/" + id].N("household_units");
                var lastLocal = prior.Rows["local/" + id];
                bool stable = lastLocal.N("house_seek_move") == 0 && lastLocal.N("eaten") >= lastLocal.N("need");
                Fact report = null;
                reports?.TryGetValue(id, out report);
                var group = MutualClock.Plan(day, id, old, closed.Jurisdictions[id].Controller, homes, stable, free,
                    kin[id].Select(p => p.Key).FirstOrDefault() ?? "",
                    crew[id].Select(p => p.Key).FirstOrDefault() ?? "", report, local.N("weather_industry_lost"));
                plan.Rows.Add(key, group);
                local.Numbers["mutual_today"] = group.N("today");
                // Meetings occupy real public time, but cannot increase the
                // routine floor that certifies the earlier service order.
                Add(local, "public_today", group.N("today"));
                Add(local, "public_days", group.N("today"));
            }
        }

        private void ProjectMutualMonth(string domain, MonthInput input, DomainState plan)
        {
            if (!UsesWorldDay || domain != "public" || !mutualEnabled) return;
            foreach (string id in opening.Regions.Keys)
            {
                string key = MutualClock.Prefix + id;
                var row = plan.Rows[key];
                var mandate = input.Environment.Row(key);
                foreach (string field in new[] { "state", "service", "authority", "mandate" })
                    mandate.Text[field] = row.S(field);
                mandate.Numbers["until"] = row.N("until");
            }
        }

        private void ReadMutualTime(DomainState view)
        {
            if (!mutualEnabled) return;
            foreach (string id in opening.Regions.Keys)
            {
                string key = MutualClock.Prefix + id;
                var prior = LatestClose.Domains[DayFrame].Rows;
                var old = prior.TryGetValue(key, out var last) ? last : new Record();
                var current = secondInDay == 0 ? old : reservedDay.Rows[key];
                bool meeting = secondInDay > 0 && current.N("today") > 0;
                var row = EnvironmentRules.CloneRecord(meeting && secondInDay < WorkClose ? old : current);
                view.Rows.Add(key, row);
                if (meeting && secondInDay >= Morning)
                {
                    row.Text["session"] = current.S("action");
                    row.Numbers["participants"] = current.N("today");
                    row.Numbers["stopped_seconds"] = IndustryLost(id, Day + 1, secondInDay);
                    row.Numbers["elapsed"] = ProductiveSeconds(secondInDay) - row.N("stopped_seconds");
                    row.Numbers["remaining"] = WorkLength - row.N("elapsed");
                }
            }
        }

        // Preserve decisions (including failed meetings) before the next
        // charter can supersede the live record. This is a receipt only.
        private void CloseMutualDay(int day, DomainState frame)
        {
            if (!mutualEnabled || day % 30 != 0) return;
            var history = new System.Collections.Generic.List<Fact>();
            foreach (string id in opening.Regions.Keys)
            {
                var r = frame.Rows[MutualClock.Prefix + id];
                if (r.N("month_days") == 0 && r.N("ended") <= day - 30) continue;
                var copy = EnvironmentRules.CloneRecord(r);
                var f = new Fact { Topic = "mutual_session", Subject = id,
                    Basis = MutualClock.Prefix + "session/" + id + "/" + Number(day),
                    Numbers = copy.Numbers, Text = copy.Text };
                if (r.S("invitation_basis") != "") f.Refs.Add(r.S("invitation_basis"));
                history.Add(f);
            }
            if (history.Count != 0) state.Batches[state.Month].Facts.Add("mutual", history);
        }

        private void ValidateMutual(DomainState frame)
        {
            if (!mutualEnabled || state.Day == 0) return;
            foreach (string id in opening.Regions.Keys)
            {
                var local = frame.Rows["local/" + id];
                if (!frame.Rows.TryGetValue(MutualClock.Prefix + id, out var r) || r.N("day") != state.Day ||
                    r.N("today") != local.N("mutual_today") || r.N("today") < 0 || r.N("today") > 2 ||
                    r.N("month_days") > local.N("public_days") || r.N("today") > local.N("public_today") ||
                    r.N("month_days") < r.N("today") || r.N("person_days") < r.N("month_days") ||
                    checked(r.N("person_days") * WorkLength) != checked(r.N("person_seconds") + r.N("lost_seconds")) ||
                    (r.S("state") == "active" ? r.N("members") != 2 || r.N("invited") >= r.N("answered") ||
                        r.N("answered") >= r.N("formed") || r.N("until") < state.Day || r.S("mandate") == "" :
                        r.N("members") != 0))
                    throw new InvalidDataException("Invalid local mandate at " + id);
            }
        }
    }
}
