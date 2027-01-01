using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.People.Agency.Living;

namespace MingMo.Core.People.Living
{
    public sealed partial class TownAudit
    {
        public IReadOnlyList<(long Promise, long Attempt)> Repairs => town.Repairs;
    }

    internal sealed partial class Town
    {
        readonly HashSet<long> renewed = new HashSet<long>();
        readonly List<(long Promise, long Attempt)> repairs = new List<(long, long)>();
        internal IReadOnlyList<(long Promise, long Attempt)> Repairs => repairs.AsReadOnly();

        // The missed date stays missed. Only the original requester's complete
        // confirmation can motivate a new, undated attempt to make good.
        void ReconsiderLapse(Inhabitant listener, HearingRecord heard, long? reference, long now)
        {
            if (listener.Player || !(reference is long id)) return;
            var question = spoken.SingleOrDefault(u => u.Id == id && u.Speaker == listener.Id &&
                u.Complete && u.Kind == Saying.Clarify && u.To == heard.Speaker);
            if (!(question?.Reference is long old) || !promises.TryGetValue(old, out var prior) ||
                !listener.Mind.ResumeFavour(prior, question, heard, now)) return;
            renewed.Add(old);
            listener.Dirty = true;
        }

        void RecordRepair(Inhabitant actor, Work work, Func<Aim, bool> realized)
        {
            if (renewed.Count == 0) return;
            var candidates = promises.Values.Where(p => p.Speaker == actor.Id &&
                realized(actor.Mind.Interpretation(p.Target, p.Action))).ToLookup(p => (p.Target, p.Action));
            foreach (var group in candidates)
            {
                if (group.Count() != 1) continue;
                long id = group.Single().Id;
                if (!renewed.Remove(id)) continue;
                promises.Remove(id);
                var prior = group.Single();
                var requester = people[prior.To].Mind;
                if (agreed.TryGetValue(id, out long reply) && (!requester.Understands(prior.Action) ||
                    realized(requester.Interpretation(prior.Target, prior.Action)))) repairs.Add((reply, work.Id));
                agreed.Remove(id);
            }
        }
    }
}
