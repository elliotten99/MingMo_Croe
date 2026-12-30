using MingMo.Core.People.Decisions;

static class AuthorityChecks
{
    public static void Run()
    {
        var resident = new PersonDecisionContext {
            ActorId = "weaver", Address = "person:weaver", Day = 5, Resolution = "resident",
            Health = new HealthDecisionInput { PerceivedWorkHours = 2 }
        };
        var state = new AgendaState { Owner = resident.ActorId, Knowledge = { ["loom:uneven"] = "sample" } };
        var goal = new PersonalConcern { Id = "improve", Cue = "loom:uneven", Goal = "loom:adjusted", Resolve = 20 };
        var method = new KnownMethod {
            Id = "adjust", Action = "adjust_warp", TargetId = "loom", PlaceId = "shop",
            SourceId = "lesson", Hours = 2, Effect = goal.Goal, Capability = "weaving", MinimumSkill = 2,
            PermissionScope = "operate", RequiredPermissionId = "lease",
            ConsentAddress = "person:owner", ConsentSubjectId = "warp-trial"
        };
        var permit = new DecisionPermission {
            Id = "lease", ActorId = resident.ActorId, Scope = "operate", TargetId = "loom", FromDay = 1, ThroughDay = 9
        };
        DecisionNotice Reply(string response, int sent) => new() {
            Id = response, Source = "person:owner", Recipient = resident.Address, Topic = "consent_reply",
            SubjectId = "warp-trial", Response = response, Status = "received",
            SentDay = sent, ReceivedDay = sent + 1, ThroughDay = 9
        };
        resident.Permissions = new[] { permit };
        var skills = new Dictionary<string, int> { ["weaving"] = 2 };
        resident.Skills = skills;
        resident.Notices = new[] { Reply("refused", 6), Reply("accepted", 5) };
        AgendaDecision Think() => PersonalAgenda.Think(resident, state, new[] { goal }, new[] { method });
        void Blocked(string reason)
        {
            var result = Think();
            if (result.Intent != null || result.Next.PendingEffects.Count != 0 || result.Reasons[goal.Id] != "unavailable")
                throw new InvalidOperationException(reason);
        }

        Blocked("Consent used before delivery");
        resident.Day = 6;
        var agreed = Think();
        if (agreed.Intent?.TargetId != "loom" || !agreed.Intent.BasisIds.Contains("lease") ||
            !agreed.Intent.BasisIds.Contains("accepted") || agreed.Basis.Contains("refused"))
            throw new InvalidOperationException("The delivered agreement and target permit must support the trial");
        permit.TargetId = "other-loom";
        Blocked("A lease transferred to a different loom");
        permit.TargetId = "loom";
        skills["weaving"] = 1;
        Blocked("Agreement replaced required skill");
        skills["weaving"] = 2;
        resident.PlayerControlled = true;
        var player = Think();
        if (player.Intent != null || player.Considered != 0 || player.Next.PendingEffects.Count != 0 ||
            player.Next.WaitingSince.Count != 0)
            throw new InvalidOperationException("A fully permitted trial scheduled work for the player");
        resident.PlayerControlled = false;
        resident.Day = 7;
        Blocked("A superseded agreement overrode a delivered refusal");
        Console.WriteLine("PASS agenda target permit, minimum skill, dated consent and withdrawal, player control");
    }
}
