using System;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.Decisions;
using MingMo.Core.People.LocalContact;

internal static partial class TitleFilingChecks
{
    internal static void RunDispatch()
    {
        var options=new WorldOptions { StartYear=1644, Seed=0, HistoryEnabled=false };
        var opening=Geography.Create(options);
        var world=Game.OpenNew(options);
        world.AdvanceTo(30);
        var state=world.State;
        var batch=state.Batches[1];
        Check(opening.Regions.Count == opening.PrivateHolders.Values.Count(h=>h.Role=="land_title") &&
            opening.Regions.Keys.All(r=>batch.Land[r].S("title_owner")!="" && batch.Land[r].N("case_land_units")>0),
            "The ordinary opening should have regional title holdings.");
        bool registered=true;
        try {world.Recall("person:"+Owner,1,"inheritance_petition");} catch (ArgumentException) {registered=false;}
        Check(!registered && world.ReadControlledResidentStart()==null &&
            !state.SignalPools.Values.Any(s=>s.Source.StartsWith("person:",StringComparison.Ordinal)), "Ordinary opening manufactured a personal sender.");

        // The assembly and parcel are real. All person, court-mail and registry projections below
        // are controlled. The fixture's world key must never be used to open the ordinary save.
        var cut=new DecisionReadPoint("controlled-title-test",batch.Id,batch.Month,batch.CutoffExclusive,DecisionReadPhase.DayClosed);
        CaseInput Setup()
        {
            var c=new CaseInput(state,opening,false);
            c.Input.Month=2;c.Refresh(2);c.Input.Known.Remove(c.Mail.Id);
            var stamp=new Fact{Topic="world_cut",Basis=cut.CommitId};
            stamp.Text["world_key"]=cut.WorldKey;stamp.Numbers["day"]=cut.Day;stamp.Numbers["version"]=cut.Version;
            c.Input.PreviousFacts["world_cut"]=new System.Collections.Generic.List<Fact>{stamp};
            return c;
        }
        var c=Setup();
        string parcel=c.Parcel.S("parcel_id");
        CommittedDecisionContext Actor(string id=Owner,string scope="file_title_review",bool isGroup=false,
            string address=null, string permission=Binding, bool player=false, string controlTarget="")
        {
            var right=new DecisionPermission{Id=permission,ActorId=id,Scope=scope,TargetId=parcel,FromDay=cut.Day,ThroughDay=cut.Day};
            var control=new DecisionPermission{Id="controlled/input",ActorId=id,Scope="control:fixture",TargetId=controlTarget,
                FromDay=cut.Day,ThroughDay=cut.Day};
            var actor=new PersonDecisionContext {ActorId=id,ActorKind=isGroup?DecisionActorKind.Group:DecisionActorKind.Person,
                Address=address??((isGroup?"group:":"person:")+id),Day=cut.Day,Resolution="controlled_title_participant",
                PlayerControlled=player,Permissions=new[]{right,control}};
            return DecisionCutoff.Bind(actor,cut,cut,Array.Empty<DecisionReadPoint>(),Array.Empty<CommittedDecisionNotice>());
        }
        var owner=Actor();
        DecisionOpportunity Offer(CommittedDecisionContext who) => TitleReviewDispatch.Opportunity(c.Input,who,Case,Holder,2);
        Signal Propose(PersonActionIntent choice,string key=Case,long share=2) =>
            TitleReviewDispatch.Propose(c.Input,owner,choice,key,Holder,share);
        var option=Offer(owner);
        Check(option!=null && option.PermissionScope=="file_title_review" && option.TargetId==parcel,"Self opportunity missing.");
        var intent=owner.Select(cut,new[]{option}).Intent;
        var mail=Propose(intent);
        Check(mail!=null && mail.Sender=="person:"+Owner && mail.Recipient=="region:"+Region &&
            mail.Lag==1 && mail.Topic=="inheritance_petition" && mail.Values.S("mode")=="self" &&
            mail.Values.N("area")==2 && mail.Values.N("expected_version")==1 && mail.Values.S("operation")==option.Action &&
            mail.Values.Refs.SequenceEqual(new[]{Binding,intent.Id}),"The proposal must bind the same holder, selected case, share and cut.");
        Check(Propose(null)==null && Propose(intent,"title-review/another")==null && Propose(intent,Case,3)==null,
            "Waiting, another case or enlarged share reused the choice.");
        var wait=new DecisionOpportunity{Id="wait",Action="wait",Approach="defer",TargetId=parcel,
            PlaceId=Region,FromDay=cut.Day,ThroughDay=cut.Day,Utility=1};
        Check(Propose(owner.Select(cut,new[]{option,wait}).Intent)==null,"A feasible inquiry was sent despite choosing to wait.");
        Check(Offer(Actor(Holder))==null && Offer(Actor(Agent))==null && Offer(Actor(Owner,isGroup:true))==null &&
            Offer(Actor(Owner,address:"person:"+Agent))==null,"A holder alias, proxy, group or wrong address impersonated the principal.");
        var wrongScope=Actor(scope:"survey_register");
        Check(wrongScope.Select(cut,new[]{option}).Intent==null &&
            TitleReviewDispatch.Propose(c.Input,wrongScope,intent,Case,Holder,2)==null,"A district office scope authorized personal dispatch.");
        var alternate=Actor(permission:"different-grant");
        Check(TitleReviewDispatch.Propose(c.Input,alternate,alternate.Select(cut,new[]{option}).Intent,Case,Holder,2)==null,
            "An unrelated permission substituted for the registered title binding.");
        var player=Actor(player:true,controlTarget:option.Id);
        var command=new PlayerDecisionCommand{ActorId=Owner,ControllerId="fixture",PermissionId="controlled/input",OpportunityId=option.Id};
        var playerChoice=player.Select(cut,new[]{option},command).Intent;
        Check(player.Select(cut,new[]{option}).Intent==null && playerChoice!=null &&
            TitleReviewDispatch.Propose(c.Input,player,playerChoice,Case,Holder,2)==null &&
            TitleReviewDispatch.Propose(c.Input,player,playerChoice,Case,Holder,2,command)!=null,
            "The controller's scoped command and the holder's own filing right are independent.");
        var jurisdiction=c.Input.Jurisdictions[Region];
        c.Input.Jurisdictions.Remove(Region);
        Check(Propose(intent)==null,"No competent destination for this holding.");
        c.Input.Jurisdictions.Add(Region,jurisdiction);
        var principal=c.OwnerProof;
        var proofs=c.Input.PreviousFacts["title_filing_authority"];
        proofs.Remove(principal);
        Check(Offer(owner)==null && Propose(intent)==null,"A chosen proposal created its missing registry source.");
        proofs.Add(principal);
        c.Input.PreviousFacts["world_cut"][0].Basis="another-branch";
        Check(Propose(intent)==null,"The signed choice crossed to a different committed branch.");
        c.Input.PreviousFacts["world_cut"][0].Basis=cut.CommitId;
        principal.Numbers["revoked_month"]=2;
        Check(Propose(intent)==null,"Revocation before dispatch was ignored.");
        principal.Numbers["revoked_month"]=0;

        // The local adapter never enqueues its result. Present the same envelope to the
        // real public-works entry first as pending, then with controlled actual delivery.
        c.Mail.Values=mail.Values;c.Mail.Source=mail.Sender;c.Mail.Recipient=mail.Recipient;
        c.Mail.Status="pending";c.Mail.ReceivedMonth=0;c.Input.Known.Add(c.Mail.Id,c.Mail);
        c.Refresh(3);Check(!c.Run(3).State.Rows.ContainsKey("case/"+Case),"An outgoing proposal became a docket entry.");
        c.Mail.Status="received";c.Mail.ReceivedMonth=3;c.Refresh(4);
        var filed=c.Run(4);
        Check(c.Row.S("stage")=="filed" && c.Row.S("petition_id")==c.Mail.Id && filed.OfficeHoursUsed[Region]==0,
            "The received request lost the original docket or prematurely consumed a hearing.");
        c.Refresh(5);principal.Numbers["revoked_month"]=5;
        Check(c.Run(5).OfficeHoursUsed[Region]==0 && c.Row.S("stage")=="filed","Revocation after posting was ignored at the funded hearing.");
        Console.WriteLine($"PASS {checks} title-dispatch checks; ordinary districts={opening.Regions.Count}, ordinary tested person address rejected; controlled signed proposal, delivery and hearing checked separately");
    }
}
