using System;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.Decisions;
using MingMo.Tests.ContactFixtures;

internal static class BoundResidentChecks
{
    const string Region="sichuan", Authority="ming", Subject="resident/journey-1";
    static int count;
    static void Must(bool ok,string why) { if(!ok)throw new InvalidOperationException(why);count++; }

    // These are controlled domain inputs, including the explicit player's grant.
    // Only World can post either the underlying single arrival or an accepted case.
    sealed class Case
    {
        public readonly Fact Origin=new Fact {Topic="anonymous_single_arrival_origin",Subject=Region,Basis="anonymous-arrival/journey-1"};
        public readonly Fact Seat=new Fact {Topic="controlled_resident_player_bound",Subject=Subject,Basis="anonymous-arrival/journey-1"};
        public readonly DecisionReadPoint FiledAt=new DecisionReadPoint("world-A","fixture/90",90,90,DecisionReadPhase.DayClosed);
        public readonly DecisionReadPoint OpenedAt=new DecisionReadPoint("world-A","fixture/94",94,94,DecisionReadPhase.DayClosed);
        public readonly Fact Work=new Fact {Topic="local_recovery_completed",Subject=Region,Basis="recovery/2/sichuan"};
        public readonly Observation Service=new Observation {Topic="local_recovery_return",Source="region:sichuan",Recipient="region:sichuan",
            Id="confirmed-local-service",SourceMonth=2,ReceivedMonth=3,Status="received"};
        public readonly string Counter=BoundResidentParticipation.Recipient(Region,Authority);
        public Case()
        {
            Seat.Text["source"]="synthetic_controlled_player";Seat.Text["scope"]="own_arrival_declaration";
            Seat.Text["region"]=Region;Seat.Numbers["day"]=Origin.Numbers["day"]=90;Origin.Numbers["people"]=1;
            Seat.Refs.Add("journey-1");Origin.Refs.Add("journey-1");
            Work.Text["region"]=Region;Work.Text["controller"]=Authority;Work.Text["service"]="reception";
            Work.Text["purpose"]="recovery_service";Work.Numbers["as_of"]=2;
            Work.Numbers["workers_used"]=1;Work.Numbers["reception_units"]=1;
            Service.Values.Text["region"]=Region;Service.Values.Text["controller"]=Authority;
            Service.Values.Text["purpose"]="recovery_service";Service.Values.Text["service_completed_kind"]="reception";
            Service.Values.Numbers["as_of"]=2;Service.Values.Numbers["valid_until"]=4;Service.Values.Numbers["hosting_places"]=1;
            Service.Values.Refs.Add(Work.Basis);
        }
        public BilateralRequest File(string region=Region,bool acted=true) =>
            BoundResidentParticipation.File(Seat,Origin,FiledAt,region,Authority,"declared-by-player",acted);
        public Fact Answer(BilateralRequest r,string region=Region,bool eligible=true,bool permitted=true,
            bool delivered=true,bool refusal=false,bool otherDesk=false,bool otherBranch=false)
        {
            string address=otherDesk?BoundResidentParticipation.Recipient("nanjing",Authority):Counter;
            var permissions=permitted ? new[] {new DecisionPermission {Id=Service.Id,ActorId=address,
                Scope=BoundResidentParticipation.Duty,TargetId=r.Requester.ActorId,FromDay=91,ThroughDay=120}}
                : Array.Empty<DecisionPermission>();
            var holder=new PersonDecisionContext {ActorKind=DecisionActorKind.Group,ActorId=address,Address=address,
                Day=94,Resolution="local_reception_service",Health=new HealthDecisionInput {PerceivedWorkHours=eligible?1:0},Permissions=permissions};
            var d=new CommittedDecisionNotice(OpenedAt,new DecisionNotice {Id="received/arrival-declaration",
                Source=r.Requester.Address,Recipient=Counter,Topic=BilateralContact.RequestTopic,SubjectId=r.BusinessKey,
                ReferenceId=r.Intent.Id,Status=delivered?"received":"pending",SentDay=91,ReceivedDay=94,ThroughDay=120});
            var ancestor=otherBranch?new DecisionReadPoint("world-A","sibling/90",90,90,DecisionReadPhase.DayClosed):FiledAt;
            var view=DecisionCutoff.Bind(holder,OpenedAt,OpenedAt,new[]{ancestor},delivered?new[]{d}:Array.Empty<CommittedDecisionNotice>());
            return BoundResidentParticipation.Receive(r,Seat,Origin,view,d,Work,Service,region,Authority,!refusal);
        }
    }

    internal static void Run()
    {
        var c=new Case();
        Must(BoundResidentParticipation.File(null,c.Origin,c.FiledAt,Region,Authority,"open-map",true)==null,"ordinary anonymous arrival became a player or an AI action");
        Must(c.File(acted:false)==null,"co-location or an unplayed seat cannot file");
        Must(c.File(region:"nanjing")==null,"remote actor filed from arrival region");
        c.Seat.Text["scope"]="representation_proof_only";Must(c.File()==null,"representation command granted a civic claim");
        c.Seat.Text["scope"]="own_arrival_declaration";
        c.Origin.Numbers["people"]=2;Must(c.File()==null,"shared movement identified one person");
        c.Origin.Numbers["people"]=1;c.Origin.Refs[0]="unrelated";Must(c.File()==null,"unrelated arrival provenance");
        c.Origin.Refs[0]="journey-1";var filed=c.File();
        Must(filed!=null && filed.Requester.Kind==DecisionActorKind.Person && filed.Intent.BasisIds.Contains("journey-1"),"bound person filing lost sole origin");
        var accepted=c.Answer(filed);
        Must(accepted!=null && accepted.Topic=="resident_arrival_case_accepted" && accepted.Subject==Subject &&
            accepted.Basis==filed.BusinessKey && accepted.S("obligation")=="reply_to_arrival_declaration" &&
            accepted.Refs.Contains("received/arrival-declaration") && accepted.Refs.Contains(c.Work.Basis) &&
            !accepted.Numbers.ContainsKey("housing_places"),"receipt, duty or material boundary");
        Must(c.File().Intent.Id==filed.Intent.Id && c.File().BusinessKey==filed.BusinessKey,"same-cut retry changed the pending case");
        Must(c.Answer(filed,delivered:false)==null,"unreceived personal request yielded a duty");
        Must(c.Answer(filed,refusal:true)==null,"refusal opened duty");
        Must(c.Answer(filed,permitted:false)==null && c.Answer(filed,eligible:false)==null,"office without authority or available staff opened duty");
        Must(c.Answer(filed,otherDesk:true)==null && c.Answer(filed,otherBranch:true)==null,"wrong counterparty or fork opened duty");
        Must(c.Answer(filed,region:"")==null && c.Answer(filed,region:"nanjing")==null,"untraced exit or remote presence created interaction");
        c.Seat.Subject="resident/other";Must(c.Answer(filed)==null,"right from one person used by another");c.Seat.Subject=Subject;
        c.Service.Values.Refs.Clear();Must(c.Answer(filed)==null,"general reception summary without completed work opened duty");
        c.Service.Values.Refs.Add(c.Work.Basis);c.Service.Values.Numbers["valid_until"]=3;
        Must(c.Answer(filed)==null,"expired service was treated as available");
        c.Service.Values.Numbers["valid_until"]=4;c.Work.Numbers["workers_used"]=0;
        Must(c.Answer(filed)==null,"reported but unperformed service accepted case");
        Console.WriteLine("PASS "+count+" personal arrival declaration checks; one bounded duty to reply, zero housing or private property assigned (controlled inputs)");
    }
}
