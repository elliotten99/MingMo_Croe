using System;
using System.Globalization;
using System.Linq;

namespace MingMo.Core.People.LocalContact
{
    // The receiving office's historical information, never the applicant's
    // knowledge, authority, present recognition or currently available labour.
    public sealed class ArrivalQualificationContact
    {
        public string Reason { get; }
        public string Receipt { get; }
        public long? ReportedLower { get; }
        public long? ReportedUpper { get; }

        private ArrivalQualificationContact(string reason, string receipt = "", long? lower = null, long? upper = null)
        {
            Reason = reason;
            Receipt = receipt;
            ReportedLower = lower;
            ReportedUpper = upper;
        }

        private static string Key(params string[] parts) => string.Join("/", parts.Select(Uri.EscapeDataString));

        private static bool Delivered(WorldState closed, FlowPool ticket, Observation report, string recipient)
        {
            var v = report.Values;
            bool daily = v.Numbers.ContainsKey("sent_day") || v.Numbers.ContainsKey("due_day") ||
                v.Numbers.ContainsKey("received_day") || v.Text.ContainsKey("received_commit");
            if (!daily)
                return NativeParticipantEvidence.Read(closed, ticket.Id, recipient, report.Id) != null &&
                    closed.Batches.TryGetValue(report.ReceivedMonth, out var cut) && cut.Month == report.ReceivedMonth &&
                    cut.CutoffExclusive <= closed.Day && cut.ReachedStatistics.Count(key => key == report.Id) == 1;

            // This local handover follows physical arrival by one day. No
            // monthly ReachedStatistics entry exists yet at the first read.
            long sent = v.N("sent_day"), due = v.N("due_day"), received = v.N("received_day");
            if (report.Status != "received" || report.Recipient != recipient || report.SourceMonth != ticket.SettledMonth ||
                v.S("origin") != ticket.Origin || v.S("destination") != ticket.Destination ||
                closed.Accounts[ticket.Origin].Location != ticket.Origin ||
                closed.Accounts[ticket.Destination].Location != ticket.Destination ||
                !v.Refs.Contains(ticket.Id) || v.N("people") < ticket.People ||
                sent != closed.Batches[ticket.SettledMonth].CutoffExclusive || due != sent + 1 ||
                received < due || received > closed.Day || report.DueMonth != (due - 1) / 30 + 1 ||
                report.ReceivedMonth != (received - 1) / 30 + 1)
                return false;

            // World owns the intervention prefix/config needed to authenticate
            // the token by replay. Check its day binding here and require the
            // very same committed envelope in Known below.
            string[] stamp = v.S("received_commit").Split('/');
            if (stamp.Length != 3 || stamp[0] != "correspondence-day" || stamp[1].Length != 64 ||
                stamp[1].Any(c => !(c >= '0' && c <= '9' || c >= 'a' && c <= 'f')) ||
                stamp[2] != received.ToString(CultureInfo.InvariantCulture)) return false;

            if (report.ReceivedMonth > closed.Month)
                return !closed.Batches.ContainsKey(report.ReceivedMonth) && closed.Day < report.ReceivedMonth * 30L;
            return closed.Batches.TryGetValue(report.ReceivedMonth, out var summary) &&
                summary.Month == report.ReceivedMonth && summary.CutoffExclusive == report.ReceivedMonth * 30L &&
                summary.CutoffExclusive <= closed.Day && summary.ReachedStatistics.Count(id => id == report.Id) == 1;
        }

        // Pass the previous committed close, never the current day's draft.
        public static ArrivalQualificationContact Read(WorldState closed, string ticketId, string recipient, string requirement) =>
            Read(closed, ticketId, recipient, requirement, false);

        // Only this office may consult its own prior committed read for the
        // exact same matter. A later notice did not revoke the original record.
        internal static ArrivalQualificationContact OfficeRecord(WorldState closed, string ticketId, string recipient)
        {
            var match = Read(closed, ticketId, recipient, "qualified", true);
            if (match.Reason != "") return match;
            return ReadByOffice(closed, closed.FlowPools[ticketId], closed.SignalPools[match.Receipt], match)
                ? match : new ArrivalQualificationContact("no_same_ticket_read", match.Receipt);
        }

        private static bool ReadByOffice(WorldState closed, FlowPool ticket, Observation report, ArrivalQualificationContact match)
        {
            const string topic = "arrival_qualification_contact";
            if (!closed.Batches.TryGetValue(report.ReceivedMonth, out var batch) ||
                !batch.Facts.TryGetValue(topic, out var facts)) return false;
            var rows = facts.Where(f => f.S("ticket") == ticket.Id).Take(2).ToArray();
            if (rows.Length != 1) return false;
            var row = rows[0];
            long day = report.Values.N("received_day");
            return day > 0 && row.Topic == topic && row.Subject == ticket.Destination &&
                row.Basis == topic + "/" + Uri.EscapeDataString(ticket.Id) &&
                row.S("region") == ticket.Destination && row.S("recipient") == report.Recipient &&
                row.S("receipt") == report.Id && row.Refs.Contains(report.Id) && row.Refs.Contains(ticket.Id) &&
                row.S("reason") == match.Reason && row.N("reported_lower", -1) == match.ReportedLower &&
                row.N("reported_upper", -1) == match.ReportedUpper &&
                row.N("read_day") == day && row.N("day") == day + 1 && day + 1 <= closed.Day;
        }

        private static ArrivalQualificationContact Read(WorldState closed, string ticketId, string recipient,
            string requirement, bool officeRecord)
        {
            const string topic = "migration_arrived", prefix = "people_group/";
            if (closed == null || string.IsNullOrWhiteSpace(ticketId) ||
                !closed.FlowPools.TryGetValue(ticketId, out var ticket) || recipient != "region:" + ticket.Destination ||
                ticket.Kind != "migration" || TransferContact.Read(closed, ticketId)?.Arrival == null)
                return new ArrivalQualificationContact("no_local_arrival");

            string source = "region:" + ticket.Origin;
            string id = Key("stat", ticket.SettledMonth.ToString(CultureInfo.InvariantCulture), source, recipient, topic, "");
            if (!closed.SignalPools.TryGetValue(id, out var report) || report.Id != id || report.Topic != topic || report.Source != source ||
                report.BatchId != closed.Batches[ticket.SettledMonth].Id || report.Values.N("as_of") != ticket.SettledMonth ||
                report.Values.S("observation_key") != "" ||
                !Delivered(closed, ticket, report, recipient))
                return new ArrivalQualificationContact("no_received_arrival_report");
            if (!closed.Known.TryGetValue(Key(recipient, topic, source, ""), out var known) ||
                !closed.SignalPools.TryGetValue(known.Id, out var latest) ||
                WorldSave.Digest(known) != WorldSave.Digest(latest) ||
                (known.Id != id && (!officeRecord || known.Source != source || known.Recipient != recipient ||
                    known.Topic != topic || known.SourceMonth <= report.SourceMonth || known.Status != "received" ||
                    known.Values.N("received_day") <= report.Values.N("received_day") ||
                    known.Values.N("received_day") > closed.Day)))
                return new ArrivalQualificationContact("no_current_arrival_report");

            // World.AddSignal combines same-origin arrivals. The common receipt
            // discloses no link between a particular ticket and its skill slice.
            var values = report.Values;
            if (values.Refs.Count != 1 || values.N("people") != ticket.People)
                return new ArrivalQualificationContact("pooled_arrivals", id);
            if (values.Numbers.Keys.Count(k => k.StartsWith(prefix, StringComparison.Ordinal)) != ticket.PeopleGroups.Count ||
                ticket.PeopleGroups.Any(kv => values.N(prefix + kv.Key, -1) != kv.Value))
                return new ArrivalQualificationContact("composition_not_reconciled", id);
            if (requirement != "qualified" && requirement != "clerical" && requirement != "other_qualified")
                return new ArrivalQualificationContact("unsupported_requirement", id);

            bool detailed = ticket.PeopleGroups.Keys.Any(k => ResidentGroupSampling.GroupNames.Contains(k));
            if (detailed)
            {
                long count = requirement == "qualified"
                    ? checked(values.N(prefix + "clerical") + values.N(prefix + "other_qualified"))
                    : values.N(prefix + requirement);
                return new ArrivalQualificationContact(count == 0 ? "no_reported_match" : "", id, count, count);
            }

            // Unknown is never proof of a negative. A coarse certificate cannot
            // identify a clerical worker, even when everyone is qualified.
            long confirmed = values.N(prefix + "qualified");
            if (confirmed == 0 || requirement != "qualified")
                return new ArrivalQualificationContact("unknown_arrival_qualification", id);
            return new ArrivalQualificationContact("", id, confirmed, ticket.People);
        }
    }
}
