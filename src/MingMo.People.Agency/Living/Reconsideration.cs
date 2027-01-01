using System.Linq;

namespace MingMo.People.Agency.Living
{
    public sealed partial class Resident
    {
        long? reviewingStep;
        bool reviewingAvailable;

        // A price is a transfer still owed, not a stock target somebody
        // else can satisfy. A temporary benefit can already need renewal.
        bool AlreadyMet(Aim aim, long now) =>
            aim.Payment == null && seen.TryGetValue((aim.Object, aim.Property), out long value) &&
            aim.Reached(value) && !NeedsRenewal(aim, now);

        public bool ShouldStop(Proposal active, long now, long place, long effort)
        {
            if (active?.Step == null || active.Concerns.Count == 0 ||
                now < 0 || place <= 0 || effort <= 0) return false;
            long id = active.Step.Id;
            bool hadCredit = pauses.TryGetValue(id, out var oldCredit);
            var oldReview = reconsider;
            var oldStep = reviewingStep;
            bool oldAvailable = reviewingAvailable;
            try
            {
                // Credit elapsed effort against the actor's own estimate.
                // Exceeding that estimate does not establish completion.
                Pause(active.Step, effort);
                reviewingStep = id;
                reviewingAvailable = false;
                var next = Consider(now, place);
                if (reviewingAvailable)
                {
                    // The opening may still serve a different purpose. Keep
                    // it unless deliberation actually chooses another first.
                    return next.Step != null && next.Step.Id != id;
                }

                // Losing a slot on paper does not by itself invalidate a
                // running action. Require evidence that every end is met.
                return active.Concerns.All(aim => AlreadyMet(aim, now));
            }
            finally
            {
                if (hadCredit) pauses[id] = oldCredit;
                else pauses.Remove(id);
                reconsider = oldReview;
                reviewingStep = oldStep;
                reviewingAvailable = oldAvailable;
            }
        }
    }
}
