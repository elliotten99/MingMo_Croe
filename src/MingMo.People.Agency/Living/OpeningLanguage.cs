using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static MingMo.People.Agency.Living.OpeningKnowledge;

namespace MingMo.People.Agency.Living
{
    public static partial class OpeningKnowledge
    {
        internal static void Number(BinaryWriter w, long? value)
        {
            w.Write(value.HasValue);
            if (value.HasValue) w.Write(value.Value);
        }

        internal static long? Number(BinaryReader r) => Flag(r) ? r.ReadInt64() : (long?)null;

        internal static void Condition(BinaryWriter w, Clause clause)
        {
            w.Write(clause != null);
            if (clause == null) return;
            w.Write((byte)clause.Stage); w.Write(clause.Fact);
        }

        internal static Clause Condition(BinaryReader r) =>
            Flag(r) ? new Clause((ClauseStage)r.ReadByte(), r.ReadString()) : null;

        public static void WritePayment(BinaryWriter w, Compensation pay)
        {
            w.Write(pay != null);
            if (pay == null) return;
            w.Write(pay.Name); w.Write(pay.Property); w.Write(pay.Amount);
        }

        public static Compensation ReadPayment(BinaryReader r) =>
            Flag(r) ? new Compensation(r.ReadString(), r.ReadString(), r.ReadInt64()) : null;

        internal static Saying ReadSaying(BinaryReader r, bool hearing = false)
        {
            byte kind = r.ReadByte();
            Require(kind <= (byte)(hearing ? Saying.Counter : Saying.Confirm));
            return (Saying)kind;
        }
    }

    public sealed partial class HearingRecord
    {
        // Do not synthesize an utterance from a partial hearing. The unheard
        // referent, missing words and unknown terms must stay unknown.
        internal void WriteOpening(BinaryWriter w)
        {
            w.Write(Id); w.Write(Speaker); w.Write(To); w.Write(At);
            Count(w, Parts.Count);
            foreach (var part in Parts) w.Write(part);
            Optional(w, Name); Number(w, Target); Optional(w, Action);
            WritePayment(w, Pay); Number(w, PayTarget);
            Number(w, Due); Condition(w, Clause); Number(w, Reference);
            w.Write(Complete);
            if (Complete) w.Write((byte)Kind.Value);
            if (Kind == Saying.Report)
            {
                w.Write(Observation.SeenAt);
                w.Write(Observation.Amount);
            }
        }

        internal HearingRecord(long listener, BinaryReader r)
        {
            ListenerId = listener;
            Id = r.ReadInt64(); Speaker = r.ReadInt64(); To = r.ReadInt64(); At = r.ReadInt64();
            int n = Count(r);
            Require(Id > 0 && Speaker > 0 && To > 0 && At >= 0 && n <= 6);
            var parts = new string[n];
            for (int i = 0; i < n; i++) parts[i] = r.ReadString();
            Parts = Array.AsReadOnly(parts);
            Name = OptionalText(r); Target = Number(r); Action = OptionalText(r);
            Pay = ReadPayment(r); PayTarget = Number(r);
            Due = Number(r); Clause = Condition(r); Reference = Number(r);
            Complete = Flag(r);
            if (Complete) Kind = ReadSaying(r, hearing: true);
            if (Kind == Saying.Counter)
                Require(Speaker != To && Due.HasValue && Clause == null && Reference.HasValue == (To == listener) &&
                    n >= 4 && parts[n - 1] == "改到这个时候成吗？");
            if (Kind == Saying.Inquire)
                Require(Speaker != To && !Due.HasValue && Clause == null && !Reference.HasValue && Pay == null &&
                    n == 3 && parts[0] == Name + "，" && parts[1] == Action + "，" &&
                    parts[2] == "你亲眼见到的情形如何？");
            if (Kind == Saying.Report)
            {
                long when = r.ReadInt64(), amount = r.ReadInt64();
                Require(when >= 0 && when <= At && amount >= 0 && Speaker != To &&
                    !Due.HasValue && Clause == null && Pay == null && n == 3);
                Observation = new Observation(when, amount);
                Require(parts[0] == Name + "，" && parts[1] == Action + "，" && parts[2] == Observation.Words);
            }
            Require(!Complete || (n >= 3 && parts.All(p => p.Length > 0)));
            Require(!Reference.HasValue || (Complete && To == listener && Reference > 0 && Reference != Id));
            Require((Name != null) == (n > 0 && parts[0].Length != 0));
            Require((Action != null) == (n > 1 && parts[1].Length != 0));
            Require(!Target.HasValue || (Name != null && Target > 0));
            Require(!PayTarget.HasValue || (Pay != null && PayTarget > 0));
            Require(Pay == null || (n > 2 && parts[2] == Pay.Words + "，"));
            if (Complete)
                Require(n == 3 + (Pay == null ? 0 : 1) + (Due.HasValue ? 1 : 0) + (Clause == null ? 0 : 1));
        }
    }

    public sealed partial class Listener
    {
        internal void WriteOpening(BinaryWriter w)
        {
            Count(w, names.Count);
            foreach (var x in names.OrderBy(p => p.Key, StringComparer.Ordinal))
            { w.Write(x.Key); w.Write(x.Value); }
            Count(w, skills.Count);
            foreach (var x in skills.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                w.Write(x.Key); w.Write(x.Value.cares); w.Write(x.Value.capable); w.Write(x.Value.seconds);
            }
            Count(w, seen.Count);
            foreach (string fact in seen.OrderBy(s => s, StringComparer.Ordinal)) w.Write(fact);
            Count(w, experience.Count);
            foreach (var x in experience.OrderBy(p => p.Key.speaker).ThenBy(p => p.Key.action, StringComparer.Ordinal))
            { w.Write(x.Key.speaker); w.Write(x.Key.action); w.Write(x.Value); }
            Count(w, memory.Count);
            foreach (var x in memory.OrderBy(p => p.Key)) x.Value.WriteOpening(w);
            Count(w, abilities?.Count ?? 0);
            if (abilities != null)
                foreach (var x in abilities.OrderBy(a => a.Actor).ThenBy(a => a.Target)
                    .ThenBy(a => a.Effect, StringComparer.Ordinal))
                { w.Write(x.Actor); w.Write(x.Target); w.Write(x.Effect); }

            w.Write(conversation != null);
            if (conversation == null) return;
            var c = conversation;
            Count(w, c.Questions.Count);
            foreach (var pair in c.Questions.OrderBy(p => p.Key))
            {
                var line = pair.Value;
                w.Write(pair.Key); w.Write(line != null);
                if (line == null) continue; // already answered
                w.Write(line.To); w.Write(line.At); w.Write((byte)line.Kind); w.Write(line.Target);
                w.Write(line.Name); w.Write(line.Action);
                WritePayment(w, line.Pay);
                Number(w, line.Due); Condition(w, line.Clause); Number(w, line.Reference);
            }
            // Expected answers point into the same private hearing history.
            Count(w, c.Expected.Count);
            foreach (var x in c.Expected.Values.OrderBy(h => h.Id)) w.Write(x.Id);
            Count(w, c.Seen.Count);
            foreach (var x in c.Seen.OrderBy(x => x.Attempt).ThenBy(x => x.Target)
                .ThenBy(x => x.Action, StringComparer.Ordinal))
            { w.Write(x.Attempt); w.Write(x.Target); w.Write(x.Action); }
            Count(w, c.Lessons.Count);
            foreach (var x in c.Lessons.OrderBy(x => x.Key.Other).ThenBy(x => x.Key.Action, StringComparer.Ordinal)
                .ThenBy(x => x.Key.Question))
            {
                w.Write(x.Key.Other); w.Write(x.Key.Action); w.Write((byte)x.Key.Question);
                w.Write(x.Value.At); w.Write(x.Value.Accepted);
            }
        }

        internal void ReadOpening(BinaryReader r)
        {
            for (int i = Count(r); i > 0; i--) Recognize(r.ReadString(), r.ReadInt64());
            for (int i = Count(r); i > 0; i--) Learn(r.ReadString(), Flag(r), Flag(r), r.ReadInt64());
            for (int i = Count(r); i > 0; i--) Witness(r.ReadString());
            for (int i = Count(r); i > 0; i--) Remember(r.ReadInt64(), r.ReadString(), Flag(r));
            for (int i = Count(r); i > 0; i--)
            {
                var heard = new HearingRecord(Person, r);
                memory.Add(heard.Id, heard);
            }
            for (int i = Count(r); i > 0; i--) WitnessAbility(r.ReadInt64(), r.ReadInt64(), r.ReadString());
            if (!Flag(r)) return;
            var c = conversation = new Conversation();
            for (int i = Count(r); i > 0; i--)
            {
                long id = r.ReadInt64();
                if (!Flag(r)) { c.Questions.Add(id, null); continue; }
                long to = r.ReadInt64(), at = r.ReadInt64();
                var kind = ReadSaying(r, hearing: true);
                long target = r.ReadInt64();
                string name = r.ReadString(), action = r.ReadString();
                var pay = ReadPayment(r);
                var line = new Utterance(id, Person, to, at, kind, target,
                    name, action, Number(r), Condition(r), reference: Number(r), pay: pay);
                Require(line.To != Person && (line.Kind == Saying.Ask || line.Kind == Saying.Clarify || line.Kind == Saying.Counter));
                c.Questions.Add(id, line);
            }
            for (int i = Count(r); i > 0; i--)
            {
                Require(memory.TryGetValue(r.ReadInt64(), out var heard) && heard.Kind == Saying.Accept &&
                    heard.Target.HasValue && heard.To == Person);
                c.Expected.Add((heard.Speaker, heard.Target.Value, heard.Action), heard);
            }
            for (int i = Count(r); i > 0; i--)
                Require(c.Seen.Add((r.ReadInt64(), r.ReadInt64(), r.ReadString())));
            for (int i = Count(r); i > 0; i--)
            {
                long other = r.ReadInt64();
                string action = r.ReadString();
                var question = ReadSaying(r);
                Require(question == Saying.Ask || question == Saying.Clarify);
                c.Lessons.Add((other, action, question), (r.ReadInt64(), Flag(r)));
            }
        }
    }
}
