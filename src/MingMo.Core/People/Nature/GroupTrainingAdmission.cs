using System;
using System.Linq;

namespace MingMo.Core.People.Nature
{
    // This reader takes a committed World fact. It does not issue an offer,
    // prove authority or turn an uncommitted intent into admission.
    public sealed class GroupTrainingAdmission
    {
        public const string Topic = "resident_group_training_admitted";
        public string Id { get; }
        public string Region { get; }
        public string Group { get; }
        public string Provider { get; }
        public int StartMonth { get; }
        public long Seats { get; }

        private GroupTrainingAdmission(string id, string region, string group, string provider,
            int startMonth, long seats)
        {
            Id = id;
            Region = region;
            Group = group;
            Provider = provider;
            StartMonth = startMonth;
            Seats = seats;
        }

        public static GroupTrainingAdmission Read(Fact committed, string region, int month)
        {
            if (committed == null || month <= 1 || committed.Topic != Topic ||
                committed.Subject != region || committed.S("region") != region ||
                committed.N("as_of", -1) != month - 1 || committed.N("start_month", -1) != month)
                return null;

            string group = committed.S("group"), provider = committed.S("provider");
            string offer = committed.S("offer"), accepted = committed.S("group_acceptance");
            string authority = committed.S("authority");
            string[] proof = { offer, accepted, authority };
            long seats = committed.N("seats", -1);
            if (string.IsNullOrWhiteSpace(committed.Basis) ||
                string.IsNullOrWhiteSpace(group) || string.IsNullOrWhiteSpace(provider) || group == provider ||
                proof.Any(string.IsNullOrWhiteSpace) || proof.Distinct(StringComparer.Ordinal).Count() != proof.Length ||
                proof.Any(id => id == committed.Basis || !committed.Refs.Contains(id)) ||
                seats <= 0 || seats > committed.N("offered", -1) || seats > committed.N("accepted", -1))
                return null;

            return new GroupTrainingAdmission(committed.Basis, region, group, provider, month, seats);
        }
    }
}
