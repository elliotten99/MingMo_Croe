using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using MingMo.Core;
using MingMo.Core.People.Livelihood;
using MingMo.Core.People.Nature;

// Read an exported actual shift without reconstructing historical cash from
// closing balances. The caller supplies {rows,reply,letter} from the same batch.
internal static class PostedTrialChecks
{
    public static void Run(string ledger)
    {
        var json = new JsonSerializerOptions { IncludeFields = true };
        using var doc = JsonDocument.Parse(File.ReadAllText(ledger));
        var root = doc.RootElement;
        var rows = root.GetProperty("rows").Deserialize<Fact[]>(json);
        var reply = root.GetProperty("reply").Deserialize<Observation>(json);
        var letter = root.GetProperty("letter").Deserialize<Observation>(json);
        var reserved = rows.Single(x => x.Topic == "private_wage_reserved");
        var paid = rows.Single(x => x.Topic == "private_wage_settled" && x.Basis == reserved.Basis);
        var labor = rows.Single(x => x.Topic == "private_wage_labor_available" && x.Basis == paid.S("labor_basis"));
        int month = checked((int)reserved.N("as_of"));
        long workers = labor.N("nonfarm_workers");
        var pool = ShiftLaborAllocation.Read(reserved.Subject, month, workers, labor, reserved.N("accepted_limit"));
        string key = letter.Values.S("business_key"), holder = reserved.S("recipient");
        int day = checked(month * 30);
        long Limit(Observation received, string payee, long staff, int cutoff) =>
            RegionalShiftOffer.ReadTrialLimit(reserved.Subject, key, payee, staff, received, pool, cutoff);
        void Check(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException(label);
            Console.WriteLine("PASS " + label);
        }
        long limit = Limit(reply, holder, workers, day);
        long possible = Math.Min(reserved.N("reserved_silver"),
            Math.Min(reserved.N("available_fiber"), reserved.N("usable_frames")));
        Check(limit > 0 && reserved.Refs.Contains(key) && letter.Id == reply.Values.Refs.Single() &&
            letter.Status == "received" && letter.Recipient == reply.Source && letter.Source == reply.Recipient &&
            paid.Refs.Contains(letter.Id) && paid.Refs.Contains(reply.Id) && paid.S("recipient") == holder &&
            paid.S("work_intent") == reply.Values.S("intent") && paid.S("employer") == reserved.Subject &&
            paid.N("worked_hours") == Math.Min(limit, possible) && paid.N("paid_silver") == paid.N("worked_hours") &&
            reserved.N("funded_unworked_hours") == possible - paid.N("worked_hours"),
            $"{paid.Basis} holder={holder} funded={possible} trial={limit} paid={paid.N("paid_silver")}");
        Check(Limit(null, holder, workers, day) == 0, "no reply");
        Check(Limit(reply, holder, workers, checked((int)reply.Values.N("received_day"))) == 0, "uncommitted reply");
        Check(Limit(reply, holder, workers, day + 1) == 0, "expired trial");
        Check(Limit(reply, holder, workers - 1, day) == 0, "different nonfarm allocation");
        Check(Limit(reply, reserved.Subject, workers, day) == 0, "payer has no right to claim its own wages");
        if (root.TryGetProperty("ticket", out var ticket) && !string.IsNullOrWhiteSpace(ticket.GetString()))
        {
            string other = "arrival/" + Uri.EscapeDataString(ticket.GetString());
            Check(Limit(reply, other, workers, day) == 0, "migration ticket cannot claim a regional trial");
            string original = reply.Source;
            reply.Source = "group:" + other;
            Check(Limit(reply, holder, workers, day) == 0, "another group cannot accept for the wage holder");
            reply.Source = original;
        }
        reply.Values.Text["approach"] = "renew_paid_work";
        Check(Limit(reply, holder, workers, day) == 0, "renewal cannot use conditional trial");
    }
}
