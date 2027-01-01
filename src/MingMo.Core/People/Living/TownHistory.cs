using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using MingMo.People.Agency.Living;

namespace MingMo.Core.People.Living
{
    internal sealed partial class Town
    {
        internal TownHistory History { get; set; }

        // A compact check of real outcomes, independent of the input journal.
        internal void WriteResults(BinaryWriter w)
        {
            w.Write(Quantities.Count);
            foreach (var q in Quantities)
            {
                w.Write(q.Key.Object); w.Write(q.Key.Property); w.Write(q.Value);
            }
            foreach (var p in people.Values)
            {
                w.Write(p.Id); w.Write(p.Place); w.Write(p.Away); w.Write(p.Spent);
                p.Body?.Write(w);
                w.Write(p.Work?.Id ?? 0); w.Write(p.Work?.End ?? 0);
                w.Write(p.Seen.Count);
                foreach (string word in p.Seen) w.Write(word);
            }
            w.Write(Results.Count);
            foreach (var r in Results.Values)
            {
                w.Write(r.Attempt); w.Write(r.Actor); w.Write(r.Operation);
                w.Write(r.From); w.Write(r.Until); w.Write((int)r.Outcome);
            }
            w.Write(spoken.Count);
            foreach (var s in spoken)
            {
                w.Write(s.Id); w.Write(s.At); w.Write(s.Speaker); w.Write(s.To);
                w.Write(s.Text); w.Write(s.Complete);
            }
            w.Write(kept.Count);
            foreach (long id in kept) w.Write(id);
        }
    }

    // A Town is determined by its private opening, accepted external inputs
    // in delivery order and the elapsed time of its enclosing world.
    internal sealed class TownHistory
    {
        internal const int MaxRows = 1000000;
        const int MaxBytes = 32 * 1024 * 1024;
        static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        readonly byte[] opening;
        readonly List<(long At, long Id, long Player, Utterance Ask)> inputs =
            new List<(long, long, long, Utterance)>();

        TownHistory(byte[] opening) { this.opening = opening; }

        internal static int Count(BinaryReader r)
        {
            int n = r.ReadInt32();
            if (n < 0 || n > MaxRows) throw new InvalidDataException("Invalid Town input count");
            return n;
        }

        static byte[] Freeze(TownOpening input)
        {
            using var buffer = new MemoryStream();
            using var w = new BinaryWriter(buffer, Utf8, true);
            input.WriteOpening(w);
            if (buffer.Length > MaxBytes) throw new InvalidDataException("Town opening exceeds budget");
            return buffer.ToArray();
        }

        internal static Town Open(TownOpening input)
        {
            if (input == null) throw new ArgumentNullException(nameof(input));
            var bytes = Freeze(input);
            using var buffer = new MemoryStream(bytes, false);
            using var r = new BinaryReader(buffer, Utf8);
            var snapshot = TownOpening.ReadOpening(r);
            if (buffer.Position != buffer.Length) throw new InvalidDataException("Incomplete Town opening");
            return new Town(snapshot) { History = new TownHistory(bytes) };
        }

        internal void Request(long input, Utterance line) => inputs.Add((line.At, input, line.Speaker, line));
        internal void Withdraw(long at, long input, long player) => inputs.Add((at, input, player, null));

        static byte[] Outcome(Town town)
        {
            using var hash = System.Security.Cryptography.SHA256.Create();
            using var sink = new System.Security.Cryptography.CryptoStream(Stream.Null, hash,
                System.Security.Cryptography.CryptoStreamMode.Write);
            using (var w = new BinaryWriter(sink, Utf8, true)) town.WriteResults(w);
            sink.FlushFinalBlock();
            return hash.Hash;
        }

        internal string Encode(Town town, long elapsed)
        {
            if (inputs.Count > MaxRows) throw new InvalidDataException("Too many Town inputs");
            using var buffer = new MemoryStream();
            using var w = new BinaryWriter(buffer, Utf8, true);
            w.Write(elapsed);
            w.Write(opening);
            w.Write(inputs.Count);
            foreach (var input in inputs)
            {
                w.Write(input.At); w.Write(input.Id); w.Write(input.Player);
                var ask = input.Ask;
                w.Write(ask != null);
                if (ask == null) continue;
                w.Write(ask.To); w.Write(ask.Target); w.Write(ask.Name); w.Write(ask.Action);
                w.Write(ask.Due.HasValue);
                if (ask.Due.HasValue) w.Write(ask.Due.Value);
            }
            w.Write(Outcome(town));
            if (buffer.Length > MaxBytes) throw new InvalidDataException("Town journal exceeds budget");
            return Convert.ToBase64String(buffer.GetBuffer(), 0, (int)buffer.Length);
        }

        internal static Town Restore(string payload, long elapsed)
        {
            try
            {
                var data = Convert.FromBase64String(payload);
                if (data.Length > MaxBytes) throw new InvalidDataException("Invalid Town journal size");
                using var buffer = new MemoryStream(data, false);
                using var r = new BinaryReader(buffer, Utf8);
                if (r.ReadInt64() != elapsed) throw new InvalidDataException("Town clock mismatch");
                var initial = TownOpening.ReadOpening(r);
                var town = new Town(initial) { History = new TownHistory(Freeze(initial)) };
                long now = 0;
                void Move(long until)
                {
                    if (until < now || until > elapsed) throw new InvalidDataException("Noncausal Town input");
                    while (now < until)
                    {
                        now = town.Prepare(now, until);
                        town.Publish(now);
                    }
                }

                int count = Count(r);
                for (int i = 0; i < count; i++)
                {
                    Move(r.ReadInt64());
                    long id = r.ReadInt64(), player = r.ReadInt64();
                    bool accepted = r.ReadBoolean()
                        ? town.Ask(now, id, player, r.ReadInt64(), r.ReadInt64(), r.ReadString(), r.ReadString(),
                            r.ReadBoolean() ? r.ReadInt64() : (long?)null)
                        : town.Withdraw(now, id, player);
                    if (!accepted || town.History.inputs.Count != i + 1)
                        throw new InvalidDataException("Rejected or duplicate Town input");
                }
                if (buffer.Length - buffer.Position != 32) throw new InvalidDataException("Invalid Town trailer");
                Move(elapsed);
                if (town.History.Encode(town, now) != payload)
                    throw new InvalidDataException("Town replay differs from the recorded result");
                return town;
            }
            catch (Exception ex) when (ex is EndOfStreamException || ex is ArgumentException ||
                ex is FormatException || ex is OverflowException || ex is InvalidOperationException ||
                ex is KeyNotFoundException || ex is IndexOutOfRangeException)
            {
                throw new InvalidDataException("Invalid Town checkpoint", ex);
            }
        }
    }
}
