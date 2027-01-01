using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using static MingMo.People.Agency.Living.OpeningKnowledge;

namespace MingMo.People.Agency.Living
{
    // The enclosing opening owns the format version and the lifetime of the
    // stream. Preserve the order of observations and operations, including
    // repeated observations. They are not a set of final quantities.
    public static partial class OpeningKnowledge
    {
        internal static void Require(bool valid)
        {
            if (!valid) throw new InvalidDataException("Invalid opening knowledge");
        }

        const int MaxRows = 1000000;

        internal static void Count(BinaryWriter w, int count)
        {
            Require(count >= 0 && count <= MaxRows);
            w.Write(count);
        }

        internal static int Count(BinaryReader r)
        {
            int count = r.ReadInt32();
            Require(count >= 0 && count <= MaxRows);
            return count;
        }

        internal static bool Flag(BinaryReader r)
        {
            byte b = r.ReadByte();
            Require(b <= 1);
            return b == 1;
        }

        internal static void Optional(BinaryWriter w, string text)
        {
            w.Write(text != null);
            if (text != null) w.Write(text);
        }

        internal static string OptionalText(BinaryReader r) => Flag(r) ? r.ReadString() : null;

        static long[] Ids(BinaryReader r)
        {
            var result = new long[Count(r)];
            for (int i = 0; i < result.Length; i++) result[i] = r.ReadInt64();
            return result;
        }

        public static void Write(BinaryWriter w, ChoiceEvidence e)
        {
            w.Write(e.Id); w.Write(e.Actor); w.Write(e.First); w.Write(e.Other);
            w.Write(e.From); w.Write(e.Until);
            w.Write(e.Concede); w.Write(e.Recognized); w.Write(e.Revoked);
            w.Write(e.Condition.HasValue);
            if (e.Condition.HasValue)
            {
                var c = e.Condition.Value;
                w.Write(c.Object); w.Write(c.Property); w.Write(c.Min); w.Write(c.Max);
            }
        }

        public static ChoiceEvidence ReadChoiceEvidence(BinaryReader r)
        {
            var e = new ChoiceEvidence(r.ReadInt64(), r.ReadInt64(), r.ReadInt64(), r.ReadInt64(),
                r.ReadInt64(), r.ReadInt64(), Flag(r), Flag(r), Flag(r));
            return Flag(r) ? e.When(r.ReadInt64(), r.ReadString(), r.ReadInt64(), r.ReadInt64()) : e;
        }

        public static void Write(BinaryWriter w, Background b)
        {
            w.Write(b.Person); w.Write(b.Role);
            b.Language.WriteOpening(w);
            Count(w, b.Interests.Count);
            foreach (var effect in b.Interests.OrderBy(x => x, StringComparer.Ordinal)) w.Write(effect);
            Count(w, b.Observations.Count);
            foreach (var x in b.Observations)
            {
                w.Write(x.Effect); w.Write(x.Property); w.Write(x.Range.Min); w.Write(x.Range.Max);
            }
            Count(w, b.Beliefs.Count);
            foreach (var x in b.Beliefs) { w.Write(x.Object); w.Write(x.Property); w.Write(x.Amount); }
            Count(w, b.Free.Count);
            foreach (var x in b.Free) { w.Write(x.From); w.Write(x.Until); }
            Count(w, b.Deadlines.Count);
            foreach (var x in b.Deadlines) { w.Write(x.Key.Item1); w.Write(x.Key.Item2); w.Write(x.Value); }
            Count(w, b.Occasions.Count);
            foreach (var x in b.Occasions)
            {
                w.Write(x.Key); w.Write(x.Value.Source); w.Write(x.Value.Begin); Optional(w, x.Value.End);
            }
            Count(w, b.Shares.Count);
            foreach (var x in b.Shares)
            {
                w.Write(x.Object); x.Share.WriteOpening(w); w.Write(x.Effect); Optional(w, x.Case);
            }
            Count(w, b.Ways.Count);
            foreach (var pair in b.Ways.OrderBy(k => k.Key.From).ThenBy(k => k.Key.To))
            { w.Write(pair.Key.From); w.Write(pair.Key.To); w.Write(pair.Value); }
            Count(w, b.Prices.Count);
            foreach (var x in b.Prices.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                w.Write(x.Key);
                WritePayment(w, x.Value);
            }
            Count(w, b.Grounds.Count);
            foreach (var x in b.Grounds)
            {
                w.Write(x.Id); w.Write(x.Actor); w.Write(x.First); w.Write(x.Other); w.Write(x.Evidence);
                w.Write(x.Concede); w.Write(x.IsFatal);
                Count(w, x.Attacks.Count);
                foreach (long id in x.Attacks) w.Write(id);
                Count(w, x.Requires.Count);
                foreach (long id in x.Requires) w.Write(id);
            }
            Count(w, b.Skills.Count);
            foreach (var x in b.Skills) Write(w, x);
            Count(w, b.Patterns.Count);
            foreach (var x in b.Patterns) Write(w, x);
        }

        public static Background ReadBackground(BinaryReader r)
        {
            var b = new Background(r.ReadInt64(), r.ReadString());
            b.Language.ReadOpening(r);
            for (int i = Count(r); i > 0; i--) b.Care(r.ReadString());
            for (int i = Count(r); i > 0; i--)
                b.Experienced(r.ReadString(), r.ReadString(), new QuantityRange(r.ReadInt64(), r.ReadInt64()));
            for (int i = Count(r); i > 0; i--) b.Remember(r.ReadInt64(), r.ReadString(), r.ReadInt64());
            for (int i = Count(r); i > 0; i--) b.ExpectTime(r.ReadInt64(), r.ReadInt64());
            for (int i = Count(r); i > 0; i--) b.ExpectClose(r.ReadInt64(), r.ReadString(), r.ReadInt64());
            for (int i = Count(r); i > 0; i--) b.AssociateTime(r.ReadString(), r.ReadInt64(), r.ReadString(), OptionalText(r));
            for (int i = Count(r); i > 0; i--)
                b.DependOn(r.ReadInt64(), Provision.ReadOpening(r, b.Person), r.ReadString(), OptionalText(r));
            for (int i = Count(r); i > 0; i--) b.KnowWay(r.ReadInt64(), r.ReadInt64(), r.ReadInt64());
            for (int i = Count(r); i > 0; i--) b.OfferFor(r.ReadString(), ReadPayment(r));
            for (int i = Count(r); i > 0; i--)
            {
                long id = r.ReadInt64(), actor = r.ReadInt64(), first = r.ReadInt64(), other = r.ReadInt64();
                long evidence = r.ReadInt64();
                bool concede = Flag(r), fatal = Flag(r);
                var ground = new Ground(id, actor, first, other, evidence, concede, Ids(r)).DependingOn(Ids(r));
                b.Reason(fatal ? ground.Fatal() : ground);
            }
            for (int i = Count(r); i > 0; i--) b.Learned(ReadOperation(r));
            for (int i = Count(r); i > 0; i--) b.Learned(ReadAffordance(r));
            return b;
        }

        public static void Write(BinaryWriter w, Operation value) => value.WriteOpening(w);
        public static Operation ReadOperation(BinaryReader r) => Operation.ReadOpening(r);
        public static void Write(BinaryWriter w, Affordance value) => value.WriteOpening(w);
        public static Affordance ReadAffordance(BinaryReader r) => Affordance.ReadOpening(r);
    }

    public sealed partial class Provision
    {
        internal void WriteOpening(BinaryWriter w)
        {
            w.Write(Place); w.Write(Property); w.Write(Initial); w.Write(Retained);
            Count(w, needs.Count);
            foreach (var n in needs)
            {
                w.Write(n.Key); w.Write(n.Value.At); w.Write(n.Value.Amount);
                w.Write(n.Value.From.HasValue);
                if (n.Value.From.HasValue) w.Write(n.Value.From.Value);
            }
            Count(w, claims.Count);
            foreach (var c in claims) { w.Write(c.Key); w.Write(c.Value); }
            Count(w, received.Count);
            foreach (var x in received)
            {
                w.Write(x.Key); w.Write(x.Value.Claim); w.Write(x.Value.At); w.Write(x.Value.Amount);
            }
            Count(w, spent.Count);
            foreach (var x in spent)
            {
                w.Write(x.Key); w.Write(x.Value.Need); w.Write(x.Value.At); w.Write(x.Value.Amount);
            }
            Count(w, expected.Count);
            foreach (var x in expected)
            {
                w.Write(x.Key.Case); w.Write(x.Key.Source); w.Write(x.Value.Claim);
                w.Write(x.Value.At); w.Write(x.Value.Min); w.Write(x.Value.Max);
            }
        }

        internal static Provision ReadOpening(BinaryReader r, long person)
        {
            var p = new Provision(person, r.ReadInt64(), r.ReadString(), r.ReadInt64(), r.ReadInt64());
            for (int i = Count(r); i > 0; i--)
            {
                long id = r.ReadInt64(), at = r.ReadInt64(), amount = r.ReadInt64();
                if (Flag(r)) p.IntakeNeed(id, r.ReadInt64(), checked(at + 1), amount);
                else p.Need(id, at, amount);
            }
            for (int i = Count(r); i > 0; i--) p.Claim(r.ReadInt64(), r.ReadInt64());
            for (int i = Count(r); i > 0; i--)
                Require(p.Receive(r.ReadInt64(), r.ReadInt64(), person, p.Place, r.ReadInt64(), r.ReadInt64()));
            for (int i = Count(r); i > 0; i--)
                Require(p.Use(r.ReadInt64(), r.ReadInt64(), r.ReadInt64(), r.ReadInt64()));
            for (int i = Count(r); i > 0; i--)
                Require(p.Expect(r.ReadString(), r.ReadInt64(), r.ReadInt64(), person, p.Place,
                    r.ReadInt64(), r.ReadInt64(), r.ReadInt64()));
            return p;
        }
    }

    public sealed partial class Operation
    {
        internal void WriteOpening(BinaryWriter w)
        {
            w.Write(Id); w.Write(Name); w.Write(Seconds); w.Write(frozen);
            Count(w, requirements.Count);
            foreach (var x in requirements)
            {
                w.Write(x.Object); w.Write(x.Property); w.Write(x.Min); w.Write(x.Max);
            }
            Count(w, changes.Count);
            foreach (var x in changes)
            {
                w.Write(x.Object); w.Write(x.Property); w.Write(x.Delta);
                w.Write(Lifetime(x.Object, x.Property) ?? 0);
                w.Write(spent != null && spent.Contains((x.Object, x.Property)));
            }
        }

        internal static Operation ReadOpening(BinaryReader r)
        {
            var op = new Operation(r.ReadInt64(), r.ReadString(), r.ReadInt64());
            bool locked = Flag(r);
            for (int i = Count(r); i > 0; i--) op.Require(r.ReadInt64(), r.ReadString(), r.ReadInt64(), r.ReadInt64());
            for (int i = Count(r); i > 0; i--)
            {
                long obj = r.ReadInt64();
                string property = r.ReadString();
                long delta = r.ReadInt64(), life = r.ReadInt64();
                op.Change(obj, property, delta);
                if (life != 0) op.Lasts(obj, property, life);
                if (Flag(r))
                {
                    // UseOnce's exact input and net debit are already in the two lists.
                    OpeningKnowledge.Require(life == 0 && delta == -1 && op.requirements.Contains((obj, property, 1L, 1L)));
                    (op.spent ??= new HashSet<(long, string)>()).Add((obj, property));
                }
            }
            op.frozen = locked;
            return op;
        }
    }

    public sealed partial class Affordance
    {
        // Measure.Key stores UTF-16 lengths, so separators inside names are data.
        static Measure Field(BinaryReader r)
        {
            string key = r.ReadString();
            const string prefix = "measure/";
            int pos = prefix.Length;
            string NamePart()
            {
                int end = key.IndexOf(':', pos);
                if (end < 0 || !int.TryParse(key.Substring(pos, end - pos), NumberStyles.None,
                    CultureInfo.InvariantCulture, out int length) || length <= 0 || length >= key.Length - end - 1)
                    throw new InvalidDataException("Invalid measurement key");
                string text = key.Substring(end + 1, length);
                pos = end + 2 + length;
                return text;
            }
            OpeningKnowledge.Require(key.StartsWith(prefix, StringComparison.Ordinal));
            var result = new Measure(NamePart(), NamePart(), key.Substring(pos));
            OpeningKnowledge.Require(result.Key == key);
            return result;
        }

        internal void WriteOpening(BinaryWriter w)
        {
            w.Write(Id); w.Write(Name); w.Write(Seconds); w.Write(frozen);
            Count(w, slots.Count);
            foreach (var slot in slots) w.Write(slot);
            var pairs = aliases.Where(p => string.CompareOrdinal(p.Item1, p.Item2) <= 0)
                .OrderBy(p => p.Item1, StringComparer.Ordinal).ThenBy(p => p.Item2, StringComparer.Ordinal).ToArray();
            Count(w, pairs.Length);
            foreach (var p in pairs) { w.Write(p.Item1); w.Write(p.Item2); }
            Count(w, contact.Count);
            foreach (var p in contact.OrderBy(p => p.Item1, StringComparer.Ordinal).ThenBy(p => p.Item2, StringComparer.Ordinal))
            { w.Write(p.Item1); w.Write(p.Item2); }
            Count(w, limits.Count);
            foreach (var p in limits)
            {
                w.Write(p.Key.Slot); w.Write(p.Key.Key); w.Write(p.Value.Min); w.Write(p.Value.Max);
            }
            Count(w, changes.Count);
            foreach (var p in changes)
            {
                w.Write(p.Key.Slot); w.Write(p.Key.Key); w.Write(p.Value.Factor); w.Write(p.Value.Divisor); w.Write(p.Value.Delta);
            }
            Count(w, fits.Count);
            foreach (var p in fits)
            { w.Write(p.A); w.Write(p.Left); w.Write(p.B); w.Write(p.Right); w.Write(p.AtLeast); }
        }

        internal static Affordance ReadOpening(BinaryReader r)
        {
            var a = new Affordance(r.ReadInt64(), r.ReadString(), r.ReadInt64());
            bool locked = Flag(r);
            for (int i = Count(r); i > 0; i--) a.Slot(r.ReadString());
            for (int i = Count(r); i > 0; i--) a.AllowSame(r.ReadString(), r.ReadString());
            for (int i = Count(r); i > 0; i--) a.Contact(r.ReadString(), r.ReadString());
            for (int i = Count(r); i > 0; i--) a.Require(r.ReadString(), Field(r), r.ReadInt64(), r.ReadInt64());
            for (int i = Count(r); i > 0; i--)
            {
                string slot = r.ReadString();
                var field = Field(r);
                long multiply = r.ReadInt64(), divide = r.ReadInt64(), delta = r.ReadInt64();
                if (delta == 0) a.Scale(slot, field, multiply, divide);
                else
                {
                    OpeningKnowledge.Require(multiply == 1 && divide == 1);
                    a.Change(slot, field, delta);
                }
            }
            for (int i = Count(r); i > 0; i--) a.Fit(r.ReadString(), Field(r), r.ReadString(), Field(r), Flag(r));
            return locked ? a.Seal() : a;
        }
    }
}
