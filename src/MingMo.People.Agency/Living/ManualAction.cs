using System;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    public sealed partial class Resident
    {
        // Choosing an action supplies neither a motive nor evidence for a
        // habit. Knowledge of the technique and objects is still personal.
        public Proposal ManualAction(long operation)
        {
            var step = methods.Repeatable.SingleOrDefault(s => s.Id == operation);
            if (step == null ||
                imitations.ContainsKey(operation) && step.Requirements.Any(r =>
                    !seen.TryGetValue((r.Object, r.Property), out long n) || n != r.Min) ||
                step.Requirements.Any(r => !seen.ContainsKey((r.Object, r.Property))) ||
                step.Changes.Any(c => !seen.ContainsKey((c.Object, c.Property)))) return null;
            return new Proposal("manual", Array.Empty<Aim>(), step) { ChosenBy = trialOwner };
        }
    }
}
