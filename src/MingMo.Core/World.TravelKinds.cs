using System;
using System.Collections.Generic;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // Only completed movement in (before, elapsed] is visible locally.
        // Distinct stops in the same region all count. Sea points do not.
        private void RecordVisits(DomainState frame,IReadOnlyList<string> route,long before,long elapsed,
            string kind,long units)
        {
            if(units<=0 || before>=elapsed)return;
            long begin=0;
            foreach(string edge in route)
            {
                if(begin>=elapsed)break;
                var path=atlas.Routes[edge];
                long end=begin+CloseAt(path.Days);
                if(before<end)
                {
                    var steps=path.Steps;
                    if(before<=begin)Add(frame.Row("visit/"+steps[0].Start),kind,units);
                    long at=begin;
                    for(int i=0;i+1<steps.Length;i++)
                    {
                        at+=steps[i].Seconds;
                        if(at>elapsed)break;
                        string site=steps[i].End;
                        if(before<at && atlas.Sites[site].S("role")!="sea")
                            Add(frame.Row("visit/"+site),kind,units);
                    }
                    // The last point requires terminal handling as well as movement.
                    if(end<=elapsed)Add(frame.Row("visit/"+steps[steps.Length-1].End),kind,units);
                }
                begin=end;
            }
        }

        // Only yesterday's active manifests travelled. Today's dispatches
        // and the price held against an outbound lot are not moving cargo.
        private void RecordFreightVisits(WorldState closed,DomainState frame)
        {
            foreach(var entry in WithPrefix(closed.Domains[DayFrame],FreightLine))
            {
                var old=entry.Value;
                if(old.N("arrived_day")!=0)continue;
                var row=frame.Rows[entry.Key];
                long before=old.N("elapsed_seconds"),elapsed=row.N("elapsed_seconds");
                if(before>=elapsed)continue;
                var pool=closed.FlowPools[old.Refs[0]];
                var route=pool.Route;
                if(pool.Kind=="migration")
                {
                    RecordVisits(frame,route,before,elapsed,"people",pool.People);
                    long left=row.N("passage_stock")+row.N("passage_private_stock");
                    RecordVisits(frame,route,before,elapsed,"food",left);
                    // The portions eaten today reached only the stops at or
                    // before the meal. Waiting time doesn't advance a crossing.
                    long used=row.N("passage_used")+row.N("passage_private_used");
                    long meal=row.N("passage_meal_at")-CloseAt(row.N("sent_day"))-row.N("passage_stopped_at_meal");
                    RecordVisits(frame,route,before,Math.Min(elapsed,meal),"food",used);
                }
                else if(pool.Kind=="service_access")
                {
                    // Load measures funded supplies, not people. Retained
                    // workers are already at the destination on renewal.
                    var duty=frame.Rows[DutyLine+pool.Basis];
                    RecordVisits(frame,route,before,elapsed,"people",duty.N("enrolled")-duty.N("retained_from_prior"));
                }
                else
                {
                    string kind=pool.Grain>0?"food":pool.Fiber>0 || RepairDelivery(pool.Kind)?"goods":"money";
                    RecordVisits(frame,route,before,elapsed,kind,pool.Load);
                }
            }
        }
    }
}
