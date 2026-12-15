using System;
using System.IO;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private void ValidateDiet(DomainState frame)
        {
            foreach (string id in opening.Regions.Keys)
            {
                var row = frame.Rows[Diet+id];
                var local = frame.Rows["local/"+id];
                var a = state.Accounts[id];
                var stock = a.SectorStock;
                DietClock.CheckLots(row,state.Day);
                if (row.N("day") != state.Day || row.N("fresh") != DietClock.Quantity(row,DietClock.Fresh) ||
                    row.N("salted") != DietClock.Quantity(row,DietClock.Salted) ||
                    row.N("meat") != DietClock.Quantity(row,DietClock.Meat) || row.N("live") < row.N("reserve") ||
                    row.N("fresh")+row.N("salted") != Units(stock,"fish") ||
                    row.N("live")+row.N("meat") != Units(stock,"livestock"))
                    throw new InvalidDataException("Mismatched kitchen inventory for "+id);
                if (state.Day==0) continue;
                foreach (string k in new[]{"fish","livestock","salt"})
                    if (row.N("closing_"+k) != Units(stock,k) || row.N("closing_"+k) != checked(row.N("opening_"+k)
                        +row.N("landed_"+k)-row.N(k+"_eaten")-row.N(k+"_lost")-row.N(k+"_used")))
                        throw new InvalidDataException("Unreconciled food stock "+k+" at "+id);
                HouseholdShifts.Left(local);
                long workers = local.N("diet_workers");
                if (workers != row.N("workers") || workers != row.N("cure_workers")+row.N("dress_workers") ||
                    row.N("worked_seconds")+row.N("stopped_seconds") > WorkLength*workers ||
                    row.N("food_eaten") > local.N("eaten") || row.N("food_eaten") !=
                    a.N(Serving+"fresh")+a.N(Serving+"salted")+a.N(Serving+"meat"))
                    throw new InvalidDataException("Invalid household work or meal in "+id);
            }
        }

        private void ReadDietTime(DomainState view)
        {
            foreach (string id in opening.Regions.Keys)
            {
                string key = Diet+id;
                var prior = LatestClose.Domains[DayFrame].Rows[key];
                if (OpenDayPhase==0)
                {
                    var last = EnvironmentRules.CloneRecord(prior);
                    DietClock.DescribeLots(last,last,Day);
                    view.Rows.Add(key,last);
                    continue;
                }
                var actual = state.Accounts[id];
                var result = view.Row(key);
                var n = result.Numbers;
                n["day"] = OpenDayPhase;
                foreach (string k in new[]{"fish","salt","livestock"}) n[k] = Units(actual.SectorStock,k);
                var planned = reservedDay.Rows[key];
                if (secondInDay>=HouseholdMeal)
                    foreach (string k in new[]{"fresh_eaten","salted_eaten","fish_eaten","livestock_eaten","food_eaten"})
                        n[k] = planned.N(k);
                if (secondInDay>=WorkClose)
                {
                    n["salt_used"] = planned.N("salt_used");
                    n["dressed"] = planned.N("dressed");
                }
                n["fresh"] = prior.N("fresh")-result.N("fresh_eaten")-result.N("salt_used");
                n["salted"] = prior.N("salted")-result.N("salted_eaten")+result.N("salt_used");
                n["meat"] = prior.N("meat")-result.N("livestock_eaten")+result.N("dressed");
                n["live"] = n["livestock"]-n["meat"];
                DietClock.DescribeLots(prior,result,OpenDayPhase);
                if (secondInDay<Morning) continue;
                long stop = IndustryLost(id,OpenDayPhase,secondInDay);
                long available = ProductiveSeconds(secondInDay)-stop;
                n["workers"] = planned.N("workers");
                n["stopped_seconds"] = stop*n["workers"];
                result.Text["status"] = planned.S("status");
                foreach (string task in new[]{"dress","cure"})
                {
                    if (planned.N(task+"_workers")==0) continue;
                    long start = planned.N(task+"_opening");
                    long elapsed = Math.Min(WorkLength-start,available);
                    n[task+"_opening"] = start;
                    n[task+"_worked"] = elapsed;
                    n[task+"_remaining"] = WorkLength-start-elapsed;
                    result.Text[task+"_state"] = secondInDay>=WorkClose ?
                        (start+elapsed==WorkLength ? "completed" : "incomplete") :
                        start+elapsed==WorkLength ? "awaiting_check" :
                        secondInDay>=Noon && secondInDay<Afternoon ? "recess" :
                        exposure.Stopped(id,ElapsedSeconds,true) ? "stopped" : "working";
                    Add(result,"worked_seconds",elapsed);
                }
            }
        }
    }
}
