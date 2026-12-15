using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private bool sowingEnabled;
        private const string SeedLot = "seed_lot/";

        private void OpenSowing(DomainState frame)
        {
            sowingEnabled = SowingClock.Enabled(options);
            if (!sowingEnabled) return;
            foreach (string id in opening.Regions.Keys)
                frame.Rows.Add(SowingClock.Row + id, SowingClock.Opening());
        }

        private Record SowingThrough(WorldState closed, DomainState plan, string id, int through)
        {
            var old = closed.Domains[DayFrame].Rows[SowingClock.Row + id];
            if (through < HouseholdMeal) return WorldSave.Copy(old);
            int day = closed.Day + 1;
            var field = plan.Rows["local/" + id];
            var season = SeasonalWindow.At(opening,closed.Month + 1);
            var row = SowingClock.Start(day, opening.Regions[id], season.Season, old, field);
            if (row.S("state") != "window") return row;

            // Exclude even the opening tags retired at lunch. A shipment is
            // debited only at close and must leave its contractual food floor.
            var account = closed.Accounts[id];
            long tagged = new[]{"restricted","unverified","business"}.Sum(bucket =>
                account.N(StockBook + "grain/" + bucket + "/units"));
            long freight = Orders(plan).Where(o => o.S("seller") == id && o.N("dispatched_day") == day)
                .Sum(o => o.N("held_grain"));
            long garden = gardenSites.Contains(id) ? plan.Rows[GardenClock.Plot(id)].N("seed_today") : 0;
            long food = Math.Max(field.N("need"), freight > 0 ? plan.Rows[Pantry + id].N("reserve") : 0);
            long dawn = CloseAt(closed.Day);
            SowingClock.Reserve(row, dawn + HouseholdMeal, field, tagged, freight, garden, food);
            if (row.N("held") == 0) return row;

            long crew = row.N("crew");
            var shift = exposure.Outdoor(id, day, Afternoon, WorkClose, through, crew,
                checked(crew * (WorkClose - Afternoon)));
            row.Numbers["work_today"] = shift.Worked;
            row.Numbers["stopped_today"] = shift.Stopped;
            if (through >= WorkClose) SowingClock.Finish(row,dawn + WorkClose);
            return row;
        }

        private void PlanSowing(int day, WorldState closed, DomainState plan)
        {
            if (!sowingEnabled) return;
            // Preserve only this month's attempts. Month close archives them
            // with the corresponding area and actual harvest in the batch.
            if (day % ProductionClock.Period != 1)
                foreach (var p in WithPrefix(closed.Domains[DayFrame],SeedLot)) plan.Rows.Add(p.Key,p.Value);
            foreach (string id in opening.Regions.Keys)
            {
                var row = SowingThrough(closed,plan,id,WorkClose);
                plan.Rows.Add(SowingClock.Row + id,row);
                if (row.Numbers.ContainsKey("free"))
                    plan.Rows.Add(Key("seed_lot",id,Number(day)),WorldSave.Copy(row));
            }
        }

        private void ScheduleSowing(DomainState plan, Action<int,int,string,Action> at)
        {
            if (!sowingEnabled) return;
            foreach (string id in opening.Regions.Keys)
            {
                var row = plan.Rows[SowingClock.Row + id];
                long reserved = row.N("reserved_today");
                if (reserved == 0) continue;
                at(HouseholdMeal,5,"sowing/reserve/" + id,() =>
                {
                    var a = state.Accounts[id];
                    if (a.N(SowingClock.Held) != 0 || reserved > row.N("free") ||
                        a.Grain != row.N("after_meal") - row.N("garden"))
                        throw new InvalidOperationException("Unbacked seed reservation");
                    a.Grain -= reserved;
                    a.Numbers[SowingClock.Held] = reserved;
                });
                at(WorkClose,5,"sowing/settle/" + id,() =>
                {
                    var a = state.Accounts[id];
                    long used = row.N("used_today"), released = row.N("released_today");
                    if (used < 0 || released < 0 || a.N(SowingClock.Held) != checked(used + released))
                        throw new InvalidOperationException("Missing seed lot");
                    a.Numbers.Remove(SowingClock.Held);
                    a.Grain = checked(a.Grain + released);
                    Add(a,SowingClock.Used,used);
                });
            }
        }

        private static void SowingCustody(Record totals, Account a)
        {
            Add(totals,"grain",a.N(SowingClock.Held));
            Add(totals,"consumed",a.N(SowingClock.Used));
            Add(totals,SowingClock.Held,a.N(SowingClock.Held));
            Add(totals,SowingClock.Used,a.N(SowingClock.Used));
        }

        private void ReadSowingTime(DomainState view)
        {
            if (!sowingEnabled) return;
            foreach (string id in opening.Regions.Keys)
                view.Rows.Add(SowingClock.Row + id,SowingThrough(LatestClose,reservedDay,id,secondInDay));
        }

        private void ValidateSowing(DomainState frame)
        {
            if (!sowingEnabled) return;
            foreach (string id in opening.Regions.Keys)
            {
                var a = state.Accounts[id];
                var field = frame.Rows["local/" + id];
                if (!frame.Rows.TryGetValue(SowingClock.Row + id,out var row) ||
                    row.N("day") != state.Day || row.N("held") != 0 || a.N(SowingClock.Held) != 0 ||
                    row.N("seed_total") != a.N(SowingClock.Used) || row.N("seed_total") < row.N("cycle_seed") ||
                    row.N("area") < 0 || row.N("opening_area") < 0 || row.N("month_seed") < 0 ||
                    row.N("area") > checked(row.N("cycle_seed") * row.N("area_per_seed")) ||
                    checked(row.N("area") * row.N("seconds_per_area")) > row.N("cycle_work") ||
                    row.N("reserved_today") < 0 || row.N("released_today") < 0 || row.N("used_today") < 0 ||
                    row.N("work_today") + row.N("stopped_today") != checked(row.N("crew") * (WorkClose - Afternoon)) ||
                    row.N("reserved_today") > row.N("free") || row.N("crew") > field.N("prod_farm") ||
                    row.N("crew") != field.N("prod_sowing_crew") ||
                    row.N("reserved_today") != checked(row.N("released_today") + row.N("used_today")) ||
                    row.N("opening_area") > 0 && (row.S("origin") != "opening_unobserved" || row.N("cycle_seed") != 0) ||
                    row.N("used_today") > 0 && (state.Day > row.N("deadline") ||
                        row.N("settled_at") != CloseAt(state.Day - 1) + WorkClose))
                    throw new InvalidDataException("Unreconciled sowing in " + id);
            }
        }

        private void CloseSowing(int day, DomainState frame)
        {
            if (!sowingEnabled) return;
            if (day % ProductionClock.Period != 0) return;
            var batch = state.Batches[state.Month];
            var facts = new List<Fact>();
            foreach (var field in batch.Facts["environment"].Where(f => f.Topic == "field_work"))
            {
                string id = field.Subject;
                var row = frame.Rows[SowingClock.Row + id];
                var lots = WithPrefix(frame,SeedLot + id + "/").ToArray();
                long area = field.N("cycle_area");
                if (lots.Sum(p => p.Value.N("used_today")) != row.N("month_seed") ||
                    area > row.N("area") + row.N("opening_area") || area > batch.Land[id].N("grain_land_units"))
                    throw new InvalidOperationException("Sowing and harvest disagree");
                foreach (var lot in lots)
                    facts.Add(new Fact { Topic="seed_lot", Subject=id, Basis=lot.Key,
                        Numbers=lot.Value.Numbers, Text=lot.Value.Text });
                var summary = new Fact { Topic="sowing_cycle", Subject=id, Basis=Key("sowing",id,Number(day)) };
                foreach (var p in row.Numbers) summary.Numbers.Add(p.Key,p.Value);
                foreach (var p in row.Text) summary.Text.Add(p.Key,p.Value);
                summary.Numbers["cycle_area"] = area;
                summary.Numbers["harvest"] = batch.Regions[id].Produced;
                summary.Refs.AddRange(lots.Select(p => p.Key));
                if (row.N("start_day") > 0 && row.N("start_day") <= day - ProductionClock.Period)
                    summary.Refs.Add(Key("sowing", id, Number(row.N("start_day") + ProductionClock.Period - 1)));
                facts.Add(summary);
            }
            batch.Facts.Add("sowing",facts);
        }
    }
}
