using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core.People.LocalContact
{
    // Controlled retrospective evidence of one observed attendance, independently
    // of both the applicant's instruction and the issuing court's witness mandate.
    // It never restores population custody or supplies a title, staff or fees.
    public static class ControlledTitleAppearance
    {
        public const string Topic = "title_hearing_appearance";
        public const string GrantPrefix = "controlled_title_witness_v1/";
        public const string AttendPrefix = "controlled_title_attend_v1/";
        public const string SeenPrefix = "controlled_title_seen_v1/";
        public const string Scope = "attest_title_hearing_appearance";

        public static bool IsPrivateOption(string key) => key.StartsWith(GrantPrefix,StringComparison.Ordinal) ||
            key.StartsWith(AttendPrefix,StringComparison.Ordinal) || key.StartsWith(SeenPrefix,StringComparison.Ordinal);

        static bool Id(string key,string prefix) => key.StartsWith(prefix,StringComparison.Ordinal) && key.Length>prefix.Length;

        static bool Slot(WorldOptions options,string id,string prefix,out Record value)
        {
            value=null;
            return Id(id,prefix) && options.Parameters.TryGetValue(id,out value) && value!=null;
        }

        static Record Parcel(WorldState cut,string id)
        {
            if(!cut.Domains.TryGetValue("land",out var land) || !land.Rows.TryGetValue("parcel/"+id,out var r))return null;
            return new Record {Text=r.Text,Numbers={["right_version"]=r.N("right_version"),["case_land_units"]=r.N("land_units")}};
        }

        static bool GrantActive(Record grant,long month) => grant.N("from_month")>0 &&
            grant.N("from_month")<=month && grant.N("through_month")>=month && grant.N("revoked_month",-1)>=0 &&
            (grant.N("revoked_month")==0 || grant.N("revoked_month")>month);

        static bool Original(WorldState cut,string key,string rid,string holder,string person,string deed,
            out Observation petition,out Fact filed)
        {
            petition=null;filed=null;
            if(!cut.Domains.TryGetValue("public",out var court) || !court.Rows.TryGetValue("case/"+key,out var row) ||
                row.S("kind")!="title_review" || row.S("stage")!="filed" || row.S("case_id")!=key ||
                row.S("region")!=rid || row.S("principal")!=person || row.S("actor")!=person ||
                row.S("mode")!="self" || row.S("holder_binding")!=deed || row.S("holder")!=holder ||
                !cut.Jurisdictions.TryGetValue(rid,out var j) || row.S("opened_controller")!=j.Controller ||
                !cut.SignalPools.TryGetValue(row.S("petition_id"),out petition) || petition.Status!="received" ||
                !cut.Batches.TryGetValue(petition.ReceivedMonth,out var received) || !received.ReachedStatistics.Contains(petition.Id) ||
                !cut.Batches.TryGetValue(checked((int)row.N("filed_month")),out var batch) ||
                !batch.Facts.TryGetValue("public",out var entries)) return false;
            string original=petition.Id;
            filed=entries.SingleOrDefault(f=>f.Topic=="civil_case_filed" && f.Subject==rid && f.Basis==key && f.Refs.Contains(original));
            return filed!=null;
        }

        // Only an unresolved exposure on this original identity can be followed up.
        // A proven death or departure, a different person or a different district cannot.
        static Fact Unresolved(WorldState cut,string person,string rid,string anchor,int eventMonth,long day)
        {
            if(!cut.Accounts.TryGetValue(rid,out var residents) || residents.People<=0 ||
                residents.S("resident_coverage_outcome/"+person)!="residence_unresolved")return null;
            string basis=residents.S("resident_coverage_outcome_basis/"+person);
            if(basis.Length==0)return null;
            foreach(var b in cut.Batches.Values.Reverse())
            {
                if(!b.Facts.TryGetValue("resident_coverage_outcomes",out var entries))continue;
                var loss=entries.SingleOrDefault(f=>f.Subject==person && f.Basis==basis && f.S("region")==rid);
                if(loss==null)continue;
                if(loss.S("outcome")!="residence_unresolved" || loss.N("day")>=day || !loss.Refs.Contains(anchor))return null;
                // This local appearance is contemporary with fresh evidence following the ambiguity.
                // A later anonymous loss must not be bridged by reusing the old witness statement.
                if(!cut.Batches.TryGetValue(eventMonth-1,out var before) || !before.OpeningBalances.ContainsKey(rid))return null;
                return loss;
            }
            return null;
        }

        static Signal Inspect(WorldOptions options,Opening opening,WorldState cut,string eventId,int month,
            Record currentParcel,out Observation petition,out Record deed,int? observedThroughDay=null)
        {
            petition=null;deed=null;
            if(!Slot(options,eventId,SeenPrefix,out var seen) || seen.S("source")!="controlled_observed_attendance_v1" ||
                !Slot(options,seen.S("grant"),GrantPrefix,out var grant) ||
                !Slot(options,seen.S("attendance"),AttendPrefix,out var attend) ||
                !Slot(options,seen.S("deed"),ControlledTitleReview.DeedPrefix,out deed))return null;
            long day=seen.N("day");
            if(day<=0 || day>int.MaxValue || day>(observedThroughDay??cut.Day))return null;
            int eventMonth=checked((int)((day-1)/30+1));
            if(month<eventMonth || month>eventMonth+2 || !GrantActive(grant,eventMonth) || !GrantActive(grant,month))return null;
            string region=deed.S("region"),person=deed.S("principal"),key=deed.S("case_id"),witness=grant.S("witness");
            if(witness.Length==0 || witness==person || grant.S("source")!="controlled_local_court_witness_v1" ||
                grant.S("scope")!=Scope || seen.S("witness")!=witness || seen.S("case_id")!=key || seen.S("person")!=person || seen.S("region")!=region ||
                grant.S("region")!=region || grant.S("case_id")!=key || !cut.Jurisdictions.TryGetValue(region,out var j) ||
                grant.S("controller")!=j.Controller || j.ControllerSince>(day-1)/30+1 ||
                attend.S("source")!="controlled_voluntary_appearance_v1" || attend.S("actor")!=person ||
                attend.S("region")!=region || attend.S("case_id")!=key || attend.S("deed")!=seen.S("deed") || attend.N("day")!=day ||
                !Original(cut,key,region,deed.S("holder"),person,seen.S("deed"),out petition,out var filed) ||
                seen.S("petition")!=petition.Id || filed.N("month")*30>=day ||
                !ControlledTitleReview.MatchesMail(options,petition,out var original) || !ReferenceEquals(original,deed))return null;
            string anchor=deed.S("presence");
            var loss=Unresolved(cut,person,region,anchor,eventMonth,day);
            if(loss==null)return null;
            var account=cut.Accounts[region];
            // The month before the observed event is already closed when the attestation is issued.
            // The next court read must find the very same exposure counters as at that event.
            if(!cut.Batches.TryGetValue(eventMonth-1,out var previous))return null;
            long deaths=checked(previous.OpeningBalances[region].Deaths+previous.Regions[region].Deaths);
            long outflow=checked(previous.OpeningBalances[region].MigrationOut+
                previous.PostedFlows.Select(id=>cut.FlowPools[id]).Where(p=>p.Kind=="migration" && p.Origin==region).Sum(p=>p.People));
            if(account.Deaths!=deaths || account.MigrationOut!=outflow)return null;
            bool Present(string who,string where,string proof) => who==person && where==region && proof==anchor;
            var parcel=currentParcel??Parcel(cut,deed.S("parcel_id"));
            if(!ControlledTitleReview.Eligible(options,opening,seen.S("deed"),deed,parcel,month,Present))return null;
            var v=new Record {Text={["case_id"]=key,["region"]=region,["principal"]=person,["controller"]=j.Controller,
                ["event"]=eventId,["observation_key"]=key,["holder_binding"]=seen.S("deed")},
                Numbers={["observed_day"]=day,["through_month"]=eventMonth+2,["right_version"]=deed.N("right_version")}};
            v.Refs.AddRange(new[]{eventId,seen.S("attendance"),seen.S("grant"),petition.Id,seen.S("deed"),loss.Basis});
            return new Signal {Sender="region:"+region,Recipient="region:"+region,Topic=Topic,Lag=1,Values=v};
        }

        public static List<Signal> Proposals(WorldOptions options,Opening opening,WorldState prior,int month) =>
            SelectProposals(options,opening,prior,month,null);

        // Called during the named day's commit, using the preceding closed state.
        public static List<Signal> ProposalsForDay(WorldOptions options,Opening opening,WorldState previous,int day)
        {
            if(day<=0 || (long)previous.Day+1!=day)return new List<Signal>();
            return SelectProposals(options,opening,previous,(day-1)/30+1,day);
        }

        static List<Signal> SelectProposals(WorldOptions options,Opening opening,WorldState prior,int month,int? today)
        {
            var valid=new List<Signal>();
            if(prior.Month!=month-1)return valid;
            foreach(var entry in options.Parameters.Where(p=>Id(p.Key,SeenPrefix) && p.Value!=null))
            {
                long day=entry.Value.N("day");
                if(day<=0 || (day-1)/30+1!=month || (today.HasValue && day!=today.Value))continue;
                var note=Inspect(options,opening,prior,entry.Key,month,null,out _,out _,today);
                if(note!=null)valid.Add(note);
            }
            // Two conflicting case attendances cannot use the same participant's single session.
            return valid.GroupBy(s=>s.Values.S("principal"),StringComparer.Ordinal).Where(g=>g.Count()==1)
                .Select(g=>g.Single()).Where(s=>!prior.SignalPools.Values.Any(m=>m.Topic==Topic &&
                    m.SourceMonth==month && m.Values.N("sent_day")>0 && m.Values.S("principal")==s.Values.S("principal"))).ToList();
        }

        public static bool CanDispatchOnDay(WorldOptions options,Opening opening,WorldState previous,Signal proposal,int day)
        {
            if(proposal==null || proposal.Values==null || proposal.Topic!=Topic)return false;
            return ProposalsForDay(options,opening,previous,day).Any(expected=>expected.Sender==proposal.Sender &&
                expected.Recipient==proposal.Recipient && expected.Lag==proposal.Lag &&
                expected.Values.Text.SequenceEqual(proposal.Values.Text) && expected.Values.Numbers.SequenceEqual(proposal.Values.Numbers) &&
                expected.Values.Refs.SequenceEqual(proposal.Values.Refs));
        }

        static bool TransportField(string key) => key=="sent_day" || key=="due_day" || key=="received_day";

        static bool Matches(Signal expected,Observation mail,bool daily=false) => expected!=null && mail.Topic==Topic &&
            mail.Source==expected.Sender && mail.Recipient==expected.Recipient && mail.SourceMonth==(expected.Values.N("observed_day")-1)/30+1 &&
            mail.Values.Text.SequenceEqual(expected.Values.Text) && expected.Values.Numbers.SequenceEqual(
                mail.Values.Numbers.Where(kv=>!daily || !TransportField(kv.Key))) && mail.Values.Refs.SequenceEqual(expected.Values.Refs);

        static bool HasDailyRoute(Observation mail)
        {
            if(mail==null || mail.Values==null || mail.Id.Length==0 || mail.Topic!=Topic)return false;
            long sent=mail.Values.N("sent_day"),due=mail.Values.N("due_day");
            return sent>0 && sent==mail.Values.N("observed_day") && due>sent && due<=int.MaxValue;
        }

        static bool SameStoredMail(WorldState cut,Observation mail) =>
            cut.SignalPools.TryGetValue(mail.Id,out var stored) && stored.Status==mail.Status &&
            stored.SourceMonth==mail.SourceMonth && stored.Topic==mail.Topic && stored.Source==mail.Source &&
            stored.Recipient==mail.Recipient && stored.Values.Text.SequenceEqual(mail.Values.Text) &&
            stored.Values.Numbers.SequenceEqual(mail.Values.Numbers) && stored.Values.Refs.SequenceEqual(mail.Values.Refs);

        public static bool CanDeliverOnDay(WorldOptions options,Opening opening,WorldState current,Observation mail,int day)
        {
            if(!HasDailyRoute(mail) || mail.Status!="pending" || mail.Values.N("received_day")!=0 ||
                day!=mail.Values.N("due_day") || current.Day>day || (long)current.Day+1<day ||
                !SameStoredMail(current,mail))return false;
            return Matches(Inspect(options,opening,current,mail.Values.S("event"),(day-1)/30+1,null,out _,out _),mail,true);
        }

        public static bool CanReadOnDay(WorldOptions options,Opening opening,WorldState closed,Observation mail,int day)
        {
            if(!HasDailyRoute(mail) || day!=closed.Day || mail.Status!="received" ||
                mail.Values.N("received_day")<mail.Values.N("due_day") || mail.Values.N("received_day")>day ||
                !SameStoredMail(closed,mail) || !closed.Known.Values.Any(n=>n.Id==mail.Id && n.Status=="received"))return false;
            return Matches(Inspect(options,opening,closed,mail.Values.S("event"),(day-1)/30+1,null,out _,out _),mail,true);
        }

        public static bool CanDeliver(WorldOptions options,Opening opening,WorldState current,Observation mail,int month)
        {
            return Matches(Inspect(options,opening,current,mail.Values.S("event"),month,null,out _,out _),mail) &&
                (mail.DueMonth==0 || mail.DueMonth==mail.SourceMonth+1);
        }

        public static void ProjectCourt(WorldOptions options,Opening opening,MonthInput court,
            IReadOnlyDictionary<string,Record> land,WorldState prior)
        {
            foreach(var mail in court.Known.Values.Where(n=>n.Topic==Topic && n.Status=="received" &&
                (HasDailyRoute(n) || (n.ReceivedMonth==n.SourceMonth+1 && court.Month==n.ReceivedMonth+1))))
            {
                bool daily=HasDailyRoute(mail);
                if(!land.TryGetValue(mail.Values.S("region"),out var parcel))continue;
                if(daily ? !CanReadOnDay(options,opening,prior,mail,prior.Day) :
                    !prior.Batches.TryGetValue(mail.ReceivedMonth,out var arrived) || !arrived.ReachedStatistics.Contains(mail.Id))continue;
                var match=Inspect(options,opening,prior,mail.Values.S("event"),court.Month,parcel,out _,out var deed);
                if(!Matches(match,mail,daily))continue;
                var binding=ControlledTitleReview.Proof(mail.Values.S("holder_binding"),deed,court.Month);
                binding.Refs.Add(mail.Id);
                ControlledTitleReview.Add(court,parcel,binding);
            }
        }
    }
}
