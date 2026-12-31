using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.People.Agency.Living;

namespace MingMo.Core.People.Living
{
    internal sealed partial class Town
    {
        sealed class SpeechTurn
        {
            internal readonly Utterance Line;
            internal int Count;
            internal int LogIndex = -1;
            internal long Next => checked(Line.At + Count + 1);
            internal SpeechTurn(Utterance line) { Line = line; }
        }

        readonly Dictionary<long, SpeechTurn> talking = new Dictionary<long, SpeechTurn>();
        readonly Dictionary<long, Utterance> requests = new Dictionary<long, Utterance>();
        readonly HashSet<long> withdrawn = new HashSet<long>();
        readonly List<Utterance> spoken = new List<Utterance>();
        readonly List<long> kept = new List<long>();
        readonly Dictionary<long, Utterance> promises = new Dictionary<long, Utterance>();
        long lastLine;

        internal IReadOnlyList<Utterance> Spoken => spoken.AsReadOnly();
        internal IReadOnlyList<long> Kept => kept.AsReadOnly();
        internal bool Speaking(long person) => talking.ContainsKey(person);
        internal long? NextWord(long now) => talking.Values.Min(t => (long?)t.Next);

        internal bool Ask(long now, long input, long player, long to, long obj, string name, string action, long? due)
        {
            if (input <= 0 || !people.TryGetValue(player, out var actor) || !actor.Player) return false;
            if (requests.TryGetValue(input, out var prior))
                return prior.Speaker == player && prior.To == to && prior.Target == obj &&
                    prior.Name == name && prior.Action == action && prior.Due == due;

            if (to == player || !people.ContainsKey(to) || Speaking(player) || actor.Body?.CanSpeak == false ||
                obj <= 0 || string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(action) || due < now)
                return false;

            var line = new Utterance(checked(++lastLine), player, to, now, Saying.Ask, obj, name, action, due);
            requests.Add(input, line);
            talking.Add(player, new SpeechTurn(line));
            actor.Dirty = true;
            return true;
        }

        internal bool Withdraw(long now, long input, long player)
        {
            if (!requests.TryGetValue(input, out var line) || line.Speaker != player || line.At > now) return false;
            if (withdrawn.Contains(input)) return true;
            if (!talking.TryGetValue(player, out var turn) || turn.Line != line) return false;
            talking.Remove(player);
            withdrawn.Add(input);
            people[player].Dirty = true;
            return true;
        }

        internal void SpeakAt(long now)
        {
            var batch = new List<Utterance>();
            foreach (var turn in talking.Values.Where(t => t.Next == now).OrderBy(t => t.Line.Speaker).ToArray())
            {
                var actor = people[turn.Line.Speaker];
                if (actor.Body?.CanSpeak != false)
                {
                    var prefix = turn.Line.Prefix(++turn.Count);
                    if (turn.LogIndex < 0)
                    {
                        turn.LogIndex = spoken.Count;
                        spoken.Add(prefix);
                    }
                    else spoken[turn.LogIndex] = prefix;
                    batch.Add(prefix);
                    if (!prefix.Complete) continue;
                }
                talking.Remove(actor.Id);
                actor.Dirty = true;
            }

            var proposals = new List<(long Person, ReplyPlan Plan)>();
            foreach (var line in batch)
            {
                int segment = line.Parts.Count - 1;
                var source = people[line.Speaker];
                foreach (var listener in people.Values)
                {
                    if (listener.Id == line.Speaker || listener.Place != source.Place || listener.Deaf ||
                        listener.Body?.Alive == false || listener.Masked.Contains(segment)) continue;

                    // Retain only earlier fragments actually received. Someone
                    // arriving now cannot reconstruct the start from a suffix.
                    var language = listener.Mind.Language;
                    var heard = language.Hear(line, Enumerable.Range(0, segment).ToArray());
                    listener.Seen.Add(line.Parts[segment]);
                    if (!heard.Complete || listener.Player || listener.Id != line.To ||
                        listener.Body?.CanSpeak == false || Speaking(listener.Id)) continue;

                    // A plain answer takes three seconds. No requested term
                    // silently becomes part of the respondent's own words.
                    var plan = language.Decide(heard, now, checked(now + 3));
                    if (plan != null) proposals.Add((listener.Id, plan));
                }

                if (line.Complete && line.Kind == Saying.Accept && line.Reference.HasValue &&
                    requests.Values.Any(r => r.Id == line.Reference && r.Speaker == line.To &&
                        r.To == line.Speaker && r.Target == line.Target && r.Action == line.Action))
                    promises.Add(line.Id, line);
            }

            // With no personal basis for choosing between simultaneous
            // answers, neither arrival order nor identity breaks the tie.
            foreach (var group in proposals.GroupBy(x => x.Person))
            {
                if (group.Count() != 1) continue;
                var reply = group.Single().Plan.Say(checked(++lastLine), now);
                talking.Add(group.Key, new SpeechTurn(reply));
                people[group.Key].Dirty = true;
            }
        }

        // Called after the effect was independently verified. A receipt that
        // cannot distinguish between two beneficiaries discharges neither.
        internal void Performed(long now, long person, long obj, string action)
        {
            var eligible = promises.Values.Where(p => p.Speaker == person && p.Target == obj &&
                p.Action == action && p.Clause == null && !(p.Due < now) &&
                p.At + p.Parts.Count <= now).Take(2).ToArray();
            if (eligible.Length != 1) return;
            kept.Add(eligible[0].Id);
            promises.Remove(eligible[0].Id);
        }
    }
}
