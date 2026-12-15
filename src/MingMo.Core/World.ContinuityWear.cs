using System;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private bool wearEnabled;

        private void OpenWear(DomainState frame)
        {
            wearEnabled = WearClock.Enabled(options);
            if (wearEnabled && !rules.ContainsKey("nonfarm"))
                throw new ArgumentException("Household clothing requires actual textile issues.");
            if (!wearEnabled) return;
            foreach (string id in opening.Regions.Keys)
                frame.Rows.Add(WearClock.Prefix+id,WearClock.Open(state.Accounts[id].People));
        }

        // No individual title or baggage is inferred from net population.
        // The wraps stay with the regional household pool. Only the users
        // present at the opening of this day draw down its service.
        private void PlanWear(int day, WorldState closed, DomainState plan)
        {
            if (!wearEnabled) return;
            var prior = closed.Domains[DayFrame];
            int season = SeasonalWindow.At(opening,closed.Month+1).Season;
            var groups = WithPrefix(prior,WearClock.Lot).Where(p=>p.Value.N("remaining")>0)
                .OrderBy(p=>p.Value.N("issue_day")).ToLookup(p=>p.Value.S("region"),StringComparer.Ordinal);
            foreach (string id in opening.Regions.Keys)
            {
                string key = WearClock.Prefix+id;
                var book = WorldSave.Copy(prior.Rows[key]);
                plan.Rows.Add(key,book);
                var lots = groups[id].Select(p=>{
                    var lot = WorldSave.Copy(p.Value);
                    plan.Rows.Add(p.Key,lot);
                    return lot;
                }).ToArray();
                WearClock.Use(day,closed.Accounts[id].People,season,book,lots);
                plan.Rows["local/"+id].Numbers[WearClock.Need] = book.N("requested");
            }
        }

        // ObserveClothUse has already matched imported invoices to the actual
        // grade issued. They identify a subset of this lot, never extra cloth.
        private void IssueWear(int day, DomainState frame)
        {
            var batch = state.Batches[state.Month];
            var imported = TradeRows(frame,TradeUse).Where(r=>r.N("used_day")==day && r.S("used_for")=="home")
                .ToLookup(r=>(r.S("buyer"),r.S("grade")));
            foreach (string id in opening.Regions.Keys)
            {
                var book = frame.Rows[WearClock.Prefix+id];
                var physical = state.Domains["nonfarm"].Rows[id];
                foreach (string grade in new[]{"unknown","coarse","fine","named"})
                {
                    long units = physical.N("v5/home/"+grade);
                    var invoices = imported[(id,grade)];
                    if (units < invoices.LongCount())
                        throw new InvalidOperationException("Unmatched household invoice.");
                    if (units == 0) continue;
                    var lot = WearClock.Issue(id,grade,day,units,batch.Id);
                    foreach (var item in invoices)
                    {
                        if (item.S("use_basis") != batch.Id || item.N("accepted_day") >= day)
                            throw new InvalidOperationException("Premature household invoice.");
                        lot.Refs.Add(TradeUse+item.S("version"));
                    }
                    frame.Rows.Add(WearClock.Lot+id+"/"+Number(day)+"/"+grade,lot);
                    Add(book,"issued",units);
                }
                long issued = book.N("issued");
                if (issued != physical.N("household_cloth") ||
                    checked(issued+physical.N("cloth_provided")) != batch.Industry[id].ClothUsed ||
                    checked(issued+book.N("total_issued")) != physical.N("total_household_cloth"))
                    throw new InvalidOperationException("Household issue differs from the textile posting.");
            }
        }

        private void CloseWear(int day, DomainState frame)
        {
            if (!wearEnabled) return;
            if (day%ProductionClock.Period == 0) IssueWear(day,frame);
            var groups = WithPrefix(frame,WearClock.Lot).ToLookup(p=>p.Value.S("region"),p=>p.Value,StringComparer.Ordinal);
            foreach (string id in opening.Regions.Keys)
                WearClock.Close(opening,day,state.Accounts[id].People,frame.Rows[WearClock.Prefix+id],groups[id].ToArray());
        }

        private void ReadWearTime(DomainState view)
        {
            if (!wearEnabled) return;
            foreach (var pair in WithPrefix(LatestClose.Domains[DayFrame],WearClock.Prefix))
                view.Rows.Add(pair.Key,WorldSave.Copy(pair.Value));
            if (OpenDayPhase==0) return;
            // Service has duration even though the accounting debit is at close.
            // Only places held at dawn can serve a resident. A last single
            // warm-season credit covers exactly half a two-credit cold day.
            foreach (var id in opening.Regions.Keys)
            {
                var plan=reservedDay.Rows[WearClock.Prefix+id];
                var live=view.Row("clothing/"+id);
                Interval(live,CloseAt(Day),SecondsPerDay);
                long users=plan.N("users");
                long shortUse=checked(users*plan.N("rate")-plan.N("used"));
                if (shortUse<0 || shortUse>users)
                    throw new InvalidOperationException("Invalid clothing service interval");
                long served=checked((users-shortUse)*secondInDay +
                    shortUse*Math.Min(secondInDay,SecondsPerDay/2));
                live.Numbers["day"]=OpenDayPhase;
                live.Numbers["active_users"]=secondInDay<SecondsPerDay/2 ? users : users-shortUse;
                live.Numbers["served_person_seconds"]=served;
                live.Numbers["unserved_person_seconds"]=checked(plan.N("people")*secondInDay-served);
            }
        }
    }
}
