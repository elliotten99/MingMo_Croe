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
        // The speaker's outstanding words are independent of whether the
        // parties meant the same thing. Only the audit uses the matched reply.
        readonly Dictionary<long, Utterance> promises = new Dictionary<long, Utterance>();
        readonly Dictionary<long, long> agreed = new Dictionary<long, long>();
        readonly Dictionary<(long Listener, long Line), HearingRecord> fragments =
            new Dictionary<(long, long), HearingRecord>();
        // A partly heard answer to a clarification is not a fresh motive.
        readonly HashSet<(long Person, long Other, long Object, string Action)> pursued =
            new HashSet<(long, long, long, string)>();
        readonly HashSet<(long Person, long Target, string Effect)> raised =
            new HashSet<(long, long, string)>();
        readonly Dictionary<long, long[]> presentWitnesses = new Dictionary<long, long[]>();
        readonly Dictionary<long, Aim> unsolved = new Dictionary<long, Aim>();
        readonly Dictionary<long, IReadOnlyList<Aim>> pendingHelp = new Dictionary<long, IReadOnlyList<Aim>>();
        readonly HashSet<long> reunited = new HashSet<long>();
        readonly HashSet<long> returning = new HashSet<long>();
        readonly List<(long Person, long To, HearingRecord Heard, ReplyPlan Plan)> replies =
            new List<(long, long, HearingRecord, ReplyPlan)>();
        // Keep what reached the listener, never a preselected future answer.
        readonly Dictionary<long, HearingRecord> unanswered = new Dictionary<long, HearingRecord>();
        long lastLine;

        bool Meets(Inhabitant actor, Inhabitant other) =>
            !actor.Away && !other.Away && !actor.Blind && actor.Id != other.Id && actor.Place == other.Place && other.Body?.Alive != false;

        // Called instead of starting work when personal deliberation has
        // found no known route within the person's own perceived window.
        void ConsiderTalk(long now, Inhabitant actor, Proposal intent)
        {
            if (actor.Away) return;
            var parts = intent.Concerns.Count == 1 && (intent.Reason == "missing_method_or_window" ||
                actor.Body?.CanWork == false || raised.Any(r => r.Person == actor.Id))
                ? actor.Mind.Prerequisites(intent.Concerns.Single(), now) : Array.Empty<Aim>();
            raised.RemoveWhere(x => x.Person == actor.Id &&
                !intent.Concerns.Concat(intent.Shareable).Concat(parts)
                    .Any(c => c.Object == x.Target && c.Effect == x.Effect));
            if (intent.Shareable.Count != 0 && !actor.Player && !Speaking(actor.Id) &&
                actor.Body?.CanSpeak != false && !Busy(actor, now))
            {
                var help = (from need in intent.Shareable
                            from other in people.Values
                            where Meets(actor, other) && actor.Mind.Language.CanApproach(other.Id, need.Object, need.Effect)
                            select (Goal: need, Other: other.Id)).ToArray();
                if (help.Length != 1)
                {
                    pendingHelp[actor.Id] = intent.Shareable;
                    presentWitnesses[actor.Id] = help.Select(o => o.Other).Distinct().ToArray();
                    return;
                }
                var (goal, otherId) = help.Single();
                if (!actor.Mind.TryOffer(goal.Effect, out var payment) ||
                    !raised.Add((actor.Id, goal.Object, goal.Effect))) return;
                var request = new Utterance(checked(++lastLine), actor.Id, otherId, now, Saying.Ask,
                    goal.Object, actor.Mind.Language.Description(goal.Object), goal.Effect,
                    due: actor.Mind.RequestBy(goal, now), pay: payment);
                actor.Mind.AskedForHelp(request, goal);
                talking.Add(actor.Id, new SpeechTurn(request));
                return;
            }
            bool cannotAct = actor.Body?.CanWork == false && needs.ContainsKey(actor.Id);
            if ((!cannotAct && intent.Reason != "missing_method_or_window") || intent.Concerns.Count != 1 ||
                actor.Player || Speaking(actor.Id)) return;
            var concern = intent.Concerns.Single();
            unsolved[actor.Id] = concern;
            var language = actor.Mind.Language;
            // Ask only for a gap the speaker can describe to someone they
            // have reason to approach. No ordering among people or remedies.
            var options = (from aim in parts.Append(concern)
                           let name = language.Description(aim.Object)
                           where name != null && actor.Body?.CanSpeak != false
                           from other in people.Values
                           where Meets(actor, other) && language.CanApproach(other.Id, aim.Object, aim.Effect)
                           select (other.Id, aim.Object, name, aim.Effect, Part: aim)).Distinct().Take(2).ToArray();
            if (options.Length != 0) presentWitnesses[actor.Id] = options.Select(o => o.Id).ToArray();
            Compensation pay = null;
            bool canAsk = options.Any(o => actor.Mind.TryOffer(o.Effect, out _));
            var unknown = CanInspect(actor, now)
                ? actor.Mind.InquiryTargets(now, InspectionSeconds, concern)
                    .Where(obj => !searched.Contains((actor.Id, actor.Place, obj))).Take(2).ToArray()
                : Array.Empty<long>();
            // The person may know who to question without knowing what
            // that person has seen, or whether they will answer at all.
            var questions = (from other in people.Values
                             where actor.Body?.CanSpeak != false && !Busy(actor, now) && Meets(actor, other)
                             from item in actor.Mind.QuestionsFor(other.Id, now, concern)
                             select (other.Id, item.Object, item.Property)).Distinct().Take(2).ToArray();
            if (questions.Length != 0) presentWitnesses[actor.Id] = questions.Select(q => q.Id).ToArray();
            if (ConsiderWalking(actor, now, concern, canAsk || unknown.Length != 0 || questions.Length != 0))
                return;
            if (questions.Length != 0)
            {
                if (!canAsk && unknown.Length == 0 && questions.Length == 1)
                {
                    var q = questions.Single();
                    var inquiry = new Utterance(checked(++lastLine), actor.Id, q.Id, now,
                        Saying.Inquire, q.Object, language.Description(q.Object), q.Property);
                    talking.Add(actor.Id, new SpeechTurn(inquiry));
                }
                return;
            }
            if (unknown.Length != 0)
            {
                if (!canAsk && unknown.Length == 1) actor.Looking = (unknown.Single(), now, 0);
                return;
            }
            if (options.Length != 1) return;
            var choice = options.Single();
            if (!actor.Mind.TryOffer(choice.Effect, out pay)) return;
            long? due = actor.Mind.RequestBy(concern, choice.Part, now);
            if (choice.Part != concern && due - now <= (pay == null ? 4 : 5) ||
                !raised.Add((actor.Id, choice.Object, choice.Effect))) return;
            var line = new Utterance(checked(++lastLine), actor.Id, choice.Id, now,
                Saying.Ask, choice.Object, choice.name, choice.Effect,
                due: due, pay: pay);
            if (concern.Period.HasValue || choice.Part != concern)
                actor.Mind.AskedForHelp(line, choice.Part);
            talking.Add(actor.Id, new SpeechTurn(line));
        }

        void Revisit(long now)
        {
            // A reunion can clarify a fragment. An overdue speaker can
            // also become free to ask while the other person is still here.
            bool Encounter(Inhabitant a, Inhabitant b) => Meets(a, b) &&
                (now % World.SecondsPerDay == 0 || returning.Contains(a.Id) || returning.Contains(b.Id));
            var questions = new List<Utterance>();
            foreach (var actor in people.Values.OrderBy(p => p.Id))
            {
                if (actor.Away || actor.Player || actor.Looking.HasValue || actor.Work != null || Speaking(actor.Id) || actor.Body?.CanSpeak == false)
                    continue;
                var language = actor.Mind.Language;
                var unfinished = fragments.Values.Where(h => h.To == actor.Id && h.Action != null &&
                    h.Target.HasValue && !h.Complete && !Speaking(h.Speaker) &&
                    !pursued.Contains((actor.Id, h.Speaker, h.Target.Value, h.Action)) &&
                    (h.At + h.Parts.Count) / World.SecondsPerDay < now / World.SecondsPerDay &&
                    language.WantsClarification(h.Speaker, h.Action) && Encounter(actor, people[h.Speaker]))
                    .Select(h => (h.Id, Other: h.Speaker, Target: h.Target.Value, h.Name, h.Action));
                var debts = promises.Values.Where(u => u.Speaker == actor.Id && !Speaking(u.To) &&
                    !Busy(actor, now) && !(u.Due > now) &&
                    !pursued.Contains((actor.Id, u.To, u.Target, u.Action)) &&
                    (u.At + u.Parts.Count) / World.SecondsPerDay < now / World.SecondsPerDay &&
                    language.WantsClarification(u.To, u.Action) &&
                    (Encounter(actor, people[u.To]) || u.Due.HasValue && actor.Dirty && Meets(actor, people[u.To])))
                    .Select(u => (u.Id, Other: u.To, u.Target, u.Name, u.Action));
                var grounds = unfinished.Concat(debts).Take(2).ToArray();
                if (grounds.Length != 1) continue;
                var ground = grounds.Single();
                pursued.Add((actor.Id, ground.Other, ground.Target, ground.Action));
                var question = new Utterance(checked(++lastLine), actor.Id, ground.Other, now,
                    Saying.Clarify, ground.Target, ground.Name, ground.Action, reference: ground.Id);
                questions.Add(question);
            }
            foreach (var question in questions)
            {
                talking.Add(question.Speaker, new SpeechTurn(question));
                people[question.Speaker].Dirty = true;
            }
        }

        internal IReadOnlyList<Utterance> Spoken => spoken.AsReadOnly();
        internal IReadOnlyList<long> Kept => kept.AsReadOnly();
        internal bool Speaking(long person) => talking.ContainsKey(person);
        internal long? NextWord(long now) => talking.Values.Min(t => (long?)t.Next);

        internal bool Ask(long now, long input, long player, long to, long obj, string name, string action, long? due, Compensation pay)
        {
            if (input <= 0 || !people.TryGetValue(player, out var actor) || !actor.Player) return false;
            if (searches.ContainsKey(input) || walksByInput.ContainsKey(input) || actions.ContainsKey(input)) return false;
            if (requests.TryGetValue(input, out var prior))
                return prior.Kind == Saying.Ask && !prior.Reference.HasValue && prior.Speaker == player && prior.To == to && prior.Target == obj &&
                    prior.Name == name && prior.Action == action && prior.Due == due && prior.Pay == pay;

            // The player can call out an addressee. A successful input
            // means only that speech began, even if no one answers.
            if (actor.Looking.HasValue || actor.Work != null || pendingAction != null || actor.Away || to <= 0 || to == player || Speaking(player) || actor.Body?.CanSpeak == false ||
                obj <= 0 || string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(action) || due < now)
                return false;

            var line = new Utterance(checked(++lastLine), player, to, now, Saying.Ask, obj, name, action, due, pay: pay);
            History.Request(input, line);
            requests.Add(input, line);
            talking.Add(player, new SpeechTurn(line));
            actor.Dirty = true;
            return true;
        }

        internal bool Withdraw(long now, long input, long player)
        {
            if (searches.ContainsKey(input)) return StopInspection(now, input, player);
            if (walksByInput.ContainsKey(input)) return WithdrawWalk(now, input, player);
            if (actions.ContainsKey(input)) return StopAction(now, input, player);
            if (!requests.TryGetValue(input, out var line) || line.Speaker != player || line.At > now) return false;
            if (withdrawn.Contains(input)) return true;
            if (!talking.TryGetValue(player, out var turn) || turn.Line != line) return false;
            talking.Remove(player);
            History.Withdraw(now, input, player);
            withdrawn.Add(input);
            people[player].Dirty = true;
            return true;
        }

        internal void SpeakAt(long now)
        {
            returning.Clear();
            returning.UnionWith(reunited);
            reunited.Clear();
            foreach (var person in people.Values)
                if (person.Away) returning.Add(person.Id);
            var batch = new List<Utterance>();
            foreach (var turn in talking.Values.Where(t => t.Next == now).OrderBy(t => t.Line.Speaker).ToArray())
            {
                var actor = people[turn.Line.Speaker];
                if (!actor.Away && actor.Body?.CanSpeak != false && !Busy(actor, now - 1))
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

            foreach (var line in batch)
            {
                int segment = line.Parts.Count - 1;
                var source = people[line.Speaker];
                if (line.Complete)
                {
                    if (line.Kind == Saying.Ask && line.Reference.HasValue)
                        source.Mind.RenewAppeal(line);
                    source.Mind.Language.RememberOwn(line);
                    if (line.Kind == Saying.Inquire) source.Mind.RememberInquiry(line);
                    // A speaker acts on their own understanding, even if the
                    // other party meant a different object by the same name.
                    if (line.Kind == Saying.Accept) source.Mind.Undertake(line);
                }
                foreach (var listener in people.Values)
                {
                    if (listener.Away || listener.Id == line.Speaker || listener.Place != source.Place || listener.Deaf ||
                        listener.Body?.Alive == false || listener.Masked.Contains(segment)) continue;

                    // Retain only earlier fragments actually received. Someone
                    // arriving now cannot reconstruct the start from a suffix.
                    var language = listener.Mind.Language;
                    var heard = language.Hear(line, Enumerable.Range(0, segment).ToArray());
                    listener.Seen.Add(line.Parts[segment]);
                    if (heard.Kind == Saying.Report && listener.Mind.HearObservation(heard))
                    {
                        attemptedReview.Remove((listener.Id, listener.Place, heard.Target.Value));
                        listener.Dirty = true;
                    }
                    if (listener.Id == line.To)
                    {
                        var key = (listener.Id, line.Id);
                        if (heard.Complete)
                        {
                            language.RememberHeard(heard);
                            if (heard.Kind == Saying.Refuse && heard.Target is long target &&
                                !language.CanApproach(heard.Speaker, target, heard.Action))
                                raised.Remove((listener.Id, target, heard.Action));
                            if (heard.Kind == Saying.Accept || heard.Kind == Saying.Refuse)
                                listener.Dirty = true;
                            if (heard.Kind == Saying.Confirm) ReconsiderLapse(listener, heard, line.Reference, now);
                            fragments.Remove(key);
                            if (heard.Kind == Saying.Ask && heard.Target.HasValue)
                            {
                                pursued.Remove((listener.Id, heard.Speaker, heard.Target.Value, heard.Action));
                                var older = fragments.Where(pair => pair.Key.Listener == listener.Id &&
                                    pair.Value.At < heard.At && pair.Value.Speaker == heard.Speaker &&
                                    pair.Value.Target == heard.Target && pair.Value.Action == heard.Action);
                                foreach (var previous in older.Select(pair => pair.Key).ToArray())
                                    fragments.Remove(previous);
                            }
                        }
                        else if (line.Kind != Saying.Report && line.Kind != Saying.Inquire)
                            fragments[key] = heard;
                    }
                    if (!heard.Complete || listener.Player || listener.Id != line.To ||
                        listener.Body?.CanSpeak == false || Speaking(listener.Id)) continue;

                    ConsiderReply(listener, heard, now);
                }

                if (line.Complete && line.Kind == Saying.Accept && line.Reference.HasValue)
                {
                    var prior = promises.Values.SingleOrDefault(p => p.Speaker == line.Speaker && p.To == line.To &&
                        p.Target == line.Target && p.Action == line.Action && p.Due == line.Due && p.Pay == line.Pay &&
                        p.Clause?.Stage == line.Clause?.Stage && p.Clause?.Fact == line.Clause?.Fact);
                    if (prior == null) promises.Add(line.Id, line);
                    if (spoken.Any(r => r.Kind == Saying.Ask && r.Complete && r.Id == line.Reference &&
                        r.Speaker == line.To && r.To == line.Speaker && r.Target == line.Target && r.Action == line.Action && r.Pay == line.Pay))
                        agreed.TryAdd(prior?.Id ?? line.Id, line.Id);
                }
            }
        }

        void ConsiderReply(Inhabitant listener, HearingRecord heard, long now)
        {
            if (heard.Kind == Saying.Inquire)
            {
                if (listener.Mind.DescribeFor(checked(lastLine + 1), heard, now) != null)
                    replies.Add((listener.Id, heard.Speaker, heard, null));
                return;
            }
            var plan = heard.Kind == Saying.Clarify
                ? listener.Mind.RevisitRequest(heard, spoken.Where(u => u.Speaker == listener.Id), now, listener.Place)
                : listener.Mind.AnswerRequest(heard, now, listener.Place, listener.Work?.Proposal);
            if (plan != null) replies.Add((listener.Id, heard.Speaker, heard, plan));
        }

        void ReconsiderReplies(long now)
        {
            foreach (var entry in unanswered.ToArray())
            {
                var listener = people[entry.Value.ListenerId];
                var speaker = people[entry.Value.Speaker];
                if (listener.Away || speaker.Away || listener.Place != speaker.Place ||
                    listener.Body?.Alive == false || speaker.Body?.Alive == false)
                {
                    unanswered.Remove(entry.Key);
                    continue;
                }
                if (listener.Work != null || Busy(listener, now) || Speaking(listener.Id) ||
                    listener.Body?.CanSpeak == false) continue;
                unanswered.Remove(entry.Key);
                ConsiderReply(listener, entry.Value, now);
            }
        }

        // Speech has paid for [now-1, now). Apply outgoing words before
        // transfers and only start the next turn after attendance settles.
        internal void AttendanceChanged(long now)
        {
            returning.RemoveWhere(id => people[id].Away);
            // Losing sight of the addressee mid-question is observable.
            // Silence after the whole question conveys no such evidence.
            foreach (var turn in talking.Values.ToArray())
            {
                var line = turn.Line;
                if (line.Kind != Saying.Clarify || !(line.Reference is long id) ||
                    !promises.TryGetValue(id, out var old) || !old.Due.HasValue ||
                    Meets(people[line.Speaker], people[line.To])) continue;
                talking.Remove(line.Speaker);
                pursued.Remove((line.Speaker, line.To, line.Target, line.Action));
                people[line.Speaker].Dirty = true;
            }
            foreach (var id in talking.Keys.Where(id => people[id].Away).ToArray())
            {
                talking.Remove(id);
                people[id].Dirty = true;
            }

            foreach (var person in people.Values)
            {
                if (person.Away || person.Blind || person.Body?.Alive == false || Busy(person, now)) continue;
                foreach (var need in person.Mind.MissingHelp(now, id => Meets(person, people[id])))
                {
                    raised.Remove((person.Id, need.Object, need.Effect));
                    person.Dirty = true;
                }
            }
            foreach (var previous in presentWitnesses)
            {
                var person = people[previous.Key];
                if (!person.Away && previous.Value.Any(id => !Meets(person, people[id]))) person.Dirty = true;
            }
            // A new encounter can open a route to knowledge. Don't wake
            // unrelated people or consult the arriving person's memory.
            if (returning.Count != 0)
                foreach (var item in unsolved)
                {
                    var person = people[item.Key];
                    if (returning.Any(id => Meets(person, people[id]) &&
                        (person.Mind.QuestionsFor(id, now, item.Value).Count != 0 ||
                         person.Mind.Prerequisites(item.Value, now).Append(item.Value).Any(part =>
                             person.Mind.Language.CanApproach(id, part.Object, part.Effect))))) person.Dirty = true;
                }

            if (returning.Count != 0)
                foreach (var item in pendingClues)
                {
                    var person = people[item.Key];
                    if (returning.Any(id => Meets(person, people[id]) &&
                        person.Mind.ClueQuestions(id, now, item.Value).Count != 0)) person.Dirty = true;
                }

            if (returning.Count != 0)
                foreach (var item in pendingHelp)
                {
                    var person = people[item.Key];
                    if (returning.Any(id => Meets(person, people[id]) && item.Value.Any(aim =>
                        person.Mind.Language.CanApproach(id, aim.Object, aim.Effect)))) person.Dirty = true;
                }
            ReconsiderReplies(now);
            // With no personal basis for choosing between simultaneous
            // answers, neither arrival order nor identity breaks the tie.
            bool Together(long a, long b) => !people[a].Away && !people[b].Away &&
                people[a].Place == people[b].Place && people[a].Body?.Alive != false &&
                people[b].Body?.Alive != false;
            foreach (var group in replies.Where(x => Together(x.Person, x.To)).GroupBy(x => x.Person))
            {
                if (group.Count() != 1)
                {
                    // No independent reason to choose yet. Keep what was
                    // actually heard in case the available company changes.
                    foreach (var pending in group) unanswered.TryAdd(pending.Heard.Id, pending.Heard);
                    continue;
                }
                var proposal = group.Single();
                var responder = people[proposal.Person];
                var reply = proposal.Plan != null ? proposal.Plan.Say(checked(lastLine + 1), now)
                    : responder.Mind.DescribeFor(checked(lastLine + 1), proposal.Heard, now);
                if (reply == null) continue;
                // Between two operations the work slot is empty, but the
                // remaining task can still depend on every second left.
                var active = responder.Work?.Proposal ?? responder.Mind.Consider(now, responder.Place);
                if (responder.Looking.HasValue || responder.Body?.CanWork != false &&
                    !responder.Mind.CanPauseToReply(active, now, reply.Parts.Count, responder.Place, proposal.Heard))
                {
                    // Keep each question until the listener can reconsider
                    // the whole group. One caller might have gone by then.
                    unanswered.TryAdd(proposal.Heard.Id, proposal.Heard);
                    continue;
                }
                lastLine = reply.Id;
                talking.Add(group.Key, new SpeechTurn(reply));
                people[group.Key].Dirty = true;
            }
            replies.Clear();
            if (returning.Count != 0 || now % World.SecondsPerDay == 0 ||
                promises.Values.Any(p => p.Due <= now && people[p.Speaker].Dirty)) Revisit(now);
        }
    }
}
