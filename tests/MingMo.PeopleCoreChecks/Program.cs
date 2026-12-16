using MingMo.Core;

static WorldOptions Options(bool daily)
{
    var options = new WorldOptions { StartYear = 1640, Seed = 0 };
    if (daily)
        options.Parameters.Add(World.DailyHouseholdFoodOption, new Record { Numbers = { ["enabled"] = 1 } });
    return options;
}

static void Check(bool ok, string basis)
{
    if (!ok) throw new InvalidOperationException(basis);
}

static void Conserved(Record before, Record after)
{
    Check(after.N("grain") - before.N("grain") ==
          after.N("produced") - before.N("produced") - (after.N("consumed") - before.N("consumed")),
          "Grain left the single account without a matching production or consumption entry.");
    Check(after.N("people") - before.N("people") ==
          after.N("births") - before.N("births") - (after.N("deaths") - before.N("deaths")),
          "People changed outside the census.");
    Check(after.N("silver") == before.N("silver"), "Rations changed the total silver.");
}

if (args.SequenceEqual(new[] { "--employment-custody" }))
{
    CustodyContinuityChecks.Run();
    return;
}
if (args.SequenceEqual(new[] { "--employment-care" }))
{
    CareContinuityChecks.Run();
    return;
}
if (args.SequenceEqual(new[] { "--employment-career" }))
{
    CareerContinuityChecks.Run();
    return;
}
if (args.SequenceEqual(new[] { "--employment-docket" }))
{
    DocketContinuityChecks.Run();
    return;
}
if (args.SequenceEqual(new[] { "--employment-income" }))
{
    IncomeContinuityChecks.Run();
    return;
}
if (args.SequenceEqual(new[] { "--employment-justice" }))
{
    JusticeContinuityChecks.Run();
    return;
}
if (args.SequenceEqual(new[] { "--employment-frame" }))
{
    PopulationFrameChecks.Run();
    return;
}
if (args.SequenceEqual(new[] { "--employment-clock" }))
{
    EmploymentClockChecks.Run();
    return;
}

if (args.SequenceEqual(new[] { "--employment-capacity" }))
{
    EmploymentCapacityChecks.Run();
    return;
}

if (args.SequenceEqual(new[] { "--employment-entry" }))
{
    EmploymentEntryChecks.Run();
    return;
}

if (args.SequenceEqual(new[] { "--employment-settle" }))
{
    EmploymentSettlementChecks.Run();
    return;
}

if (args.SequenceEqual(new[] { "--employment-institutions" }))
{
    EmploymentInstitutionsChecks.Run();
    return;
}

if (args.SequenceEqual(new[] { "--employment-world" }))
{
    EmploymentWorldChecks.Run();
    return;
}

if (args.SequenceEqual(new[] { "--arrival-status-day" }))
{
    ArrivalStatusDayChecks.Run();
    return;
}

if (args.SequenceEqual(new[] { "--arrival-clock" }))
{
    ArrivalClockChecks.Run();
    return;
}

if (args.SequenceEqual(new[] { "--arrival-shift" }))
{
    ArrivalShiftChecks.Run();
    return;
}

if (args.Contains("--arrival-inquiry"))
{
    ArrivalInquiryChecks.Run(args.SkipWhile(a=>a!="--arrival-inquiry").Skip(1).FirstOrDefault());
    return;
}

if (args.Contains("--arrival-qualification"))
{
    ArrivalQualificationChecks.Run(args.SkipWhile(a=>a!="--arrival-qualification").Skip(1).FirstOrDefault());
    return;
}

if (args.Contains("--wage-custody"))
{
    WageCustodyChecks.Run();
    return;
}

if (args.Contains("--regional-shift"))
{
    RegionalShiftChecks.Run(args.SkipWhile(a=>a!="--regional-shift").Skip(1).FirstOrDefault());
    return;
}

if (args.Contains("--day-checkpoint"))
{
    DayCheckpointChecks.Run();
    return;
}

if (args.Contains("--daily-wage-boundaries"))
{
    DailyWageBoundaries.Run();
    return;
}

if (args.Contains("--scoped-contact-boundaries"))
{
    ScopedContactBoundaries.Run();
    return;
}

if (args.Contains("--new-game-baseline"))
{
    NewGameBaselineChecks.Run();
    return;
}

if (args.Contains("--controlled-resident-coverage"))
{
    ControlledResidentCoverageChecks.Run(args.SkipWhile(a=>a!="--controlled-resident-coverage").Skip(1).FirstOrDefault());
    return;
}

if (args.Contains("--life-input-boundaries"))
{
    GroupLifeInputBoundaryChecks.Run();
    return;
}

if (args.Contains("--grouped-resident-coverage"))
{
    ControlledResidentCoverageChecks.Run(args.SkipWhile(a=>a!="--grouped-resident-coverage").Skip(1).FirstOrDefault(),true);
    return;
}

if (args.Contains("--coverage-mortality-world"))
{
    CoverageMortalityWorldChecks.Run();
    return;
}

if (args.Contains("--land-identity-boundary"))
{
    LandIdentityBoundaryChecks.Run();
    return;
}

if (args.Length > 0 && args[0]=="--arrival-presence")
{
    ArrivalIntakeWorldChecks.RunPresence(args.Length>1?args[1]:null);
    return;
}

if (args.SequenceEqual(new[] { "--arrival-joint-presence" }))
{
    ArrivalJointPresenceWorldChecks.Run();
    return;
}

if (args.Length > 0 && args[0]=="--household-care-world")
{
    HouseholdCareWorldChecks.Run(args.Length > 1 ? args[1] : null);
    return;
}
if (args.Length > 0 && args[0]=="--arrival-status-followup")
{
    ArrivalStatusFollowupWorldChecks.Run(args.Length > 1 ? args[1] : null);
    return;
}
if (args.Length > 0 && args[0]=="--arrival-daily-docket")
{
    ArrivalOfficeBookingWorldChecks.RunDailyDocket(args.Length > 1 ? args[1] : null);
    return;
}
if (args.Length > 0 && args[0]=="--arrival-office-booking")
{
    string bookingOutput=args.Length>1?args[1]:null;
    ArrivalStatusReviewWorldChecks.Run(bookingOutput,requireBooking:true);
    ArrivalOfficeBookingWorldChecks.Run(bookingOutput);
    return;
}

if (args.Length > 0 && args[0]=="--arrival-status-review")
{
    ArrivalStatusReviewWorldChecks.Run(args.Length>1?args[1]:null);
    return;
}

if (args.Length > 0 && args[0]=="--daily-arrival-verification")
{
    DailyArrivalVerificationChecks.Run(args.Length>1?args[1]:null);
    return;
}

if (args.Length > 0 && args[0]=="--arrival-verification")
{
    ArrivalVerificationWorldChecks.Run(args.Length>1?args[1]:null);
    return;
}

if (args.Length > 0 && args[0]=="--arrival-intake")
{
    ArrivalIntakeWorldChecks.Run(args.Length>1?args[1]:null);
    return;
}

if (args.Contains("--arrival-origin"))
{
    WageDecisionChecks.ArrivalOrigin();
    return;
}

if (args.Length > 0 && args[0]=="--daily-wage-payment")
{
    WageDecisionChecks.DailyPayment(args.Length>1?args[1]:null);
    return;
}

if (args.Contains("--wage-group"))
{
    WageDecisionChecks.Run();
    return;
}

if (args.Contains("--coverage"))
{
    CoverageChecks.Run();
    return;
}

if (args.Contains("--migration"))
{
    MingMo.Tests.ResidentGroupChecks.Run();
    Console.WriteLine("resident migration custody, delayed report, qualification and native replay verified");
    return;
}

var options = Options(true);
var opening = Geography.Create(options);
var world = Game.Open(options);
var original = world.State;
var begin = world.Conservation();
world.AdvanceTo(1);
var receipts = opening.Regions.Keys.Select(world.ReadDailyHouseholdRation).ToArray();
Check(receipts.Length > 1 && receipts.All(f => f.N("day") == 1), "A region missed the daily debit.");
Check(receipts.Any(f => f.N("consumed") > 0), "The World did not commit any actual consumption.");
foreach (var fact in receipts)
{
    var current = world.State.Accounts[fact.Subject];
    var start = original.Accounts[fact.Subject];
    Check(current.Grain == start.Grain - fact.N("consumed") && current.People == start.People &&
          current.Consumed - start.Consumed == fact.N("consumed"), "Daily receipt does not match the original account.");
}
var measure = receipts.First(f => f.N("consumed") > 0);
var dayOne = world.Save();
world.AdvanceTo(1);
Check(dayOne == world.Save(), "Duplicate day changed the original application.");
measure.Numbers["consumed"] = long.MaxValue;
Check(dayOne == world.Save(), "Editing a detached receipt changed world state.");
var restored = Game.Restore(dayOne);
world.AdvanceTo(29);
restored.AdvanceTo(2);
restored.AdvanceTo(10);
restored.AdvanceTo(29);
Check(world.Save() == restored.Save(), "Whole and split same-release save replay disagree.");
Conserved(begin, restored.Conservation());
Console.WriteLine($"daily debit {measure.Subject}; D29 consumed {restored.Conservation().N("consumed")}; duplicate and save replay equal");

var altered = new WorldOptions { StartYear = 1640, Seed = 0 };
altered.Parameters[World.DailyHouseholdFoodOption] = new Record { Numbers = { ["enabled"] = 1 } };
altered.Parameters["earned_livelihood"] = new Record { Numbers = { ["enabled"] = 1 } };
try
{
    Game.Open(altered);
    throw new InvalidOperationException("Earned livelihood was opened without private employment.");
}
catch (ArgumentException e) when (e.Message == "Earned livelihood requires private employment") { }

// Earned livelihood now shares the daily ledger. Reconcile actual daily
// postings against the single regional total after enabling its prerequisite.
altered.Parameters["private_employment"] = new Record { Numbers = { ["enabled"] = 1 } };
var shared = Game.Open(altered);
var sharedOpening = shared.Conservation();
var usage = opening.Regions.Keys.ToDictionary(region => region, _ => 0L);
for (int day = 1; day <= 30; day++)
{
    shared.AdvanceTo(day);
    foreach (string region in opening.Regions.Keys)
    {
        var ration = shared.ReadDailyHouseholdRation(region);
        Check(ration.N("day") == day && ration.N("wage_grain", -1) >= 0 && ration.N("regional_grain", -1) >= 0 &&
            ration.N("consumed") == ration.N("wage_grain") + ration.N("regional_grain"),
            "The worker share does not reconcile with the daily ration.");
        usage[region] += ration.N("consumed");
    }
}
var sharedState = shared.State;
foreach (var (region, consumed) in usage)
{
    var account = sharedState.Accounts[region];
    Check(consumed == sharedState.Batches[1].Regions[region].Consumed &&
        consumed == account.N("daily_household_month_consumed") &&
        consumed == account.N("daily_household_month_public_grain") + account.N("daily_household_month_wage_grain"),
        "The daily worker share was counted again during the monthly close.");
}
Conserved(sharedOpening, shared.Conservation());
Console.WriteLine("employment prerequisite rejected when absent; daily and monthly ration totals reconcile");

var testWorld = new World(opening, options, Rules());
testWorld.AdvanceTo(29);
var preFailure = testWorld.Save();
try
{
    testWorld.AdvanceTo(30);
    throw new ArgumentException("The mismatched environment was accepted.");
}
catch (InvalidOperationException e) when (e.Message.Contains("committed daily household ration", StringComparison.Ordinal)) { }
Check(testWorld.Day == 29 && testWorld.Save() == preFailure, "Failed day 30 changed balances or the checkpoint.");
Check(testWorld.ReadDailyHouseholdRation(measure.Subject).N("day") == 29, "Failed day leaked a day 30 result.");
Console.WriteLine("bad month return rejected; same D29 native bytes");

var legacy = Game.Open(Options(false));
legacy.AdvanceTo(29);
Check(legacy.ReadDailyHouseholdRation(measure.Subject) == null && legacy.Conservation().N("consumed") == 0,
      "The default monthly route consumed food before its existing cutoff.");
legacy.AdvanceTo(30);
Check(legacy.Conservation().N("consumed") > 0, "The default monthly debit was removed.");
Conserved(begin, legacy.Conservation());

if (args.Contains("--integrated"))
{
    world.AdvanceTo(45);
    restored.AdvanceTo(30);
    var month = restored.State.Batches[1];
    foreach (var region in opening.Regions.Keys)
    {
        var receipt = restored.ReadDailyHouseholdRation(region);
        var closed = month.Regions[region];
        var accounted = restored.State.Accounts[region];
        Check(receipt.N("day") == 30 && closed.Need == accounted.N("daily_household_month_need") &&
              closed.Consumed == accounted.N("daily_household_month_consumed") &&
              accounted.Shortfall == closed.Need - closed.Consumed,
              "Official environment or World has lost its actual monthly ration input.");
        var evidence = month.Facts["environment"].Single(f=>f.Topic=="region_environment_settled" && f.Subject==region);
        Check(evidence.N("hunger_shortfall") == accounted.Shortfall, "Nutrition input was not read by the official environment.");
    }
    restored = Game.Restore(restored.Save());
    restored.AdvanceTo(45);
    Check(world.Save() == restored.Save(), "Official D30 recovery double-debited household food.");
    Conserved(begin, restored.Conservation());
    Console.WriteLine("official cutoff consumed the actual ledger; all regions, conservation and D45 replay verified");
}

static IEnumerable<DomainRule> Rules()
{
    yield return new DomainRule("land","tenure/1",LandTenure.Initial,LandTenure.Plan) { ImplementationId=SourceIdentity.Sha256 };
    yield return new DomainRule("nonfarm","textiles/2",Nonfarm.Initial,Nonfarm.Plan) { ImplementationId=SourceIdentity.Sha256 };
    yield return new DomainRule("environment","environment/1",EnvironmentRules.Initial,WrongEnvironment) { ImplementationId="people-core-test-bad-ration/1" };
    yield return new DomainRule("history","history/1",History.Initial,History.Plan) { ImplementationId=SourceIdentity.Sha256 };
    yield return new DomainRule("polities","polities/2",Polities.Initial,Polities.Plan) { ImplementationId=SourceIdentity.Sha256 };
    yield return new DomainRule("economy","economy/1",Economy.Initial,Economy.Plan) { ImplementationId=SourceIdentity.Sha256 };
    yield return new DomainRule("public","public/1",PublicWorks.Initial,PublicWorks.Plan) { ImplementationId=SourceIdentity.Sha256 };
}

static DomainPlan WrongEnvironment(MonthInput input)
{
    var plan = EnvironmentRules.Plan(input);
    var region = input.DailyHouseholdRations.First();
    plan.Regions[region.Key].Need = checked(region.Value.Need + 1);
    return plan;
}
