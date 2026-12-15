using MingMo.Core.Continuity;

static void Check(bool condition, string detail)
{
    if (!condition) throw new InvalidOperationException(detail);
}

var request = new OfficeRequest
{
    Id = "canal", Place = "east", Applicant = "house", SentDay = 1, ReceivedDay = 2,
    Cost = 8, Material = 2
};
var desk = new OfficeDesk
{
    Day = 3, Place = "east", Officer = "deputy", Slots = 1, Budget = 8, Stock = 2
};
var register = new OfficeGrant
{
    Id = "register", Place = "east", Officer = "deputy", Power = OfficePower.Register,
    SentDay = 1, ReceivedDay = 2, EffectiveDay = 2, LastDay = 10
};
var release = register with { Id = "release", Power = OfficePower.Release, EffectiveDay = 4 };

var filed = OfficeRules.Plan(request, desk, register, release);
Check(filed.Stage == OfficeStage.Registered && filed.SlotsUsed == 1 && filed.GrantId == "register"
      && filed.Spend == 0 && filed.Take == 0 && filed.SendReturn, "Filing used release power or failed to register");

var pending = request with { Stage = filed.Stage };
var early = OfficeRules.Plan(pending, desk, register, release);
Check(early.Stage == OfficeStage.Registered && early.Reason == OfficeReason.NotEffective
      && early.Spend == 0 && early.Take == 0, "A future power released material or erased the pending case");

// Only the release mandate's effective date changes.
var effective = release with { EffectiveDay = 3 };
var issued = OfficeRules.Plan(pending, desk, register, effective);
Check(issued.Stage == OfficeStage.Released && issued.Reason == OfficeReason.None && issued.GrantId == "release"
      && issued.Spend == 8 && issued.Take == 2 && issued.SlotsUsed == 1 && issued.SendReturn,
      "The effective power failed to release exactly the funded lot");

static void Held(OfficeDecision decision, OfficeStage stage, OfficeReason reason, bool reviewed = false)
{
    Check(decision.Stage == stage && decision.Reason == reason && decision.Spend == 0 && decision.Take == 0
          && decision.SlotsUsed == (reviewed ? 1 : 0) && decision.SendReturn == reviewed,
          $"Expected {stage}/{reason}, got {decision.Stage}/{decision.Reason} or incorrect debits");
}

// A delegate's desk sees only local, addressed and received papers.
Held(OfficeRules.Plan(request with { ReceivedDay = 4 }, desk, register), OfficeStage.Submitted, OfficeReason.RequestInTransit);
Held(OfficeRules.Plan(request with { ReceivedDay = 0 }, desk, register), OfficeStage.Submitted, OfficeReason.RequestInTransit);
Held(OfficeRules.Plan(request, desk with { Place = "west" }, register), OfficeStage.Submitted, OfficeReason.WrongPlace);
Held(OfficeRules.Plan(request, desk, effective), OfficeStage.Submitted, OfficeReason.NoAuthority);
Held(OfficeRules.Plan(pending, desk, register), OfficeStage.Registered, OfficeReason.NoAuthority);
foreach (var invalid in new[]
{
    effective with { Place = "west" }, effective with { RequestId = "bridge" }, effective with { Id = "" },
    effective with { ReceivedDay = 0 }, effective with { ReceivedDay = 4 }, effective with { SentDay = 3 },
    effective with { EffectiveDay = 0 }
})
    Held(OfficeRules.Plan(pending, desk, invalid), OfficeStage.Registered, OfficeReason.NoAuthority);

var single = effective with { RequestId = "canal", LastDay = 3 };
Check(OfficeRules.Plan(pending, desk, single).Stage == OfficeStage.Released, "Last authorized day excluded");
Held(OfficeRules.Plan(pending, desk with { Day = 4 }, single), OfficeStage.Registered, OfficeReason.Expired);
var alternate = effective with { Id = "a" };
Check(OfficeRules.Plan(pending, desk, release, effective, alternate).GrantId == "a"
      && OfficeRules.Plan(pending, desk, alternate, effective, release).GrantId == "a",
      "Enumeration order selected a future or noncanonical grant");

// A vacancy preserves the case. The successor must receive their own authority.
Held(OfficeRules.Plan(pending, desk with { Officer = "" }, effective), OfficeStage.Registered, OfficeReason.Vacancy);
var successor = desk with { Day = 4, Officer = "successor" };
var renewed = effective with { Id = "renewed", Officer = "successor", ReceivedDay = 5 };
Held(OfficeRules.Plan(pending, successor, effective, renewed), OfficeStage.Registered, OfficeReason.NoAuthority);
Check(OfficeRules.Plan(pending, successor with { Day = 5 }, effective, renewed).GrantId == "renewed",
      "Successor could not continue the pending case with a fresh grant");

// Authorized shortage reviews consume office time. They never reserve goods or funds.
Held(OfficeRules.Plan(pending, desk with { Slots = desk.Slots - filed.SlotsUsed }, effective),
     OfficeStage.Registered, OfficeReason.NoCapacity);
var treasury = desk with { Budget = 17, CommittedBudget = 11 };
var shortfall = OfficeRules.Plan(pending, treasury, effective);
Held(shortfall, OfficeStage.Registered, OfficeReason.ShortBudget, reviewed: true);
Held(OfficeRules.Plan(pending, desk with { Stock = 1 }, effective), OfficeStage.Registered, OfficeReason.ShortStock, reviewed: true);
Held(OfficeRules.Plan(pending, desk with { ReservedStock = 1 }, effective), OfficeStage.Registered, OfficeReason.ShortStock, reviewed: true);
Check(OfficeRules.Plan(pending, treasury with { Budget = 19 }, effective).Stage == OfficeStage.Released,
      "New funds could not reopen the unfunded case");
Check(OfficeRules.Plan(request, desk with { Budget = 0, Stock = 0 }, register).Stage == OfficeStage.Registered,
      "A shortage incorrectly prevented registration");

// Release is not work, and work alone cannot certify service.
var lot = pending with { Stage = issued.Stage, Releaser = issued.Officer };
var inspector = desk with { Officer = "inspector", Stock = 0, Budget = 0, Day = 6 };
var inspect = register with { Id = "inspect", Power = OfficePower.Inspect, Officer = inspector.Officer };
Held(OfficeRules.Plan(lot, inspector, inspect), OfficeStage.Released, OfficeReason.AwaitingWork);
Held(OfficeRules.Plan(lot, desk, effective), OfficeStage.Released, OfficeReason.AwaitingWork);
var done = lot with { Stage = OfficeStage.Completed };
Held(OfficeRules.Plan(done, desk, inspect with { Officer = "deputy" }), OfficeStage.Completed, OfficeReason.SelfInspection);
Held(OfficeRules.Plan(done, inspector, effective), OfficeStage.Completed, OfficeReason.NoAuthority);
var passed = OfficeRules.Plan(done, inspector, inspect);
Check(passed.Stage == OfficeStage.Inspected && passed.GrantId == "inspect" && passed.Spend == 0
      && passed.Take == 0 && passed.SlotsUsed == 1 && passed.SendReturn, "Inspection failed or debited twice");
Held(OfficeRules.Plan(done with { Stage = passed.Stage }, inspector, inspect), OfficeStage.Inspected, OfficeReason.Closed);

// Read each decision only through its own actual dispatch and delivery.
Check(filed.RequestId == "canal" && filed.Officer == "deputy" && filed.Place == "east"
      && filed.Recipient == "house" && filed.Day == 3, "Registration reply lost its source or destination");
Check(!filed.ReturnVisibleTo("house", 3, 4, 3) && filed.ReturnVisibleTo("house", 3, 4, 4)
      && !issued.ReturnVisibleTo("house", 3, 5, 4) && issued.ReturnVisibleTo("house", 3, 5, 5)
      && !passed.ReturnVisibleTo("house", 6, 0, 7) && passed.ReturnVisibleTo("house", 6, 7, 7)
      && !passed.ReturnVisibleTo("other", 6, 7, 7) && !passed.ReturnVisibleTo("house", 5, 7, 7)
      && !passed.ReturnVisibleTo("house", 8, 7, 8) && !early.ReturnVisibleTo("house", 3, 4, 4)
      && shortfall.ReturnVisibleTo("house", 4, 5, 6), "Decision leaked or was lost at a receipt boundary");

static void Invalid(Action action)
{
    try { action(); }
    catch (ArgumentException) { return; }
    throw new InvalidOperationException("Malformed input accepted");
}
Invalid(() => OfficeRules.Plan(pending with { Cost = -1 }, desk, effective));
Invalid(() => OfficeRules.Plan(pending with { Material = 0 }, desk, effective));
Invalid(() => OfficeRules.Plan(request with { SentDay = 3 }, desk, register));
Invalid(() => OfficeRules.Plan(done with { Releaser = "" }, inspector, inspect));
Invalid(() => OfficeRules.Plan(pending, desk with { CommittedBudget = -1 }, effective));
Invalid(() => OfficeRules.Plan(pending, desk with { ReservedStock = 3 }, effective));
// A landed kit earmarked for another job cannot fill the canal shortage.
var works = new MingMo.Core.DomainState();
Check(OfficeRules.AvailableKits(works, "east") == 0 && works.Rows.Count == 0,
      "Reading an empty public store created stock or a ledger entry");
works.Row("east").Text["controller"] = "county";
foreach (string asset in new[] { "building_material", "tools" })
{
    works.Row("recovery/east").Numbers[asset] = 2;
    var bins = works.Row("public_store/east/" + asset);
    bins.Refs.AddRange(new[] { "free", "restricted" });
    bins.Numbers["free"] = bins.Numbers["restricted"] = 1;
}
var receipt = works.Row("repair_delivery/east/restricted");
receipt.Text["controller"] = "county";
receipt.Text["family"] = "housing";
receipt.Text["operation"] = "repair";
var publicDesk = desk with { Stock = OfficeRules.AvailableKits(works, "east") };
Held(OfficeRules.Plan(pending, publicDesk, effective), OfficeStage.Registered, OfficeReason.ShortStock, reviewed: true);
Check(OfficeRules.AvailableKits(works, "east", "housing", "repair") == 2, "Authorized kit lost");
works.Row("east").Text["controller"] = "successor";
Check(OfficeRules.AvailableKits(works, "east", "housing", "repair") == 1,
      "Change of controller silently inherited disposition of restricted stock");
Console.WriteLine("PASS: delegated works, funding, succession, independent inspection, addressed returns and eligible repair kits");
