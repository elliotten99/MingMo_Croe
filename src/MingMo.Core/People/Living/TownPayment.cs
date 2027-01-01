using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.People.Agency.Living;

namespace MingMo.Core.People.Living
{
    public sealed partial class TownOpening
    {
        internal readonly Dictionary<long, (long Payer, long Payee, long FromObject, long ToObject,
            string Property, long Amount)> Transfers =
            new Dictionary<long, (long, long, long, long, string, long)>();

        public void Transfer(long operation, long payer, long payee, long fromObject, long toObject,
            string property, long amount)
        {
            if (operation <= 0 || payer <= 0 || payee <= 0 || payer == payee ||
                fromObject <= 0 || toObject <= 0 || fromObject == toObject ||
                string.IsNullOrWhiteSpace(property) || amount <= 0)
                throw new ArgumentException("Expected a transfer between distinct people and stores");
            Transfers.Add(operation, (payer, payee, fromObject, toObject, property, amount));
        }
    }

    public sealed partial class TownAudit
    {
        public IReadOnlyList<long> Paid => town.Paid.ToArray();
    }

    internal sealed partial class Town
    {
        readonly Dictionary<long, (long Payer, long Payee, long FromObject, long ToObject,
            string Property, long Amount)> transfers =
            new Dictionary<long, (long, long, long, long, string, long)>();
        readonly Dictionary<long, (Utterance Line, long At)> earned =
            new Dictionary<long, (Utterance, long)>();
        readonly List<long> paid = new List<long>();
        readonly HashSet<long> payments = new HashSet<long>();
        internal IReadOnlyList<long> Paid => paid.AsReadOnly();

        void RegisterPayments(TownOpening input)
        {
            foreach (var item in input.Transfers)
            {
                var t = item.Value;
                if (!people.ContainsKey(t.Payer) || !people.ContainsKey(t.Payee) ||
                    !rules.TryGetValue(item.Key, out var process) || process.Recipient.HasValue ||
                    !sites.TryGetValue(t.FromObject, out long from) || from != process.Site ||
                    !sites.TryGetValue(t.ToObject, out long to) || to != process.Site ||
                    process.Rule.Changes.Count != 2 ||
                    !process.Rule.Changes.Contains((t.FromObject, t.Property, -t.Amount)) ||
                    !process.Rule.Changes.Contains((t.ToObject, t.Property, t.Amount)) ||
                    process.Rule.Lifetime(t.FromObject, t.Property).HasValue ||
                    process.Rule.Lifetime(t.ToObject, t.Property).HasValue)
                    throw new ArgumentException("Expected an equal permanent debit and credit at the transfer site");
                transfers.Add(item.Key, t);
            }
        }

        // The service and its payment have distinct completion times.
        void Earned(long reply, long now)
        {
            if (transfers.Count == 0 || !kept.Contains(reply) || paid.Contains(reply)) return;
            var line = spoken.SingleOrDefault(s => s.Id == reply);
            if (line != null && line.Complete && line.Kind == Saying.Accept && line.Pay != null)
                earned.TryAdd(reply, (line, now));
        }

        bool CanTransfer(Work work)
        {
            if (!transfers.TryGetValue(work.Kind, out var t)) return true;
            var payer = people[t.Payer];
            var payee = people[t.Payee];
            return work.Actor == t.Payer && !payer.Away && !payee.Away &&
                payer.Body?.Alive != false && payee.Body?.Alive != false &&
                payer.Place == work.Process.Site && payee.Place == work.Process.Site;
        }

        void RecordPayment(Work work, long now)
        {
            if (earned.Count == 0 || !transfers.TryGetValue(work.Kind, out var t) ||
                !CanTransfer(work) || payments.Contains(work.Id)) return;
            var payer = people[t.Payer];
            var payee = people[t.Payee];
            var receipt = Receipt(work.Id, work.Actor, work.Kind);
            if (receipt == null || receipt.Until != now || receipt.From >= now ||
                (receipt.Outcome != Result.Done && receipt.Outcome != Result.UnauthorizedUse) ||
                receipt.Changes.Count != 2) return;
            bool Settled(long obj, long amount) => receipt.Changes.Any(c =>
                c.Object == obj && c.Property == t.Property && c.After - c.Before == amount &&
                c.After == Quantities[(obj, t.Property)]);
            if (!Settled(t.FromObject, -t.Amount) || !Settled(t.ToObject, t.Amount)) return;

            // Neither the order of assent nor the order of work receipts
            // identifies a debt when two agreements fit this same transfer.
            long answer = 0;
            foreach (var service in earned.Values)
            {
                var line = service.Line;
                if (service.At > work.Began || line.To != t.Payer || line.Speaker != t.Payee ||
                    line.Pay.Property != t.Property || line.Pay.Amount != t.Amount ||
                    payer.Mind.Language.Referent(line.Pay.Name) != t.ToObject ||
                    payee.Mind.Language.Referent(line.Pay.Name) != t.ToObject) continue;
                if (answer != 0) return;
                answer = line.Id;
            }
            if (answer == 0) return;
            payments.Add(work.Id);
            paid.Add(answer);
            earned.Remove(answer);
        }
    }
}
