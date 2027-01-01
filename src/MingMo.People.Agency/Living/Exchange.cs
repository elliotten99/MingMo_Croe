using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    public enum Saying { Ask, Hint, Acknowledge, Accept, Refuse, Clarify, Confirm, Inquire, Report, Counter }
    public enum ClauseStage { Consent, Start, Maintain, Finish }

    public sealed class Clause
    {
        public ClauseStage Stage { get; }
        public string Fact { get; }

        public Clause(ClauseStage stage, string fact)
        {
            if (!Enum.IsDefined(typeof(ClauseStage), stage) || string.IsNullOrWhiteSpace(fact))
                throw new ArgumentException("Specify the fact and when it matters.");
            Stage = stage;
            Fact = fact;
        }

        internal string Words => Stage switch
        {
            ClauseStage.Consent => "眼下得是" + Fact,
            ClauseStage.Start => "动手时得是" + Fact,
            ClauseStage.Maintain => "从头到尾都得是" + Fact,
            _ => "完工时得是" + Fact
        };
    }

    // The host holds the intended referent. Only the audible description
    // crosses into a listener's memory; the actual object key never does.
    public sealed class Utterance
    {
        public long Id { get; }
        public long Speaker { get; }
        public long To { get; }
        public long At { get; }
        public Saying Kind { get; }
        public long Target { get; }
        public string Name { get; }
        public string Action { get; }
        public Observation Observation { get; }
        public Compensation Pay { get; }
        public long? Due { get; }
        public Clause Clause { get; }
        public long? Reference { get; }
        public IReadOnlyList<string> Parts { get; }
        public bool Complete { get; }
        public string Text => string.Concat(Parts);

        public Utterance(long id, long speaker, long to, long at, Saying kind, long target,
            string name, string action, long? due = null, Clause clause = null, int? spoken = null,
            long? reference = null, Compensation pay = null)
            : this(null, id, speaker, to, at, kind, target, name, action, due, clause, spoken, reference, pay) { }

        internal Utterance(Observation observation, long id, long speaker, long to, long at, Saying kind,
            long target, string name, string action, long? due = null, Clause clause = null,
            int? spoken = null, long? reference = null, Compensation pay = null)
        {
            if ((kind == Saying.Report) != (observation != null) ||
                observation != null && (observation.SeenAt > at || to == speaker ||
                due.HasValue || clause != null || pay != null))
                throw new ArgumentException("A report describes a single past observation.");
            if (kind == Saying.Inquire && (to == speaker || due.HasValue || clause != null ||
                reference.HasValue || pay != null)) throw new ArgumentException("Expected a question about a property.");
            if (kind == Saying.Counter && (speaker == to || !due.HasValue || !reference.HasValue || clause != null))
                throw new ArgumentException("Expected a proposed date for an earlier request.");
            Observation = observation;
            if (id <= 0 || speaker <= 0 || to <= 0 || at < 0 || target <= 0 || due < 0 ||
                reference <= 0 || reference == id || string.IsNullOrWhiteSpace(name) ||
                string.IsNullOrWhiteSpace(action))
                throw new ArgumentException("Expected positive identities, nonnegative time and explicit words.");
            Id = id;
            Speaker = speaker;
            To = to;
            At = at;
            Kind = kind;
            Target = target;
            Name = name;
            Action = action;
            Pay = pay;
            Due = due;
            Clause = clause;
            Reference = reference;
            var parts = new List<string> { name + "，", action + "，" };
            if (pay != null) parts.Add(pay.Words + "，");
            if (due.HasValue)
            {
                long second = due.Value;
                parts.Add(string.Format(CultureInfo.InvariantCulture, "最迟第{0}日{1:D2}时{2:D2}分{3:D2}秒，",
                    second / 86400 + 1, second / 3600 % 24, second / 60 % 60, second % 60));
            }
            if (clause != null) parts.Add(clause.Words + "，");
            parts.Add(kind switch
            {
                Saying.Counter => "改到这个时候成吗？",
                Saying.Ask => "能劳你帮忙吗？",
                Saying.Hint => "有人搭把手就好了。",
                Saying.Acknowledge => "我听见了。",
                Saying.Accept => "这事我应下了。",
                Saying.Refuse => "我不能应你。",
                Saying.Inquire => "你亲眼见到的情形如何？",
                Saying.Report => observation.Words,
                Saying.Confirm => "对，我说的就是这一件。",
                Saying.Clarify => "你说的是这一件吗？",
                _ => throw new ArgumentOutOfRangeException(nameof(kind))
            });
            int count = spoken ?? parts.Count;
            if (count < 0 || count > parts.Count) throw new ArgumentOutOfRangeException(nameof(spoken));
            Parts = Array.AsReadOnly(parts.Take(count).ToArray());
            Complete = count == parts.Count;
        }

        public Utterance Prefix(int spoken)
        {
            if (spoken > Parts.Count) throw new ArgumentOutOfRangeException(nameof(spoken));
            return new Utterance(Observation, Id, Speaker, To, At, Kind, Target, Name, Action, Due, Clause, spoken, Reference, Pay);
        }
    }

    public sealed partial class HearingRecord
    {
        public long Id { get; }
        public long Speaker { get; }
        public long ListenerId { get; }
        public long To { get; }
        public long At { get; }
        public IReadOnlyList<string> Parts { get; }
        public string Text => string.Concat(Parts);
        public bool Complete { get; }
        public string Name { get; }
        public long? Target { get; }
        public long? PayTarget { get; }
        public Saying? Kind { get; }
        internal long? Reference { get; }
        public string Action { get; }
        public Observation Observation { get; }
        public Compensation Pay { get; }
        public long? Due { get; }
        public Clause Clause { get; }

        internal HearingRecord(long listener, Utterance line, string[] parts, long? target, long? payTarget)
        {
            Id = line.Id;
            Speaker = line.Speaker;
            ListenerId = listener;
            To = line.To;
            At = line.At;
            Parts = Array.AsReadOnly(parts);
            bool Heard(int index) => index < parts.Length && parts[index].Length != 0;
            Complete = line.Complete && parts.All(part => part.Length != 0);
            if (Heard(0))
            {
                Name = line.Name;
                Target = target;
            }
            if (Heard(1)) Action = line.Action;
            int next = 2;
            if (line.Pay != null && Heard(next++))
            {
                Pay = line.Pay;
                PayTarget = payTarget;
            }
            if (line.Due.HasValue && Heard(next++)) Due = line.Due;
            if (line.Clause != null && Heard(next)) Clause = line.Clause;
            if (Complete)
            {
                Kind = line.Kind;
                Observation = line.Observation;
                if (line.To == listener) Reference = line.Reference;
            }
        }
    }

    public sealed class ReplyPlan
    {
        readonly HearingRecord basis;
        readonly Compensation renewedTerms;
        readonly long? negotiatedDue;
        public Saying Kind { get; }
        public string Reason { get; }

        internal ReplyPlan(HearingRecord heard, Saying kind, string reason, Compensation terms = null, long? due = null)
        {
            basis = heard;
            renewedTerms = terms;
            negotiatedDue = due;
            Kind = kind;
            Reason = reason;
        }

        // Neither the grounds for the choice nor the petitioner's deadline
        // and qualifications become words by implication.
        public Utterance Say(long id, long at, long? due = null, Clause clause = null, int? spoken = null)
        {
            if (at < basis.At || basis.Pay != null && at - basis.At < basis.Parts.Count)
                throw new ArgumentOutOfRangeException(nameof(at));
            return new Utterance(id, basis.ListenerId, basis.Speaker, at, Kind, basis.Target.Value,
                basis.Name, basis.Action, negotiatedDue ?? due, clause, spoken, basis.Id, Kind == Saying.Accept ? basis.Pay : renewedTerms);
        }
    }

    public sealed partial class Listener
    {
        readonly Dictionary<string, long> names = new Dictionary<string, long>();
        readonly Dictionary<string, (bool cares, bool capable, long seconds)> skills =
            new Dictionary<string, (bool, bool, long)>();
        readonly HashSet<string> seen = new HashSet<string>();
        readonly Dictionary<(long speaker, string action), bool> experience =
            new Dictionary<(long, string), bool>();
        readonly Dictionary<long, HearingRecord> memory = new Dictionary<long, HearingRecord>();

        public long Person { get; }

        public Listener(long person)
        {
            if (person <= 0) throw new ArgumentOutOfRangeException(nameof(person));
            Person = person;
        }

        public Listener Copy()
        {
            var copy = new Listener(Person);
            foreach (var pair in names) copy.names.Add(pair.Key, pair.Value);
            foreach (var pair in skills) copy.skills.Add(pair.Key, pair.Value);
            copy.seen.UnionWith(seen);
            foreach (var pair in experience) copy.experience.Add(pair.Key, pair.Value);
            // Hearing records are immutable. A longer prefix replaces the entry.
            foreach (var pair in memory) copy.memory.Add(pair.Key, pair.Value);
            CopyConversationTo(copy);
            return copy;
        }

        public void Recognize(string name, long target)
        {
            if (target <= 0 || string.IsNullOrWhiteSpace(name)) throw new ArgumentException();
            names[name] = target;
        }

        public long? Referent(string name) =>
            name != null && names.TryGetValue(name, out long target) ? target : (long?)null;

        public void Learn(string action, bool cares, bool capable, long seconds)
        {
            if (seconds <= 0 || string.IsNullOrWhiteSpace(action)) throw new ArgumentException();
            skills[action] = (cares, capable, seconds);
        }

        public void Witness(string fact, bool present = true)
        {
            if (string.IsNullOrWhiteSpace(fact)) throw new ArgumentException(nameof(fact));
            if (present) seen.Add(fact);
            else seen.Remove(fact);
        }

        public void Remember(long speaker, string action, bool reliable)
        {
            if (speaker <= 0 || string.IsNullOrWhiteSpace(action)) throw new ArgumentException();
            experience[(speaker, action)] = reliable;
        }

        // A personal description and a history of relying on this person
        // for the effect. No lookup of the other person's actual abilities.
        public string Description(long obj)
        {
            var labels = names.Where(e => e.Value == obj).Take(2).ToArray();
            return labels.Length == 1 ? labels[0].Key : null;
        }

        public bool WouldAsk(long other, string effect) =>
            AskAgain(other, effect) ?? (experience.TryGetValue((other, effect), out var reliable) && reliable);

        public bool WantsClarification(long other, string action) =>
            skills.TryGetValue(action, out var skill) && skill.cares &&
            (!experience.TryGetValue((other, action), out var reliable) || reliable);

        // A clarification is about what I meant, not another commitment.
        // Match against my own actual words, not an unseen request id.
        public ReplyPlan Explain(HearingRecord heard, IEnumerable<Utterance> ownWords, IReadOnlyList<Aim> needs)
        {
            if (heard.ListenerId != Person || heard.To != Person || !heard.Complete ||
                heard.Kind != Saying.Clarify || !heard.Target.HasValue) return null;
            // A counter and the renewed request may have identical words.
            // Only a complete answer heard here links the question to one.
            long? request = null;
            if (heard.Reference is long id && memory.TryGetValue(id, out var answer) &&
                answer.Kind == Saying.Accept && answer.Complete && answer.To == Person &&
                answer.Speaker == heard.Speaker) request = answer.Reference;
            var originals = ownWords.Where(u => (!request.HasValue || u.Id == request) &&
                u.Speaker == Person && u.To == heard.Speaker &&
                u.At < heard.At && u.Kind == Saying.Ask && u.Parts.Count >= 2 &&
                u.Action == heard.Action && u.Target == heard.Target).Take(2).ToArray();
            if (originals.Length != 1) return null;
            bool reliable = CanApproach(heard.Speaker, heard.Target.Value, heard.Action) &&
                needs.Any(aim => aim.Object == heard.Target && aim.Effect == heard.Action);
            return new ReplyPlan(heard, reliable ? Saying.Confirm : Saying.Refuse,
                reliable ? "recognized_request" : "unwilling_to_confirm");
        }

        public HearingRecord Hear(Utterance line, params int[] masked)
        {
            memory.TryGetValue(line.Id, out var prior);
            if (prior != null && (line.Speaker != prior.Speaker || line.To != prior.To || line.At != prior.At))
                throw new ArgumentException("The same utterance cannot change participants or time.");
            int kept = prior?.Parts.Count ?? 0;
            if (prior != null && kept >= line.Parts.Count) return prior;
            var parts = line.Parts.ToArray();
            for (int i = 0; i < parts.Length; i++)
            {
                if (i < kept)
                {
                    if (prior.Parts[i].Length != 0 && parts[i] != prior.Parts[i])
                        throw new ArgumentException("An audible phrase changed on replay.");
                    parts[i] = prior.Parts[i];
                }
                else if (Array.IndexOf(masked, i) >= 0) parts[i] = "";
            }
            long? target = prior?.Target;
            if (kept == 0 && parts.Length > 0 && parts[0].Length != 0 &&
                names.TryGetValue(line.Name, out var known)) target = known;
            // Resolve payment words when first heard, not at the end of
            // the sentence using a possibly changed vocabulary.
            long? payTarget = prior?.PayTarget;
            if (kept <= 2 && parts.Length > 2 && parts[2].Length != 0 && line.Pay != null)
                payTarget = Referent(line.Pay.Name);
            return memory[line.Id] = new HearingRecord(Person, line, parts, target, payTarget);
        }

        public ReplyPlan Decide(HearingRecord heard, long now, long freeAt) =>
            Decide(heard, now, freeAt, false);

        public ReplyPlan Decide(HearingRecord heard, long now, long freeAt, bool wantsPay)
        {
            if (now < 0 || freeAt < 0 || now < heard.At) throw new ArgumentOutOfRangeException();
            if (heard.ListenerId != Person || heard.To != Person || !heard.Complete ||
                heard.Kind != Saying.Ask || !heard.Target.HasValue) return null;
            ReplyPlan Refuse(string reason) => new ReplyPlan(heard, Saying.Refuse, reason);
            if (!skills.TryGetValue(heard.Action, out var skill)) return null;
            if (heard.Pay != null)
            {
                if (now - heard.At < heard.Parts.Count) return null;
                if (!heard.PayTarget.HasValue) return Refuse("unknown_destination");
                if (!wantsPay) return Refuse("no_interest");
                // The assent itself repeats the payment as a fourth segment.
                if (now > long.MaxValue - 4) return Refuse("insufficient_time");
                freeAt = Math.Max(freeAt, now + 4);
            }
            else if (!skill.cares) return Refuse("no_interest");
            if (!skill.capable) return Refuse("no_means");
            if (!(AnswerAgain(heard.Speaker, heard.Action) ??
                (!experience.TryGetValue((heard.Speaker, heard.Action), out bool trusted) || trusted)))
                return Refuse("prior_experience");
            if (heard.Clause?.Stage == ClauseStage.Consent && !seen.Contains(heard.Clause.Fact))
                return Refuse("unconfirmed");
            if (heard.Due.HasValue && heard.Due.Value - Math.Max(now, freeAt) < skill.seconds)
                return Refuse("insufficient_time");
            return new ReplyPlan(heard, Saying.Accept, "willing_and_able");
        }
    }
}
