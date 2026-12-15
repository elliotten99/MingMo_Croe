using System;

namespace MingMo.Core.People.LocalContact
{
    // Legacy receipts refer to whole districts, institutions and account holders.
    // Keep their granularity and use only the day of a real, closed monthly batch.
    public static class ContactWorldEvidence
    {
        private static int ClosedDay(int month) => checked(month*30);

        public static ContactEvidence MigrationArrival(FlowPool pool, int asOfDay)
        {
            if (pool==null || pool.Kind!="migration" || pool.Status!="settled" || pool.People<=0 ||
                pool.Route.Count==0 || string.IsNullOrWhiteSpace(pool.Id) || string.IsNullOrWhiteSpace(pool.BatchId) ||
                string.IsNullOrWhiteSpace(pool.Origin) || string.IsNullOrWhiteSpace(pool.Destination) ||
                pool.Origin==pool.Destination || pool.StartMonth<=0 || pool.DueMonth<=pool.StartMonth ||
                pool.SettledMonth<pool.DueMonth || ClosedDay(pool.SettledMonth)>asOfDay) return null;
            return ContactEvidence.ArrivedInRegion(pool.Id,pool.Destination,ClosedDay(pool.SettledMonth));
        }

        public static ContactEvidence Received(Observation notice, string addressee, int asOfDay)
        {
            if(string.IsNullOrWhiteSpace(addressee) || !(addressee.StartsWith("region:",StringComparison.Ordinal) ||
                addressee.StartsWith("polity:",StringComparison.Ordinal) || addressee.StartsWith("treasury:",StringComparison.Ordinal)))return null;
            if(notice==null || notice.Status!="received" || notice.Recipient!=addressee ||
                string.IsNullOrWhiteSpace(notice.Id) || string.IsNullOrWhiteSpace(notice.BatchId) ||
                string.IsNullOrWhiteSpace(notice.Source) || string.IsNullOrWhiteSpace(addressee) ||
                notice.SourceMonth<=0 || notice.DueMonth<=notice.SourceMonth ||
                notice.ReceivedMonth<notice.DueMonth || ClosedDay(notice.ReceivedMonth)>asOfDay) return null;
            return ContactEvidence.Delivered(notice.Id,notice.Recipient,ClosedDay(notice.ReceivedMonth));
        }

        public static ContactEvidence OpenCredit(CreditAccount credit, string holder, int committedDay)
        {
            if(credit==null || string.IsNullOrWhiteSpace(holder) || string.IsNullOrWhiteSpace(credit.Id) ||
                (holder!=credit.Lender && holder!=credit.Borrower) || credit.OpenedMonth<=0 ||
                ClosedDay(credit.OpenedMonth)>committedDay || credit.DueMonth<credit.OpenedMonth ||
                credit.Repaid<0 || credit.InRepayment<0 || credit.Principal<=credit.Repaid ||
                credit.InRepayment>credit.Principal-credit.Repaid) return null;
            // A repayment in transit is still outstanding until the lender receives it.
            return ContactEvidence.HolderDebt(credit.Id,holder,committedDay,ClosedDay(credit.DueMonth));
        }
    }
}
