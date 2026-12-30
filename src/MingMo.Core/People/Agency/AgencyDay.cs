using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core.People.Agency
{
    public sealed class Resident
    {
        internal Resident(string id, string role)
        {
            Work = new Practice(id);
            Role = role;
        }

        public Practice Work { get; }
        public string Role { get; internal set; }
        public Deliberation Judgment { get; } = new Deliberation();
        public Habits Habits { get; } = new Habits();
        internal readonly Dictionary<string, (int due, string objection)> Windows =
            new Dictionary<string, (int, string)>();
        internal readonly HashSet<string> Conditions = new HashSet<string>();

        public void Window(string purpose, int due, string objection = null) =>
            Windows[purpose] = (due, objection);

        public void AcceptException(string yielding, string first, string reason, string condition)
        {
            Judgment.Endorse(yielding, first, reason, condition);
            Conditions.Add(condition);
        }
    }

    public sealed class Turn
    {
        internal Turn(Decision decision, WorkResult work = null, bool habitual = false)
        {
            Decision = decision;
            Work = work;
            Habitual = habitual;
        }

        public Decision Decision { get; }
        public WorkResult Work { get; }
        public bool Habitual { get; }
    }

    // Local, sequential offline host. Only the practice fixture changes physical facts.
    public sealed class AgencyDay
    {
        private readonly Speech speech = new Speech();
        private readonly Dictionary<string, Resident> people = new Dictionary<string, Resident>();
        private readonly Dictionary<Request, (PracticeWorld site, string trigger, string source)> terms =
            new Dictionary<Request, (PracticeWorld, string, string)>();
        private readonly Dictionary<(Resident person, string source, string purpose),
            (string opening, string role, bool independent)> started =
            new Dictionary<(Resident, string, string), (string, string, bool)>();

        public int Now { get; private set; }
        public int Day => Now / 1440;

        public Resident Join(string id, string role, string place)
        {
            Practice.RequireName(role);
            Practice.RequireName(place);
            var person = new Resident(id, role);
            people.Add(id, person);
            Move(id, place, role);
            return person;
        }

        public void Move(string id, string place, string role, bool listening = true)
        {
            Practice.RequireName(role);
            var person = people[id];
            speech.Place(id, place, listening);
            person.Role = role;
            person.Work.Place = place;
        }

        public void Elapse(int minutes)
        {
            if (minutes < 0) throw new ArgumentOutOfRangeException(nameof(minutes));
            Now = checked(Now + minutes);
            speech.Advance(Now);
        }

        public void Tomorrow() => Elapse(1440 - Now % 1440);
        public void Willing(string id, string purpose, bool willing = true) =>
            speech.Willing(id, purpose, willing);
        public PromiseState Feedback(string speaker, string other) => speech.Feedback(speaker, other);
        public bool Inspect(string request, string observer) => speech.Observe(request, observer);

        // The caller provides whom to approach. A request needs a witnessed, still
        // unmet concern. After a missed promise the speaker first seeks confirmation.
        public Request Ask(string id, PracticeWorld site, string speaker, string other,
            string purpose, int due, bool complete = true)
        {
            var needs = people[speaker].Work.Notice(site).Where(n => n.Purpose == purpose).ToArray();
            if (needs.Length != 1 || Feedback(speaker, other) == PromiseState.Overdue) return null;
            var need = needs[0];
            var request = speech.Ask(id, speaker, other, purpose, Now, due, complete);
            if (!terms.ContainsKey(request)) terms.Add(request, (site, need.Trigger, site.Source(need.Trigger)));
            Elapse(1);
            return request;
        }

        public Turn Step(string id, PracticeWorld site, string tryMethod = "", bool commanded = false)
        {
            var actor = people[id];
            var work = actor.Work;
            var pending = speech.Pending(id).Where(r => terms.TryGetValue(r, out var term)
                && term.site == site && site.Source(term.trigger) == term.source).ToArray();
            var needs = work.Notice(site).ToList();
            foreach (var request in pending)
            {
                string trigger = terms[request].trigger;
                var need = work.Undertake(trigger, request.Goal);
                if (work.Open(site, need) && !needs.Any(n => n.Trigger == trigger && n.Purpose == request.Goal))
                    needs.Add(need);
            }

            Turn Pause(Decision why)
            {
                Elapse(why.Delay);
                return new Turn(why);
            }

            if (needs.Count > 2 || needs.Select(n => n.Purpose).Distinct().Count() != needs.Count)
                return Pause(new Decision(null, null, "ambiguous_scope"));

            var plans = new Dictionary<string, WorkPlan>();
            TimedConcern Consider(Concern n)
            {
                string recalled = actor.Habits.Recall(n.Trigger, n.Purpose, actor.Role, site.Place);
                var plan = work.Plan(site, n, tryMethod.Length > 0 ? tryMethod : recalled);
                plans[n.Purpose] = plan;
                int due = actor.Windows.TryGetValue(n.Purpose, out var window) ? window.due : int.MaxValue;
                foreach (var promise in pending.Where(r => r.Goal == n.Purpose && r.State == PromiseState.Open))
                    due = Math.Min(due, promise.Due);
                return new TimedConcern(n.Purpose, plan?.Minutes ?? 0, due, plan != null, window.objection);
            }

            var matters = needs.Select(Consider).ToArray();
            var choice = actor.Judgment.Decide(Now, matters.ElementAtOrDefault(0), matters.ElementAtOrDefault(1),
                actor.Conditions.Where(site.Has).ToArray());
            if (choice.First == null) return Pause(choice);

            var chosen = plans[choice.First];
            var goal = chosen.Need;
            string source = chosen.TriggerSource;
            var key = (actor, source, goal.Purpose);
            bool automatic = chosen.UsedPreference && tryMethod.Length == 0;
            bool independent = !automatic && !commanded;
            if (!started.TryGetValue(key, out var path))
                path = (chosen.Method, actor.Role, independent);
            path.independent &= independent && path.role == actor.Role;

            var result = site.Try(work, chosen);
            Elapse(result.Minutes);
            if (result.Success && !result.Complete) started[key] = path;
            else
            {
                started.Remove(key);
                if (result.Minutes > 0)
                    actor.Habits.Record(source, Day, goal.Trigger, goal.Purpose, actor.Role, site.Place,
                        result.Success ? path.opening : result.Method, result.Complete, path.independent);
                if (result.Complete)
                    foreach (var promise in pending.Where(r => r.Goal == goal.Purpose))
                        speech.Fulfill(promise.Id, id, goal.Purpose, Now);
            }
            return new Turn(choice, result, automatic);
        }
    }
}
