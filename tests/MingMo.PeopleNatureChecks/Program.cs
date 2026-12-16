using MingMo.Core;
using MingMo.Core.People.Nature;

static void Check(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(message);
}

static void Reject(Action operation)
{
    try { operation(); }
    catch (ArgumentException) { return; }
    throw new InvalidOperationException("Invalid population evidence was accepted");
}

if (args.SequenceEqual(new[] { "--p21-health" }))
{
    CareHealthChecks.Run();
    PublicCareChecks.Run(daily:true);
    return;
}

if (args.Length is 1 or 2 && args[0] == "--p20-qualification")
{
    ArrivalQualificationChecks.Run(args.Length == 2 ? args[1] : null);
    return;
}

if (args.Length is 1 or 2 && args[0] == "--p19-arrival-evidence")
{
    ArrivalDayEvidenceChecks.Run(args.Length == 2 ? args[1] : null);
    return;
}

if (args.Length is 1 or 2 && args[0] == "--p18-arrival-day")
{
    ArrivalDayChecks.Run(args.Length == 2 ? args[1] : null);
    return;
}

if (args.SequenceEqual(new[] { "--p18-shift" }))
{
    ShiftLaborChecks.Run();
    return;
}

if (args.SequenceEqual(new[] { "--p16-work-intersection" }))
{
    WorkIntersectionChecks.Run();
    return;
}

if (args.SequenceEqual(new[] { "--p16-work-capacity" }))
{
    WorkCapacityChecks.Run();
    return;
}

if (args.SequenceEqual(new[] { "--p16-wage-work" }))
{
    WageWorkPartitionChecks.Run();
    return;
}

if (args.SequenceEqual(new[] { "--p15-office-closure" }))
{
    OfficeClosureChecks.Run();
    return;
}

if (args.SequenceEqual(new[] { "--p15-ordinary-household-work" }))
{
    OrdinaryHouseholdWorkChecks.Run();
    return;
}

if (args.Length == 2 && args[0] == "--arrival-intake")
{
    ArrivalIntakeChecks.Run(args[1]);
    return;
}

if (args.SequenceEqual(new[] { "--household-care-filing" }))
{
    HouseholdCareFilingChecks.Run();
    return;
}

if (args.SequenceEqual(new[] { "--p14-care-work-window" }))
{
    ResidentCareWorkChecks.CheckOrdinaryMissingAuthority();
    ResidentCareWorkChecks.Run();
    return;
}

if (args.SequenceEqual(new[] { "--resident-care-work" }))
{
    ResidentCareWorkChecks.Run();
    return;
}

if (args.SequenceEqual(new[] { "--arrival-office-booking" }))
{
    ArrivalOfficeBookingChecks.Run();
    return;
}

if (args.SequenceEqual(new[] { "--arrival-office-review" }))
{
    ArrivalOfficeReviewChecks.Run();
    return;
}

if (args.SequenceEqual(new[] { "--joint-arrival" }))
{
    ArrivalJointPresenceChecks.Run();
    return;
}

if (args.SequenceEqual(new[] { "--arrival-review" }))
{
    ArrivalReviewChecks.Run();
    return;
}

if (args.SequenceEqual(new[] { "--arrival-presence" }))
{
    ArrivalPresenceChecks.Run();
    return;
}

if (args.SequenceEqual(new[] { "--building-mobility" }))
{
    Environment.ExitCode = BuildingMobilityChecks.Run();
    return;
}

if (args.Length >= 1 && args.Length <= 2 && args[0] == "--mobility")
{
    string? mobilityOutput = args.Length == 2 ? args[1] : null;
    GroupMobilityChecks.Run(7, mobilityOutput);
    GroupMobilityChecks.Run(8, mobilityOutput);
    return;
}

if (args.SequenceEqual(new[] { "--mortality-representation" }))
{
    Environment.ExitCode = MortalityRepresentationChecks.Run();
    return;
}

if (args.SequenceEqual(new[] { "--group-life-guard" }))
{
    GroupLifeChecks.CheckGuard();
    return;
}

if (args.SequenceEqual(new[] { "--group-life-reader" }))
{
    GroupLifeChecks.Run(requireWorldConsumer: true);
    return;
}

if (args.SequenceEqual(new[] { "--group-life" }))
{
    GroupLifeChecks.Run();
    return;
}

if (args.SequenceEqual(new[] { "--group-training" }))
{
    GroupTrainingChecks.Run();
    return;
}

if (args.SequenceEqual(new[] { "--care" }))
{
    PublicCareChecks.Run();
    return;
}

if (args.SequenceEqual(new[] { "--rations" }))
{
    RationChecks.Run();
    return;
}

var options = new WorldOptions { StartYear = 1640, Seed = 0, Shock = false, HistoryEnabled = false };
var qualification = new Record();
qualification.Numbers.Add("enabled", 1);
options.Parameters.Add("qualification_transport", qualification);
var world = Game.Open(options);
world.AdvanceTo(90);

var state = world.State;
for (int day = 120; day <= 240 && !state.FlowPools.Values.Any(
         f => f.Kind == "migration" && f.Status == "in_transit"); day += 30)
{
    world.AdvanceTo(day);
    state = world.State;
}
var batch = state.Batches[1];
int regions = 0;
foreach (var (region, regionBatch) in batch.Regions)
{
    long people = batch.OpeningBalances[region].People + regionBatch.Births - regionBatch.Deaths;
    var census = PeopleNatureGroups.FromResidents(region, batch.Id + "/census/" + region, people, regionBatch);
    Check(census.Slices.All(s => s.People > 0) && census.Slices.Sum(s => s.People) == people,
        "The real closing census has one positive partition");
    var pressureReport = batch.Facts["environment"].Single(f => f.Topic == "group_pressure" && f.Subject == region);
    var pressure = PeopleNatureGroups.FromPressure(batch.Id + "/pressure/" + region, pressureReport);
    Check(pressure.Slices.Count == new[] { "infirm", "strained", "recovering", "stable_people" }
        .Count(k => pressureReport.N(k) > 0), "Only actual nonzero pressure cohorts form");
    var society = CommittedSociety.Read(batch.Id + "/society/" + region,
        batch.Facts["environment"].Single(f => f.Topic == "region_social_settled" && f.Subject == region));
    Check(society.Margins["dependents"] + society.Margins["working_age"] == society.Margins["people"],
        "Actual age margin must conserve its own cutoff");
    Check(society.Margins["productive_workers"] == batch.Facts["environment"]
        .Single(f => f.Topic == "region_social_settled" && f.Subject == region).N("productive_workers"),
        "Read committed work capacity without assigning work to particular family members");

    var actualHousing = batch.Facts["economy"]
        .SingleOrDefault(f => f.Topic == "regional_shelter_balance" && f.Subject == region);
    if (actualHousing != null)
        Check(PeopleNatureGroups.FromHousing(batch.Id + "/housing/" + region, actualHousing).People == people,
            "Housing is another view of the same closing population");
    regions++;
}

var sourceReport = state.Batches.Values.SelectMany(b => b.Facts["environment"]
    .Where(f => f.Topic == "group_pressure").Select(f => (Batch: b, Fact: f)))
    .First(x => x.Fact.N("stable_people") > 0 && x.Fact.N("stable_people") < x.Fact.N("actual_people"));
string basis = sourceReport.Batch.Id + "/pressure/" + sourceReport.Fact.Subject;
var available = PeopleNatureGroups.FromResidents(sourceReport.Fact.Subject, basis,
    sourceReport.Fact.N("actual_people"), new RegionSettlement());
var sourceSlice = available.Slices.Single();
long actualStable = sourceReport.Fact.N("stable_people");
var observed = PeopleNatureGroups.Refine(available, available.Revision, sourceSlice.Key, basis, "pressure", "stable_people", actualStable);
var missing = PeopleNatureGroups.Refine(available, available.Revision, sourceSlice.Key, basis, "pressure", "stable_people", 0);
Check(observed.Reason == "affected_subset" && observed.Projection.Slices.Count == 2 &&
    observed.Projection.Slices.Sum(s => s.People) == available.People &&
    observed.Projection.Slices.Single(s => s.Labels.ContainsKey("pressure")).People == actualStable,
    "One newly available exact subset splits only the observed quantity");
Check(missing.Reason == "no_affected_people" && ReferenceEquals(missing.Projection, available),
    "Absence of observed membership leaves the coverage unsplit");
var unlabelled = observed.Projection.Slices.Single(s => !s.Labels.ContainsKey("pressure"));
Reject(() => PeopleNatureGroups.Refine(observed.Projection, observed.SourceRevision, unlabelled.Key,
    basis, "pressure", "stable_people", 1));
Check(observed.SourceRevision == available.Revision && observed.Projection.Revision == available.Revision + 1,
    "A changed projection must reject a stale replay even if another resident still fits");

Reject(() => PeopleNatureGroups.Refine(observed.Projection, observed.Projection.Revision, unlabelled.Key, basis,
    "pressure", "stable_people", unlabelled.People + 1));
var stable = observed.Projection.Slices.Single(s => s.Labels.ContainsKey("pressure"));
Check(PeopleNatureGroups.Refine(observed.Projection, observed.Projection.Revision, stable.Key, basis, "pressure", "stable_people",
    stable.People).Reason == "label_already_applies", "A repeated whole-label observation is a no-op");

// Synthetic equal-label convergence exercises merge only; it is not a finding
// that the remaining source residents are healthy.
var merged = PeopleNatureGroups.Refine(observed.Projection, observed.Projection.Revision, unlabelled.Key, "fixture/all-stable",
    "pressure", "stable_people", unlabelled.People);
Check(merged.Reason == "coalesced_equal_labels" && merged.Projection.Slices.Single().People == available.People,
    "Equal live labels converge without population duplication");

var inTransit = state.FlowPools.Values.Where(f => f.Kind == "migration" && f.Status == "in_transit").ToArray();
Check(inTransit.Length > 0, "The chosen real opening must reach a genuine in-transit migration by D240");
foreach (var ticket in inTransit)
{
    var transit = PeopleNatureGroups.FromTransit(ticket);
    Check(transit.Region == ticket.Origin && transit.Destination == ticket.Destination &&
        transit.CensusOrFlow == ticket.Id && transit.Slices.Sum(s => s.People) == ticket.People,
        "The actual ticket keeps its exclusive composition and custody");
}
int departureDay = world.Day;
var example = inTransit.OrderBy(t => t.DueMonth).ThenBy(t => t.Id, StringComparer.Ordinal).First();
Reject(() => PeopleNatureGroups.FromArrival(example));
var priorArrivalCensus = state.Accounts[example.Destination];
var destinationClasses = state.Batches[state.Month].Regions[example.Destination].ResidentGroups;
Check(example.PeopleGroups.Any(p => destinationClasses.TryGetValue(p.Key, out long count) && count > 0),
    "The arriving lot must join a destination which already contains its class");
world.AdvanceTo(example.DueMonth * 30);
var after = world.State;
var settled = after.FlowPools[example.Id];
CoverageLifecycleChecks.Run(example, settled);
Check(settled.Status == "settled" && settled.PeopleGroups.SequenceEqual(example.PeopleGroups),
    "The settled ticket keeps the source class amounts");
Reject(() => PeopleNatureGroups.FromTransit(settled));
var arrivedGroup = PeopleNatureGroups.FromArrival(settled);
Check(arrivedGroup.Ticket == example.Id && arrivedGroup.Origin == example.Origin &&
    arrivedGroup.Destination == example.Destination && arrivedGroup.SettledMonth == settled.SettledMonth &&
    arrivedGroup.Slices.Sum(s => s.People) == example.People,
    "The same actual ticket can form an arrival increment only after real arrival");
var arrivals = after.FlowPools.Values.Where(f => f.Kind == "migration" && f.Destination == example.Destination &&
    f.Status == "settled" && f.SettledMonth > state.Month).ToArray();
foreach (string group in example.PeopleGroups.Keys)
{
    long amount = arrivals.Sum(f => f.PeopleGroups.TryGetValue(group, out long count) ? count : 0);
    Check(after.Accounts[example.Destination].N("skill_in/" + group) ==
        priorArrivalCensus.N("skill_in/" + group) + amount,
        "Same-class arrival must append exactly once to the existing destination group");
}
string afterArrival = world.StateHash();
world.AdvanceTo(example.DueMonth * 30);
Check(world.StateHash() == afterArrival, "Repeated committed cutoff cannot re-merge the same lot");
Console.WriteLine($"PM-NAT census regions={regions}, D{departureDay} in-transit tickets={inTransit.Length}, " +
    $"actual intake={example.Destination}/M{example.DueMonth} people={settled.People}, " +
    $"single-cut {sourceReport.Fact.Subject}/M{sourceReport.Batch.Month} total={available.People} affected={actualStable} " +
    $"slices={missing.Projection.Slices.Count}->{observed.Projection.Slices.Count}, state={world.StateHash()}");
