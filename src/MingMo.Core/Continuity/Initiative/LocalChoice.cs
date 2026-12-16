using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.People.Decisions;

namespace MingMo.Core.Continuity
{
    // The caller projects one person's current knowledge and remaining time.
    // A proposal never reserves work or transfers the person's authority.
    internal static class LocalChoice
    {
        internal static Record Select(Record actor, int day, string home, string goal, IEnumerable<Record> choices)
        {
            string id = actor.S("id");
            bool stay = actor.N("stay_home") > 0;
            int care = Amount(actor.N("care"));
            string duty = "";
            if (stay || care > 0)
                duty = string.IsNullOrWhiteSpace(actor.S("duty")) ? "care/" + id : actor.S("duty");
            var options = choices.Select(row => Project(row, day, goal, duty)).ToArray();
            var context = new PersonDecisionContext {
                ActorId = id, Address = "person:" + id, Day = day, Resolution = "local-person",
                Health = new HealthDecisionInput {
                    PerceivedWorkHours = Amount(actor.N("hours")), PerceivedStamina = Amount(actor.N("stamina"))
                },
                Household = new HouseholdDecisionInput {
                    HomeId = home, ObligationId = duty, DutyThroughDay = day, CarePriority = care, MustRemainHome = stay
                },
                Skills = new Dictionary<string, int> { ["local"] = Amount(actor.N("skill")) },
                RiskAversion = Amount(actor.N("risk")),
                Permissions = Permission(actor, options)
            };
            if (!string.IsNullOrWhiteSpace(actor.S("commitment")) && !string.IsNullOrWhiteSpace(actor.S("committed_choice")))
                context.Commitment = new DecisionCommitment {
                    Id = actor.S("commitment"), OpportunityId = actor.S("committed_choice"),
                    ThroughDay = Amount(actor.N("commitment_through")),
                    ContinuationPriority = Amount(actor.N("continuation"))
                };

            var decision = PersonDecision.Select(context, options);
            var intent = decision.Intent;
            // Retaining available time is worth zero. Explicit existing work may
            // have positive value and competes in the same decision as new work.
            long score = intent == null ? 0 : decision.Evaluations.Single(e => e.OpportunityId == intent.OpportunityId).Score;
            string reason = intent != null && score <= 0 ? "declined" : decision.Reason;
            if (score <= 0) intent = null;
            var result = new Record {
                Text = {
                    ["actor"] = id, ["choice"] = intent?.OpportunityId ?? "", ["action"] = intent?.Action ?? "",
                    ["reason"] = reason, ["intent"] = intent?.Id ?? "", ["goal"] = goal,
                    ["place"] = intent?.PlaceId ?? "", ["target"] = intent?.TargetId ?? ""
                },
                Numbers = { ["day"] = day, ["score"] = Math.Max(0, score) }
            };
            if (intent != null) result.Refs.AddRange(intent.BasisIds);
            foreach (var e in decision.Evaluations)
            {
                result.Numbers["score:" + e.OpportunityId] = e.Score;
                result.Text["reason:" + e.OpportunityId] = e.Reason != "feasible" ? e.Reason :
                    e.Score <= 0 ? "declined" : e.OpportunityId == intent?.OpportunityId ? "selected" :
                    e.Score == score ? "tie_break" : "lower_score";
            }
            return result;
        }

        private static DecisionOpportunity Project(Record row, int day, string goal, string duty)
        {
            string action = row.S("action"), permit = row.S("permit") ?? "";
            long benefit = row.N("benefit"), cost = row.N("cost");
            if (cost < 0 || row.N("risk") < 0) throw new ArgumentOutOfRangeException(nameof(row), "Negative cost or risk.");
            // Preserve small differences between large amounts and avoid underflow.
            long net = benefit < long.MinValue + cost ? long.MinValue : benefit - cost;
            return new DecisionOpportunity {
                Id = row.S("id"), Action = action, Approach = "local", GoalId = goal,
                TargetId = row.S("target"), PlaceId = row.S("place"), FromDay = day, ThroughDay = day,
                WorkHours = Requirement(row.N("hours")), MinimumStamina = Requirement(row.N("stamina")),
                Capability = "local", MinimumSkill = Requirement(row.N("skill")),
                Utility = (int)Math.Clamp(net, int.MinValue, int.MaxValue), Risk = Amount(row.N("risk")),
                RequiredPermissionId = permit, PermissionScope = permit.Length > 0 ? action : "",
                FulfilledHouseholdObligation = row.N("meets_duty") > 0 ? duty : ""
            };
        }

        private static DecisionPermission[] Permission(Record actor, DecisionOpportunity[] options)
        {
            string permit = actor.S("permit");
            if (string.IsNullOrWhiteSpace(permit)) return Array.Empty<DecisionPermission>();
            string action = actor.S("permit_action"), target = actor.S("permit_target");
            // A permit projected for this single use cannot be spread across
            // different actions or targets by introducing more candidates.
            if (action.Length == 0 && target.Length == 0)
            {
                var scopes = options.Where(o => o.RequiredPermissionId == permit)
                    .Select(o => (o.Action, o.TargetId)).Distinct().Take(2).ToArray();
                if (scopes.Length != 1) return Array.Empty<DecisionPermission>();
                (action, target) = scopes[0];
            }
            return new[] { new DecisionPermission {
                Id = permit, ActorId = actor.S("id"), Scope = action, TargetId = target,
                FromDay = Requirement(actor.N("permit_from")), ThroughDay = Amount(actor.N("permit_through"))
            } };
        }

        private static int Amount(long value) => (int)Math.Clamp(value, 0, int.MaxValue);

        // PersonDecision rejects a negative minimum. Saturating a requirement
        // above Int32.MaxValue could make unavailable work appear possible.
        private static int Requirement(long value) => value >= 0 && value <= int.MaxValue ? (int)value : -1;
    }
}
