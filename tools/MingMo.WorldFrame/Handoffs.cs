using System.Text.Json;
using static MingMo.WorldFrame.Composition;
using static MingMo.WorldFrame.Codec;

namespace MingMo.WorldFrame;

internal static partial class Standard
{
    // Checked subgraph of the general reference index. No assertions of
    // activity if a decision or its required observation never occurred.
    static JsonElement Handoffs(Cut cut)
    {
        var b = cut["batch"];
        var exchange = cut["exchange"];
        var mail = exchange.GetProperty("SignalPools");
        var flows = exchange.GetProperty("FlowPools");
        var service = cut["authority"].GetProperty("ServiceAccounts");
        var decisions = new List<object>();
        var administration = new List<object>();
        var obligations = new List<object>();
        var duties = new List<object>();
        var payments = new List<object>();
        foreach (var e in mail.EnumerateObject())
        {
            var next = e.Value;
            if (next.N("SourceMonth") != b.N("Month")) continue;
            string? topic = next.S("Topic") switch {
                "civil_levy_order" or "diplomatic_offer" => "regional_return",
                "diplomatic_reply" => "diplomatic_offer",
                "diplomatic_confirmation" => "diplomatic_reply",
                _ => null
            };
            if (topic == null) continue;
            var payload = next.GetProperty("Values");
            var input = payload.GetProperty("Refs").EnumerateArray().Single().GetString()!;
            var report = mail.GetProperty(input);
            var n = report.GetProperty("Values").GetProperty("Numbers");
            // A route may not exist. Preserve a failed dispatch without inventing a sent day.
            var numbers = payload.GetProperty("Numbers");
            long? sent = numbers.TryGetProperty("post_sent_day", out var stamp) ? stamp.GetInt64() : null;
            Require(sent.HasValue || next.S("Status") == "undeliverable", "missing dispatch time " + e.Name);
            long readable = n.N("post_readable_day");
            Require(report.S("Topic") == topic && report.S("Status") == "received" &&
                report.S("Recipient") == next.S("Source") && n.N("post_received_day") < readable &&
                readable <= (sent ?? cut.Day) && (sent == null || sent <= cut.Day), $"D{cut.Day} missing knowledge for {e.Name}");
            decisions.Add(new { input, readable, actor = next.S("Source"), action = next.S("Topic"),
                output = e.Name, sent, statusAtClose = next.S("Status") });
        }
        foreach (var group in b.GetProperty("Facts").EnumerateObject())
        foreach (var fact in group.Value.EnumerateArray())
        {
            var n = fact.GetProperty("Numbers");
            var id = fact.S("Basis");
            string topic = fact.S("Topic"), who = fact.S("Subject");
            if (topic == "commitment_used")
            {
                long at = n.N("authority/at"), amount = n.N("authority/amount");
                Require(fact.GetProperty("Text").S("authority/account") == who &&
                    n.N("authority/issued") <= n.N("authority/known") && n.N("authority/known") <= at &&
                    at < n.N("authority/until") && at <= cut.Second && amount > 0 && amount <= n.N("authority/limit") &&
                    (!n.TryGetProperty("authority/notice", out var notice) || at < notice.GetInt64()),
                    $"D{cut.Day} invalid commitment stamp {id}");
                obligations.Add(new { basis = id, who, at, amount });
            }
            if (topic == "service_shifts")
            {
                var account = service.GetProperty(id);
                duties.Add(new { service = id, authority = account.S("Polity"), origin = account.S("Region"),
                    target = account.S("Target"), workedDays = n.N("worked_days"), unfilledDays = n.N("unfilled_days") });
            }
            if (topic is "levy_period_closed" or "levy_order_lapsed")
            {
                var order = mail.GetProperty(id);
                var tickets = fact.GetProperty("Refs").EnumerateArray().Select(x => x.GetString()!)
                    .Where(x => flows.TryGetProperty(x, out var flow) &&
                        flow.S("Kind") == "tax" && flow.S("Basis") == id).ToArray();
                long dispatched = tickets.Sum(x => flows.GetProperty(x).N("Silver"));
                Require(order.S("Topic") == "civil_levy_order" && order.S("Recipient") == "region:" + who &&
                    tickets.Distinct().Count() == tickets.Length && dispatched == n.N("debited"),
                    $"D{cut.Day} tax custody {id}");
                administration.Add(new { order = id, region = who, topic, tickets, dispatched });
            }
        }
        foreach (var entry in flows.EnumerateObject())
        {
            var p = entry.Value;
            if (p.S("Kind") != "payment" || p.N("StartMonth") != b.N("Month")) continue;
            string trade = p.S("Basis");
            var goods = flows.GetProperty(trade);
            Require(goods.S("Status") == "settled" && goods.S("Origin") == p.S("Destination") &&
                goods.S("Destination") == p.S("Origin") && goods.N("Silver") == p.N("Silver"),
                "unmatched reverse payment " + entry.Name);
            payments.Add(new { trade, payment = entry.Name, statusAtClose = p.S("Status") });
        }
        return Pack(new { decisions, administration, obligations, duties, payments });
    }
}
