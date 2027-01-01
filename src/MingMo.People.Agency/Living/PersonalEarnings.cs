using System.Collections.Generic;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    public sealed partial class Resident
    {
        // The destination is the worker's reading of the words when heard.
        // Neither agreeing to work nor seeing somebody else finish earns pay.
        readonly List<(long Payer, Aim Goal, long Destination, Compensation Pay, long From, long Until)>
            promisedWork = new List<(long, Aim, long, Compensation, long, long)>();
        readonly List<(long Payer, string Action, long Destination, Compensation Pay, long At)>
            outstandingPay = new List<(long, string, long, Compensation, long)>();

        internal void AcceptTerms(Utterance own)
        {
            if (own.Pay == null || !Language.AnswersRequest(own)) return;
            var request = Language.HeardLines().Single(h => h.Id == own.Reference);
            var goal = Interpretation(own.Target, own.Action);
            if (goal == null || !(request.PayTarget is long destination)) return;
            promisedWork.Add((own.To, goal, destination, own.Pay, own.At + own.Parts.Count,
                own.Due ?? long.MaxValue));
        }

        void ReleaseUnworked(long obj, string property, long quantity)
        {
            if (promisedWork.Count != 0)
                promisedWork.RemoveAll(w => w.Goal.Object == obj && w.Goal.Property == property &&
                    w.Goal.Reached(quantity));
        }

        internal void Performed(Proposal own, long now)
        {
            if (promisedWork.Count == 0) return;
            promisedWork.RemoveAll(w => w.Until < now);
            foreach (var item in own.Observed)
            {
                var (obj, property) = item.Key;
                var (before, after) = item.Value;
                var matches = promisedWork.Where(w => w.From < now &&
                    w.Goal.Object == obj && w.Goal.Property == property &&
                    !w.Goal.Reached(before) && w.Goal.Reached(after)).Take(2).ToArray();
                if (matches.Length == 1)
                {
                    var work = matches[0];
                    outstandingPay.Add((work.Payer, work.Goal.Effect, work.Destination, work.Pay, now));
                }
                // A single observed change cannot identify multiple clients.
                ReleaseUnworked(obj, property, after);
            }
        }

        public void SawIncome(long payer, long obj, string property, long after, long now)
        {
            if (outstandingPay.Count == 0 || !seen.TryGetValue((obj, property), out long before) ||
                before < 0 || after <= before) return;
            var matching = outstandingPay.Where(w => w.Payer == payer && w.At < now &&
                w.Destination == obj && w.Pay.Property == property && w.Pay.Amount == after - before)
                .Take(2).ToArray();
            if (matching.Length == 1) outstandingPay.Remove(matching[0]);
        }

        internal bool AwaitingPay(long payer, string action) =>
            outstandingPay.Any(w => w.Payer == payer && w.Action == action);
    }
}
