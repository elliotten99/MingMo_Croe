using System;
using System.Globalization;
using System.Linq;
using MingMo.Core.People.LocalContact;

namespace MingMo.Core.People.Nature
{
    public sealed class ArrivalReviewConfirmation
    {
        public string Group { get; }
        public string Ticket { get; }
        public string Region { get; }
        public int AtMonth { get; }
        public long People { get; }
        public string Request { get; }
        public string HostArrivalNotice { get; }
        public string Encounter { get; }
        public string Intent { get; }

        internal ArrivalReviewConfirmation(ResidentArrivalPresence present, long people, string request,
            string hostArrivalNotice,string encounter,string intent)
        {
            Group = present.Group;
            Ticket = present.Ticket;
            Region = present.Region;
            AtMonth = present.AtMonth;
            People = people;
            Request = request;
            HostArrivalNotice = hostArrivalNotice;
            Encounter = encounter;
            Intent = intent;
        }
    }

    public static class ResidentArrivalReview
    {
        public const string RequestTopic = "arrival_verification_request";

        internal static bool DayStamp(string token,long day)
        {
            if(string.IsNullOrWhiteSpace(token))return false;
            var parts=token.Split('/');
            return parts.Length==3 && parts[0]=="correspondence-day" && parts[1].Length==64 &&
                parts[1].All(c=>c>='0' && c<='9' || c>='a' && c<='f') &&
                parts[2]==day.ToString(CultureInfo.InvariantCulture);
        }

        internal static bool DailyDelivery(WorldState closed,Observation mail)
        {
            long sent=mail.Values.N("sent_day"),due=mail.Values.N("due_day"),day=mail.Values.N("received_day");
            string id=string.Join("/",new[]{"stat",mail.SourceMonth.ToString(CultureInfo.InvariantCulture),
                mail.Source,mail.Recipient,mail.Topic,mail.Values.S("ticket")}.Select(Uri.EscapeDataString));
            return mail.Status=="received" && mail.Id==id && sent>0 && sent<closed.Day && due==sent+1 &&
                day==due && day<=closed.Day && mail.SourceMonth==(sent-1)/30+1 &&
                mail.DueMonth==(due-1)/30+1 && mail.ReceivedMonth==mail.DueMonth &&
                DayStamp(mail.BatchId,sent) && DayStamp(mail.Values.S("received_commit"),day);
        }

        private static bool DeliveredRequest(WorldState closed,Observation mail,string host,FlowPool ticket)
        {
            if(!mail.Values.Numbers.ContainsKey("sent_day"))
                return ContactWorldEvidence.Received(mail,host,closed.Day)!=null &&
                    mail.ReceivedMonth<=closed.Month && closed.Batches.TryGetValue(mail.ReceivedMonth,out var reached) &&
                    reached.ReachedStatistics.Contains(mail.Id);
            if(mail.Recipient!=host || !DailyDelivery(closed,mail) ||
               !closed.Jurisdictions.TryGetValue(ticket.Destination,out var office) ||
               string.IsNullOrWhiteSpace(office.Controller) || mail.Values.S("controller")!=office.Controller ||
               office.ControllerSince>ticket.SettledMonth ||
               !closed.SignalPools.TryGetValue(mail.Values.S("encounter"),out var encounter) ||
               encounter.Topic!=Decisions.ArrivalVerification.OwnArrivalTopic || encounter.Status!="received" ||
               encounter.Source!=host || encounter.Recipient!=mail.Source || encounter.SourceMonth!=ticket.SettledMonth ||
               encounter.Id!=mail.Values.S("encounter") || encounter.Values.S("ticket")!=ticket.Id ||
               encounter.Values.S("group")!=mail.Values.S("group") ||
               encounter.Values.N("through_month")!=mail.Values.N("through_month") ||
               mail.Values.N("through_month")*30L<closed.Day ||
               encounter.ReceivedMonth<encounter.DueMonth || encounter.DueMonth<=ticket.SettledMonth ||
               !closed.Batches.TryGetValue(encounter.ReceivedMonth,out var prior) ||
               prior.CutoffExclusive>=mail.Values.N("sent_day") ||
               prior.ReachedStatistics.Count(id=>id==encounter.Id)!=1)return false;
            return true;
        }

        // A task-specific verification of arrival and current presence. It
        // awards no bed, household registration, qualification, or position.
        // World archives each ticket's verification once and owns delivery.
        public static ArrivalReviewConfirmation Verify(WorldState committed, ResidentArrivalPresence present,
            Observation request, string hostArrivalNotice)
        {
            if (committed == null || present == null || present.Lower <= 0 || present.AtMonth != committed.Month ||
                !committed.Batches.TryGetValue(committed.Month, out var cutoff) || cutoff.Id != present.Cutoff ||
                request == null || string.IsNullOrWhiteSpace(request.Id) ||
                !committed.SignalPools.TryGetValue(request.Id, out var archived) || archived.Id != request.Id)
                return null;

            string host = "region:" + present.Region;
            string group = "group:arrival/" + Uri.EscapeDataString(present.Ticket);
            if (archived.Topic != RequestTopic || archived.Source != group ||
                archived.Values == null ||
                !committed.FlowPools.TryGetValue(present.Ticket, out var ticket) ||
                archived.SourceMonth < ticket.SettledMonth || !DeliveredRequest(committed,archived,host,ticket) ||
                archived.Values.Numbers.ContainsKey("sent_day") && present.VerifiedDay!=committed.Day)
                return null;

            var values = archived.Values;
            string encounter = values.S("encounter"), intent = values.S("intent");
            long requested = values.N("people", -1);
            if (values.S("ticket") != present.Ticket || values.S("group") != present.Group ||
                values.S("region") != present.Region || values.S("business_key") != present.Ticket ||
                values.S("observation_key") != present.Ticket || !values.Refs.Contains(present.Ticket) ||
                string.IsNullOrWhiteSpace(encounter) || !values.Refs.Contains(encounter) ||
                string.IsNullOrWhiteSpace(intent) ||
                values.N("through_month", -1) < committed.Month ||
                requested <= 0 || requested > present.HistoricalArrivals)
                return null;

            var delivery = NativeParticipantEvidence.Read(committed, present.Ticket, host, hostArrivalNotice);
            if (delivery == null || delivery.Action != ParticipantAction.Arrival)
                return null;

            return new ArrivalReviewConfirmation(present, Math.Min(requested, present.Lower),
                archived.Id, delivery.Receipt, encounter, intent);
        }
    }
}
