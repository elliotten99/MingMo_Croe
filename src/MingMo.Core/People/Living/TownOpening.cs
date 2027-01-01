using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.People.Agency.Living;

namespace MingMo.Core.People.Living
{
    public enum Authority { Unrestricted, Use, Issue }

    // The action model is independent of any person's recollection of it.
    // A use may be physically possible without a right. An issue needs a
    // valid right for the institutional effect itself.
    internal sealed class Process
    {
        internal Operation Rule;
        internal long Site;
        internal Authority Authority;
        internal long? Recipient;
        internal long Intake;
        internal bool Light;
    }

    internal sealed class Inhabitant
    {
        internal long Id, Place, Spent;
        internal bool Player, Deaf, Blind, Away, Dirty = true;
        internal Body Body;
        internal Resident Mind;
        internal readonly Preparation Readings = new Preparation();
        internal readonly List<string> Seen = new List<string>();
        internal readonly HashSet<int> Masked = new HashSet<int>();
        internal readonly List<(long From, long Until)> Occupied = new List<(long, long)>();
        internal readonly HashSet<long> Watched = new HashSet<long>();
        internal (long Object, long From, long Input)? Looking;
        internal Work Work;
        internal long? Review;
    }

    public sealed partial class TownOpening
    {
        internal readonly Dictionary<long, (Background Past, string Identity, long Place, bool Player,
            Body Body, bool Blind, bool Deaf, int[] Masked)> Residents =
            new Dictionary<long, (Background, string, long, bool, Body, bool, bool, int[])>();
        internal readonly Dictionary<(long Object, string Property), long> Quantities =
            new Dictionary<(long, string), long>();
        internal readonly Dictionary<long, long> Sites = new Dictionary<long, long>();
        internal readonly Dictionary<long, Process> Rules = new Dictionary<long, Process>();
        internal readonly Dictionary<long, (Affordance Pattern, long Site, Authority Authority)> Patterns =
            new Dictionary<long, (Affordance, long, Authority)>();
        internal readonly Dictionary<(long A, long B), bool> Contacts = new Dictionary<(long, long), bool>();
        internal readonly List<(long Person, long Operation, long From, long Until)> Permits =
            new List<(long, long, long, long)>();
        internal readonly List<(long Person, long From, long Until, bool Known)> Holds =
            new List<(long, long, long, bool)>();
        internal readonly List<(long At, long Person, ChoiceEvidence Evidence)> Letters =
            new List<(long, long, ChoiceEvidence)>();
        internal readonly List<(long At, long Person, long Object)> Sight =
            new List<(long, long, long)>();
        internal readonly List<(long At, long Object, string Property, long Quantity)> Changes =
            new List<(long, long, string, long)>();

        public void Add(Background person, string identity, long place, bool player = false, Body body = null,
            bool blind = false, bool deaf = false, params int[] masked)
        {
            if (place <= 0 || string.IsNullOrWhiteSpace(identity) || Residents.Values.Any(x =>
                x.Identity == identity || (player && x.Player))) throw new ArgumentException("Duplicate identity or controller");
            Residents.Add(person.Person, (person, identity, place, player, body, blind, deaf, masked.ToArray()));
        }

        public void Put(long obj, long place, string property, long amount)
        {
            if (obj <= 0 || place <= 0 || amount < 0 || string.IsNullOrWhiteSpace(property) ||
                Sites.TryGetValue(obj, out long old) && old != place) throw new ArgumentException();
            Sites[obj] = place;
            Quantities.Add((obj, property), amount);
        }

        public void Define(Operation actual, long place, Authority authority = Authority.Unrestricted,
            long? drinker = null, long intake = 0, bool light = false)
        {
            if (place <= 0 || !Enum.IsDefined(typeof(Authority), authority) || actual.Changes.Count == 0 ||
                intake < 0 || (intake > 0) != drinker.HasValue || drinker <= 0 ||
                light && (!drinker.HasValue || actual.Changes.Count != 1 || actual.Changes[0].Delta != -intake))
                throw new ArgumentException("Incomplete physical effect");
            Rules.Add(actual.Id, new Process { Rule = actual.Snapshot(), Site = place,
                Authority = authority, Recipient = drinker, Intake = intake, Light = light });
        }

        public void Define(Affordance actual, long place, Authority authority = Authority.Unrestricted)
        {
            if (place <= 0 || !Enum.IsDefined(typeof(Authority), authority)) throw new ArgumentException();
            Patterns.Add(actual.Id, (actual.Seal(), place, authority));
        }

        public void Contact(long a, long b, bool touching)
        {
            if (a <= 0 || b <= 0) throw new ArgumentOutOfRangeException();
            Contacts.Add(a < b ? (a, b) : (b, a), touching);
        }

        public void Allow(long person, long operation, long from, long until) =>
            Permits.Add((person, operation, from, until));
        public void Occupy(long person, long from, long until, bool known) =>
            Holds.Add((person, from, until, known));
        public void Look(long at, long person, long obj) => Sight.Add((at, person, obj));
        public void Deliver(long at, long person, ChoiceEvidence evidence) => Letters.Add((at, person, evidence));
        public void Change(long at, long obj, string property, long amount) =>
            Changes.Add((at, obj, property, amount));
    }

    public enum Result { Done, UnauthorizedUse, Ineffective, Blocked, Contested, Exhausted, Interrupted, SetAside }

    public sealed class WorkReceipt
    {
        public long Attempt { get; }
        public long Actor { get; }
        public long Operation { get; }
        public long From { get; }
        public long Until { get; }
        public Result Outcome { get; }
        public IReadOnlyList<(long Object, string Property, long Before, long After)> Changes { get; }
        internal WorkReceipt(Work work, long until, Result outcome,
            IEnumerable<(long, string, long, long)> changes)
        {
            Attempt = work.Id;
            Actor = work.Actor;
            Operation = work.Kind;
            From = work.From;
            Until = until;
            Outcome = outcome;
            Changes = Array.AsReadOnly(changes.ToArray());
        }
    }

    internal sealed class Work
    {
        internal long Id, Actor, From, End, Began;
        internal Proposal Proposal;
        internal Process Process;
        internal Operation Rule => Process.Rule;
        internal long Kind => Proposal.Binding?.DefinitionId ?? Rule.Id;
        internal IEnumerable<long> Participants => Proposal.Binding?.Objects.Values.Distinct() ??
            Rule.Changes.Select(c => c.Object).Concat(Rule.Requirements.Select(r => r.Object)).Distinct();
        internal Result? Denied;
        internal bool Replaced;
        internal bool HelpNoticed;
        internal Dictionary<(Inhabitant Observer, long Object, string Property), long> WatchingEffects;
        internal Dictionary<Inhabitant, Dictionary<(long, string), long>> Openings;
    }
}
