using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private bool settlementsEnabled, settlementMoves;

        private void OpenSettlements(DomainState frame)
        {
            settlementsEnabled = SettlementClock.Enabled(options, out settlementMoves);
            if (!settlementsEnabled) return;
            foreach (var region in opening.Regions.Values)
                if (state.Assets.TryGetValue(region.Id + "/housing", out var stock))
                    frame.Rows.Add(SettlementClock.Prefix + region.Id, SettlementClock.Open(region, stock));
        }

        private void PlanSettlementDay(int day, WorldState prior, DomainState plan)
        {
            if (!settlementsEnabled) return;
            foreach (string id in opening.Regions.Keys)
            {
                string key = SettlementClock.Prefix + id;
                if (!prior.Domains[DayFrame].Rows.TryGetValue(key, out var old)) continue;
                var family = prior.Domains["environment"].Rows["social/" + id];
                plan.Rows.Add(key, SettlementClock.Plan(day, old, plan.Rows["local/" + id], family, settlementMoves));
            }
        }

        private void MovingTime(Record r, string id, int through)
        {
            if (r.N("workers") == 0) return;
            long remaining = SettlementClock.Cost - r.N("progress");
            int day = checked((int)r.N("day"));
            var morning = exposure.Outdoor(id, day, Morning, Noon, through, 1, remaining);
            remaining -= morning.Worked;
            var afternoon = remaining > 0
                ? exposure.Outdoor(id, day, Afternoon, WorkClose, through, 1, remaining) : default;
            SettlementClock.Attendance(r, morning.Worked + afternoon.Worked, morning.Stopped + afternoon.Stopped,
                Math.Max(morning.FinishedAt, afternoon.FinishedAt), ProductiveSeconds(through));
        }

        private void ReadSettlementTime(DomainState view)
        {
            if (!settlementsEnabled) return;
            foreach (string id in opening.Regions.Keys)
            {
                string key = SettlementClock.Prefix + id;
                if (!LatestClose.Domains[DayFrame].Rows.TryGetValue(key, out var old)) continue;
                var row = EnvironmentRules.CloneRecord(secondInDay >= Morning ? reservedDay.Rows[key] : old);
                if (secondInDay >= Morning)
                {
                    MovingTime(row, id, secondInDay);
                    row.Numbers["open_seconds"] = row.N("workers") * ProductiveSeconds(secondInDay);
                    // Post-inspection places await the district handover.
                    row.Numbers["inspected_unassigned"] = state.Assets[id + "/housing"].UsableCapacity - old.N("capacity");
                }
                view.Rows.Add(key, row);
            }
        }

        private static long InboundResidents(IEnumerable<FlowPool> pools) =>
            pools.Where(f => f.Kind == "migration" && f.Status == "in_transit").Sum(f => f.People);

        private void CloseSettlementDay(int day, DomainState frame)
        {
            if (!settlementsEnabled) return;
            // The freight frame spans all active tickets plus this period's
            // settled tickets. Only new physical arrivals count today.
            string Location(string holder) => state.Accounts.TryGetValue(holder, out var a) ? a.Location : holder;
            var flows = WithPrefix(frame, FreightLine)
                .Where(p => p.Value.N("arrived_day") == day || p.Value.N("arrived_day") == 0)
                .Select(p => state.FlowPools[p.Value.Refs[0]])
                .ToLookup(f => Location(f.Destination), StringComparer.Ordinal);
            var cloth = TradeRows(frame, TradePost).Where(p => p.N("accepted_day") == day || p.N("paid_day") == day).ToArray();
            foreach (string id in opening.Regions.Keys)
            {
                if (!frame.Rows.TryGetValue(SettlementClock.Prefix + id, out var r)) continue;
                var stock = state.Assets[id + "/housing"];
                var local = frame.Rows["local/" + id];
                var arrivals = flows[id].Where(f => f.Status == "settled" && Location(f.Origin) != id);
                long inbound = InboundResidents(flows[id]);
                state.Domains["economy"].Rows.TryGetValue("shelter/" + id, out var board);
                MovingTime(r, id, WorkClose);
                var vital = frame.Rows[VitalClock.Prefix + id];
                SettlementClock.Settle(r, stock, vital, inbound, board);
                if (frame.Rows.TryGetValue(WarningClock.Work + id, out var work))
                    WarningAttendance(work, id, day, WorkClose);
                WarningClock.Handover(r, work, vital);

                long office = frame.Rows.TryGetValue(LevyDesk + id, out var desk) ? LevyShifts(desk) : 0;
                if (day % 30 == 0)
                {
                    var batch = state.Batches[state.Month];
                    batch.OfficeHoursUsed.TryGetValue(id, out long civil);
                    batch.EconomyOfficeHoursUsed.TryGetValue(id, out long market);
                    office = checked(office + civil + market);
                }
                // Keep physical units separate. A delivery is a visit,
                // not a conversion between grain, cotton and finished cloth.
                var goods = arrivals.Where(f => f.Kind == "trade" || f.Kind == "fiber_trade").ToArray();
                r.Numbers["grain_received"] = goods.Sum(f => f.Grain);
                r.Numbers["fiber_received"] = goods.Sum(f => f.Fiber);
                r.Numbers["cloth_received"] = cloth.Count(p => p.S("buyer") == id && p.N("accepted_day") == day);
                long cargo = goods.Length + r.N("cloth_received");
                long receipts = checked(arrivals.Where(f => f.Kind == "payment").Sum(f => f.Silver)
                    + cloth.Where(p => p.S("seller") == id && p.N("paid_day") == day).Sum(p => p.N("paid")));
                // Carrier shifts have finished, but CloseCarriers has yet to add
                // today's wear. Traffic is the physical cut for this district.
                frame.Rows.TryGetValue(CarrierClock.Traffic + id, out var traffic);
                frame.Rows.TryGetValue(CarrierClock.Prefix + id, out var carrier);
                SettlementClock.Observe(r, local, office, cargo, receipts, carrier, traffic?.N("through") ?? 0);
                SettlementClock.Validate(r, day, state.Accounts[id].People, stock, inbound, local);
            }
        }

        private void ValidateSettlements(DomainState frame)
        {
            var incoming = state.FlowPools.Values.Where(f => f.Kind == "migration" && f.Status == "in_transit")
                .ToLookup(f => f.Destination, StringComparer.Ordinal);
            foreach (string id in opening.Regions.Keys)
            {
                bool measured = state.Assets.TryGetValue(id + "/housing", out var stock);
                if (frame.Rows.TryGetValue(SettlementClock.Prefix + id, out var row) != (settlementsEnabled && measured))
                    throw new InvalidDataException("Missing or unexpected housing register at " + id);
                if (row == null) continue;
                SettlementClock.Validate(row, state.Day, state.Accounts[id].People, stock,
                    InboundResidents(incoming[id]), frame.Rows["local/" + id]);
                if (frame.Rows.TryGetValue(CarrierClock.Prefix + id, out var carrier))
                    SettlementClock.ValidateRelay(row, carrier, 0);
            }
        }
    }
}
