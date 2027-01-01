using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    public sealed partial class Background
    {
        internal readonly Dictionary<string, Compensation> Prices = new Dictionary<string, Compensation>();

        // Terms this person is willing to offer, not an instruction to hire.
        public void OfferFor(string effect, Compensation terms) =>
            Prices.Add(Operation.Text(effect), terms ?? throw new ArgumentNullException(nameof(terms)));
    }

    public sealed partial class Listener
    {
        internal HearingRecord ExpectedWork(long other, long target, string action)
        {
            if (conversation != null &&
                conversation.Expected.TryGetValue((other, target, action), out var promise)) return promise;
            return null;
        }
    }

    public sealed partial class Resident
    {
        readonly Dictionary<string, Compensation> prices;
        readonly Dictionary<long, HearingRecord> earned = new Dictionary<long, HearingRecord>();

        public bool WantsPay(HearingRecord request, long now, long place)
        {
            var terms = request.Pay;
            if (!request.Complete || request.To != Person || terms == null ||
                AwaitingPay(request.Speaker, request.Action) || !(request.PayTarget is long target) ||
                !seen.TryGetValue((target, terms.Property), out long current)) return false;
            return shares.Any(s => s.Object == target && s.Share.Property == terms.Property &&
                s.Share.Place == place && s.Share.ForecastSeen(now, current, s.Case).FirstGap != null);
        }

        // Do not silently replace an unaffordable offer with a request for
        // free labour. The person's beliefs can still be mistaken.
        public bool TryOffer(string action, out Compensation pay)
        {
            if (!prices.TryGetValue(action, out pay)) return true;
            var offer = pay;
            if (!(Language.Referent(offer.Name) is long obj) ||
                !seen.TryGetValue((obj, offer.Property), out long current) ||
                current > long.MaxValue - offer.Amount) return false;
            return methods.Repeatable.Any(op => !blocked.ContainsKey(op.Id) &&
                IsTransfer(op, obj, offer) &&
                op.Requirements.All(r => seen.TryGetValue((r.Object, r.Property), out long q) &&
                    r.Min <= q && q <= r.Max) &&
                op.Changes.All(c => c.Delta >= 0 ||
                    seen.TryGetValue((c.Object, c.Property), out long q) && q >= -c.Delta));
        }

        static bool IsTransfer(Operation op, long destination, Compensation pay) =>
            op.Changes.Count == 2 &&
            op.Changes.All(c => c.Property == pay.Property && !op.Lifetime(c.Object, c.Property).HasValue) &&
            op.Changes.Any(c => c.Object == destination && c.Delta == pay.Amount) &&
            op.Changes.Any(c => c.Object != destination && c.Delta == -pay.Amount);

        // A payer only reconsiders on recognizing what the person who replied
        // actually did. This code has no access to the host's fulfilment log.
        public void WitnessService(long attempt, long now, long actor, long target, string action)
        {
            var promise = Language.ExpectedWork(actor, target, action);
            Language.WitnessWork(attempt, now, actor, target, action);
            if (promise?.Pay != null && promise.PayTarget.HasValue && !(promise.Due < now) &&
                Language.ExpectedWork(actor, target, action) == null)
                earned.TryAdd(promise.Id, promise);
        }

        IEnumerable<Aim> PaymentConcerns()
        {
            foreach (var group in earned.Values.GroupBy(h => (h.PayTarget, h.Pay.Property)))
            {
                if (group.Count() != 1) continue;
                var debt = group.Single();
                long target = debt.PayTarget.Value;
                var pay = debt.Pay;
                if (!seen.TryGetValue((target, pay.Property), out long current) ||
                    current > long.MaxValue - pay.Amount) continue;
                long total = current + pay.Amount;
                yield return new Aim(target, pay.Property, total, debt.Action, minimum: true)
                    { Payment = pay, Undertaken = true };
            }
        }

        void RecognizeTransfer(Proposal own)
        {
            var matching = earned.Values.Where(h => IsTransfer(own.Step, h.PayTarget.Value, h.Pay) &&
                own.Step.Changes.All(c => own.Observed.TryGetValue((c.Object, c.Property), out var q) &&
                    q.After - q.Before == c.Delta)).Take(2).ToArray();
            if (matching.Length == 1) earned.Remove(matching.Single().Id);
        }
    }
}
