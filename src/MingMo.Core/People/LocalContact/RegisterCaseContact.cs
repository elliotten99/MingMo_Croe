using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.People.Decisions;

namespace MingMo.Core.People.LocalContact
{
    // Addresses identify parties to a single pending register review. The commission
    // identifies the office responsible for the return; it does not identify its writer.
    public static class RegisterCaseContact
    {
        private const string Prefix = "group:register-case/";
        private const string Rows = "register_contact/";
        private const string Answered = "register_contact_answered";
        private const string DeliveryCuts = "register_contact_delivery";
        private const string Request = BilateralContact.RequestTopic, Reply = BilateralContact.ReplyTopic;

        public static bool Enabled(MonthInput i) => i.Options.Parameters.TryGetValue("regional_office", out var m) &&
            m.N("case_contact") == 1 && m.N("role_decisions") == 1 &&
            i.Options.Parameters.TryGetValue("population_composition", out var pop) && pop.N("enabled") == 1;

        public static bool IsAddress(string address) => address != null && address.StartsWith(Prefix, StringComparison.Ordinal);

        public static bool TryLocation(DomainState state, string address, out string region)
        {
            region = "";
            if (state == null || !IsAddress(address)) return false;
            int end = address.IndexOf('/', Prefix.Length);
            if (end <= Prefix.Length) return false;
            var rid = Uri.UnescapeDataString(address.Substring(Prefix.Length, end - Prefix.Length));
            if (!state.Rows.TryGetValue(Rows + rid, out var entry) ||
                (address != entry.S("surveyors") && address != entry.S("registrar")) ||
                !state.Rows.TryGetValue("register/" + rid, out var book) || book.S("phase") != "surveyed" ||
                book.S("authority") != entry.S("authority") || book.S("survey_role_intent") != entry.S("survey") ||
                !state.Rows.TryGetValue("desk/" + rid, out var desk) || desk.S("authority") != entry.S("authority") ||
                desk.S("appointment_id") != entry.S("appointment") || desk.S("on_duty_appointment") != entry.S("appointment") ||
                desk.N("on_duty_since") != entry.N("duty_since")) return false;
            region = rid;
            return true;
        }

        private static bool Envelope(DomainState state, string topic, string sender, string recipient, Record values,
            int source, int cutoff)
        {
            if ((topic != Request && topic != Reply) || values == null || !TryLocation(state, recipient, out var rid)) return false;
            var r = state.Rows[Rows + rid];
            bool request = topic == Request;
            return values.Text.Count == 5 && values.Numbers.Count == 1 && values.Text.ContainsKey("response") &&
                source > 0 && cutoff >= source && cutoff <= r.N("through_month") &&
                sender == r.S(request ? "surveyors" : "registrar") && recipient == r.S(request ? "registrar" : "surveyors") &&
                values.S("region") == rid && values.S("business_key") == r.S("case") &&
                values.S("observation_key") == r.S("case") && values.N("as_of") == source &&
                values.S("response") == (request ? "" : r.S("response")) &&
                (request || r.S("response") == "accepted" || r.S("response") == "refused") &&
                values.S("reference_id").Length > 0 && values.S("reference_id") == r.S(request ? "request_id" : "reply_id") &&
                source == r.N(request ? "request_month" : "reply_month") &&
                values.Refs.SequenceEqual(request ? new[] {r.S("survey"),r.S("appointment")} : new[] {r.S("request_receipt")});
        }

        public static bool Authorizes(DomainState state, string domain, Signal signal, int month) =>
            domain == "public" && signal != null && signal.Lag == 1 &&
            Envelope(state, signal.Topic, signal.Sender, signal.Recipient, signal.Values, month, month);

        public static bool CanReceive(DomainState state, Observation note, int month) =>
            note != null && month > note.SourceMonth &&
            Envelope(state, note.Topic, note.Source, note.Recipient, note.Values, note.SourceMonth, month);

        // Only a party's already delivered case envelope can expose its proof.
        // For a reply, recover the actual answer from the batch that sent it.
        public static void ProjectDeliveryCuts(MonthInput i, WorldState state)
        {
            if (!Enabled(i) || !i.PreviousFacts.ContainsKey("world_cut")) return;
            var cuts = new List<Fact>();
            foreach (var n in i.Known.Values)
            {
                if (!IsAddress(n.Recipient) || n.Status != "received" || n.ReceivedMonth >= i.Month ||
                    !CanReceive(i.State, n, n.ReceivedMonth) || !state.Batches.TryGetValue(n.ReceivedMonth, out var batch) ||
                    !batch.ReachedStatistics.Contains(n.Id)) continue;
                if (!state.Batches.TryGetValue(n.SourceMonth, out var sent) || n.BatchId != sent.Id) continue;
                var entry = i.State.Rows[Rows + n.Values.S("region")];
                var requestMonth = checked((int)entry.N("request_month"));
                if (!state.Batches.TryGetValue(requestMonth - 1, out var requestRead) ||
                    requestRead.Id != entry.S("request_commit") || requestRead.CutoffExclusive != entry.N("request_day")) continue;
                var f = new Fact();
                if (n.Topic == Reply)
                {
                    if (!sent.Facts.TryGetValue("public", out var facts) ||
                        !state.Batches.TryGetValue(n.SourceMonth - 1, out var answerRead)) continue;
                    var saved = facts.SingleOrDefault(x => x.Topic == Answered && x.Subject == n.Values.S("region") &&
                        x.Basis == n.Values.S("reference_id") && x.S("business_key") == entry.S("case") &&
                        x.S("answer_commit") == answerRead.Id && x.N("answer_version") == answerRead.Month &&
                        x.N("answer_day") == answerRead.CutoffExclusive);
                    if (saved == null) continue;
                    f = WorldSave.Copy(saved);
                    f.Text["emitted_commit"] = sent.Id;
                    f.Numbers["emitted_day"] = sent.CutoffExclusive;
                }
                f.Topic = DeliveryCuts; f.Subject = n.Id; f.Basis = batch.Id;
                f.Numbers["version"] = batch.Month; f.Numbers["day"] = batch.CutoffExclusive; cuts.Add(f);
            }
            if (cuts.Count != 0) i.PreviousFacts[DeliveryCuts] = cuts;
        }

        private static DecisionReadPoint Cut(Fact f, string world) =>
            new DecisionReadPoint(world, f.Basis, f.N("version"), checked((int)f.N("day")), DecisionReadPhase.DayClosed);

        private static PersonDecisionContext Actor(string address, int day, string basis, string scope, string target, long hours, int through) =>
            new PersonDecisionContext { ActorKind = DecisionActorKind.Group, ActorId = address, Address = address,
                Resolution = "local_register_case_role", Day = day,
                Health = new HealthDecisionInput { PerceivedWorkHours = hours > 0 ? 1 : 0 },
                Permissions = new[] {new DecisionPermission { ActorId = address, Id = basis, Scope = scope,
                    TargetId = target, FromDay = day, ThroughDay = through }} };

        private static BilateralRequest MakeRequest(Record r, string region, DecisionReadPoint cut)
        {
            var a = r.S("surveyors"); var b = r.S("registrar");
            int through = checked((int)r.N("through_month") * 30);
            var actor = Actor(a, cut.Day, r.S("survey"), "refer_pending_survey", b, 0, through);
            var o = new DecisionOpportunity { Id = r.S("case") + "/refer", BusinessKey = r.S("case"),
                Action = "refer_pending_survey", Approach = "refer_verified_survey", TargetId = b, PermissionScope = "refer_pending_survey", PlaceId = region,
                FromDay = cut.Day, ThroughDay = through, Utility = 1 };
            var wait = new DecisionOpportunity {Id = r.S("case") + "/wait", BusinessKey = r.S("case"),
                Action = "wait", Approach = "hold_verified_survey", TargetId = a, PlaceId = region, FromDay = cut.Day, ThroughDay = through};
            var choice = DecisionCutoff.Bind(actor, cut, cut, Array.Empty<DecisionReadPoint>(),
                Array.Empty<CommittedDecisionNotice>()).Select(cut, new[] {o, wait}).Intent;
            return choice?.OpportunityId == o.Id ? new BilateralRequest(choice, new ContactParty(a, a, DecisionActorKind.Group),
                new ContactParty(b, b, DecisionActorKind.Group)) : null;
        }

        private static void Send(DomainPlan p, Record r, string rid, int month, bool request)
        {
            var s = new Signal { Topic = request ? Request : Reply, Sender = r.S(request ? "surveyors" : "registrar"),
                Recipient = r.S(request ? "registrar" : "surveyors"), Lag = 1 };
            s.Values.Text["region"] = rid; s.Values.Text["observation_key"] = s.Values.Text["business_key"] = r.S("case");
            s.Values.Text["reference_id"] = r.S(request ? "request_id" : "reply_id");
            s.Values.Text["response"] = request ? "" : r.S("response");
            s.Values.Numbers["as_of"] = month;
            if (request) s.Values.Refs.AddRange(new[] {r.S("survey"), r.S("appointment")});
            else s.Values.Refs.Add(r.S("request_receipt"));
            p.Signals.Add(s);
        }

        private static Observation Read(MonthInput i, DomainPlan p, Record r, string rid, bool request)
        {
            return i.Observations(r.S(request ? "registrar" : "surveyors"), request ? Request : Reply)
                .SingleOrDefault(n => n.Status == "received" && n.ReceivedMonth < i.Month &&
                    CanReceive(p.State, n, n.ReceivedMonth) && r.S("case") == n.Values.S("business_key") &&
                    n.Values.S("region") == rid);
        }

        private static bool PresentAcceptedSurvey(MonthInput i, DomainPlan p, Record r, string rid,
            DecisionReadPoint origin, DecisionReadPoint cut, BilateralRequest request, List<Fact> deliveries)
        {
            var reply = Read(i, p, r, rid, false);
            if (reply == null) return false;
            var saved = deliveries.SingleOrDefault(f => f.Topic == DeliveryCuts && f.Subject == reply.Id &&
                f.N("version") == reply.ReceivedMonth && f.S("emitted_commit") == reply.BatchId);
            if (saved == null || saved.S("response") != "accepted") return false;
            var arrived = Cut(saved, cut.WorldKey);
            var emitted = new DecisionReadPoint(cut.WorldKey, reply.BatchId, reply.SourceMonth,
                checked((int)saved.N("emitted_day")), DecisionReadPhase.DayClosed);
            var answerRead = new DecisionReadPoint(cut.WorldKey, saved.S("answer_commit"), saved.N("answer_version"),
                checked((int)saved.N("answer_day")), DecisionReadPhase.DayClosed);
            var notice = new CommittedDecisionNotice(arrived, new DecisionNotice {
                Id = reply.Id, Source = reply.Source, Recipient = reply.Recipient, Topic = reply.Topic,
                SubjectId = reply.Values.S("business_key"), ReferenceId = reply.Values.S("reference_id"),
                PriorReceiptId = reply.Values.Refs.Single(), Response = reply.Values.S("response"),
                SentDay = emitted.Day, ReceivedDay = arrived.Day, ThroughDay = request.Intent.ThroughDay, Status = reply.Status
            });
            var respondent = request.Respondent.Address;
            var actor = Actor(request.Requester.Address, cut.Day, r.S("survey"), "refer_pending_survey",
                respondent, 0, request.Intent.ThroughDay);
            var ancestors = new[] {origin, answerRead, emitted, arrived}.Where(a => a.Version < cut.Version);
            var bound = DecisionCutoff.Bind(actor, cut, cut, ancestors, new[] {notice});
            // The surveyors may present their work. Only the registrar may certify it.
            var action = new DecisionOpportunity { Id = r.S("case") + "/present", BusinessKey = request.BusinessKey,
                Action = "present_accepted_survey", Approach = "refer_verified_survey", PlaceId = rid,
                TargetId = request.Respondent.ActorId, PermissionScope = "refer_pending_survey",
                ConsentAddress = respondent, ConsentSubjectId = request.BusinessKey, Utility = 1,
                FromDay = cut.Day, ThroughDay = request.Intent.ThroughDay };
            var intent = BilateralContact.ProceedRecorded(bound, request, saved, emitted, notice, cut, action).Intent;
            if (intent == null || !intent.BasisIds.Contains(reply.Id)) return false;
            r.Text["reply_receipt"] = reply.Id; r.Text["proceed_intent"] = intent.Id;
            r.Numbers["proceed_month"] = i.Month;
            return true;
        }

        // This gate only applies to work previously done by the delegated role.
        // Every successful response still goes through the original funding, hours,
        // attendance, permission and reconciliation checks in RegionalOffice.
        internal static bool Ready(MonthInput i, DomainPlan p, string rid, Record book, Observation report, bool allowed)
        {
            if (!Enabled(i) || book.S("phase") != "surveyed" || book.S("case_survey_role") != "commissioned_survey_clerks") return true;
            if (!i.PreviousFacts.TryGetValue("world_cut", out var cuts) || cuts.Count != 1 ||
                !p.State.Rows.TryGetValue("desk/" + rid, out var desk) || !i.State.Rows.TryGetValue("desk/" + rid, out var previous)) return false;
            var stamp = cuts[0]; var world = stamp.S("world_key");
            if (stamp.Topic != "world_cut" || stamp.N("version") != i.Month - 1 || world.Length == 0) return false;
            var cut = Cut(stamp, world);
            string appointment = desk.S("on_duty_appointment"), survey = book.S("survey_role_intent");
            if (appointment.Length == 0 || appointment != desk.S("appointment_id") || previous.S("on_duty_appointment") != appointment ||
                desk.N("on_duty_since") <= 0 || desk.N("on_duty_since") >= i.Month || desk.N("appointed_month") <= 0 ||
                desk.N("appointed_month") >= desk.N("on_duty_since") || desk.S("authority") != book.S("authority") ||
                book.S("authority") != i.Jurisdictions[rid].Controller || book.S("scope_basis") != "ming_huidian_registers" ||
                survey.Length == 0 || book.N("survey_month") >= i.Month || book.S("survey_return").Length == 0 || book.S("survey_fee").Length == 0) return false;
            string key = "register-case/" + Uri.EscapeDataString(rid) + "/" + Uri.EscapeDataString(survey) + "/" + Uri.EscapeDataString(appointment);
            // A newly confirmed return to duty requires a fresh invitation. Its
            // decision and month distinguish it from any earlier delivery.
            var r = p.State.Row(Rows + rid);
            if (r.S("case") != key || r.N("duty_since") != desk.N("on_duty_since"))
            {
                if (!allowed || report == null || report.SourceMonth <= book.N("survey_source_month")) return false;
                r = new Record(); p.State.Rows[Rows + rid] = r;
                r.Text["case"] = key; r.Text["authority"] = book.S("authority"); r.Text["survey"] = survey;
                r.Text["appointment"] = appointment; r.Numbers["survey_month"] = book.N("survey_month"); r.Numbers["duty_since"] = desk.N("on_duty_since");
                r.Text["surveyors"] = "group:" + key + "/surveyors"; r.Text["registrar"] = "group:" + key + "/registrar";
                r.Numbers["request_month"] = i.Month; r.Text["request_commit"] = cut.CommitId;
                r.Text["world"] = world; r.Numbers["request_day"] = cut.Day;
                // A V5 invitation follows the same survey and appointment. The
                // decision API represents its last possible whole period in days.
                r.Numbers["through_month"] = Continuity.SeasonalWindow.Enabled(i) ? int.MaxValue / 30 :
                    Continuity.SeasonalWindow.ThroughYear(i, i.Opening.Regions[rid].N("dues_register_last_year"));
                if (r.N("through_month") <= i.Month) return false;
                var issued = MakeRequest(r, rid, cut);
                if (issued == null) return false;
                r.Text["request_id"] = issued.Intent.Id; Send(p, r, rid, i.Month, true); return false;
            }
            if (r.S("world") != world || i.Month > r.N("through_month") || r.N("duty_since") != desk.N("on_duty_since")) return false;
            if (!i.PreviousFacts.TryGetValue(DeliveryCuts, out var received)) return false;
            var origin = new DecisionReadPoint(world, r.S("request_commit"), r.N("request_month") - 1,
                checked((int)r.N("request_day")), DecisionReadPhase.DayClosed);
            var request = MakeRequest(r, rid, origin);
            if (request == null || r.S("request_id") != request.Intent.Id) return false;
            if (r.S("reply_id").Length != 0)
                return allowed && PresentAcceptedSurvey(i, p, r, rid, origin, cut, request, received);
            var invitation = Read(i, p, r, rid, true);
            if (invitation == null) return false;
            var evidence = received.SingleOrDefault(f => f.Topic == "register_contact_delivery" && f.Subject == invitation.Id &&
                f.N("version") == invitation.ReceivedMonth);
            if (evidence == null) return false;
            var arrived = Cut(evidence, world);
            var n = new CommittedDecisionNotice(arrived, new DecisionNotice { Id = invitation.Id, Source = invitation.Source,
                Recipient = invitation.Recipient, Topic = invitation.Topic, SubjectId = key, ReferenceId = request.Intent.Id,
                SentDay = checked(invitation.SourceMonth * 30), ReceivedDay = arrived.Day, ThroughDay = request.Intent.ThroughDay, Status = "received" });
            var hours = i.PreviousFacts.TryGetValue("environment", out var facts) && facts.Any(f => f.Subject == rid &&
                f.Topic == "region_social_settled" && f.N("month") == cut.Version && f.N("clerical_service_workers") > 0) ? 1 : 0;
            var actor = Actor(r.S("registrar"), cut.Day, appointment, "review_register", r.S("surveyors"), hours, request.Intent.ThroughDay);
            var ancestors = new[] {origin, arrived}.Where(s => s.Version < cut.Version).ToList();
            var bound = DecisionCutoff.Bind(actor, cut, cut, ancestors, new[] {n});
            var answer = BilateralContact.Respond(bound, request, n, cut, new ResponseTerms {ReplyPlace = rid,
                AcceptUtility = 1, RefuseUtility = 0, WorkHours = 1, PermissionScope = "review_register"}).Intent;
            if (answer == null) return false;
            var saved = BilateralContact.CaptureAnswer(request, answer, n);
            if (saved == null) return false;
            p.Facts.Add(new Fact { Topic = Answered, Subject = rid, Basis = answer.Id,
                Text = saved.Text, Numbers = saved.Numbers, Refs = saved.Refs });
            r.Text["request_receipt"] = invitation.Id; r.Text["reply_id"] = answer.Id;
            r.Text["response"] = answer.Action == BilateralContact.AcceptAction ? "accepted" : "refused";
            r.Numbers["reply_month"] = i.Month; Send(p, r, rid, i.Month, false); return false;
        }
    }
}
