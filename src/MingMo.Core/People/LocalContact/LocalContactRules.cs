using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core.People.LocalContact
{
    // This is a scheduler recommendation on committed evidence. Only World may
    // materialize a person, change coverage or settle an obligation.
    public static class LocalContactRules
    {
        private sealed class Location
        {
            internal Presence? Position;
            internal bool Here;
            internal int Since;
            internal string[] Sources=Array.Empty<string>();

            internal void Update(IEnumerable<ContactEvidence> stamps, ContactScope scope, int day)
            {
                var applicable = stamps.Where(e => e.Type==ContactEvidence.Kind.Position &&
                    (e.Region==scope.Region && e.Place==scope.Place || e.Position!=Presence.Away)).ToList();
                if(applicable.Count==0)return;
                var first = Classify(applicable[0],scope);
                bool consistent = applicable.All(e=>Classify(e,scope)==first);
                Presence? position=consistent?first.Position:null;
                bool here=consistent && first.Here;
                if(Position!=position || Here!=here)Since=day;
                Position=position;Here=here;
                Sources=applicable.Select(e=>e.Source).Distinct(StringComparer.Ordinal).OrderBy(x=>x,StringComparer.Ordinal).ToArray();
            }

            private static (Presence? Position, bool Here) Classify(ContactEvidence e,ContactScope scope)
            {
                if(e.Region==scope.Region && e.Place==scope.Place)return(e.Position,true);
                if(e.Position==Presence.Present)return(Presence.Away,false);
                if(e.Position==Presence.Travelling)return(Presence.Travelling,false);
                return(null,false);
            }
        }

        public static ContactDecision Evaluate(ContactScope scope,IEnumerable<ContactEvidence> evidence)
        {
            if(scope==null || evidence==null || string.IsNullOrWhiteSpace(scope.Region) ||
                scope.Day<0 || scope.LastConversionDay<0 || scope.LastConversionDay>scope.Day ||
                scope.MergeDelayDays<0 || !Enum.IsDefined(typeof(ContactLevel),scope.Level))
                throw new ArgumentException("Invalid contact scope, cutoff or cooling period.");
            bool named=scope.IndividualSubject, site=!string.IsNullOrWhiteSpace(scope.Place);
            if ((named && string.IsNullOrWhiteSpace(scope.Subject)) || (scope.Level>=ContactLevel.L2 && !named) ||
                (named && scope.Subject==scope.Observer))throw new ArgumentException("Invalid subject or observer.");

            var result=new ContactDecision{RequestedLevel=scope.Level,Activity=ContactActivity.Dormant};
            var used=new SortedSet<string>(StringComparer.Ordinal);
            var subject=new Location();var observer=new Location();
            bool regionContact=false, wake=false;
            var open=new Dictionary<string,ContactEvidence>(StringComparer.Ordinal);
            void AtLeast(ContactLevel level) { if(result.RequestedLevel<level)result.RequestedLevel=level; }

            var relevant=evidence.Where(e=>e!=null && e.Day<=scope.Day &&
                (e.Type!=ContactEvidence.Kind.AccountDebt || e.Day==scope.Day) && (e.Actor==scope.Subject ||
                e.Actor==scope.Observer || e.Other!=null && e.Other==scope.Subject ||
                e.Type==ContactEvidence.Kind.RegionArrival && e.Region==scope.Region));
            // A committed fact is immutable. Conflicting contents for one source
            // cannot be resolved by whichever copy happens to be enumerated last.
            var unique=relevant.GroupBy(e=>(e.Source,e.Type,e.Actor)).Select(group=>
            {
                var first=group.First();
                if(group.Any(e=>!first.SameRecord(e)))throw new ArgumentException("Conflicting contact source: "+group.Key);
                return first;
            });
            foreach(var day in unique.GroupBy(e=>e.Day).OrderBy(g=>g.Key))
            {
                if(site)
                {
                    subject.Update(day.Where(e=>e.Actor==scope.Subject),scope,day.Key);
                    observer.Update(day.Where(e=>e.Actor==scope.Observer),scope,day.Key);
                    if(observer.Here && observer.Position==Presence.Present && !scope.RegionActive)
                    {
                        regionContact=true;used.UnionWith(observer.Sources);
                    }
                }
                foreach(var e in day)
                {
                    switch(e.Type)
                    {
                        case ContactEvidence.Kind.RegionArrival:
                            if(e.Region==scope.Region && !scope.RegionActive){regionContact=true;used.Add(e.Source);}
                            break;
                        case ContactEvidence.Kind.Pending:
                        case ContactEvidence.Kind.AccountDebt:
                            if(e.Actor==scope.Subject && named==(e.Type==ContactEvidence.Kind.Pending))
                                open[e.Source]=e;
                            break;
                        case ContactEvidence.Kind.Notice:
                            if(!named && e.Actor==scope.Subject && day.Key==scope.Day){wake=true;used.Add(e.Source);}
                            break;
                        case ContactEvidence.Kind.KeyRole:
                            if(named && e.Actor==scope.Subject){AtLeast(ContactLevel.L4);used.Add(e.Source);}
                            break;
                        case ContactEvidence.Kind.Encounter:
                            if(!named || string.IsNullOrWhiteSpace(scope.Observer) ||
                                !(e.Actor==scope.Subject && e.Other==scope.Observer ||
                                  e.Other==scope.Subject && e.Actor==scope.Observer))break;
                            if(ContactEvidence.NeedsSharedSite(e.Interaction))
                            {
                                if(!site || e.Region!=scope.Region || e.Place!=scope.Place ||
                                    !observer.Here || observer.Position!=Presence.Present ||
                                    !subject.Here || subject.Position!=Presence.Present)break;
                                used.UnionWith(subject.Sources);used.UnionWith(observer.Sources);
                            }
                            AtLeast(e.Interaction==Interaction.SharedLifeOrResponsibility?ContactLevel.L4:ContactLevel.L3);
                            used.Add(e.Source);if(day.Key==scope.Day)wake=true;
                            break;
                    }
                }
                foreach(var closure in day.Where(e=>e.Type==ContactEvidence.Kind.Closed && e.Actor==scope.Subject && named))
                    if(open.Remove(closure.Other))used.Add(closure.Source);
            }
            bool blocked=open.Count!=0;
            foreach(var obligation in open.Values)
            {
                used.Add(obligation.Source);
                if(obligation.DueDay>=0 && obligation.DueDay<=scope.Day)result.WakeForDeadline=true;
            }

            result.RequestRegionActivation=regionContact && !scope.RegionActive;
            bool active=scope.RegionActive || regionContact;
            if(active)AtLeast(ContactLevel.L1);
            bool near=observer.Here && (observer.Position==Presence.Present || observer.Position==Presence.Near);
            result.PrewarmSite=site && (near || observer.Here && observer.Position==Presence.Travelling);
            if(result.PrewarmSite)used.UnionWith(observer.Sources);
            bool local=active && near && (!named || subject.Here && subject.Position==Presence.Present);
            if(local && named){AtLeast(ContactLevel.L2);used.UnionWith(subject.Sources);}
            result.Activity=local?ContactActivity.Nearby:
                wake || blocked || subject.Position==Presence.Travelling || result.RequestedLevel==ContactLevel.L3
                    ?ContactActivity.EventDriven:ContactActivity.Dormant;
            if(subject.Position==Presence.Travelling)used.UnionWith(subject.Sources);
            if(scope.Level==ContactLevel.L2 && result.RequestedLevel==ContactLevel.L2 && !blocked && !wake &&
                scope.MergeDependenciesChecked && scope.MergeDelayDays>0 && subject.Here && subject.Position==Presence.Present &&
                observer.Position==Presence.Away && scope.Day-Math.Max(scope.LastConversionDay,observer.Since)>=scope.MergeDelayDays)
            {
                result.MayRequestMergeAudit=true;used.UnionWith(subject.Sources);used.UnionWith(observer.Sources);
            }
            result.Sources=Array.AsReadOnly(used.ToArray());return result;
        }
    }
}
