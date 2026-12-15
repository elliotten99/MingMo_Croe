using System;
using System.Linq;
using MingMo.Core.People.Decisions;

using MingMo.Core;

namespace MingMo.Tests.ContactFixtures
{
    // Hypothetical controlled intake policy. No ordinary office holds this mandate.
    // The resident may ask the local reception desk to acknowledge their own arrival.
    // The already completed trip, the filing and the desk undertaking to answer are separate facts.
    internal static class BoundResidentParticipation
    {
        public const string Duty = "answer_own_arrival_declaration";
        public const string Action = "file_own_arrival_declaration";

        public static string Recipient(string region, string controller)
        {
            if (string.IsNullOrWhiteSpace(region) || string.IsNullOrWhiteSpace(controller)) return "";
            return "group:arrival-desk/" + Uri.EscapeDataString(region) + "/" + Uri.EscapeDataString(controller);
        }

        private static string Address(string actor) => actor.StartsWith("person:", StringComparison.Ordinal) ? actor : "person:" + actor;
        private static string Business(Fact origin) => "arrival-declaration/" + Uri.EscapeDataString(origin.Basis);

        private static bool OwnArrival(Fact binding, Fact origin, string region, int day) =>
            binding != null && origin != null && !string.IsNullOrWhiteSpace(region) &&
            binding.Topic == "controlled_resident_player_bound" && origin.Topic == "anonymous_single_arrival_origin" &&
            binding.S("source") == "synthetic_controlled_player" && binding.S("scope") == "own_arrival_declaration" &&
            binding.S("region") == region && origin.Subject == region &&
            !string.IsNullOrWhiteSpace(binding.Subject) && !binding.Subject.StartsWith("group:", StringComparison.Ordinal) &&
            !string.IsNullOrWhiteSpace(binding.Basis) && binding.Basis == origin.Basis &&
            origin.N("people") == 1 && origin.N("day") > 0 && origin.N("day") == binding.N("day") && origin.N("day") <= day &&
            origin.Refs.Count == 1 && !string.IsNullOrEmpty(origin.Refs[0]) && origin.Refs.SequenceEqual(binding.Refs);

        // A map lookup, an arrival origin by itself, or a different player's command
        // cannot file a claim. The business identity stays the same across command retries.
        public static BilateralRequest File(Fact binding, Fact origin, DecisionReadPoint cut, string currentPlace,
            string controller, string operationId, bool submittedByBoundPlayer)
        {
            if (!submittedByBoundPlayer || cut == null || string.IsNullOrWhiteSpace(operationId) ||
                !OwnArrival(binding, origin, currentPlace, cut.Day)) return null;
            string desk = Recipient(currentPlace, controller);
            if (desk.Length == 0) return null;
            string subject = binding.Subject, address = Address(subject), business = Business(origin);
            string opportunity = business + "/file/" + Uri.EscapeDataString(operationId);
            var actor = new PersonDecisionContext {
                ActorKind = DecisionActorKind.Person, ActorId = subject, Address = address, Resolution = "single_arrival_participant",
                PlayerControlled = true, Day = cut.Day, Permissions = new[] {
                    new DecisionPermission {Id = binding.Basis, ActorId = subject, Scope = "control:local-player",
                        TargetId = opportunity, FromDay = cut.Day, ThroughDay = int.MaxValue},
                    new DecisionPermission {Id = origin.Refs[0], ActorId = subject, Scope = Action,
                        TargetId = desk, FromDay = cut.Day, ThroughDay = int.MaxValue}
                }
            };
            var option = new DecisionOpportunity {Id = opportunity, Action = Action, BusinessKey = business, TargetId = desk,
                PlaceId = currentPlace, Approach = "submit_to_reception_desk", PermissionScope = Action,
                FromDay = cut.Day, ThroughDay = int.MaxValue};
            var command = new PlayerDecisionCommand {ControllerId = "local-player", ActorId = subject,
                OpportunityId = opportunity, PermissionId = binding.Basis};
            var selected = DecisionCutoff.Bind(actor, cut, cut, Array.Empty<DecisionReadPoint>(),
                Array.Empty<CommittedDecisionNotice>()).Select(cut, new[] {option}, command).Intent;
            return selected == null ? null : new BilateralRequest(selected,
                new ContactParty(subject, address, DecisionActorKind.Person), new ContactParty(desk, desk, DecisionActorKind.Group));
        }

        // Receiver sees its own committed service and only the filing actually delivered
        // to its scoped address. A regional summary is not a personal notification.
        // The World remains the only writer of a pending obligation and of L2 coverage.
        public static Fact Receive(BilateralRequest request, Fact binding, Fact origin, CommittedDecisionContext receiver,
            CommittedDecisionNotice delivery, Fact completedReception, Observation ownServiceReturn, string currentPlace,
            string controller, bool intakeAvailable)
        {
            if (request == null || receiver == null || delivery == null ||
                !OwnArrival(binding, origin, currentPlace, receiver.DecisionDay) ||
                request.Intent.Action != Action || request.BusinessKey != Business(origin) ||
                request.Requester.ActorId != binding.Subject || request.Requester.Kind != DecisionActorKind.Person ||
                request.Requester.Address != Address(binding.Subject) || request.Intent.PlaceId != currentPlace ||
                !request.Intent.BasisIds.Contains(origin.Basis) || !request.Intent.BasisIds.Contains(origin.Refs[0]) ||
                request.Respondent.Address != Recipient(currentPlace, controller) ||
                !ValidDeskService(completedReception, ownServiceReturn, currentPlace, controller, receiver.DecisionDay)) return null;
            var decision = BilateralContact.Respond(receiver, request, delivery, receiver.ReadAt,
                new ResponseTerms {ReplyPlace = currentPlace, WorkHours = 1, PermissionScope = Duty,
                    AcceptUtility = intakeAvailable ? 1 : 0, RefuseUtility = intakeAvailable ? 0 : 1});
            if (decision.Intent?.Action != BilateralContact.AcceptAction ||
                !decision.Intent.BasisIds.Contains(ownServiceReturn.Id)) return null;

            var f = new Fact {Topic = "resident_arrival_case_accepted", Subject = binding.Subject, Basis = request.BusinessKey};
            f.Text["region"] = currentPlace; f.Text["authority"] = controller;
            f.Text["applicant_address"] = request.Requester.Address; f.Text["recipient"] = receiver.Address;
            f.Text["obligation"] = "reply_to_arrival_declaration"; f.Text["request_intent"] = request.Intent.Id;
            f.Text["accept_intent"] = decision.Intent.Id; f.Text["receipt"] = delivery.Notice.Id;
            f.Numbers["day"] = receiver.DecisionDay;
            f.Refs.AddRange(new[] {origin.Basis, origin.Refs[0], request.Intent.Id, delivery.Notice.Id,
                ownServiceReturn.Id, completedReception.Basis, decision.Intent.Id});
            return f;
        }

        private static bool ValidDeskService(Fact f, Observation n, string region, string controller, int day)
        {
            string local = "region:" + region;
            return f != null && n != null && n.Id.Length > 0 && n.Topic == "local_recovery_return" &&
                n.Source == local && n.Recipient == local && n.Status == "received" && n.SourceMonth > 0 &&
                n.SourceMonth < n.ReceivedMonth && (long)n.ReceivedMonth * 30 <= day &&
                n.Values.S("region") == region && n.Values.S("controller") == controller &&
                n.Values.N("as_of") == n.SourceMonth && n.Values.N("valid_until") >= (day + 29L) / 30 &&
                n.Values.S("service_completed_kind") == "reception" && n.Values.S("purpose") == "recovery_service" &&
                f.Topic == "local_recovery_completed" && f.Subject == region && f.S("controller") == controller &&
                f.S("region") == region && f.S("service") == "reception" && f.S("purpose") == "recovery_service" &&
                f.N("as_of") == n.SourceMonth && f.N("reception_units") > 0 && f.N("workers_used") >= f.N("reception_units") &&
                f.N("reception_units") == n.Values.N("hosting_places") && !string.IsNullOrEmpty(f.Basis) && n.Values.Refs.Contains(f.Basis);
        }
    }
}
