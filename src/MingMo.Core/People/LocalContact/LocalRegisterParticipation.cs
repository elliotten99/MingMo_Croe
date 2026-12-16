using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MingMo.Core.People.Decisions;

namespace MingMo.Core.People.LocalContact
{
    // The registrar and commissioned survey clerks are scoped office roles.
    // An appointment number identifies a commission, not a named natural person.
    public static class LocalRegisterParticipation
    {
        internal const string Choice = "local_register_role_choice";

        internal static bool Choose(MonthInput input, DomainPlan plan, string region, Observation survey,
            Record register, bool certification, bool allowed)
        {
            if (!input.Options.Parameters.TryGetValue("regional_office", out var mode) || mode.N("role_decisions") != 1 ||
                !RegionalOfficeDuty.Enabled(input, region) || !input.PreviousFacts.TryGetValue("world_cut", out var stamps))
                return allowed;

            var stamp = stamps.Single();
            if (stamp.Topic != "world_cut" || stamp.N("version") != input.Month - 1 ||
                stamp.N("day") != (long)(input.Month - 1) * 30 || stamp.S("world_key").Length == 0 || stamp.Basis.Length == 0)
                throw new InvalidOperationException("Invalid committed local register cutoff");
            var cut = new DecisionReadPoint(stamp.S("world_key"), stamp.Basis, stamp.N("version"),
                checked((int)stamp.N("day")), DecisionReadPhase.DayClosed);
            var desk = plan.State.Rows["desk/" + region];
            var government = register.S("authority");
            bool principal = desk.S("on_duty_appointment").Length > 0 && desk.N("on_duty_month") == input.Month &&
                input.State.Rows.TryGetValue("desk/" + region, out var priorDesk) &&
                priorDesk.S("authority") == government && priorDesk.S("on_duty_appointment") == desk.S("on_duty_appointment") &&
                priorDesk.N("on_duty_since") <= cut.Version;
            string role = principal ? "registrar" : "commissioned_survey_clerks";
            string appointment = principal ? desk.S("on_duty_appointment") : "";
            if (!principal && mode.N("register_delegation_enabled", 1) <= 0) return false;
            if (register.Refs.Count == 0 || government != desk.S("authority") || government != input.Jurisdictions[region].Controller ||
                survey.Status != "received" || survey.Recipient != "region:" + region || survey.Source != survey.Recipient ||
                survey.ReceivedMonth > cut.Version || survey.Values.S("controller") != government) return false;
            string fee = register.Refs[0];
            if (!plan.State.Rows.TryGetValue("register_sessions/" + fee, out var sessions) ||
                sessions.N("available") < 1 || sessions.S("region") != region || sessions.Refs.Count == 0) return false;
            var roleHolder = "group:register/" + region + "/" + government + "/" + (principal ? appointment : role);
            string task = certification ? "certify_register" : "survey_register";
            string scope = "register/" + government + "/" + region + "/" + task;
            string key = "register-duty/" + region + "/" + input.Month.ToString(CultureInfo.InvariantCulture);
            var social = input.PreviousFacts.TryGetValue("environment", out var facts) ? facts.SingleOrDefault(f =>
                f.Topic == "region_social_settled" && f.Subject == region && f.N("month") == cut.Version) : null;
            int perceivedHours = social != null && social.N("clerical_service_workers") > 0 ? 1 : 0;
            var rights = new List<DecisionPermission>();
            if (principal || !certification)
                rights.Add(new DecisionPermission { Id = principal ? appointment : fee, ActorId = roleHolder,
                    Scope = scope, TargetId = region, FromDay = cut.Day, ThroughDay = cut.Day });
            var actor = new PersonDecisionContext { ActorKind = DecisionActorKind.Group, ActorId = roleHolder, Address = roleHolder,
                Resolution = "district_register_role", Day = cut.Day, Permissions = rights,
                Health = new HealthDecisionInput { PerceivedWorkHours = perceivedHours } };
            // The office has an addressed source and a settled commission. The group
            // receives its scoped task; no regional notice is copied to a personal inbox.
            var work = new DecisionOpportunity { Id = key + "/work", BusinessKey = key, Action = task,
                PlaceId = region, TargetId = region, Approach = role, PermissionScope = scope, WorkHours = 1, Utility = 1,
                FromDay = cut.Day, ThroughDay = cut.Day };
            var wait = new DecisionOpportunity { Id = key + "/wait", BusinessKey = key, Action = "wait",
                PlaceId = region, TargetId = region, Approach = "hold_register_session", FromDay = cut.Day, ThroughDay = cut.Day };
            var decision = DecisionCutoff.Bind(actor, cut, cut, Array.Empty<DecisionReadPoint>(),
                Array.Empty<CommittedDecisionNotice>()).Select(cut, new[] { work, wait });
            var intent = decision.Intent;
            bool selected = intent != null && intent.OpportunityId == work.Id;
            var f = new Fact { Topic = Choice, Subject = region, Basis = key };
            f.Text["role"] = role; f.Text["role_holder"] = roleHolder; f.Text["controller"] = government;
            f.Text["appointment"] = appointment; f.Text["duty"] = task; f.Text["action"] = intent?.Action ?? "wait";
            f.Text["intent"] = intent?.Id ?? ""; f.Text["read_commit"] = cut.CommitId; f.Text["report"] = survey.Id;
            f.Text["funding_receipt"] = fee; f.Text["scope"] = scope; f.Text["person_identity"] = "unknown";
            f.Numbers["read_month"] = cut.Version; f.Numbers["decision_hours_available"] = perceivedHours;
            f.Numbers["authorized_now"] = allowed ? 1 : 0;
            if (certification)
            {
                // This office holds the actual surveyed case in its own register.
                // Crossing to a different administration expires the prior case.
                f.Text["prior_survey"] = register.S("survey_return");
                f.Text["prior_survey_intent"] = register.S("survey_role_intent");
                f.Numbers["prior_survey_month"] = register.N("survey_month");
                if (f.S("prior_survey").Length > 0) f.Refs.Add(f.S("prior_survey"));
            }
            f.Refs.Add(survey.Id); f.Refs.Add(fee);
            if (principal) f.Refs.Add(appointment);
            plan.Facts.Add(f);
            return selected && allowed;
        }

        internal static void LinkOutcome(DomainPlan plan,string region,Fact outcome)
        {
            var choice = plan.Facts.SingleOrDefault(f => f.Topic == Choice && f.Subject == region);
            if (choice == null) return;
            bool attempted = outcome.Topic == "regional_register_surveyed" ? choice.S("action") == "survey_register" :
                choice.S("action") == "certify_register";
            if (!attempted || choice.N("authorized_now") != 1 || outcome.N("clerical_hours") != 1 ||
                outcome.S("signer_role") != choice.S("role") || !outcome.Refs.Contains(choice.S("funding_receipt")))
                throw new InvalidOperationException("Register work does not match its chosen office, session or role");
            outcome.Text["role_intent"] = choice.S("intent");
            outcome.Text["role_business"] = choice.Basis;
            var ledger = plan.State.Rows["register/" + region];
            if (outcome.Topic == "regional_register_surveyed")
                ledger.Text["survey_role_intent"] = choice.S("intent");
            else
            {
                if (plan.State.Rows.TryGetValue("register_contact/"+region,out var contact) &&
                    contact.S("survey")==ledger.S("survey_role_intent") && contact.S("reply_receipt").Length>0 &&
                    contact.S("proceed_intent").Length>0 && contact.N("proceed_month")==choice.N("read_month")+1 &&
                    contact.S("appointment")==outcome.S("appointment_id"))
                {
                    outcome.Text["register_contact_case"]=contact.S("case");
                    outcome.Text["reply_receipt"]=contact.S("reply_receipt");
                    outcome.Text["register_contact_proceed"] = contact.S("proceed_intent");
                    outcome.Refs.Add(contact.S("reply_receipt"));
                    outcome.Refs.Add(contact.S("proceed_intent"));
                }
                ledger.Text.Remove("survey_role_intent");
            }
        }

        // Read a committed result of that intent. Petitions, waiting choices and
        // arrival at the desk do not count as actual work. This is an audit read.
        public static Fact ReadCompleted(WorldState state,int month,string region,string intentId)
        {
            if (state == null || month < 1 || month > state.Month || (long)month * 30 > state.Day ||
                string.IsNullOrEmpty(region) || string.IsNullOrEmpty(intentId) || !state.Batches.TryGetValue(month,out var batch) ||
                !batch.Facts.TryGetValue("public",out var facts) || !batch.ClericalHoursUsed.TryGetValue(region,out var clerical) ||
                !batch.OfficeHoursUsed.TryGetValue(region,out var office) || clerical < 1 || office < clerical) return null;
            var choice = facts.SingleOrDefault(f=>f.Subject==region && f.Topic==Choice && f.S("intent")==intentId);
            if (choice == null || choice.N("authorized_now")!=1 || choice.S("action")=="wait")return null;
            var done = facts.SingleOrDefault(f=>f.Subject==region && f.S("role_intent")==intentId && f.S("role_business")==choice.Basis);
            if (done == null || done.N("clerical_hours")!=1 || done.S("signer_role")!=choice.S("role") ||
                !done.Refs.Contains(choice.S("funding_receipt"))||
                (done.Topic!="regional_register_surveyed" && done.Topic!="regional_register_certified" &&
                 done.Topic!="regional_register_unreconciled"))return null;
            bool surveyed=done.Topic=="regional_register_surveyed";
            if ((surveyed && choice.S("action")!="survey_register") ||
                (!surveyed && (choice.S("action")!="certify_register" || done.S("signer_role")!="registrar" ||
                  done.S("appointment_id").Length==0 || done.S("appointment_id")!=choice.S("appointment") ||
                  done.N("signer_on_duty_month")!=month || !done.Refs.Contains(choice.S("appointment")))))return null;
            if (!state.SignalPools.TryGetValue(choice.S("funding_receipt"),out var fee) || fee.Status!="received" ||
                fee.ReceivedMonth<=0 || fee.ReceivedMonth>=month || fee.Topic!="investment_settled" ||
                fee.Source!="treasury:"+choice.S("controller") || fee.Recipient!="region:"+region ||
                fee.Values.S("purpose")!=RegionalOffice.Purpose || fee.Values.S("region")!=region ||
                fee.Values.S("polity")!=choice.S("controller") || fee.Values.N("amount")<=0)return null;
            long paid=0;
            foreach (var id in fee.Values.Refs)
                if (state.FlowPools.TryGetValue(id,out var p) && p.Kind=="investment" && p.Purpose==RegionalOffice.Purpose &&
                    p.Origin==fee.Source && p.Destination==region && p.Status=="settled" && p.SettledMonth==fee.SourceMonth)
                    paid=checked(paid+p.Silver);
            if(paid!=fee.Values.N("amount"))return null;
            return WorldSave.Copy(done);
        }
    }
}
