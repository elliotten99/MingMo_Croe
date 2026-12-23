using System;
using System.Collections.Generic;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string Diet = DietClock.Prefix, Serving = DietClock.Meal;
        private static readonly string[] DietTotals = {"fresh_eaten","salted_eaten","fish_eaten",
            "livestock_eaten","food_eaten","salt_used","fish_lost","livestock_lost","workers","worked_seconds"};

        private void OpenDiet(DomainState frame)
        {
            foreach (string id in opening.Regions.Keys)
            {
                var a = state.Accounts[id];
                var row = frame.Row(Diet+id);
                DietClock.Land(row,DietClock.Fresh,0,Units(a.SectorStock,"fish"));
                CountDietStock(row,a);
            }
        }

        private long PrepareDietMeal(Account a,RationPosting meal,int day,long need,long grain)
        {
            // A keeper who elected to stretch staple stores can use already
            // cured food first. No claim on unprocessed fish or future work.
            bool stretch=HouseholdDeliberation && HouseholdCeiling(a.Id,day)>0;
            return DietClock.Serve(state.Domains[DayFrame].Rows[Diet+a.Id],day,need,
                stretch ? 0 : grain,meal.Quantities);
        }

        private static void TakeSector(Account a,string kind,long quantity)
        {
            if (quantity == 0) return;
            long stock = Units(a.SectorStock,kind);
            if (stock < quantity || quantity < 0) throw new InvalidOperationException("Missing food or salt");
            a.SectorStock[kind] = stock-quantity;
        }

        // Same physical equivalence as PostSectors. Only the portion
        // actually served is converted, directly into today's consumption.
        private static void ApplyDietMeal(Account a,RationPosting meal)
        {
            var q = meal.Quantities;
            if (!q.TryGetValue(Serving+"fresh",out long fresh)) return;
            long fish = checked(fresh+q[Serving+"salted"]), meat = q[Serving+"meat"];
            TakeSector(a,"fish",fish);
            TakeSector(a,"livestock",meat);
            a.Produced = checked(a.Produced+fish+meat);
            a.IndustryFoodProduced = checked(a.IndustryFoodProduced+fish+meat);
        }

        private static long DescribeDietMeal(Account a,Fact receipt)
        {
            receipt.Numbers["fresh_fish"] = a.N(Serving+"fresh");
            receipt.Numbers["salted_fish"] = a.N(Serving+"salted");
            receipt.Numbers["meat"] = a.N(Serving+"meat");
            return checked(receipt.N("fresh_fish")+receipt.N("salted_fish")+receipt.N("meat"));
        }

        private void PlanDietDay(int day,WorldState closed,DomainState plan,SortedDictionary<string,RationPosting> meals)
        {
            int life = DietClock.Life(opening,day);
            foreach (var site in opening.Regions)
            {
                string id = site.Key;
                var old = closed.Domains[DayFrame].Rows[Diet+id];
                var a = closed.Accounts[id];
                var local = plan.Rows["local/"+id];
                var row = DietClock.AfterMeal(old,meals[id].Quantities);
                plan.Rows.Add(Diet+id,row);
                var n = row.Numbers;
                n["day"] = day;
                n["life"] = life;
                foreach (string k in new[]{"fish","livestock","salt"}) n["opening_"+k] = Units(a.SectorStock,k);
                long room = HouseholdShifts.Left(local);
                var j = closed.Jurisdictions[id];
                row.Text["authority"] = j.Controller;
                n["controller_since"] = j.ControllerSince;
                bool allowed = site.Value.N("sector_enabled") != 0 &&
                    closed.Domains["polities"].Rows.TryGetValue("cabinet/"+j.Controller,out var office) &&
                    office.N("active") > 0;
                // Existing household food remains edible through a change
                // of control. New communal processing needs local authority.
                long live = n["opening_livestock"]-old.N("meat");
                // A completed shift first feeds the following meal. Use
                // today's home roster and carry, without predicting returns,
                // departures, purchases or the outcome of today's work.
                long present = a.People - closed.Domains[DayFrame].Rows["local/"+id].N("crew_away");
                n["next_roster"] = present;
                n["next_need"] = HouseholdPortions(site.Value,present,meals[id].Quantities[Remainder],out _);
                n["kept_food"] = DietClock.KeptOvernight(row,day,life);
                n["next_stock"] = checked(local.N("grain_after_ration")+local.N("relief_after_ration")+
                    local.N("garden_after_ration")+n["kept_food"]);
                bool dress = live > 1 && n["next_stock"] < n["next_need"];
                bool cure = n["opening_salt"] > 0 && DietClock.Quantity(row,DietClock.Fresh) > 0;
                n["reserve"] = Math.Min(1,live);
                n["dress_workers"] = allowed && dress && room > 0 ? 1 : 0;
                n["cure_workers"] = allowed && cure && room > n["dress_workers"] ? 1 : 0;
                local.Numbers["diet_workers"] = n["workers"] = n["dress_workers"]+n["cure_workers"];
                row.Text["status"] = !allowed ? "no_authority" : !dress && !cure ? "no_task" :
                    n["workers"] == 0 ? "no_crew" : "assigned";
                // Only the private result uses final exposure. Neither the
                // roster nor today's meal depends on the pending outcome.
                long available = WorkLength-local.N("weather_industry_lost");
                foreach (string task in new[]{"dress","cure"})
                    if (n[task+"_workers"]>0) DietClock.Work(row,old,day,task,available,WorkLength);
                n["stopped_seconds"] = n["workers"]*(WorkLength-available);
                n["worked_seconds"] = row.N("dress_worked")+row.N("cure_worked");
                DietClock.Expire(row,day,life);
                foreach (string k in DietTotals)
                    n["month_"+k] = checked((day%30==1?0:old.N("month_"+k))+row.N(k));
            }
        }

        private void ScheduleDietDay(int day,DomainState plan,Action<int,int,string,Action> at)
        {
            at(WorkClose,4,"diet/prepare",() =>
            {
                foreach (string id in opening.Regions.Keys)
                {
                    var row = plan.Rows[Diet+id];
                    if (row.N("stopped_seconds") != row.N("workers")*IndustryLost(id,day,WorkClose))
                        throw new InvalidOperationException("Kitchen shift disagrees with elapsed weather");
                    TakeSector(state.Accounts[id],"salt",row.N("salt_used"));
                }
            });
            at(SecondsPerDay,4,"diet/discard",() =>
            {
                foreach (string id in opening.Regions.Keys)
                {
                    var row = plan.Rows[Diet+id];
                    TakeSector(state.Accounts[id],"fish",row.N("fish_lost"));
                    TakeSector(state.Accounts[id],"livestock",row.N("livestock_lost"));
                }
            });
        }

        private static void CountDietStock(Record row,Account a)
        {
            var n = row.Numbers;
            n["fresh"] = DietClock.Quantity(row,DietClock.Fresh);
            n["salted"] = DietClock.Quantity(row,DietClock.Salted);
            n["meat"] = DietClock.Quantity(row,DietClock.Meat);
            n["live"] = Units(a.SectorStock,"livestock")-n["meat"];
            foreach (string k in new[]{"fish","livestock","salt"}) n["closing_"+k] = Units(a.SectorStock,k);
        }

        private void CloseDietDay(int day,DomainState frame)
        {
            var meals = day%30==0 ? new List<Fact>(opening.Regions.Count) : null;
            foreach (string id in opening.Regions.Keys)
            {
                var row = frame.Rows[Diet+id];
                if (day%30==0)
                {
                    var work = state.Batches[state.Month].Industry[id];
                    if (work.FoodDelivered != 0) throw new InvalidOperationException("Double food conversion");
                    foreach (string k in new[]{"fish","livestock","salt"})
                        row.Numbers["landed_"+k] = Units(work.SectorProduced,k);
                    DietClock.Land(row,DietClock.Fresh,day,row.N("landed_fish"));
                    row.Refs.Add(state.Batches[state.Month].Id);
                    // Already eaten at noon. Archive only the reconciliation
                    // between physical stocks and reported meal equivalents.
                    var f = new Fact { Topic="non_grain_meals", Subject=id, Basis=state.Batches[state.Month].Id };
                    foreach (string k in DietTotals) f.Numbers.Add(k,row.N("month_"+k));
                    meals.Add(f);
                }
                CountDietStock(row,state.Accounts[id]);
            }
            ValidateDiet(frame);
            if (meals != null) state.Batches[state.Month].Facts.Add("diet",meals);
        }
    }
}
