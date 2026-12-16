using System;
using MingMo.Core.People.Nature;
using MingMo.Core.People.LocalContact;

namespace MingMo.Core.People.Livelihood
{
    // A projection of already verified domain facts. It cannot grant worker
    // standing, certify the employer's control, reserve hours or move silver.
    public sealed class AddressedWorkOffer
    {
        public const string Topic = "group_paid_work_offer";
        public const string StandingTopic = "group_paid_work_standing";

        private readonly Observation notice;

        private AddressedWorkOffer(Observation notice, Fact offer, Fact standing, long hours)
        {
            this.notice = WorldSave.Copy(notice);
            Holder = offer.S("recipient");
            Region = offer.Subject;
            OfferId = offer.Basis;
            BusinessKey = offer.S("business_key");
            Payer = offer.S("payer");
            PriorReceiptId = offer.S("prior_receipt");
            EmployerAuthorityId = offer.S("authority");
            WorkerStandingId = standing.Basis;
            AvailableHours = hours;
            UnitWage = offer.N("unit_wage");
            ValidThroughMonth = offer.N("valid_until");
        }

        public string Holder { get; }
        public string Region { get; }
        public string OfferId { get; }
        public string BusinessKey { get; }
        public string Payer { get; }
        public string PriorReceiptId { get; }
        public string EmployerAuthorityId { get; }
        public string WorkerStandingId { get; }
        public long AvailableHours { get; }
        public long UnitWage { get; }
        public long ValidThroughMonth { get; }
        public Observation Notice => WorldSave.Copy(notice);

        // Employer offer and worker standing must be projected from the
        // authoritative world. A delivered copy must refer to the very same
        // earlier offer and stable business; it cannot create either authority.
        public static AddressedWorkOffer Read(Observation notice, Fact employerOffer,
            Fact workerStanding, Account payer, Account payee, int month)
        {
            var region = employerOffer?.Subject ?? "";
            return ReadEligible(notice, employerOffer, workerStanding, payer, payee, month,
                "wage:" + region + ":" + WageLivelihoodRules.Group, long.MaxValue);
        }

        // The account and standing are explicit legal projections supplied by
        // the caller. Arrival proves a headcount bound; it never creates them.
        public static AddressedWorkOffer ReadArrival(Observation notice, Fact employerOffer,
            Fact workerStanding, Account payer, Account payee, WorldState committed, string ticketId, int month)
        {
            if (committed == null || committed.Month != month - 1 || month <= 1 || workerStanding == null)
                return null;
            var presence = ResidentArrivalPresence.Read(committed, ticketId, committed.Month);
            if (presence == null || presence.Lower <= 0 || presence.Region != employerOffer?.Subject ||
                workerStanding.S("ticket") != ticketId || workerStanding.S("arrival_group") != presence.Group ||
                workerStanding.S("read_cutoff") != presence.Cutoff ||
                workerStanding.N("as_of") != presence.AtMonth ||
                !workerStanding.Refs.Contains(ticketId) || !workerStanding.Refs.Contains(presence.Group) ||
                !workerStanding.Refs.Contains(presence.Cutoff))
                return null;
            string holder = "arrival/" + Uri.EscapeDataString(ticketId);
            bool daily = notice?.Values != null && CommittedDelivery.Dated(notice.Values);
            if (daily)
            {
                employerOffer = CommittedDelivery.ReadOffer(committed, notice, ticketId, committed.Day);
                if (employerOffer == null || !committed.Accounts.TryGetValue(notice.Source, out payer)) return null;
                committed.Accounts.TryGetValue(holder, out payee);
            }
            return ReadEligible(notice, employerOffer, workerStanding, payer, payee, month, holder, presence.Lower, daily);
        }

        private static AddressedWorkOffer ReadEligible(Observation notice, Fact employerOffer, Fact workerStanding,
            Account payer, Account payee, int month, string holder, long presentHours, bool daily = false)
        {
            if (employerOffer == null || workerStanding == null || payer == null || (!daily && payee == null) ||
                month <= 0 || payer.Id == holder || employerOffer.Topic != Topic ||
                workerStanding.Topic != StandingTopic || notice?.Values == null)
                return null;

            string region = employerOffer.Subject;
            string business = employerOffer.S("business_key");
            string employerRight = employerOffer.S("authority");
            long unitWage = employerOffer.N("unit_wage");
            if (region.Length == 0 || employerOffer.Basis.Length == 0 || business.Length == 0 ||
                employerRight.Length == 0 || !employerOffer.Refs.Contains(employerRight) ||
                !payer.Id.StartsWith("private:" + region + ":", StringComparison.Ordinal) ||
                payer.Id.Length <= ("private:" + region + ":").Length || payer.Location != region ||
                (payee != null && (payee.Id != holder || payee.Location != region)) ||
                employerOffer.S("payer") != payer.Id || employerOffer.S("recipient") != holder ||
                employerOffer.S("task").Length == 0 || unitWage <= 0 ||
                employerOffer.N("hours") <= 0 || employerOffer.N("spendable") <= 0)
                return null;

            if (!MatchesStanding(workerStanding, region, holder, employerOffer.S("task"), month) ||
                !MatchesDelivery(notice, employerOffer, "group:" + holder, month, daily))
                return null;

            // Caller projects the uncommitted authorized share; the general
            // account balance remains a second ceiling, never a source of rights.
            if (payer.Silver < 0 || payer.WorkingCapital < 0 || payer.WorkingCapital > payer.Silver)
                return null;
            long spendable = Math.Min(employerOffer.N("spendable"), payer.Silver - payer.WorkingCapital);
            long hours = Math.Min(spendable / unitWage,
                Math.Min(employerOffer.N("hours"), Math.Min(workerStanding.N("available_hours"), presentHours)));
            return hours > 0 ? new AddressedWorkOffer(notice, employerOffer, workerStanding, hours) : null;
        }

        private static bool MatchesStanding(Fact standing, string region, string holder, string task, int month)
        {
            string right = standing.S("authority");
            return standing.Subject == region && standing.Basis.Length > 0 &&
                right.Length > 0 && standing.Refs.Contains(right) && standing.S("recipient") == holder &&
                standing.S("address") == "group:" + holder && standing.S("task") == task &&
                standing.N("as_of") > 0 && standing.N("as_of") < month &&
                standing.N("valid_until") >= month && standing.N("available_hours") > 0;
        }

        internal static bool MatchesDelivery(Observation notice, Fact offer, string address, int month, bool daily)
        {
            var row = notice.Values;
            return notice.Status == "received" && notice.Topic == Topic && notice.Id.Length > 0 &&
                notice.Source == offer.S("payer") && notice.Recipient == address && notice.SourceMonth > 0 &&
                notice.SourceMonth == offer.N("as_of") && (daily || (!CommittedDelivery.Dated(row) &&
                notice.SourceMonth < notice.ReceivedMonth && notice.ReceivedMonth < month)) && offer.N("valid_until") >= month &&
                row.S("business_key") == offer.S("business_key") && row.S("offer") == offer.Basis &&
                row.S("region") == offer.Subject && row.S("payer") == offer.S("payer") &&
                row.S("recipient") == offer.S("recipient") && row.S("task") == offer.S("task") &&
                row.S("prior_receipt") == offer.S("prior_receipt") &&
                (offer.S("prior_receipt").Length == 0 || row.Refs.Contains(offer.S("prior_receipt"))) &&
                row.N("hours") == offer.N("hours") && row.N("unit_wage") == offer.N("unit_wage") &&
                row.N("as_of") == offer.N("as_of") && row.N("valid_until") == offer.N("valid_until") &&
                row.Refs.Contains(offer.Basis);
        }
    }
}
