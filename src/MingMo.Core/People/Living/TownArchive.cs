using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MingMo.People.Agency.Living;

namespace MingMo.Core.People.Living
{
    public sealed partial class TownOpening
    {
        // Freeze the causes, including future observations. Never persist
        // scheduled callbacks or references into a caller's mutable opening.
        internal void WriteOpening(BinaryWriter w)
        {
            void Put<T>(ICollection<T> rows, Action<T> write)
            {
                if (rows.Count > TownHistory.MaxRows) throw new InvalidDataException("Town collection too large");
                w.Write(rows.Count);
                foreach (var row in rows) write(row);
            }

            Put(Residents.Values, p =>
            {
                OpeningKnowledge.Write(w, p.Past);
                w.Write(p.Identity); w.Write(p.Place); w.Write(p.Player);
                w.Write(p.Body != null); p.Body?.Write(w);
                w.Write(p.Blind); w.Write(p.Deaf); Put(p.Masked, w.Write);
            });
            Put(Quantities, q =>
            {
                w.Write(q.Key.Object); w.Write(Sites[q.Key.Object]); w.Write(q.Key.Property); w.Write(q.Value);
            });
            Put(Rules.Values, p =>
            {
                OpeningKnowledge.Write(w, p.Rule);
                w.Write(p.Site); w.Write((byte)p.Authority); w.Write(p.Recipient.HasValue);
                if (p.Recipient.HasValue) w.Write(p.Recipient.Value);
                w.Write(p.Intake); w.Write(p.Light);
            });
            Put(Patterns.Values, p =>
            {
                OpeningKnowledge.Write(w, p.Pattern); w.Write(p.Site); w.Write((byte)p.Authority);
            });
            Put(Contacts, c => { w.Write(c.Key.A); w.Write(c.Key.B); w.Write(c.Value); });
            Put(Permits, p => { w.Write(p.Person); w.Write(p.Operation); w.Write(p.From); w.Write(p.Until); });
            Put(Holds, h => { w.Write(h.Person); w.Write(h.From); w.Write(h.Until); w.Write(h.Known); });
            Put(Letters, l => { w.Write(l.At); w.Write(l.Person); OpeningKnowledge.Write(w, l.Evidence); });
            Put(Sight, s => { w.Write(s.At); w.Write(s.Person); w.Write(s.Object); });
            Put(Changes, c => { w.Write(c.At); w.Write(c.Object); w.Write(c.Property); w.Write(c.Quantity); });
            Put(Journeys, j =>
            {
                w.Write(j.Person); w.Write(j.From); w.Write(j.Until); w.Write(j.Destination);
                w.Write(j.Role != null); if (j.Role != null) w.Write(j.Role);
            });
            Put(Windows.Values, v =>
            {
                w.Write(v.Id); w.Write(v.Actor); w.Write(v.Operation); w.Write(v.Object); w.Write(v.Property);
                w.Write(v.Target); w.Write(v.Until); w.Write(v.StillRequired); w.Write(v.From);
            });
            Put(Inspections, i => { w.Write(i.At); w.Write(i.Person); w.Write(i.Window); });
            Put(Conditions.Values, c =>
            {
                w.Write(c.Id); w.Write(c.Object); w.Write(c.Property);
                w.Write(c.Range.Min); w.Write(c.Range.Max); w.Write(c.From); w.Write(c.Until);
            });
            Put(ConditionInspections, i => { w.Write(i.At); w.Write(i.Person); w.Write(i.Condition); });
            Put(Passages, x => { w.Write(x.Key.From); w.Write(x.Key.To); w.Write(x.Value); });
            Put(Transfers, x =>
            {
                var v = x.Value;
                w.Write(x.Key); w.Write(v.Payer); w.Write(v.Payee); w.Write(v.FromObject); w.Write(v.ToObject);
                w.Write(v.Property); w.Write(v.Amount);
            });
            Put(Motions, m => { w.Write(m.Key); w.Write(m.Value); });
            Put(Needs, n => { w.Write(n.Key); w.Write(n.Value.Threshold); w.Write(n.Value.Property); });
        }

        internal static TownOpening ReadOpening(BinaryReader r)
        {
            long Number() => r.ReadInt64();
            string Word() => r.ReadString();
            bool Flag() => r.ReadByte() switch
            {
                0 => false, 1 => true, _ => throw new InvalidDataException("Invalid Town flag")
            };
            Authority Right()
            {
                byte tag = r.ReadByte();
                if (tag > (byte)Authority.Issue) throw new InvalidDataException("Unknown authority");
                return (Authority)tag;
            }
            void Rows(Action read)
            {
                int n = TownHistory.Count(r);
                for (int i = 0; i < n; ++i) read();
            }

            var t = new TownOpening();
            Rows(() =>
            {
                var past = OpeningKnowledge.ReadBackground(r);
                string name = Word();
                long place = Number();
                bool player = Flag();
                var body = Flag() ? Body.Read(r) : null;
                bool blind = Flag(), deaf = Flag();
                var mask = new List<int>();
                Rows(() => mask.Add(r.ReadInt32()));
                t.Add(past, name, place, player, body, blind, deaf, mask.ToArray());
            });
            Rows(() => t.Put(Number(), Number(), Word(), Number()));
            Rows(() => t.Define(OpeningKnowledge.ReadOperation(r), Number(), Right(),
                Flag() ? Number() : (long?)null, Number(), Flag()));
            Rows(() => t.Define(OpeningKnowledge.ReadAffordance(r), Number(), Right()));
            Rows(() => t.Contact(Number(), Number(), Flag()));
            Rows(() => t.Allow(Number(), Number(), Number(), Number()));
            Rows(() => t.Occupy(Number(), Number(), Number(), Flag()));
            Rows(() => t.Deliver(Number(), Number(), OpeningKnowledge.ReadChoiceEvidence(r)));
            Rows(() => t.Look(Number(), Number(), Number()));
            Rows(() => t.Change(Number(), Number(), Word(), Number()));
            Rows(() => t.Travel(Number(), Number(), Number(), Number(), Flag() ? Word() : null));
            Rows(() => t.Track(new CompletionWindow(Number(), Number(), Number(), Number(), Word(),
                Number(), Number(), Flag(), Number())));
            Rows(() => t.InspectWindow(Number(), Number(), Number()));
            Rows(() => t.Track(new ConditionWindow(Number(), Number(), Word(),
                new QuantityRange(Number(), Number()), Number(), Number())));
            Rows(() => t.InspectCondition(Number(), Number(), Number()));
            Rows(() => t.Passage(Number(), Number(), Number()));
            Rows(() => t.Transfer(Number(), Number(), Number(), Number(), Number(), Word(), Number()));
            Rows(() => t.DescribeMotion(Number(), Word()));
            Rows(() => t.SenseReserve(Number(), Number(), Word()));
            return t;
        }
    }
}
