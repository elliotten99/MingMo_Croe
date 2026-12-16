using System;
using System.Linq;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private static long CloseAt(long day) => checked(day*SecondsPerDay);

        // Duration is observed work, not an invented percentage of output.
        // For interrupted processes, only actual open seconds may accrue.
        private void Interval(Record row,long start,long required,long held=0,bool stopped=false)
        {
            if(start>ElapsedSeconds || required<0 || held<0 || held>ElapsedSeconds-start)
                throw new InvalidOperationException("Noncausal work interval");
            long earned=Math.Min(required,ElapsedSeconds-start-held);
            row.Numbers["started"]=start;
            row.Numbers["elapsed"]=earned;
            row.Numbers["remaining"]=required-earned;
            row.Numbers["stopped"]=held;
            row.Text["state"]=earned==required?"elapsed":stopped?"stopped":"active";
        }

        private void ReadNaturalTime(DomainState view)
        {
            var env=state.Domains["environment"];
            foreach(var p in WithPrefix(env,Continuity.RiverReaches.Trip))
            {
                var row=view.Row("water/"+Continuity.RiverReaches.Batch(p.Value));
                long began=CloseAt(p.Value.N("departed_day")-1)+FieldClose;
                long days=p.Value.N("due_day")-p.Value.N("departed_day");
                Interval(row,began,CloseAt(days));
                if(days>1)
                {
                    row.Numbers["departed_day"]=p.Value.N("departed_day");
                    row.Numbers["due_day"]=p.Value.N("due_day");
                }
                row.Numbers["in_transit"]=p.Value.N("amount");
                row.Text["source"]=p.Value.S("source");
                row.Text["destination"]=p.Value.S("field").Length>0?p.Value.S("field"):p.Value.S("downstream");
            }
            foreach(var id in opening.Basins.Keys)
            {
                var row=view.Row("basin/"+id);
                row.Numbers["stored"]=env.Rows["basin/"+id].N("water");
                row.Numbers["capacity"]=opening.Basins[id].StorageCapacity;
                row.Numbers["next_observation"]=CloseAt(Day)+(secondInDay>=FieldClose?SecondsPerDay:0)+FieldClose;
                if(env.Rows.TryGetValue("daily_basin/"+id,out var ledger))
                    foreach(var key in new[]{"recharge","evaporation","irrigation","outflow","spill"})
                        row.Numbers[key]=ledger.N(key);
            }
            foreach(var source in opening.Basins.Values)
                if(Continuity.RiverReaches.Days(source)>1 &&
                    env.Rows.TryGetValue("daily_basin/"+source.Downstream,out var received))
                    view.Row("basin/"+source.Downstream).Numbers["incoming"]=received.N("incoming");
            foreach(var p in state.Modifiers)
            {
                long start=CloseAt((p.StartMonth-1L)*30),end=CloseAt((long)p.EndMonth*30);
                if(ElapsedSeconds<start || end<=ElapsedSeconds)continue;
                var active=view.Row("exposure/"+p.Key);
                Interval(active,start,end-start);
                active.Text["channel"]=p.Channel;
                active.Text["target"]=p.Target;
                active.Text["source"]=p.Source;
                active.Numbers["rate"]=p.Value;
            }
        }

        private void ReadCommunityTime(DomainState view)
        {
            var closed=LatestClose.Domains[DayFrame];
            foreach(var id in opening.Regions.Keys)
            {
                var local=closed.Rows["local/"+id];
                var family=view.Row("household/"+id);
                if(local.N("house_choice_day")!=0)
                    family.Numbers["decision_at"]=CloseAt(local.N("house_choice_day"));
                family.Text["last_choice"]=local.S("house_choice");
                foreach(string name in new[]{"social_day","students","care_gap","care_hold","work_cap","paid_present",
                    "health_load","training_days","formation_days","move_days","no_food_streak"})
                    if(local.Numbers.TryGetValue("house_"+name,out long n))family.Numbers[name]=n;
                var account=state.Accounts[id];
                family.Numbers["births"]=account.Births;
                family.Numbers["deaths"]=account.Deaths;
                family.Numbers["in"]=account.MigrationIn;
                family.Numbers["out"]=account.MigrationOut;
                if(closed.Rows.TryGetValue("vital/"+id,out var vital))
                {
                    var census=view.Row("vital/"+id);
                    foreach(string field in new[]{"exposed","eligible","births","deaths","matured","risk_bp","debt_milli",
                        "next_maturity","arrival_matured","month_births","month_deaths","month_incoming","month_outgoing"})
                        if(vital.Numbers.TryGetValue(field,out long n))census.Numbers[field]=n;
                    census.Numbers["as_of"]=CloseAt(Day);
                }
                var land=view.Row("field/"+id);
                var crop=state.Domains["environment"].Rows["region/"+id];
                foreach(var name in new[]{"crop_cycle","crop_started_month","crop_water_need","crop_water_sum",
                    "water_percent","frozen_water","infrastructure_damage","bast_established_units"})
                    if(crop.Numbers.ContainsKey(name))land.Numbers[name]=crop.N(name);
                foreach(var part in local.Numbers.Where(q=>q.Key.StartsWith("prod_",StringComparison.Ordinal)))
                    view.Row("production/"+id).Numbers.Add(part.Key,part.Value);
                if(!string.IsNullOrEmpty(local.S("prod_stage")))
                    view.Row("production/"+id).Text["stage"]=local.S("prod_stage");
                // A jurisdiction remains in force until its authoritative replacement.
                var j=state.Jurisdictions[id];
                var office=view.Row("authority/"+id);
                office.Text["legal"]=j.LegalPolity;
                office.Text["controller"]=j.Controller;
                office.Text["collector"]=j.Collector;
                office.Text["basis"]=j.Basis;
                office.Numbers["control_since"]=CloseAt(30L*j.ControllerSince);
                office.Numbers["collection_since"]=CloseAt(30L*j.CollectorSince);
                office.Numbers["last_local_review"]=CloseAt(local.N("review_day"));
                office.Numbers["last_general_review"]=CloseAt(local.N("general_day"));
            }
            ReadProjectTime(view);
            foreach(var p in state.ServiceAccounts.Values)
            {
                if(p.ThroughMonth<state.Month && p.Status!="funded")continue;
                var service=view.Row("service/"+p.Id);
                service.Text["state"]=p.Status;
                service.Text["polity"]=p.Polity;
                service.Numbers["scheduled"]=p.ScheduledWork;
                service.Numbers["worked"]=p.Worked;
                service.Numbers["unfilled"]=p.Unstaffed;
                service.Numbers["through"]=CloseAt(30L*p.ThroughMonth);
                service.Numbers["renewal_review"]=CloseAt(30L*p.RenewalDueMonth);
            }
        }

        private void ReadLiabilityTime(DomainState view)
        {
            void Obligation(string id,string from,string to,long total,long settled,long inFlight,long dueMonth)
            {
                if(settled>=total && inFlight==0)return;
                var v=view.Row(id);
                v.Text["from"]=from;
                v.Text["to"]=to;
                v.Numbers["assessed"]=total;
                v.Numbers["paid"]=settled;
                v.Numbers["in_settlement"]=inFlight;
                v.Numbers["still_due"]=checked(total-settled-inFlight);
                long due=CloseAt(30L*dueMonth);
                v.Numbers["review_at"]=due;
                v.Numbers["past_review"]=Math.Max(0,ElapsedSeconds-due);
            }
            foreach(var pair in state.Credits)
            {
                var a=pair.Value;
                Obligation("credit/"+pair.Key,a.Borrower,a.Lender,a.Principal,a.Repaid,a.InRepayment,a.DueMonth);
            }
            foreach(var pair in state.RentClaims)
            {
                var a=pair.Value;
                Obligation("rent/"+pair.Key,a.Payer,a.Payee,a.Assessed,a.Paid,a.InPayment,a.DueMonth);
            }
            foreach(var pair in state.Accounts.Where(p=>p.Key.StartsWith("treasury:",StringComparison.Ordinal)))
            {
                var ledger=view.Row("treasury/"+pair.Key);
                ledger.Numbers["silver"]=pair.Value.Silver;
                ledger.Numbers["grain"]=pair.Value.Grain;
            }
            foreach(var p in state.Policies)
            {
                long start=CloseAt((p.StartMonth-1L)*30);
                long end=CloseAt(p.EndMonth*30L);
                if(ElapsedSeconds<start || ElapsedSeconds>=end)continue;
                var row=view.Row(Key("policy",p.Polity,p.Region,p.Kind,p.Purpose,p.Basis));
                Interval(row,start,end-start);
                row.Numbers["limit"]=p.Limit;
                row.Text["basis"]=p.Basis;
            }
        }

        private void ReadExchangeTime(DomainState view)
        {
            var prior=LatestClose.Domains[DayFrame];
            foreach(var p in WithPrefix(prior,"trade/"))
            {
                var item=p.Value;
                if(item.N("remaining")<=0 || item.N("leg_start_day")<=0)continue;
                var leg=view.Row("route/"+p.Key);
                DescribePassage(leg,Position(item.S("edge"),CloseAt(item.N("leg_start_day")),ElapsedSeconds,ClockTicket(item)));
                leg.Text["route"]=item.S("edge");
                leg.Text["stage"]=item.S("stage");
            }
            foreach(var p in WithPrefix(prior,"canal/"))
            {
                var order=p.Value;
                if(p.Key!="canal/"+order.S("site"))continue;
                var work=view.Row("works/"+p.Key);
                work.Text["stage"]=order.S("stage");
                work.Text["basis"]=order.S("request");
                work.Numbers["damage"]=prior.Rows["local/"+order.S("site")].N("canal_damage");
                foreach(string key in new[]{"sent_day","received_day","registered_day","released_day","worked_day",
                    "inspected_day","reported_day","paid_day","water_day","harvest_day","review_day"})
                    if(order.N(key)>0 && order.N(key)<=Day)work.Numbers[key]=order.N(key);
                void Leg(string name,string start,string due,string end)
                {
                    string edge=order.S(name+"_edge");
                    if(order.N(start)==0 || order.N(end)>0 || !opening.Routes.TryGetValue(edge,out var route) ||
                       order.N(due)<=Day)return;
                    var leg=view.Row("route/"+p.Key+"/"+name);
                    DescribePassage(leg,Position(edge,CloseAt(order.N(start)),ElapsedSeconds,ClockTicket(order)));
                    leg.Text["route"]=edge;
                }
                Leg("work","released_day","arrival_due","arrived_day");
                Leg("return","return_day","return_due","paid_day");
                Leg("offer","offer_sent","offer_due","offer_day");
            }
        }
    }
}
