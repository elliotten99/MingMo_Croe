using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private ReviewCalendar reviews;

        private long StapleRequirement(string region,long residents,long days)
        {
            var r=opening.Regions[region];
            if(residents<=0 || r.People<=0 || r.NeedPerMonth<=0)return 0;
            var units=(BigInteger)r.NeedPerMonth*residents*days;
            var divisor=(BigInteger)30*r.People;
            return checked((long)((units+divisor-1)/divisor));
        }

        // A forecast has no reservation, claim, mail or publication rights.
        // A closed observation may replace it, never the other way round.
        private void ForecastReview(WorldState closed,string region,DomainState plan)
        {
            var window=reviews.Local(closed.Day);
            var prior=closed.Domains[DayFrame];
            string key="forecast/"+region;
            if(closed.Day!=window.Last && prior.Rows.TryGetValue(key,out var earlier))
            {
                plan.Rows[key]=earlier;
                return;
            }
            var account=closed.Accounts[region];
            var after=reviews.Local(window.Next);
            var proposal=plan.Row(key);
            long draw=StapleRequirement(region,account.People,window.Next-closed.Day);
            long reserve=StapleRequirement(region,account.People,after.Next-window.Next);
            proposal.Numbers["cut"]=closed.Day;
            proposal.Numbers["until"]=window.Next;
            proposal.Numbers["after_meals"]=Math.Max(0,account.Grain-draw);
            proposal.Numbers["reserve"]=reserve;
            proposal.Numbers["people"]=account.People;
            proposal.Text["controller"]=closed.Jurisdictions[region].Controller;
            proposal.Text["proposal"]=account.Grain<draw?"seek_food":
                account.Grain-draw<reserve?"retain":"routine";
        }

        private void CloseReviews(int day,WorldState closed,DomainState frame)
        {
            var prior=closed.Domains[DayFrame];
            var local=reviews.Local(day);
            var general=reviews.General(day);
            var clock=frame.Rows["clock"];
            clock.Numbers["business_month"]=state.Month;
            clock.Numbers["local_reviews"]=local.Number;
            clock.Numbers["general_reviews"]=general.Number;
            clock.Text["review_basis"]=reviews.Basis(day-1);
            foreach(string id in opening.Regions.Keys)
            {
                var row=frame.Rows["local/"+id];
                string key="review/"+id;
                if(local.Last!=day)
                {
                    if(prior.Rows.TryGetValue(key,out var previous))frame.Rows[key]=previous;
                    continue;
                }
                var forecast=frame.Rows["forecast/"+id];
                if(forecast.N("until")!=day || forecast.N("cut")>=day)
                    throw new InvalidOperationException("Stale or forward-dated forecast");
                var a=state.Accounts[id];
                long goal=StapleRequirement(id,a.People,local.Next-day);
                bool shortage=row.N("window_gap")>0 && a.Grain<goal;
                string response=shortage?"seek_food":a.Grain<goal?"retain":"routine";
                string controller=state.Jurisdictions[id].Controller;
                var decision=frame.Row(key);
                decision.Numbers["before"]=forecast.N("cut");
                decision.Numbers["decided"]=day;
                decision.Numbers["starts"]=(long)day+1;
                decision.Numbers["through"]=local.Next;
                decision.Numbers["basis_stock"]=a.Grain;
                decision.Numbers["shortfall"]=row.N("window_gap");
                decision.Numbers["meals_required"]=row.N("window_need");
                decision.Numbers["water_deficit"]=row.N("window_dry");
                decision.Numbers["care_gap_days"]=row.N("window_care");
                decision.Numbers["public_work"]=row.N("window_public");
                decision.Numbers["staple_goal"]=goal;
                decision.Text["controller"]=controller;
                decision.Text["response"]=response;
                decision.Text["verdict"]=forecast.S("controller")!=controller?"replace_authority":
                    forecast.S("proposal")!=response || forecast.N("people")!=a.People ||
                    forecast.N("after_meals")!=a.Grain || forecast.N("reserve")!=goal?"revise":"accept";
                row.Numbers["review_day"]=day;
                row.Numbers["reserve"]=Math.Min(a.Grain,goal);
                row.Numbers["review_requirement"]=goal;
                row.Text["response"]=response;
                if(general.Last==day)row.Numbers["general_day"]=day;
            }
            if(general.Last==day)ReviewCabinets(day,closed,frame);
            else foreach(var p in WithPrefix(prior,"agenda/"))frame.Rows[p.Key]=p.Value;
        }

        // A cabinet ranks requests from reports already on its own desk. A
        // coincident operating close still uses the preceding agenda. No new
        // relief is issued on the review cut and no future funds are promised.
        private void ReviewCabinets(int day,WorldState closed,DomainState frame)
        {
            foreach(string pid in opening.Polities.Keys)
            {
                string address="polity:"+pid;
                var row=frame.Row("agenda/"+pid);
                row.Text["recipient"]=address;
                row.Numbers["day"]=day;
                row.Numbers["input_through"]=closed.Day;
                long need=0;
                foreach(var o in closed.Known.Values.Where(o=>o.Recipient==address && o.Topic=="regional_return" &&
                    o.Status=="received" && o.Values.N("post_readable_day")<=day && o.Values.N("post_received_day")<day &&
                    o.SourceMonth<=closed.Month && closed.Month-o.SourceMonth<=3 && PostCurrent(o,day))
                    .OrderBy(o=>o.Id,StringComparer.Ordinal))
                {
                    if(o.Source!="region:"+o.Values.S("region") || !opening.Regions.ContainsKey(o.Values.S("region")))continue;
                    row.Refs.Add(o.Id);
                    need=checked(need+Math.Max(0,o.Values.N("food_need")));
                }
                row.Numbers["reports"]=row.Refs.Count;
                row.Numbers["reported_need"]=need;
            }
        }

        private void ProjectCivilAgenda(MonthInput input,string domain)
        {
            if(!UsesWorldDay || domain!="polities")return;
            var prior=state.Domains[DayFrame];
            input.CivilAgenda=new Dictionary<string,Record>(StringComparer.Ordinal);
            var authorized=input.Known.Values.Where(o=>o.Topic=="regional_return" && o.Status=="received")
                .Select(o=>o.Id).ToHashSet(StringComparer.Ordinal);
            foreach(var p in WithPrefix(prior,"agenda/"))
            {
                var r=p.Value;
                var entry=new Record();
                entry.Numbers["day"]=r.N("day");
                entry.Refs.AddRange(r.Refs.Where(authorized.Contains));
                input.CivilAgenda.Add(r.S("recipient"),entry);
            }
        }

        private void ValidateReviews(DomainState frame)
        {
            var area=reviews.Local(state.Day);
            var central=reviews.General(state.Day);
            var clock=frame.Rows["clock"];
            if(clock.N("local_reviews")!=area.Number || clock.N("general_reviews")!=central.Number ||
                clock.N("business_month")!=state.Month)throw new InvalidDataException("Invalid review timing");
            foreach(string id in opening.Regions.Keys)
            {
                if(!frame.Rows.TryGetValue("local/"+id,out var r) || r.N("review_day")!=area.Last ||
                    r.N("general_day")!=central.Last || (area.Last!=0 &&
                    (!frame.Rows.TryGetValue("review/"+id,out var decision) ||
                    decision.N("decided")!=area.Last || decision.N("through")!=area.Next ||
                    decision.N("starts")!=area.Last+1 || decision.N("staple_goal")!=r.N("review_requirement"))))
                    throw new InvalidDataException("Review incompatible with closed region");
            }
        }
    }
}
