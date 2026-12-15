using System.Linq;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private void ReadGranaryTime(DomainState view)
        {
            var prior = LatestClose.Domains[DayFrame];
            foreach (string id in opening.Regions.Keys)
                if (prior.Rows.TryGetValue(Pantry+id, out var book))
                    view.Rows.Add(Pantry+id, EnvironmentRules.CloneRecord(book));
            foreach (var row in Orders(prior))
            {
                string stage = row.S("stage");
                if (stage == "cargo" || stage == "remit")
                {
                    string key = stage == "cargo" ? "goods" : "payment";
                    var flow = state.FlowPools[row.S(key)];
                    var sent = prior.Rows[FreightLine+flow.Id].N("sent_day");
                    var progress = view.Row("route/granary/"+row.S("out"));
                    DescribePassage(progress, Position(flow.Route, CloseAt(sent), ElapsedSeconds,ClockTicket(prior.Rows[FreightLine+flow.Id])));
                    progress.Text["stage"] = stage;
                    progress.Text["buyer"] = row.S("buyer");
                    progress.Text["seller"] = row.S("seller");
                    progress.Numbers["grain"] = flow.Grain;
                    progress.Numbers["silver"] = flow.Silver;
                    progress.Refs.Add(flow.Id);
                }
                else if (row.N("remaining") > 0)
                {
                    var progress = view.Row("route/granary/"+row.S("out"));
                    DescribePassage(progress, Position(LetterPath(row), CloseAt(row.N("leg_start_day")), ElapsedSeconds,ClockTicket(row)));
                    progress.Text["stage"] = stage;
                    progress.Text["buyer"] = row.S("buyer");
                    progress.Text["seller"] = row.S("seller");
                    progress.Numbers["escrow"] = row.N("escrow");
                }
            }
            if (secondInDay < GrainSigning) return;
            foreach (var order in Orders(reservedDay).Where(o => o.N("ordered_day") == OpenDayPhase))
            {
                var signed = view.Row("route/granary/"+order.S("out"));
                signed.Text["stage"] = "signed";
                signed.Text["buyer"] = order.S("buyer");
                signed.Text["seller"] = order.S("seller");
                signed.Numbers["escrow"] = order.N("escrow");
                if (GrainMandate(order))
                {
                    signed.Numbers["max_unit_price"] = order.N("max_unit_price");
                    signed.Numbers["requested"] = order.N("requested");
                }
                Interval(signed, CloseAt(Day) + GrainSigning, SecondsPerDay - GrainSigning);
            }
        }
    }
}
