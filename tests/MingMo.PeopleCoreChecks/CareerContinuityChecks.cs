using MingMo.Core;
using MingMo.Core.People.Nature;
using MingMo.Core.People.Decisions;
using System.Reflection;

internal static class CareerContinuityChecks
{
    public static void Run()
    {
        int checks=0;
        void Check(bool condition,string reason)
        {
            checks++;
            if(!condition)throw new Exception(reason);
        }
        const string actor="weaver",one="person:master",two="person:second",guild="group:workshop";
        string[] firms={one,two,guild};
        DecisionReadPoint At(int day,string branch="closed")=>
            new DecisionReadPoint("career",branch+"/"+day,day,day,DecisionReadPhase.DayClosed);
        CommittedDecisionNotice Notice(int day,string id,string from,string topic,string subject,
            string reference,string answer="",int through=180)=>
            new CommittedDecisionNotice(At(day),new DecisionNotice {
                Id=id,Source=from,Recipient="person:"+actor,Topic=topic,SubjectId=subject,ReferenceId=reference,
                Response=answer,SentDay=day-1,ReceivedDay=day,ThroughDay=through,Status="received" });
        CommittedDecisionContext Reader(int day,IEnumerable<CommittedDecisionNotice> notices,
            bool care=false,int hours=6,string identity=actor,int diverge=0,bool authorized=true)
        {
            var person=new PersonDecisionContext{ActorId=identity,Address="person:"+identity,Day=day+1,
                Resolution="named",Skills=new Dictionary<string,int>{{"spin",2}},
                Health=new HealthDecisionInput{PerceivedWorkHours=hours,PerceivedStamina=1},
                Household=new HouseholdDecisionInput{ObligationId="care",HomeId="home",MustRemainHome=care,DutyThroughDay=130},
                Permissions=authorized?firms.Select(target=>new DecisionPermission{
                    ActorId=identity,TargetId=target,Id="permit/"+target,FromDay=1,ThroughDay=150,
                    Scope=target==guild?PersonContinuity.JoinWorkshop:WageWorkDecision.RequestAction
                }).ToArray():Array.Empty<DecisionPermission>()};
            return DecisionCutoff.Bind(person,At(day),At(day),
                Enumerable.Range(1,day-1).Select(d=>At(d,d==diverge?"other":"closed")),notices);
        }
        CareerOffer Offer(int day,string employer,int net,int required=0)
        {
            string id=employer+"/"+day;
            return new CareerOffer{
                Invitation=Notice(day,id+"/notice",employer,employer==guild?PersonContinuity.WorkshopOffer:
                    WageWorkDecision.OfferTopic,id,"order/"+id),
                Skill="spin",MinimumSkill=1,Hours=4,NetValue=net,MinimumExperienceHours=required,
                UnsecuredValue=net,Place="shop",Permit="permit/"+employer};
        }
        CareerChoice Choose(int day,CareerOffer[] terms,PersonMemory[] history,int home=0,bool care=false,
            int hours=6,int diverge=0,bool authorized=true,string identity=actor)
        {
            var notices=terms.SelectMany(t=>new[]{t.Invitation,t.Introduction}).Where(n=>n!=null);
            return PersonContinuity.ChooseCareer(Reader(day,notices,care,hours,identity,diverge,authorized),
                At(day),history,terms,home);
        }
        PersonMemory Result(PersonActionIntent accepted,int delivered,string answer,int hours,
            string accountable="",bool misdirect=false)
        {
            string fact="settled/"+accepted.Id;
            var proof=Notice(delivered,"receipt/"+fact,accepted.TargetId,"intent_outcome",fact,
                misdirect?"other":accepted.Id,answer);
            return Reader(delivered,new[]{proof}).AfterOutcome(accepted,new PersonOutcomeEvidence {
                FactId=fact,IntentId=accepted.Id,ActorId=actor,AuthorityAddress=accepted.TargetId,
                OccurredDay=accepted.CreatedDay,Result=answer=="default"?ObservedIntentResult.Failed:
                    hours==2?ObservedIntentResult.PartiallyFulfilled:ObservedIntentResult.Fulfilled,
                ActualWorkHours=hours,ResponsibleActorId=accountable
            },ExperienceInterpretation.Uncertain,90).Memory;
        }
        var blank=Array.Empty<PersonMemory>();
        var first=Choose(9,new[]{Offer(9,one,4)},blank);
        Check(first.Reason=="first_known_employer" && first.Decision.Intent.TargetId==one &&
            first.LastEmployer=="","Acceptance invented a past job");
        var worked=Result(first.Decision.Intent,13,"worked",4);
        Check(worked.WorkedHours==4 && worked.KnownOnDay==13 && worked.OccurredDay==10,"Real shift missing");
        var renew=Choose(29,new[]{Offer(29,one,4)},new[]{worked});
        Check(renew.Reason=="return_to_employer" && renew.LastEmployer==one,"Renewal lost provenance");
        var failed=Result(renew.Decision.Intent,41,"default",0,one);
        var pair=new[]{Offer(40,one,4),Offer(40,two,3,4)};
        Check(Choose(40,pair,new[]{failed,worked}).Decision.Intent.TargetId==one,
            "A future report changed an earlier bid");
        pair=new[]{Offer(59,one,4),Offer(59,two,3,4)};
        var known=new[]{worked,failed};
        var alternative=Choose(59,pair,known);
        Check(alternative.Reason=="change_employer" && alternative.Decision.Intent.TargetId==two &&
            alternative.LastEmployer==one,"A reported default did not change a feasible bid");
        Check(Choose(59,pair,new[]{worked}).Decision.Intent.TargetId==one,"Application switched without receipt");
        Check(Choose(59,pair,new[]{worked,Result(renew.Decision.Intent,41,"default",0,two)})
            .Decision.Intent.TargetId==one,"Third-party default punished employer");
        Check(Choose(59,pair,known,diverge:41).Decision.Intent.TargetId==one,"Memory crossed branches");
        Check(Choose(59,pair,known,care:true).Decision.Intent==null,"Care obligation ignored");
        Check(Choose(59,pair,known,hours:3).Decision.Intent==null,"Lack of available hours ignored");
        Check(Choose(59,pair,known,home:3).Reason=="retain_home_option","Lost viable home alternative");
        Check(Choose(59,pair,known,authorized:false).Decision.Intent==null,"No permit");
        Check(Choose(59,pair,known,identity:"other").History.Count==0,"Experience transferred between people");
        Check(Choose(59,pair.Reverse().ToArray(),new[]{failed,worked,worked}).Decision.Intent.Id==
            alternative.Decision.Intent.Id,"Order or repetition changed employer");
        var partial=Result(first.Decision.Intent,13,"worked",2);
        Check(partial.WorkedHours==2 && Choose(59,pair,new[]{partial,partial,failed}).Decision.Intent==null,
            "Partial shift credited twice");
        Check(Result(first.Decision.Intent,13,"worked",6).WorkedHours==0,"Unplanned hours credited");
        Check(Result(first.Decision.Intent,13,"worked",4,misdirect:true).WorkedHours==0,
            "Wrong settlement receipt");
        var second=Result(alternative.Decision.Intent,61,"worked",4);
        var history=new[]{second,failed,worked};
        var workshop=Offer(95,guild,7,8);
        workshop.Introducer="person:neighbour";
        var choices=new[]{Offer(95,two,3),workshop};
        Check(Choose(95,choices,history).Decision.Intent.TargetId==two,"Joined without introduction");
        workshop.Introduction=Notice(95,"introduction",workshop.Introducer,PersonContinuity.Introduction,
            workshop.Invitation.Notice.SubjectId,guild,"endorsed");
        var apply=Choose(95,choices,history);
        Check(apply.Reason=="apply_to_workshop" && apply.Decision.Intent.BasisIds.Contains("introduction") &&
            apply.History.All(m=>!m.Joined) && apply.LastEmployer==two,"Application created membership");
        Check(Choose(95,choices,new[]{failed,worked}).Decision.Intent.TargetId==two,
            "Introduction substituted for experience");
        workshop.Introduction.Notice.ThroughDay=95;
        Check(Choose(95,choices,history).Decision.Intent.TargetId==two,"Expired sponsor");
        workshop.Introduction.Notice.ThroughDay=180;
        workshop.Introduction.Notice.Status="withheld";
        Check(Choose(95,choices,history).Decision.Intent.TargetId==two,"Withheld introduction");
        var joined=Result(apply.Decision.Intent,100,"joined",0);
        var ledger=Choose(115,Array.Empty<CareerOffer>(),history.Append(joined).Append(joined).ToArray());
        Check(ledger.History.Count(m=>m.Joined)==1 && ledger.History.Sum(m=>m.WorkedHours)==8 &&
            ledger.LastEmployer==two,"Missing admission or duplicated work");

        var state=new WorldState{Day=22};
        var office=state.Domains["public"]=new DomainState();
        var n=new Observation{Id="offer",Status="received",Values=new Record {Numbers={["work_day"]=30,["unit_wage"]=1}}};
        var review=typeof(EmploymentEntry).GetMethod("ReviewTrial",BindingFlags.Static|BindingFlags.NonPublic);
        Record Trial()
        {
            var row=new Record{Text={["ticket"]="case",["choice"]="trial"},Numbers={["day"]=30,["people"]=1}};
            review.Invoke(null,new object[]{state,n,row,1L});
            return row;
        }
        Check(Trial().S("choice")=="trial","Available group refused");
        string key="arrival_shift_slice/travel";
        var travel=office.Rows[key]=new Record {Text={["ticket"]="case"},Numbers={["shift_day"]=30,["travel_hours"]=2}};
        Check(Trial().S("choice")=="refused" && Trial().S("reason")=="in_transit" && Trial().Refs.Contains(key),
            "Travel occupation still generated an application");
        travel.Numbers["shift_day"]=31;
        Check(Trial().S("choice")=="trial","Unrelated shift blocked application");
        travel.Numbers["shift_day"]=30;
        travel.Text["ticket"]="other";
        Check(Trial().S("choice")=="trial","Unrelated ticket blocked application");
        Console.WriteLine($"PASS employment-career checks={checks} actual_hours=8 jobs=2 defaults=1 membership=1");
    }
}
