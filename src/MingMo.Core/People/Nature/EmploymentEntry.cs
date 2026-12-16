using System;
using System.Linq;
using MingMo.Core.People.LocalContact;

namespace MingMo.Core.People.Nature
{
    // One local, low-threshold spinning trial. A group's reply concerns a
    // specific subset of the verified ticket, never the regional labour pool.
    // The caller must still clear actual period demand, labour and inputs.
    public static class EmploymentEntry
    {
        // Only known obligations on this very ticket can displace a voluntary
        // approach. Later anonymous losses are a separate execution-time gate.
        internal static void ReviewTrial(WorldState closed,Observation offer,Record row,long reported)
        {
            void Decline(string why)
            {
                row.Text["choice"]="refused";
                row.Text["reason"]=why;
            }
            long day=row.N("day");
            if(reported<=0 || row.N("people")<=0 || row.N("people")>reported ||
               offer.Status!="received" || offer.Values.N("work_day")!=day ||
               offer.Values.N("unit_wage")<=0 || day<=closed.Day)
            {
                Decline("invalid_terms");
                return;
            }
            foreach(var pair in closed.Domains["public"].Rows)
            {
                var duty=pair.Value;
                if(duty.S("ticket")!=row.S("ticket"))continue;
                bool booking=pair.Key.StartsWith("arrival_shift_slice/",StringComparison.Ordinal) &&
                    duty.N("shift_day")==day;
                bool pending=pair.Key.StartsWith("employment_trial/",StringComparison.Ordinal) &&
                    duty.S("notice")!=offer.Id && duty.N("day")==day && duty.S("choice")=="trial";
                if(!booking && !pending)continue;
                string reason=pending?"overlapping_application":
                    duty.N("care_hours")>0?"prior_care":
                    duty.N("travel_hours")>0?"in_transit":
                    duty.N("public_duty_hours")>0?"public_duty":
                    duty.N("committed_hours")>0 || duty.N("shift_held_hours")>0?"committed_shift":"";
                if(reason.Length==0)continue;
                row.Refs.Add(pair.Key);
                Decline(reason);
                return;
            }
            row.Text["reason"]=row.S("choice")=="trial"?"available_paid_trial":"prior_obligation_or_cost";
        }

        public static Record Project(WorldState closed,string ticket,string notice,int workDay)
        {
            var result=new Record { Text={["ticket"]=ticket,["notice"]=notice},Numbers={["day"]=workDay} };
            Record Hold(string reason)
            {
                result.Text["reason"]=reason;
                return result;
            }
            if(closed==null || workDay<=0 || workDay!=closed.Day+1L ||
               string.IsNullOrWhiteSpace(ticket) || string.IsNullOrWhiteSpace(notice) ||
               !closed.SignalPools.TryGetValue(notice,out var letter) || letter.Id!=notice ||
               letter.Status!="received" || letter.Topic!="regional_trial_invitation" ||
               letter.Recipient!="group:arrival/"+Uri.EscapeDataString(ticket))return Hold("not_heard");
            var terms=letter.Values;
            string region=terms.S("region"), business=terms.S("business_key");
            string inbox=string.Join("/",new[]{letter.Recipient,letter.Topic,letter.Source,business}
                .Select(Uri.EscapeDataString));
            long sent=terms.N("sent_day"), due=terms.N("due_day"), received=terms.N("received_day");
            if(terms.S("ticket")!=ticket || letter.Source!="region:"+region ||
               string.IsNullOrWhiteSpace(business) || terms.S("observation_key")!=business ||
               sent<=0 || due<=sent || received<due || received>closed.Day ||
               !ResidentArrivalReview.DayStamp(terms.S("received_commit"),received) ||
               !closed.Known.TryGetValue(inbox,out var known) || WorldSave.Digest(known)!=WorldSave.Digest(letter))
                return Hold("not_heard");
            result.Refs.Add(notice);
            if(terms.N("work_day")!=workDay)return Hold("wrong_day");
            if(terms.N("trial_places")<=0 || terms.N("unit_wage")<=0)return Hold("no_demand");
            if(terms.S("unit")!="spinning_period")return Hold("unknown_terms");
            if(terms.S("task")!=PrivateEmployment.Task)return Hold("unknown_skill");

            var verified=ArrivalVerificationContact.Read(closed,ticket,terms.S("verification"));
            if(verified==null || verified.Region!=region || verified.ReceivedDay>=sent ||
               verified.ThroughMonth*30L<workDay)return Hold("unverified");
            result.Refs.AddRange(new[]{ticket,verified.Receipt,verified.Verification});
            if(verified.People<=0)return Hold("cannot_attend");
            string key="employment_trial/"+notice;
            if(!closed.Domains.TryGetValue("public",out var desk) || !desk.Rows.TryGetValue(key,out var row))
                return Hold("no_response");
            if(row.S("ticket")!=ticket || row.S("region")!=region || row.S("notice")!=notice ||
               row.N("day")!=workDay || row.S("task")!=terms.S("task") || row.S("unit")!=terms.S("unit"))return Hold("wrong_response");
            if(row.S("choice")=="refused")return Hold("refused");
            if(row.S("choice")!="trial" || string.IsNullOrWhiteSpace(row.S("shift_basis")))
                return Hold("unknown_choice");

            // A later booking can displace an earlier application. Two claims
            // against this ticket cannot establish disjoint workers on their own.
            foreach(var pair in desk.Rows)
            {
                var other=pair.Value;
                if(pair.Key==key || other.S("ticket")!=ticket)continue;
                if(other.N("shift_day")==workDay ||
                   other.N("day")==workDay && other.S("choice")!="refused" &&
                   (pair.Key.StartsWith("employment_trial/",StringComparison.Ordinal) ||
                    other.S("shift_basis")!="" || other.N("committed")>0 ||
                    other.N("public_duty")>0 || other.N("care")>0 || other.N("travel")>0))
                    return Hold("competing_shift");
            }

            // Each exclusion might fall on a different volunteer. For two
            // marginal observations within this cohort the guaranteed overlap
            // is max(0, capable + free - cohort), never min(capable, free).
            long cohort=row.N("people"), capable=row.N("task_capable",-1), free=row.N("free",-1);
            if(cohort<=0 || cohort>verified.ReportedPeople || capable<0 || capable>cohort || free<0 || free>cohort)
                return Hold("unknown_subset");
            long joint=Math.Max(0,capable-(cohort-free));
            joint=Math.Max(0,joint-(verified.ReportedPeople-verified.People));
            foreach(string use in new[]{"care","public_duty","committed","travel"})
            {
                long excluded=row.N(use,-1);
                if(excluded<0 || excluded>cohort)return Hold("unknown_schedule");
                joint=Math.Max(0,joint-excluded);
            }
            if(joint==0)return Hold("cannot_attend");
            result.Numbers["people"]=Math.Min(joint,terms.N("trial_places"));
            result.Text["share_key"]=WorldSave.Digest(ticket,notice,verified.Verification,workDay,row);
            result.Refs.AddRange(new[]{key,row.S("shift_basis")});
            return result;
        }
    }
}
