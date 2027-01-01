using System.Linq;
using MingMo.People.Agency.Living;

namespace MingMo.Core.People.Living
{
    internal sealed partial class Town
    {
        // Check the work after expiring changes at this instant have settled.
        // An operation can have a different name from the effect it produces.
        void CheckUndertakings(long now, Work work, Inhabitant actor)
        {
            if (spoken.Count == 0) return;
            var receipt = Results[work.Id];
            bool Realized(Aim aim) => aim != null && receipt.Changes.Any(c =>
                c.Object == aim.Object && c.Property == aim.Property &&
                !aim.Reached(c.Before) && aim.Reached(Quantities[(c.Object, c.Property)]));

            bool Delivered(Utterance promise)
            {
                if (promise.Speaker != actor.Id || promise.Clause != null || promise.Due < now ||
                    promise.At + promise.Parts.Count > now) return false;
                if (actor.Mind.Understands(promise.Action))
                    return Realized(actor.Mind.Interpretation(promise.Target, promise.Action));
                // A literal act, with no separately understood result.
                return promise.Action == work.Rule.Name &&
                    receipt.Changes.Any(c => c.Object == promise.Target && c.Before != Quantities[(c.Object, c.Property)]);
            }

            // A receipt cannot distinguish two beneficiaries of the same
            // undertaking. Nor can restating the undertaking multiply the work.
            if (promises.Count != 0)
                foreach (var group in promises.Values.Where(Delivered).ToLookup(p => (p.Target, p.Action)))
                {
                    if (group.Count() != 1) continue;
                    var own = group.Single();
                    promises.Remove(own.Id);
                    if (!agreed.TryGetValue(own.Id, out long reply)) continue;
                    agreed.Remove(own.Id);
                    var requester = people[own.To].Mind;
                    if (!requester.Understands(own.Action) ||
                        Realized(requester.Interpretation(own.Target, own.Action))) kept.Add(reply);
                }

            // A witness knows neither the private proposal nor the promise
            // ledger. Only an effect they recognize on a watched object counts.
            foreach (var witness in people.Values)
            {
                if (!Meets(witness, actor) || witness.Body?.Alive == false) continue;
                var language = witness.Mind.Language;
                foreach (long obj in receipt.Changes.Select(c => c.Object).Distinct())
                {
                    if (!witness.Watched.Contains(obj)) continue;
                    foreach (var effect in language.ExpectedFrom(actor.Id, obj))
                        if (Realized(witness.Mind.Interpretation(obj, effect)))
                            language.WitnessWork(work.Id, now, actor.Id, obj, effect);
                }
            }
        }
    }
}
