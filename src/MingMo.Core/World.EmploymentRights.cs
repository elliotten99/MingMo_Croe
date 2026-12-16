using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.People.Nature;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private static string BeneficiaryId(Fact agreement) =>
            "beneficiary/"+WorldSave.Digest(agreement.Basis,agreement.S("share_key"));

        // The contract names a bounded share. Money, food and population
        // never move merely because the contract was signed or replayed.
        private static string BindBeneficiary(WorldState draft,Fact agreement,Record share)
        {
            string id=BeneficiaryId(agreement);
            if(!ValidGrant(draft,agreement) || share.S("share_key")!=agreement.S("share_key") ||
               share.S("ticket")!=agreement.S("ticket") || share.S("notice")!=agreement.S("notice") ||
               share.N("day")!=agreement.N("day") || share.N("people")<agreement.N("people") ||
               !share.Refs.Contains(share.S("notice")) || !share.Refs.Contains(share.S("ticket")) ||
               agreement.S("recipient",id)!=id)
                throw new InvalidOperationException("Employment grant is outside the selected share.");
            if(draft.Accounts.TryGetValue(id,out var existing))
            {
                if(!MatchesGrant(existing,agreement,id))
                    throw new InvalidOperationException("Conflicting employment grant.");
                return id;
            }
            foreach(var prior in draft.Accounts.Values)
                if(prior.S("account_type")=="employment_beneficiary" &&
                   (prior.S("agreement")==agreement.Basis ||
                    prior.S("ticket")==share.S("ticket") && prior.N("day")==share.N("day")))
                    throw new InvalidOperationException("Employment ticket already committed.");
            var account=new Account { Id=id,Location=agreement.Subject,
                Polity=draft.Accounts[agreement.Subject].Polity };
            account.Text["account_type"]="employment_beneficiary";
            account.Text["agreement"]=agreement.Basis;
            foreach(string field in new[]{"ticket","notice","share_key","payer"})account.Text[field]=agreement.S(field);
            account.Numbers["day"]=agreement.N("day");
            account.Numbers["beneficiary_count"]=agreement.N("people");
            account.Refs.Add(agreement.Basis);
            draft.Accounts.Add(id,account);
            return id;
        }

        private static bool CompleteGrantRecord(Record row) =>
            row?.Text!=null && row.Numbers!=null && row.Refs!=null && row.Text.Values.All(v=>v!=null);

        private static bool ValidGrant(WorldState draft,Fact agreement)
        {
            if(!CompleteGrantRecord(agreement) || string.IsNullOrWhiteSpace(agreement.Subject))return false;
            string ticket=agreement.S("ticket");
            long people=agreement.N("people"), day=agreement.N("day");
            return agreement.Topic=="employment_agreement" && !string.IsNullOrWhiteSpace(agreement.Basis) &&
                !string.IsNullOrWhiteSpace(agreement.S("share_key")) && people>0 && day>0 &&
                draft.Accounts.TryGetValue(agreement.Subject,out var region) && region?.Id==agreement.Subject &&
                agreement.S("payer")==agreement.Subject && agreement.S("task")==PrivateEmployment.Task &&
                agreement.S("unit")=="spinning_period" && agreement.S("pay_basis")=="piece" &&
                agreement.Refs.Contains(ticket) && agreement.Refs.Contains(agreement.S("notice")) &&
                draft.FlowPools.TryGetValue(ticket,out var flow) && flow?.Id==ticket && flow.Kind=="migration" &&
                flow.Status=="settled" && flow.Destination==agreement.Subject && flow.People>=people &&
                draft.SignalPools.TryGetValue(agreement.S("notice"),out var notice) &&
                CompleteGrantRecord(notice?.Values) && notice.Id==agreement.S("notice") && notice.Topic=="regional_trial_invitation" &&
                notice.Source=="region:"+agreement.Subject && notice.Recipient==ArrivalAddress(ticket) &&
                notice.Status=="received" && notice.Values.S("ticket")==ticket &&
                notice.Values.S("region")==agreement.Subject && notice.Values.S("task")==PrivateEmployment.Task &&
                notice.Values.N("unit_wage")>0 && notice.Values.N("unit_wage")==agreement.N("unit_wage") && notice.Values.N("work_day")==day && notice.Values.N("trial_places")>=people &&
                notice.Values.N("received_day")>0 && notice.Values.N("received_day")<day;
        }

        private static bool MatchesGrant(Account account,Fact agreement,string id) =>
            CompleteGrantRecord(account) && account.Id==id && account.Location==agreement.Subject &&
            account.People==0 && account.Births==0 && account.Deaths==0 &&
            account.MigrationIn==0 && account.MigrationOut==0 && account.Silver>=0 && account.Grain>=0 &&
            account.S("account_type")=="employment_beneficiary" && account.S("agreement")==agreement.Basis &&
            account.S("ticket")==agreement.S("ticket") && account.S("notice")==agreement.S("notice") &&
            account.S("share_key")==agreement.S("share_key") && account.S("payer")==agreement.S("payer") &&
            account.N("day")==agreement.N("day") && account.N("beneficiary_count")==agreement.N("people") &&
            account.Refs.Contains(agreement.Basis);

        // The worker's private decision alone does not prove receipt by the
        // producer. Recheck the original envelope rather than today's inbox.
        private static bool TrialReplyDelivered(WorldState draft,Record terms,Record row)
        {
            string ticket=row.S("ticket"), region=row.S("region"), posting=terms.S("posting");
            string id=Key(TrialReply,posting,ticket);
            if(string.IsNullOrWhiteSpace(posting) || !draft.SignalPools.TryGetValue(id,out var reply) ||
               !CompleteGrantRecord(reply?.Values) || reply.Id!=id || reply.Topic!=TrialReply ||
               reply.Status!="received" || reply.Source!=ArrivalAddress(ticket) ||
               reply.Recipient!="region:"+region)return false;
            var v=reply.Values;
            long sent=v.N("sent_day"), due=v.N("due_day"), received=v.N("received_day");
            return v.N("unit_wage",1)==terms.N("unit_wage") && row.N("unit_wage",1)==terms.N("unit_wage") &&
                v.S("notice")==row.S("notice") && v.S("ticket")==ticket && v.S("region")==region &&
                v.S("business_key")==terms.S("business_key") && v.S("observation_key")==row.S("notice") &&
                v.N("work_day")==row.N("day") && v.N("people")==row.N("people") &&
                v.Refs.Contains(row.S("notice")) && v.Refs.Contains(row.S("shift_basis")) &&
                row.N("read_day")==terms.N("received_day") && row.N("choice_day")==sent &&
                sent>row.N("read_day") && due>sent && received>=due && received<row.N("day") &&
                reply.SourceMonth==(sent-1)/30+1 && reply.DueMonth==(due-1)/30+1 &&
                reply.ReceivedMonth==(received-1)/30+1 && ResidentArrivalReview.DayStamp(reply.BatchId,sent) &&
                ResidentArrivalReview.DayStamp(v.S("received_commit"),received);
        }

        private static bool ArchivedTrial(WorldState draft,Batch batch,Fact agreement)
        {
            string notice=agreement.S("notice"), ticket=agreement.S("ticket");
            string key="employment_trial/"+notice;
            if(!batch.Facts.TryGetValue("employment_trial",out var rows) || rows==null ||
               !agreement.Refs.Contains(key))return false;
            var matches=rows.Where(r=>r?.Basis==key).Take(2).ToArray();
            if(matches.Length!=1)return false;
            var row=matches[0];
            var terms=draft.SignalPools[notice].Values;
            if(!CompleteGrantRecord(row) || row.Topic!="employment_trial" || row.Subject!=agreement.Subject ||
               row.S("ticket")!=ticket || row.S("notice")!=notice || row.S("region")!=agreement.Subject ||
               row.S("task")!=agreement.S("task") || row.S("choice")!="trial" ||
               row.N("day")!=agreement.N("day") || row.N("people")<agreement.N("people") ||
               !agreement.Refs.Contains(row.S("shift_basis")) || !TrialReplyDelivered(draft,terms,row) ||
               !draft.SignalPools.TryGetValue(terms.S("verification"),out var proof) ||
               !CompleteGrantRecord(proof?.Values) || proof.Status!="received" ||
               proof.Recipient!=ArrivalAddress(ticket) || proof.Source!="region:"+agreement.Subject ||
               proof.Topic!="arrival_verification_result" || proof.Values.S("response")!="verified" ||
               proof.Values.S("ticket")!=ticket || proof.Values.N("people")<row.N("people") ||
               !agreement.Refs.Contains(proof.Id) || !agreement.Refs.Contains(proof.Values.S("verification")))
                return false;
            return WorldSave.Digest(ticket,notice,proof.Values.S("verification"),checked((int)row.N("day")),
                EnvironmentRules.CloneRecord(row))==agreement.S("share_key");
        }

        // Reconstruct the exact dynamic key set. One ticket cannot commit
        // twice for the same period, even under distinct contract numbers.
        private static bool ValidBeneficiaries(WorldState draft,WorldState openingState)
        {
            if(draft?.Accounts==null || openingState?.Accounts==null || draft.Batches==null ||
               draft.FlowPools==null || draft.SignalPools==null)return false;
            var expected=new HashSet<string>(openingState.Accounts.Keys,StringComparer.Ordinal);
            var agreements=new HashSet<string>(StringComparer.Ordinal);
            var booked=new HashSet<(string,long)>();
            foreach(var pair in draft.Batches)
            {
                var batch=pair.Value;
                if(batch?.Facts==null)return false;
                if(!batch.Facts.TryGetValue("employment_agreement",out var rows))continue;
                if(rows==null)return false;
                foreach(var agreement in rows)
                {
                    if(!ValidGrant(draft,agreement))return false;
                    long day=agreement.N("day");
                    string id=BeneficiaryId(agreement);
                    if(day>draft.Day || day!=batch.CutoffExclusive ||
                       day!=pair.Key*30L || batch.Month!=pair.Key || agreement.S("recipient")!=id ||
                       !ArchivedTrial(draft,batch,agreement) || !agreements.Add(agreement.Basis) || !booked.Add((agreement.S("ticket"),day)) ||
                       !expected.Add(id) || !draft.Accounts.TryGetValue(id,out var account) ||
                       !MatchesGrant(account,agreement,id))return false;
                }
            }
            return expected.SetEquals(draft.Accounts.Keys) && ValidCustody(draft);
        }
    }
}
