using System.Text.Json;
using MingMo.Core.People.Decisions;

static void Check(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(message);
}

static PersonDecisionContext Actor(int hours = 4, bool player = false) => new()
{
    ActorId = "person:a", Address = "person:a", Resolution = "local-person", Day = 7,
    Health = new HealthDecisionInput { PerceivedWorkHours = hours, PerceivedStamina = 8 },
    PlayerControlled = player
};

static AgendaState Observed() => new()
{
    Knowledge =
    {
        ["loom/a:uneven"] = "saw-cloth-a",
        ["basket/a:frayed"] = "saw-basket-a",
        ["mentor/b:address"] = "visited-b",
        ["mentor/c:address"] = "visited-c"
    }
};

static PersonalConcern Improve(int resolve) => new()
{
    Id = "craft", Cue = "loom/a:uneven", Goal = "loom/a:trial",
    Importance = 90, Hesitation = 5, Resolve = resolve
};

static KnownMethod Method(string id, string target, string effect, int hours, params string[] requires) => new()
{
    Id = id, Action = "do-" + id, TargetId = target, PlaceId = "village",
    Effect = effect, Hours = hours, Requires = requires, SourceId = "observed-" + id
};

var mend = new PersonalConcern { Id = "home", Cue = "basket/a:frayed", Goal = "basket/a:mended", Importance = 20 };
var methods = new[]
{
    Method("trial", "loom/a", "loom/a:trial", 3, "loom/a:uneven", "loom/a:technique"),
    Method("mend", "basket/a", "basket/a:mended", 1, "basket/a:frayed"),
    Method("learn", "mentor/b", "loom/a:technique", 2, "mentor/b:available", "loom/a:uneven"),
    Method("verify", "mentor/b", "mentor/b:available", 2, "mentor/b:address")
};

var actor = Actor();
var seen = Observed();
var concerns = new[] { mend, Improve(5) };
string Snapshot() => JsonSerializer.Serialize(new { actor, seen, concerns, methods },
    new JsonSerializerOptions { IncludeFields = true });
var before = Snapshot();

var delayed = PersonalAgenda.Think(actor, seen, new[] { mend, Improve(4) }, methods);
Check(delayed.Reasons["craft"] == "deferred" && delayed.Reasons["home"] == "selected" &&
    delayed.Intent?.Action == "do-mend", "Importance alone erased hesitation or wasted the available hour");

var start = PersonalAgenda.Think(actor, seen, concerns, methods);
Check(start.Reasons["craft"] == "selected" && start.Reasons["home"] == "displaced" &&
    start.Plan.SequenceEqual(new[] { "verify", "learn", "trial" }),
    "Resolve did not activate the higher priority concern through its known prerequisites");
Check(start.Intent?.Action == "do-verify" && start.Intent.TargetId == "mentor/b" && start.Intent.WorkHours == 2 &&
    start.Next.Knowledge.Count == seen.Knowledge.Count && seen.Knowledge.All(p => start.Next.Knowledge.Contains(p)),
    "Thinking spent future shifts or turned a proposed effect into knowledge");
Console.WriteLine("PASS same motives and hours, hesitation vs starting a multi-step plan");

var reversed = PersonalAgenda.Think(actor, seen, concerns.Reverse(), methods.Reverse());
Check(reversed.Intent?.Id == start.Intent.Id && reversed.Plan.SequenceEqual(start.Plan) &&
    reversed.Reasons.Count == start.Reasons.Count && start.Reasons.All(p => reversed.Reasons.Contains(p)),
    "Enumeration order changed the proposal or its explanation");

var missing = Observed();
missing.Knowledge.Remove("mentor/b:address");
var noAddress = PersonalAgenda.Think(actor, missing, concerns, methods);
var noLesson = PersonalAgenda.Think(actor, seen, concerns, methods.Where(m => m.Id != "learn"));
var circular = methods.Where(m => m.Id != "verify")
    .Append(Method("verify", "mentor/b", "mentor/b:available", 2, "loom/a:technique"));
var loop = PersonalAgenda.Think(actor, seen, concerns, circular);
foreach (var blocked in new[] { noAddress, noLesson, loop })
    Check(blocked.Reasons["craft"] == "no_method" && blocked.Intent?.Action == "do-mend" &&
        blocked.Plan.SequenceEqual(new[] { "mend" }),
        "An unrelated address, missing lesson or circular prerequisite supplied a method");
Console.WriteLine("PASS deterministic ordering, object-specific knowledge, missing method and cycle");

var busy = PersonalAgenda.Think(Actor(hours: 1), seen, concerns, methods);
Check(busy.Reasons["craft"] == "unavailable" && busy.Intent?.Action == "do-mend" &&
    busy.Intent.WorkHours == 1, "Not enough time for the first step was confused with hesitation");
var player = PersonalAgenda.Think(Actor(player: true), seen, concerns, methods);
Check(player.Intent == null, "An autonomous proposal overrode the player");
Check(before == Snapshot(), "Thinking changed the actor, evidence, concerns or known methods");
Console.WriteLine("PASS limited time, player control and unchanged inputs");
FeedbackChecks.Run();

// The same interest may activate more than once. The caller provides
// neither an ordered itinerary nor a per-object list of desired tasks.
var interest = new PersonalConcern { Id = "quality", Cue = "uneven", Goal = "trial", Importance = 8 };
var noticed = Observed();
noticed.Knowledge["loom/z:uneven"] = "saw-cloth-z";
var discovered = PersonalAgenda.Notice(noticed, new[] { interest });
var derived = PersonalAgenda.Think(actor, noticed, discovered, methods);
Check(discovered.Count == 2 && derived.Intent?.GoalId == "loom/a:trial" &&
    derived.Basis.Contains("saw-cloth-a") && !derived.Basis.Contains("saw-cloth-z"),
    "An interest needs actual evidence on each distinct object");
var noTime = PersonalAgenda.Think(actor, seen, concerns, methods, 0);
Check(noTime.Intent == null && noTime.Considered == 0 && noTime.Reasons["craft"] == "thought_limit",
    "No time to deliberate was mistaken for missing knowledge");
var permission = Method("mend", "basket/a", "basket/a:mended", 1);
permission.PermissionScope = "repair";
Check(PersonalAgenda.Think(actor, seen, new[] { mend }, new[] { permission }).Intent == null,
    "Knowledge of a method granted authority");
Console.WriteLine("PASS discovery from interests, attention limit and absent authorization");

var learner = Actor();
learner.Day++;
var visit = new PersonOutcomeEvidence { ActorId = learner.ActorId, AuthorityAddress = "workshop",
    IntentId = start.Intent.Id, OccurredDay = 7, Result = ObservedIntentResult.Fulfilled, FactId = "visited" };
learner.Notices = new[] { new DecisionNotice { Id = "heard", Source = "workshop", SubjectId = "visited",
    Recipient = learner.Address, ReferenceId = start.Intent.Id, SentDay = 7, ReceivedDay = 8,
    Status = "received", Response = "mentor/b:available", Topic = "intent_outcome" } };
var progress = PersonalAgenda.Observe(learner, start.Next, start.Intent, visit);
var tiring = Improve(5);
tiring.ContinuationResistance = 6;
var pause = PersonalAgenda.Think(learner, progress, new[] { tiring, mend }, methods);
Check(pause.Reasons["craft"] == "deferred" && pause.Intent?.Action == "do-mend" &&
    !pause.Next.Knowledge.ContainsKey("loom/a:technique"), "Initiation did not leave scope to pause");
var resume = PersonalAgenda.Think(learner, pause.Next, concerns, methods);
Check(resume.Intent?.Action == "do-learn" && resume.Basis.Contains("heard") &&
    resume.Plan.SequenceEqual(new[] { "learn", "trial" }), "Did not replan from received evidence");
Console.WriteLine("PASS progress rests on delivered evidence, continuation can stall and resume");

var extraneous = PersonalAgenda.Think(Actor(1), seen, new[] { mend }, new[] {
    Method("a", "basket/a", mend.Goal, 5), Method("b", "basket/a", "materials:sorted", 1),
    Method("c", "basket/a", mend.Goal, 1, "materials:sorted", "materials:cord")
});
Check(extraneous.Intent == null, "An unrelated preparatory step concealed the real first step");
Console.WriteLine("PASS unused prerequisites cannot mask the time required for the real first step");
AuthorityChecks.Run();
KnowledgeChecks.Run();

IntroductionChecks.Run();
BoundFeedbackChecks.Run();
ScopedJudgmentChecks.Run();
MatterExperienceChecks.Run();
PrivateThoughtChecks.Run();
