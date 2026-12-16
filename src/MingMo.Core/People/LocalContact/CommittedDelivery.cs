using System;
using System.Linq;
using MingMo.Core.People.Livelihood;
using MingMo.Core.People.Nature;

namespace MingMo.Core.People.LocalContact
{
    // Daily employment mail is backed by the issuing office's live row
    // until closing and by its single archived fact thereafter.
    public static class CommittedDelivery
    {
        internal static bool Dated(Record data) =>
            data.Numbers.ContainsKey("sent_day") || data.Numbers.ContainsKey("due_day") ||
            data.Numbers.ContainsKey("received_day") || data.Text.ContainsKey("received_commit");

        internal static bool CurrentCopy(WorldState state, Observation mail)
        {
            var key = string.Join("/", new[] { mail.Recipient, mail.Topic, mail.Source,
                mail.Values.S("observation_key") }.Select(Uri.EscapeDataString));
            return mail.Values.S("observation_key") == mail.Values.S("business_key") &&
                state.Known.TryGetValue(key, out var current) && current.Id == mail.Id &&
                WorldSave.Digest(current) == WorldSave.Digest(mail) &&
                state.Known.Values.Count(copy => copy.Id == mail.Id) == 1;
        }

        public static Fact ReadOffer(WorldState closed, Observation notice, string ticket, int cutoffDay)
        {
            if (closed == null || notice?.Values == null || cutoffDay != closed.Day ||
                !CurrentCopy(closed, notice)) return null;
            return TraceOffer(closed, notice, ticket, cutoffDay);
        }

        // A later payroll audit traces the original letter. It cannot require
        // an old offer to remain the latest message in the recipient's inbox.
        internal static Fact TraceOffer(WorldState closed, Observation notice, string ticket, int cutoffDay)
        {
            if (string.IsNullOrWhiteSpace(ticket) || cutoffDay <= 0 || cutoffDay > closed.Day ||
                !closed.FlowPools.TryGetValue(ticket, out var arrival) || arrival.Id != ticket ||
                arrival.Kind != "migration" || arrival.Status != "settled" ||
                !closed.SignalPools.TryGetValue(notice.Id, out var mail) || mail.Id != notice.Id ||
                mail.Topic != AddressedWorkOffer.Topic || mail.Status != "received" ||
                WorldSave.Digest(mail) != WorldSave.Digest(notice)) return null;
            var data = mail.Values;
            long sent = data.N("sent_day"), due = data.N("due_day"), reached = data.N("received_day");
            string id = data.S("offer"), holder = "arrival/" + Uri.EscapeDataString(ticket);
            if (sent <= arrival.SettledMonth * 30L || sent >= due || due > reached || reached > cutoffDay ||
                data.N("valid_until") > int.MaxValue / 30 || data.N("valid_until") <= 0 ||
                data.N("work_day") <= cutoffDay || data.N("work_day") > data.N("valid_until") * 30L ||
                mail.SourceMonth != (sent - 1) / 30 + 1 || mail.DueMonth != (due - 1) / 30 + 1 ||
                mail.ReceivedMonth != (reached - 1) / 30 + 1 ||
                !ResidentArrivalReview.DayStamp(mail.BatchId, sent) ||
                !ResidentArrivalReview.DayStamp(data.S("received_commit"), reached) ||
                mail.Recipient != "group:" + holder || data.S("recipient") != holder ||
                data.S("ticket") != ticket || data.S("region") != arrival.Destination ||
                data.S("business_key").Length == 0 || data.S("observation_key") != data.S("business_key") ||
                !id.StartsWith(AddressedWorkOffer.Topic + "/", StringComparison.Ordinal) ||
                !closed.Accounts.TryGetValue(mail.Source, out var payer) || payer.Id != mail.Source ||
                payer.Location != arrival.Destination ||
                !payer.Id.StartsWith("private:" + payer.Location + ":", StringComparison.Ordinal)) return null;
            Fact source;
            if (mail.SourceMonth <= closed.Month)
            {
                if (!closed.Batches.TryGetValue(mail.SourceMonth, out var batch) || batch.Month != mail.SourceMonth ||
                    batch.CutoffExclusive != batch.Month * 30L || batch.CutoffExclusive > closed.Day ||
                    !batch.Facts.TryGetValue(mail.Topic, out var facts)) return null;
                var rows = facts.Where(f => f.Basis == id).Take(2).ToArray();
                if (rows.Length != 1 || rows[0].Topic != mail.Topic || rows[0].Subject != payer.Location) return null;
                source = rows[0];
            }
            else
            {
                if (mail.SourceMonth != closed.Month + 1 || !closed.Domains.TryGetValue("public", out var office) ||
                    !office.Rows.TryGetValue(id, out var row)) return null;
                source = new Fact { Topic = mail.Topic, Basis = id, Subject = row.S("region"),
                    Numbers = row.Numbers, Text = row.Text, Refs = row.Refs };
            }
            if (source.S("ticket") != ticket || source.S("region") != payer.Location ||
                source.S("sent_commit") != mail.BatchId || source.N("sent_day") != sent ||
                string.IsNullOrWhiteSpace(source.S("authority")) || !source.Refs.Contains(source.S("authority")) ||
                source.N("work_day") != data.N("work_day") || source.N("hours_per_applicant") != data.N("hours_per_applicant") ||
                source.S("required_qualification") != data.S("required_qualification") ||
                source.N("terms_version") != data.N("terms_version") || source.S("response") != data.S("response") ||
                !AddressedWorkOffer.MatchesDelivery(mail, source, mail.Recipient, (cutoffDay / 30) + 1, true))
                return null;
            return WorldSave.Copy(source);
        }
    }
}
