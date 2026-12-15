using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core.People.Decisions
{
    // Domain projection of a reachable, authorized, current offer at the read cut.
    // Net value is after out-of-pocket costs, in the same units as the home option.
    public sealed class CareerOffer
    {
        public CommittedDecisionNotice Invitation { get; set; }
        public CommittedDecisionNotice Introduction { get; set; }
        public string Introducer { get; set; } = "";
        public string Place { get; set; } = "";
        public string Permit { get; set; } = "";
        public string Skill { get; set; } = "";
        public int Hours { get; set; }
        public int MinimumSkill { get; set; }
        public int MinimumExperienceHours { get; set; }
        public int NetValue { get; set; }
        public int UnsecuredValue { get; set; }
    }

    public sealed class CareerChoice
    {
        internal CareerChoice(DecisionResult result, PersonMemory[] history, string reason)
        {
            Decision=result;
            Reason=reason;
            History=Array.AsReadOnly(history);
            LastEmployer=history.LastOrDefault(m=>m.WorkedHours>0)?.TargetId??"";
        }

        public DecisionResult Decision { get; }
        public IReadOnlyList<PersonMemory> History { get; }
        public string LastEmployer { get; }
        public string Reason { get; }
    }

    public static partial class PersonContinuity
    {
        public const string JoinWorkshop="join_workshop";
        public const string WorkshopOffer="workshop_invitation";
        public const string Introduction="workshop_introduction";

        // The wider world still has to accept the request and post performance.
        // Past work counts only with an actual receipt in this actor's lineage.
        // No conversion between regional spinning periods and individual hours.
        public static CareerChoice ChooseCareer(CommittedDecisionContext observer,DecisionReadPoint termsAt,
            IEnumerable<PersonMemory> memories,IEnumerable<CareerOffer> offers,int homeValue)
        {
            if(observer==null || memories==null || offers==null)throw new ArgumentNullException();
            if(observer.ActorKind!=DecisionActorKind.Person || !observer.ReadAt.Same(termsAt) ||
               termsAt.Phase!=DecisionReadPhase.DayClosed || observer.DecisionDay!=termsAt.Day+1L ||
               homeValue<0)throw new ArgumentException("Expected a closed personal work decision.");
            var known=memories.Where(m=>m!=null && m.OwnerId==observer.ActorId &&
                    m.OwnerAddress==observer.Address && observer.HasCommit(m.Origin) &&
                    observer.HasCommit(m.KnownAt) && m.KnownAt.Version>=m.Origin.Version &&
                    m.KnownOnDay<=termsAt.Day && (m.WorkedHours>0 || m.EmployerDefault || m.Joined))
                .GroupBy(m=>m.FactId,StringComparer.Ordinal)
                .Where(g=>g.Select(m=>(m.IntentId,m.ObservedResult,m.OccurredDay,m.WorkedHours,
                        m.EmployerDefault,m.Joined)).Distinct().Count()==1)
                .Select(g=>g.OrderBy(m=>m.KnownOnDay).ThenBy(m=>m.ReceiptId,StringComparer.Ordinal).First())
                .GroupBy(m=>m.IntentId,StringComparer.Ordinal).Where(g=>g.Count()==1).Select(g=>g.Single())
                .OrderBy(m=>m.OccurredDay).ThenBy(m=>m.FactId,StringComparer.Ordinal).ToArray();
            var options=new List<DecisionOpportunity>();
            foreach(var offer in offers)
            {
                if(offer==null || !observer.Knows(offer.Invitation))continue;
                var n=offer.Invitation.Notice;
                bool join=n.Topic==WorkshopOffer;
                string skill=offer.Skill;
                if((!join && n.Topic!=WageWorkDecision.OfferTopic) || n.Response!="" ||
                   string.IsNullOrWhiteSpace(n.Source) || n.Source==observer.Address ||
                   string.IsNullOrWhiteSpace(n.SubjectId) || string.IsNullOrWhiteSpace(n.ReferenceId) ||
                   string.IsNullOrWhiteSpace(offer.Permit) || string.IsNullOrWhiteSpace(skill) ||
                   offer.Hours<=0 || offer.MinimumSkill<0 || offer.MinimumExperienceHours<0 ||
                   offer.UnsecuredValue<0 || offer.UnsecuredValue>Math.Max(0,offer.NetValue))continue;
                if(known.Where(m=>m.Skill==skill).Sum(m=>(long)m.WorkedHours)<offer.MinimumExperienceHours)continue;
                if(join && known.Any(m=>m.Joined && m.TargetId==n.Source))continue;
                DecisionNoticeRequirement sponsor=null;
                if(join || !string.IsNullOrEmpty(offer.Introducer))
                {
                    if(!observer.Knows(offer.Introduction))continue;
                    var s=offer.Introduction.Notice;
                    if(string.IsNullOrWhiteSpace(offer.Introducer) || s.Source!=offer.Introducer ||
                       s.Source==n.Source || s.Source==observer.Address || s.Topic!=Introduction ||
                       s.SubjectId!=n.SubjectId || s.ReferenceId!=n.Source || s.Response!="endorsed")continue;
                    sponsor=new DecisionNoticeRequirement(s.Id,s.Source,s.Topic,s.SubjectId,s.ReferenceId);
                }
                var latest=known.LastOrDefault(m=>m.TargetId==n.Source && !m.Joined);
                // A personally observed default discounts only the exposed part
                // of this offer, never all future employers or all occupations.
                int value=offer.NetValue-(latest?.EmployerDefault==true?offer.UnsecuredValue:0);
                string action=join?JoinWorkshop:WageWorkDecision.RequestAction;
                options.Add(new DecisionOpportunity {
                    Id=n.SubjectId,TargetId=n.Source,PlaceId=offer.Place,GoalId="household_livelihood",
                    BusinessKey=n.ReferenceId,Action=action,Approach=join?"introduced":"local_shift",
                    Capability=skill,WorkHours=offer.Hours,MinimumSkill=offer.MinimumSkill,
                    Cadence=DecisionCadence.Deliberation,Utility=value,
                    FromDay=observer.DecisionDay,ThroughDay=observer.DecisionDay,
                    PermissionScope=action,RequiredPermissionId=offer.Permit,RequiredNoticeId=n.Id,
                    NoticeSource=n.Source,NoticeTopic=n.Topic,NoticeSubjectId=n.SubjectId,
                    NoticeReferenceId=n.ReferenceId,AdditionalNotice=sponsor });
            }
            // Conflicting projections of the same terms cannot create two options.
            var chosen=observer.Select(termsAt,options.GroupBy(o=>o.Id,StringComparer.Ordinal)
                .Where(g=>g.Count()==1).Select(g=>g.Single()));
            var intent=chosen.Intent;
            if(intent==null)return new CareerChoice(chosen,known,chosen.Reason);
            if(chosen.Evaluations.Single(e=>e.OpportunityId==intent.OpportunityId).Score<=homeValue)
                return new CareerChoice(new DecisionResult(null,"retain_home_option",chosen.Evaluations),
                    known,"retain_home_option");
            string last=known.LastOrDefault(m=>m.WorkedHours>0)?.TargetId;
            return new CareerChoice(chosen,known,intent.Action==JoinWorkshop?"apply_to_workshop":
                last==null?"first_known_employer":last==intent.TargetId?"return_to_employer":"change_employer");
        }
    }
}
