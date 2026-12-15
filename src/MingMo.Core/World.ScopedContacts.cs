using System;
using System.Linq;
using MingMo.Core.People.Decisions;
using MingMo.Core.People.LocalContact;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private static bool IsScopedContact(string source,string destination,string topic) =>
            topic==BilateralContact.RequestTopic || topic==BilateralContact.ReplyTopic ||
            RegisterCaseContact.IsAddress(source) || RegisterCaseContact.IsAddress(destination);

        private static bool TryScopedContactLocation(WorldState world,string address,out string region) =>
            RegisterCaseContact.TryLocation(world.Domains["public"],address,out region);

        private void ProjectScopedDeliveryCuts(MonthInput input) =>
            RegisterCaseContact.ProjectDeliveryCuts(input,state);

        private static bool MayReceiveScopedContact(WorldState world,Observation message,int month) =>
            RegisterCaseContact.CanReceive(world.Domains["public"],message,month) &&
            ActiveRegisterAuthority(world,message.Values.S("region"),month);

        private static bool ActiveRegisterAuthority(WorldState world,string region,int month)
        {
            var desk=world.Domains["public"].Rows;
            return world.Jurisdictions.TryGetValue(region,out var jurisdiction) &&
                desk.TryGetValue("register_contact/"+region,out var active) &&
                desk.TryGetValue("desk/"+region,out var duty) &&
                duty.S("authority")==jurisdiction.Controller && active.S("authority")==jurisdiction.Controller &&
                duty.N("on_duty_month")==month;
        }

        private bool HasCommittedRegisterOrigin(WorldState draft,string region,int month)
        {
            var rows=draft.Domains["public"].Rows;
            var active=rows["register_contact/"+region];
            var book=rows["register/"+region];
            var duty=rows["desk/"+region];
            long surveyMonth=book.N("survey_month"), appointed=duty.N("appointed_month"), onDuty=duty.N("on_duty_since");
            if(surveyMonth<=0 || surveyMonth>=appointed || appointed>=onDuty || onDuty>=month ||
               !state.Batches.TryGetValue((int)appointed,out var appointmentBatch) ||
               !state.Batches.TryGetValue((int)onDuty,out var attendanceBatch))return false;
            var survey=LocalRegisterParticipation.ReadCompleted(state,(int)surveyMonth,region,active.S("survey"));
            string appointment=active.S("appointment");
            return survey?.Topic=="regional_register_surveyed" && survey.S("signer_role")=="commissioned_survey_clerks" &&
                appointmentBatch.Facts["public"].Any(f=>f.Topic=="register_officer_appointed" &&
                    f.Subject==region && f.Basis==appointment && f.Refs.Contains(survey.Basis)) &&
                attendanceBatch.Facts["public"].Any(f=>f.Topic=="register_officer_reported_for_duty" &&
                    f.Subject==region && f.Basis==appointment && f.S("controller")==active.S("authority"));
        }

        private void ReadCommittedContacts(MonthInput input,string domain)
        {
            bool daily=UsesWorldDay;
            foreach(var row in state.Known)
            {
                var note=row.Value;
                if(IsArrivalMail(note.Topic) || IsControlledTitleMail(note))continue;
                // Skip private envelopes before copying them into three plans.
                // ProjectPostTerms still checks every completed projection.
                if(daily && ExcludeWorkerMail(note,domain))continue;
                if(!IsScopedContact(note.Source,note.Recipient,note.Topic) ||
                   domain=="public" && MayReceiveScopedContact(state,note,state.Month))
                    input.Known.Add(row.Key,WorldSave.Copy(note));
            }
        }

        private void CheckScopedRegisterPerformance(WorldState draft,Batch batch)
        {
            if(!options.Parameters.TryGetValue("regional_office",out var scope) ||
               scope.N("case_contact")!=1 || scope.N("role_decisions")!=1)return;
            var earlier=state.Domains["public"].Rows;
            var current=draft.Domains["public"].Rows;
            foreach(var result in batch.Facts["public"].Where(f=>
                f.Topic=="regional_register_certified" || f.Topic=="regional_register_unreconciled"))
            {
                string region=result.Subject;
                if(!earlier.TryGetValue("register/"+region,out var book) ||
                   book.S("phase")!="surveyed" || book.S("case_survey_role")!="commissioned_survey_clerks")continue;
                if(!earlier.TryGetValue("register_contact/"+region,out var contact) ||
                   !current.TryGetValue("register_contact/"+region,out var execution) ||
                   !ActiveRegisterAuthority(draft,region,batch.Month) ||
                   contact.S("case")!=execution.S("case") || contact.S("survey")!=book.S("survey_role_intent") ||
                   !state.SignalPools.TryGetValue(execution.S("reply_receipt"),out var reply) ||
                   reply.Status!="received" || reply.ReceivedMonth<=0 || reply.ReceivedMonth>=batch.Month ||
                   reply.Topic!=BilateralContact.ReplyTopic || reply.Values.S("response")!="accepted" ||
                   reply.Values.S("business_key")!=contact.S("case") ||
                   !RegisterCaseContact.CanReceive(state.Domains["public"],reply,batch.Month) ||
                   result.S("signer_role")!="registrar" || result.S("appointment_id")!=contact.S("appointment") ||
                   result.N("signer_on_duty_month")!=batch.Month || result.N("clerical_hours")!=1 ||
                   result.S("register_contact_case")!=contact.S("case") || result.S("reply_receipt")!=reply.Id ||
                   !result.Refs.Contains(reply.Id))
                    throw new InvalidOperationException("The actual registrar cannot perform this case without its own timely accepted reply and reserved session");
            }
        }

        private bool TrySendScopedContact(WorldState draft,Batch batch,string domain,Signal signal)
        {
            if(!IsScopedContact(signal.Sender,signal.Recipient,signal.Topic))return false;
            if(domain!="public" || !options.Parameters.TryGetValue("regional_office",out var scope) ||
               scope.N("case_contact")!=1 || scope.N("role_decisions")!=1 || signal.Lag<1 ||
               !TryScopedContactLocation(draft,signal.Sender,out var from) ||
               !TryScopedContactLocation(draft,signal.Recipient,out var to) ||
               !RegisterCaseContact.Authorizes(draft.Domains[domain],domain,signal,batch.Month) ||
               from!=to || !ActiveRegisterAuthority(draft,from,batch.Month) ||
               !HasCommittedRegisterOrigin(draft,from,batch.Month))
                throw new InvalidOperationException("The scoped parties or current case cannot authorize this publication");

            var values=signal.Values;
            var key=values.S("business_key");
            if(key.Length==0 || values.S("reference_id").Length==0 || values.S("observation_key")!=key)
                throw new InvalidOperationException("Scoped mail requires the actual business and a single intent");

            // Unlike aggregate statistics these messages cannot be combined:
            // the stable business and direction identify one request or reply.
            var prior=draft.SignalPools.Values.FirstOrDefault(row=>
                row.Topic==signal.Topic && row.Source==signal.Sender && row.Recipient==signal.Recipient &&
                row.Values.S("business_key")==key);
            if(prior!=null)
            {
                if(WorldSave.Digest(prior.Values)!=WorldSave.Digest(values))
                    throw new InvalidOperationException("The same scoped message has different evidence");
                return true;
            }
            AddSignal(draft,batch,signal,false,from,to);
            return true;
        }
    }
}
