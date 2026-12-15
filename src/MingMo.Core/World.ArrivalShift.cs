using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.People.Decisions;
using MingMo.Core.People.Livelihood;
using MingMo.Core.People.LocalContact;
using MingMo.Core.People.Nature;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string ArrivalShiftSlice="arrival_shift_slice";

        // The host's report cannot confer standing, knowledge or consent. Read
        // the identified holder's delivered offer before consulting a schedule.
        private static (ArrivalQualificationEvidence Evidence,PersonActionIntent Intent,string Reason,long ApplicationLimit)
            ReadArrivalWork(WorldState closed,string ticket,string batchId,Observation offer,DecisionReadPoint cut)
        {
            string business=offer?.Values.S("business_key")??"";
            string qualification=offer?.Values.S("required_qualification")??"";
            var terms=ArrivalWorkContact.Read(closed,ticket,business,qualification);
            var shift=terms.Offer==null || terms.Offer.Notice.Id!=offer?.Id ? null :
                ReadArrivalShift(closed,ticket,terms.Offer,cut);
            var evidence=ArrivalQualificationEvidence.Read(closed,ticket,closed.Day,batchId,
                offer==null?"qualified":qualification,business,shift);
            if(terms.Offer==null)return (evidence,null,terms.Reason,0);
            if(shift==null)return (evidence,null,"no_bound_shift",0);
            if(evidence.CurrentShift==null)return (evidence,null,evidence.Reason,0);
            var result=ArrivalWorkDecision.Read(closed,ticket,business,qualification,evidence.CurrentShift,cut);
            return (evidence,result.Intent,result.Reason,result.ApplicationLimit);
        }

        // One evidenced, homogeneous subset of each original slice can be
        // placed on a shift. Two separate claims on a slice are not proof of
        // disjointness. All unlinked people retain their original labels.
        private static ResidentProjection ReadArrivalShift(WorldState closed,string ticket,
            AddressedWorkOffer offer,DecisionReadPoint cut)
        {
            var anchor=closed.Batches[closed.Month];
            var flow=closed.FlowPools[ticket];
            var notice=offer.Notice;
            int day=checked(closed.Day+1);
            if(cut.Day!=closed.Day || cut.Phase!=DecisionReadPhase.DayClosed ||
                notice.Values.N("work_day")!=day)return null;
            // ReadTerms already established uniqueness and the custody link.
            var standing=anchor.Facts.Values.SelectMany(rows=>rows).Single(f=>
                f.Topic==AddressedWorkOffer.StandingTopic && f.Subject==offer.Region &&
                f.S("ticket")==ticket && f.S("business_key")==offer.BusinessKey);
            string window=standing.S("shift_basis"), skill=standing.S("qualification_basis");
            if(string.IsNullOrWhiteSpace(window) || standing.N("shift_day")!=day ||
                standing.S("offer")!=offer.OfferId)return null;

            // Closing a month archives the old queue before committing
            // that day's new records. An archived plan is never current.
            if(!closed.Domains.TryGetValue("public",out var office))return null;
            var source=ResidentArrivalIntake.OnSettlement(closed.Batches[flow.SettledMonth],flow);
            var claims=office.Rows.Where(p=>p.Key.StartsWith(ArrivalShiftSlice+"/",StringComparison.Ordinal) &&
                p.Value.S("ticket")==ticket && p.Value.N("shift_day")==day)
                .ToLookup(p=>p.Value.S("source_slice"),StringComparer.Ordinal);
            var slices=new List<ResidentSlice>();
            bool bound=false;
            foreach(var original in source.Slices)
            {
                var entries=claims[original.Key].Take(2).ToArray();
                if(entries.Length!=1)
                {
                    slices.Add(original);
                    continue;
                }
                var (basis,row)=entries[0];
                long people=row.N("people");
                if(people<=0 || people>original.People ||
                    row.S("region")!=offer.Region || row.S("business_key")!=offer.BusinessKey ||
                    row.S("standing_basis")!=standing.Basis || row.S("qualification_basis")!=skill ||
                    row.S("shift_basis")!=window || row.S("shift_notice")!=notice.Id ||
                    row.S("shift_seen")!=offer.BusinessKey || row.S("shift_use")!=nameof(ShiftEvidence.Free) ||
                    row.S("shift_commit")!=cut.CommitId || row.S("shift_world")!=cut.WorldKey ||
                    !row.Refs.Contains(ticket) || !row.Refs.Contains(standing.Basis) || !row.Refs.Contains(skill) ||
                    !row.Refs.Contains(window) || !row.Refs.Contains(notice.Id) ||
                    !FreeArrivalHours(row,out long free))
                {
                    slices.Add(original);
                    continue;
                }
                var labels=original.Labels.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);
                labels["current_group"]=standing.S("arrival_group");
                labels["current_cutoff"]=anchor.Id;
                labels["current_qualification"]=standing.S("current_qualification");
                labels["qualification_basis"]=skill;
                labels["standing_basis"]=standing.Basis;
                labels["shift_basis"]=window;
                labels["shift_slice"]=basis;
                labels["shift_business"]=offer.BusinessKey;
                labels["shift_day"]=Number(day);
                labels["shift_hours"]=Number(free);
                labels["shift_held_hours"]=Number(row.N("shift_held_hours"));
                foreach(string field in new[]{"choice","shift_notice","shift_commit","shift_world","shift_seen","shift_use",
                    "work","pay_basis","task","task_eligibility"})
                    if(row.Text.TryGetValue(field,out var value))labels[field]=value;
                slices.Add(new ResidentSlice(people,labels));
                if(people<original.People)
                    slices.Add(new ResidentSlice(original.People-people,
                        original.Labels.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal)));
                bound=true;
            }
            // Keep the original denominator. ArrivalShiftCapacity discounts
            // anonymous exits once over the intersection, never per slice.
            return bound ? new ResidentProjection(source.Region,"",ticket,source.People,slices,source.Revision+1) : null;
        }

        // Per-person hours on this exact slice and day. An omitted charge
        // is unknown. Neither worker-months nor a regional residual can fill it.
        private static bool FreeArrivalHours(Record row,out long free)
        {
            free=row.N("work_hours",-1);
            if(free<=0 || free>24 || row.Numbers.ContainsKey("worker_months"))return false;
            foreach(string key in new[]{"care_hours","public_duty_hours","committed_hours","shift_held_hours"})
            {
                long occupied=row.N(key,-1);
                if(occupied<0 || occupied>free)return false;
                free-=occupied;
            }
            return free>0;
        }
    }
}
