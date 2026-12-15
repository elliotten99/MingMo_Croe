using System;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.Decisions;
using MingMo.Core.People.LocalContact;

internal static class TitleStandingChecks
{
    private const string Region = "nanjing";
    private static int checks;

    private static void Check(bool ok, string requirement)
    {
        if (!ok) throw new InvalidOperationException(requirement);
        checks++;
    }

    // These candidates are read-only challenges to the actual survey mandate.
    // No title opportunity or permission is issued by the World.
    private static DecisionResult Evaluate(PersonDecisionContext actor, string scope, string target)
    {
        return PersonDecision.Select(actor, new[] { new DecisionOpportunity {
            Id = "scope-check", BusinessKey = "scope-check", Action = "check_requested_scope",
            TargetId = target, PlaceId = Region, Approach = "audit", PermissionScope = scope,
            FromDay = actor.Day, ThroughDay = actor.Day
        } });
    }

    private static void Rejected(PersonDecisionContext actor, string scope, string target, string reason)
    {
        var result = Evaluate(actor, scope, target);
        var evaluation = result.Evaluations.Single();
        Check(result.Intent == null && evaluation.Reason == "permission_unavailable", reason);
        Console.WriteLine($"scope challenge actor={actor.ActorId} day={actor.Day} scope={scope} target={target} result={evaluation.Reason}");
    }

    internal static void Run()
    {
        var options = RegisterRoleChecks.Options(true);
        var opening = Geography.Create(options);
        var world = Game.Open(options);
        world.AdvanceTo(300);
        var closed = world.State;
        var batch = closed.Batches[10];
        var row = batch.Facts["public"].Single(f => f.Subject == Region &&
            f.Topic == "local_register_role_choice" && f.S("action") == "survey_register");
        var work = LocalRegisterParticipation.ReadCompleted(closed, batch.Month, Region, row.S("intent"));
        var preceding = closed.Batches[(int)row.N("read_month")];
        var funding = closed.SignalPools[row.S("funding_receipt")];
        Check(work != null && work.Topic == "regional_register_surveyed" &&
            work.S("signer_role") == "commissioned_survey_clerks" && work.N("clerical_hours") == 1 &&
            preceding.Id == row.S("read_commit") && row.S("person_identity") == "unknown" &&
            work.Refs.Contains(funding.Id) && funding.Status == "received" &&
            funding.Recipient == "region:" + Region && funding.Values.S("purpose") == "register_review",
            "The case requires the actually funded and performed deputy survey.");

        var parcel = closed.Domains["land"].Rows["parcel/" + Region + "/holding"];
        string owner = parcel.S("title_owner"), holding = parcel.S("parcel_id");
        Check(opening.PrivateHolders[owner].Role == "land_title" &&
            closed.Accounts[owner].Location == Region && parcel.N("right_version") == 1 &&
            parcel.N("land_units") > 0 && !closed.SignalPools.Values.Any(n =>
                n.Topic == "inheritance_petition" && n.Values.S("parcel_id") == holding),
            "The real parcel or its unchanged separate title holder is absent.");

        // LocalRegisterParticipation grants precisely this group, target and
        // one decision day. Re-project only that original right for inspection.
        var right = new DecisionPermission {
            Id = funding.Id, ActorId = row.S("role_holder"), Scope = row.S("scope"),
            TargetId = Region, FromDay = preceding.CutoffExclusive, ThroughDay = preceding.CutoffExclusive
        };
        var deputy = new PersonDecisionContext {
            ActorId = right.ActorId, Address = right.ActorId, ActorKind = DecisionActorKind.Group,
            Day = right.FromDay, Resolution = "commission_scope_audit", Permissions = new[] {right}
        };
        var allowed = Evaluate(deputy, right.Scope, Region).Intent;
        Check(allowed != null && allowed.ThroughDay == right.ThroughDay && allowed.BasisIds.Contains(funding.Id),
            "The genuine mandate should match its own survey during the original window.");
        Rejected(deputy, right.Scope, holding, "A regional mandate was reused for a different target.");
        Rejected(deputy, "file_title_petition", Region, "A current survey mandate was widened to a different act.");
        Rejected(deputy, "file_title_petition", holding, "The public surveyor claimed private filing power.");
        deputy.Day++;
        Rejected(deputy, right.Scope, Region, "The expired original survey mandate could be reused.");

        var alias = new PersonDecisionContext {
            ActorId = owner, Address = "person:" + owner, ActorKind = DecisionActorKind.Person,
            Day = right.FromDay, Resolution = "unbound_account_alias"
        };
        Rejected(alias, "file_title_petition", holding, "Spelling a personal actor like the title account produced a grant.");
        bool registeredPersonalAddress = true;
        try { world.Recall(alias.Address, batch.Month, "inheritance_petition"); }
        catch (ArgumentException) { registeredPersonalAddress = false; }
        Check(!registeredPersonalAddress, "The private account alias became a valid personal service address.");

        // Synthetic adversarial input. No personal name or kin tie is attached
        // to the actual parcel. Even a claimed close relationship cannot lend a mandate.
        var relation = new PersonDecisionContext {
            ActorId = "same-surname-claimant", Address = "person:same-surname-claimant", ActorKind = DecisionActorKind.Person,
            Day = right.FromDay, Resolution = "claimed_kinship", Permissions = new[] {right},
            Relationships = new[] {new KnownRelationship { ActorId = "same-surname-claimant", TargetId = owner,
                Trust = 100, BasisId = "test-claimed-relative" }}
        };
        Rejected(relation, right.Scope, Region, "A different person reused the surveyors' actual mandate.");
        Rejected(relation, "file_title_petition", holding, "A claimed family relation gave the claimant a private title mandate.");
        Console.WriteLine($"M{batch.Month} {Region} surveyed by {right.ActorId}; fee={funding.Id}; " +
            $"actual clerical hours={work.N("clerical_hours")}; source cut={preceding.Id}");
        Console.WriteLine($"mandate {right.Scope} target={right.TargetId} day={right.FromDay}–{right.ThroughDay}; " +
            $"parcel={holding} title={owner} area={parcel.N("land_units")} version={parcel.N("right_version")}");
        Console.WriteLine($"PASS {checks} standing checks; recorded survey, controlled scope and expiry probes, no personal title filing");
    }
}
