namespace MingMo.Core.People.Living
{
    internal sealed partial class Town
    {
        void RecordIntake(Work work, Inhabitant recipient, long now)
        {
            long amount = work.Process.Intake;
            if (amount <= 0 || work.Process.Recipient != recipient.Id || work.Actor != recipient.Id ||
                recipient.Body?.Alive != true || recipient.Away || recipient.Place != work.Process.Site) return;
            var receipt = Receipt(work.Id, work.Actor, work.Kind);
            if (receipt == null || receipt.Until != now || receipt.Until <= receipt.From ||
                (receipt.Outcome != Result.Done && receipt.Outcome != Result.UnauthorizedUse)) return;

            // A drink may have cost another material in the same quantity.
            // Only a unique physical debit identifies the share that was used.
            (long Object, string Property)? source = null;
            foreach (var change in receipt.Changes)
            {
                if (change.Before - change.After != amount) continue;
                if (source.HasValue || work.Rule.Lifetime(change.Object, change.Property).HasValue) return;
                source = (change.Object, change.Property);
            }
            if (source.HasValue)
                recipient.Mind.RecordIntake(work.Id, recipient.Place, now,
                    source.Value.Object, source.Value.Property, amount);
        }
    }
}
