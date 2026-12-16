using System;
using System.Linq;
using MingMo.Core.People.Decisions;
using MingMo.Core.People.Nature;

namespace MingMo.Core.People.LocalContact
{
    // Evidence for asking a follow-up question. It does not establish
    // current eligibility or amend the original headcount letter.
    public sealed class ArrivalQualificationSupplement
    {
        private const string Topic = "arrival_qualification_result";
        private const string CheckTopic = "arrival_qualification_checked";
        public string Original { get; }
        public string Receipt { get; }
        public string Check { get; }
        public string Controller { get; }
        public long Lower { get; }
        public long RegisteredDay { get; }
        public long ReceivedDay { get; }

        private ArrivalQualificationSupplement(Observation original, Observation result)
        {
            Original = original.Id;
            Receipt = result.Id;
            Check = result.Values.S("qualification_check");
            Controller = result.Values.S("controller");
            Lower = result.Values.N("carried_qualified_lower");
            RegisteredDay = result.Values.N("sent_day");
            ReceivedDay = result.Values.N("received_day");
        }

        public static ArrivalQualificationSupplement Read(WorldState closed, string ticket, string originalId)
        {
            if (closed == null || string.IsNullOrWhiteSpace(ticket) || string.IsNullOrWhiteSpace(originalId) ||
                !closed.SignalPools.TryGetValue(originalId, out var original) || original.Id != originalId ||
                original.Topic != ArrivalVerification.ResultTopic || original.Values.S("ticket") != ticket ||
                original.Values.S("response") != "verified" || !ResidentArrivalReview.DailyDelivery(closed,original) ||
                original.Recipient != "group:arrival/" + Uri.EscapeDataString(ticket) ||
                original.Source != "region:" + original.Values.S("region")) return null;
            string Key(string topic) => string.Join("/",new[] { original.Recipient,topic,original.Source,ticket }
                .Select(Uri.EscapeDataString));
            if (!closed.Known.TryGetValue(Key(original.Topic),out var basis) ||
                WorldSave.Digest(original) != WorldSave.Digest(basis) ||
                !closed.Known.TryGetValue(Key(Topic),out var copy) ||
                !closed.SignalPools.TryGetValue(copy.Id,out var result) || result.Id != copy.Id ||
                result.Topic != Topic || result.Recipient != original.Recipient || result.Source != original.Source ||
                !ResidentArrivalReview.DailyDelivery(closed,result) || WorldSave.Digest(copy) != WorldSave.Digest(result))
                return null;
            var data = result.Values;
            string initial = data.S("original_request");
            string check = CheckTopic + "/" + Uri.EscapeDataString(ticket) + "/" + Uri.EscapeDataString(initial);
            long day = data.N("sent_day"), lower = data.N("carried_qualified_lower");
            if (data.S("response") != "reconciled" || data.S("qualification_check") != check ||
                lower <= 0 || lower > original.Values.N("people") || !data.Refs.Contains(check) ||
                !data.Refs.Contains(data.S("verification")) || !data.Refs.Contains(data.S("request")) ||
                day <= original.Values.N("received_day") || closed.Day > data.N("through_month") * 30L) return null;
            foreach (var name in new[] { "ticket","region","group","controller","verification","request","original_request" })
                if (string.IsNullOrWhiteSpace(data.S(name)) || data.S(name) != original.Values.S(name)) return null;
            Record row;
            if (result.SourceMonth <= closed.Month)
            {
                if (!closed.Batches.TryGetValue(result.SourceMonth,out var batch) ||
                    !batch.Facts.TryGetValue(CheckTopic,out var rows)) return null;
                var matches = rows.Where(f => f.Basis == check && f.Topic == CheckTopic).Take(2).ToArray();
                if (matches.Length != 1 || matches[0].Subject != data.S("region")) return null;
                row = matches[0];
            }
            else if (!closed.Domains.TryGetValue("public",out var office) ||
                !office.Rows.TryGetValue(check,out row)) return null;
            if (row.N("day") != day || row.N("carried_qualified_lower") != lower ||
                !row.Refs.Contains(data.S("verification")) || !row.Refs.Contains(data.S("request"))) return null;
            foreach (var name in new[] { "ticket","region","controller","request","original_request" })
                if (row.S(name) != data.S(name)) return null;
            var attachments = data.Refs.Where(id => row.Refs.Contains(id) &&
                closed.SignalPools.TryGetValue(id,out var mail) && mail.Topic == "arrival_qualification_attachment").Take(2).ToArray();
            if (attachments.Length != 1) return null;
            var filing = closed.SignalPools[attachments[0]];
            if (filing.Id != attachments[0] || filing.Source != original.Recipient || filing.Recipient != original.Source ||
                !ResidentArrivalReview.DailyDelivery(closed,filing) || !filing.Values.Refs.Contains(originalId) ||
                filing.Values.N("sent_day") <= original.Values.N("received_day") || filing.Values.N("received_day") >= day)
                return null;
            foreach (var name in new[] { "ticket","region","controller","request","original_request","verification" })
                if (filing.Values.S(name) != data.S(name)) return null;
            return new ArrivalQualificationSupplement(original,result);
        }
    }
}
