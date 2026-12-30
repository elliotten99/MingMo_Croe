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
        private readonly Dictionary<(Resident person, PracticeWorld site, string source, string trigger, string purpose),
            (string opening, string role, bool independent, bool deliberate, string product)> started =
            new Dictionary<(Resident, PracticeWorld, string, string, string), (string, string, bool, bool, string)>();

        internal Speech Voice => speech;
        internal Resident Person(string id) => people[id];
        internal IEnumerable<Resident> Residents => people.Values;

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
            string purpose, int due, bool complete = true, string condition = "", bool respond = true,
            IReadOnlyDictionary<string, Hearing> replies = null)
        {
            var request = Speak(id, site, speaker, other, purpose, due, complete, condition, respond, replies);
            if (request != null) Elapse(1);
            return request;
        }

        internal Request Speak(string id, PracticeWorld site, string speaker, string other,
            string purpose, int due, bool complete = true, string condition = "", bool respond = true,
            IReadOnlyDictionary<string, Hearing> replies = null)
        {
            var needs = people[speaker].Work.Notice(site).Where(n => n.Purpose == purpose).ToArray();
            if (needs.Length != 1 || Feedback(speaker, other) == PromiseState.Overdue) return null;
            var need = needs[0];
            var request = speech.Ask(id, speaker, other, purpose, Now, due, complete,
                condition, condition == "" || site.Has(condition), respond, replies);
            if (!terms.ContainsKey(request)) terms.Add(request, (site, need.Trigger, site.Source(need.Trigger)));
            return request;
        }

        internal Request[] Outstanding(string id, PracticeWorld site) =>
            speech.Pending(id).Where(r => terms.TryGetValue(r, out var term)
                && term.site == site && site.Source(term.trigger) == term.source).ToArray();

        internal WorkPlan Prepare(Resident actor, PracticeWorld site, Concern need, string tryMethod = "")
        {
            string recalled = actor.Habits.Recall(need.Trigger, need.Purpose, actor.Role, site.Place);
            started.TryGetValue((actor, site, site.Source(need.Trigger), need.Trigger, need.Purpose), out var previous);
            return actor.Work.Plan(site, need, tryMethod.Length > 0 ? tryMethod : recalled,
                tryMethod.Length > 0 ? "" : previous.product ?? "");
        }

        public Turn Step(string id, PracticeWorld site, string tryMethod = "", bool commanded = false)
        {
            var actor = people[id];
            var work = actor.Work;
            var pending = Outstanding(id, site);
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
                var plan = Prepare(actor, site, n, tryMethod);
                plans[n.Purpose] = plan;
                int due = actor.Windows.TryGetValue(n.Purpose, out var window) ? window.due : int.MaxValue;
                foreach (var promise in pending.Where(r => r.Goal == n.Purpose && r.State == PromiseState.Open))
                    // A promise constrains order while timely performance remains possible.
                    // Missing that window does not forbid starting a late repair.
                    if (plan != null && (long)Now + plan.Minutes <= promise.Due)
                        due = Math.Min(due, promise.Due);
                return new TimedConcern(n.Purpose, plan?.Minutes ?? 0, due, plan != null, window.objection);
            }

            var matters = needs.Select(Consider).ToArray();
            var choice = actor.Judgment.Decide(Now, matters.ElementAtOrDefault(0), matters.ElementAtOrDefault(1),
                actor.Conditions.Where(site.Has).ToArray());
            if (choice.First == null) return Pause(choice);

            return Finish(plans[choice.First], choice, true, tryMethod, commanded);
        }

        // A concurrent host has already charged time when the intent matures.
        internal Turn Finish(WorkPlan chosen, Decision choice, bool chargeTime = false,
            string tryMethod = "", bool commanded = false)
        {
            var work = chosen.Actor;
            var id = work.Person;
            var actor = people[id];
            var site = chosen.Site;
            var pending = Outstanding(id, site);
            var goal = chosen.Need;
            string source = chosen.TriggerSource;
            var key = (actor, site, source, goal.Trigger, goal.Purpose);
            bool automatic = chosen.UsedPreference && tryMethod.Length == 0;
            bool independent = !automatic && !commanded;
            if (!started.TryGetValue(key, out var path))
                path = (chosen.Method, actor.Role, independent, chosen.UsedPreference, null);
            else if (path.product != chosen.InputSource)
            {
                path.opening = chosen.Method;
                path.deliberate = chosen.UsedPreference;
            }
            path.independent &= independent && path.role == actor.Role;

            var result = site.Try(work, chosen);
            if (chargeTime) Elapse(result.Minutes);
            if (result.Success && !result.Complete)
            {
                path.product = site.Source(chosen.Step.Produces);
                started[key] = path;
            }
            else
            {
                started.Remove(key);
                if (result.Minutes > 0)
                    actor.Habits.Record(source, Day, goal.Trigger, goal.Purpose, path.role, site.Place,
                        path.opening, result.Complete, path.independent, path.deliberate);
                if (result.Complete)
                    foreach (var promise in pending.Where(r => r.Goal == goal.Purpose))
                        speech.Fulfill(promise.Id, id, goal.Purpose, Now);
            }
            return new Turn(choice, result, automatic);
        }
    }
}
