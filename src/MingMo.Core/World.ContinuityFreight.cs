using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string FreightLine="freight/";
        private const string FreightIncome="freight_income/";
        private static string FreightBatch(int month) => FreightLine+Number(month);

        // The physical pool retains its original ticket, groups and load. This
        // short ledger tracks only unfinished trips and this month's deliveries.
        private Record DispatchFreight(FlowPool pool,int day)
        {
            ValidateFreightPath(state,pool);
            bool local=pool.Route.Count==0;
            var row=new Record {
                Text={["state"]="in_transit",["edge"]=local?"":pool.Route[0],
                    ["kind"]=pool.Kind,["origin"]=pool.Origin,["destination"]=pool.Destination},
                Numbers={["sent_day"]=day,["load"]=pool.Load,
                    ["remaining_days"]=local?1:pool.Route.Sum(id=>opening.Routes[id].TravelDays)},
                Refs={pool.Id}
            };
            // A same-place transfer still requires the next handover window.
            if(local)row.Numbers["local_handover"]=1;
            if(pool.Kind=="payment" || pool.Kind=="repair_payment")
            {
                row.Refs.Add(pool.Basis);
                pool.DueMonth=BusinessMonthForDay(checked(day+(int)row.N("remaining_days")));
            }
            return row;
        }

        private void PlanFreightDay(int day,WorldState closed,DomainState plan)
        {
            var prior=closed.Domains[DayFrame];
            int month=BusinessMonthForDay(day);
            SelectCorridorAccess(month);
            try
            {
                foreach(var pair in WithPrefix(prior,FreightLine))
                {
                    var old=pair.Value;
                    if(old.N("arrived_day")>0)
                    {
                        if(closed.Day%30!=0)plan.Rows.Add(pair.Key,old);
                        continue;
                    }
                    var pool=closed.FlowPools[old.Refs[0]];
                    ValidateFreightPath(closed,pool);
                    var row=EnvironmentRules.CloneRecord(old);
                    plan.Rows.Add(pair.Key,row);
                    string edge=row.S("edge");
                    row.Text["day_edge"]=edge;
                    var pos=TravelToday(plan,day,pool.Route,CloseAt(row.N("sent_day")),old.N("stopped_seconds"),null,pool.Load,row,pool);
                    row.Numbers["elapsed_days"]=pos.Elapsed/SecondsPerDay;
                    row.Numbers["remaining_days"]=DaysRequired(pos.Remaining);
                    row.Numbers["leg_days"]=pos.LegWork/SecondsPerDay;
                    row.Numbers["days_stopped"]=DaysRequired(pos.Lost);
                    row.Numbers["leg"]=pos.Leg;
                    row.Text["edge"]=pos.Edge;
                    row.Numbers["elapsed_seconds"]=pos.Elapsed;
                    row.Numbers["stopped_seconds"]=pos.Lost;
                    row.Numbers["leg_seconds"]=pos.LegWork;
                    row.Numbers["arrived_at"]=pos.Arrival;
                    bool waiting=pos.Waiting || (pos.Lost>old.N("stopped_seconds") && IsClosed(pos.Edge,CloseAt(day)-1));
                    row.Text["state"]=pos.Remaining==0?"arriving":waiting?"stopped":"in_transit";
                }
                if(closed.Day%30!=0)
                    foreach(var pair in WithPrefix(prior,FreightIncome))plan.Rows.Add(pair.Key,pair.Value);
            }
            finally { SelectCorridorAccess(closed.Month); }
        }

        private static List<FlowPool> ArrivingFreight(WorldState draft,DomainState plan) =>
            WithPrefix(plan,FreightLine).Where(p=>p.Value.S("state")=="arriving")
                .Select(p=>draft.FlowPools[p.Value.Refs[0]]).ToList();

        // Called after all autonomous work and consumption. On a boundary the
        // real month's batch has already posted today's arrivals once.
        private void ApplyFreightDay(int day,WorldState closed,DomainState frame)
        {
            if(atlas!=null)RecordFreightVisits(closed,frame);
            bool boundary=day%30==0;
            int month=BusinessMonthForDay(day);
            Batch receipt;
            if(boundary)receipt=state.Batches[month];
            else
            {
                var due=ArrivingFreight(state,frame);
                if(due.Count==0)return;
                // ForDay detaches Accounts but not the nested claim and pool
                // tables. Settle replaces each touched flow. Pending statistics
                // are copied before aggregation and never enter Known here.
                if(ReferenceEquals(state.FlowPools,closed.FlowPools))state.FlowPools=Table(state.FlowPools);
                if(ReferenceEquals(state.SignalPools,closed.SignalPools))state.SignalPools=Table(state.SignalPools);
                if(due.Any(p=>p.Kind=="court_collection"))state.AwardSettled=Table(state.AwardSettled);
                state.ServiceAccounts=FreightClaims(state.ServiceAccounts,due.Where(p=>p.Kind=="service_access"));
                state.Credits=FreightClaims(state.Credits,
                    due.Where(p=>p.Kind=="loan" || p.Kind=="repayment" || p.Kind=="court_collection"));
                state.RentClaims=FreightClaims(state.RentClaims,due.Where(p=>p.Kind=="rent"));
                receipt=new Batch {Id=FreightBatch(month),Month=month,CutoffExclusive=checked(month*30)};
                Settle(state,receipt,due);
                if(UsesEmployment && (CompositionEnabled || QualificationTransportEnabled) &&
                   due.Any(f=>f.Kind=="migration"))
                {
                    state.Domains["environment"]=new DomainState {Rows=Table(state.Domains["environment"].Rows)};
                    MigrationProgress.Record(state,receipt,QualificationTransportEnabled);
                }
                // Apply the seller's cost basis now, before that money can be
                // spent, and carry only its journal entries to the summary.
                CottonProceeds(state,receipt,new Dictionary<string,long>(StringComparer.Ordinal));
                SaveFreightIncome(receipt,day,frame);
            }

            foreach(string id in receipt.PostedFlows)
            {
                string key=FreightLine+id;
                if(!frame.Rows.ContainsKey(key))frame.Rows.Add(key,DispatchFreight(state.FlowPools[id],day));
            }
            foreach(var pair in WithPrefix(frame,FreightLine))
            {
                var row=pair.Value;
                if(row.S("state")!="arriving")continue;
                if(state.FlowPools[row.Refs[0]].Status!="settled")
                    throw new InvalidOperationException("Missing physical handover");
                row.Text["state"]="settled";
                row.Numbers["arrived_day"]=day;
            }
            if(!boundary)return;
            var journal=new List<Fact>();
            foreach(var pair in WithPrefix(frame,FreightLine))
            {
                var row=EnvironmentRules.CloneRecord(pair.Value);
                journal.Add(new Fact {Topic="freight_progress",Basis=row.Refs[0],Subject=row.S("destination"),
                    Numbers=row.Numbers,Text=row.Text,Refs=row.Refs});
            }
            if(journal.Count>0)receipt.Facts.Add("freight",journal);
        }

        private static SortedDictionary<string,T> FreightClaims<T>(SortedDictionary<string,T> claims,
            IEnumerable<FlowPool> deliveries)
        {
            var touched=deliveries.Select(p=>p.Basis).Distinct(StringComparer.Ordinal).ToArray();
            if(touched.Length==0)return claims;
            var next=Table(claims);
            foreach(string id in touched)next[id]=WorldSave.Copy(claims[id]);
            return next;
        }

        // Stage only today's handovers. Earlier arrivals have already entered
        // the resident cohort ledger, though all remain in the monthly report.
        private static Batch FreightIntake(Batch batch,DomainState plan) =>
            new Batch {Month=batch.Month,PostedFlows=batch.PostedFlows,Facts=batch.Facts,
                SettledFlows=batch.SettledFlows.Where(id=>plan.Rows[FreightLine+id].S("state")=="arriving").ToList()};

        private static void SaveFreightIncome(Batch receipt,int day,DomainState frame)
        {
            if(!receipt.Facts.TryGetValue("settlement",out var entries))return;
            foreach(var entry in entries)
            {
                var row=EnvironmentRules.CloneRecord(entry);
                row.Text.Add("journal_topic",entry.Topic);
                row.Text.Add("journal_subject",entry.Subject);
                row.Text.Add("journal_basis",entry.Basis);
                row.Numbers["arrived_day"]=day;
                frame.Rows.Add(FreightIncome+entry.Basis,row);
            }
        }

        // A delayed service cannot draw labour for a term which has no access.
        private static void DelayFreightServices(WorldState draft,int month)
        {
            foreach(var term in draft.ServiceAccounts.Values)
            {
                if(term.ArrivedMonth!=0 || term.FirstWorkMonth>month || term.ThroughMonth<month)continue;
                // An interrupted passage can defer access, never authorize extra service.
                term.FirstWorkMonth=checked(term.FirstWorkMonth+1);
            }
        }

        private void CloseFreightMonth(WorldState draft,Batch batch,DomainState plan)
        {
            // Bind provisional reports and return postings to the reporting
            // batch. Never replay an earlier day's physical effects.
            string provisional=FreightBatch(batch.Month);
            foreach(var old in draft.SignalPools.Values.Where(p=>p.BatchId==provisional).ToArray())
            {
                var note=WorldSave.Copy(old);
                note.BatchId=batch.Id;
                if(note.Status=="unpublished")note.Status="pending";
                draft.SignalPools[note.Id]=note;
            }
            foreach(var pair in WithPrefix(plan,FreightLine))
            {
                var pool=draft.FlowPools[pair.Value.Refs[0]];
                if(pool.BatchId!=provisional)continue;
                var payment=WorldSave.Copy(pool);
                payment.BatchId=batch.Id;
                draft.FlowPools[pool.Id]=payment;
                batch.PostedFlows.Add(pool.Id);
            }
            Settle(draft,batch,ArrivingFreight(draft,plan));
        }

        // Delay appending the already-posted payments until after CottonProceeds,
        // which has just booked the current boundary's payment receipts.
        private static void SummarizeFreight(Batch batch,DomainState plan)
        {
            var prior=WithPrefix(plan,FreightLine).Where(p=>p.Value.N("arrived_day")>0)
                .OrderBy(p=>p.Value.N("arrived_day")).Select(p=>p.Value.Refs[0]);
            batch.SettledFlows.InsertRange(0,prior);
            foreach(var pair in WithPrefix(plan,FreightIncome).OrderBy(p=>p.Value.N("arrived_day")))
            {
                var row=EnvironmentRules.CloneRecord(pair.Value);
                var entry=new Fact {Topic=row.S("journal_topic"),Subject=row.S("journal_subject"),
                    Basis=row.S("journal_basis"),Numbers=row.Numbers,Text=row.Text,Refs=row.Refs};
                foreach(string tag in new[]{"journal_topic","journal_subject","journal_basis"})entry.Text.Remove(tag);
                Journal(batch,entry);
            }
        }

        private static bool PendingFreightIntake(WorldState d,string ticket) =>
            d.Day%30!=0 && d.Domains.TryGetValue(DayFrame,out var frame) &&
            frame.Rows.TryGetValue(FreightLine+ticket,out var row) && row.Refs.Count>0 &&
            row.Refs[0]==ticket && row.N("arrived_day")>d.Month*30L && row.N("arrived_day")<=d.Day &&
            row.S("state")=="settled" && d.FlowPools.TryGetValue(ticket,out var trip) &&
            trip.Kind=="migration" && trip.Status=="settled" && trip.SettledMonth==d.Month+1;

        private void ValidateFreight(DomainState frame)
        {
            foreach(var pair in WithPrefix(frame,FreightLine))
            {
                var row=pair.Value;
                if(row.Refs.Count==0 || pair.Key!=FreightLine+row.Refs[0] ||
                   !state.FlowPools.TryGetValue(row.Refs[0],out var pool) || pool.Load!=row.N("load") ||
                   pool.Origin!=row.S("origin") || pool.Destination!=row.S("destination") ||
                   pool.Kind!=row.S("kind") || row.N("leg")<0 || row.N("leg")>pool.Route.Count)
                    throw new InvalidDataException("Invalid freight ticket");
                ValidateFreightPath(state,pool);
                if(atlas!=null && pool.Kind=="migration" && (row.N("charter_units")<pool.Load ||
                   !frame.Rows.TryGetValue(FreightLine+row.S("passage_lead"),out var leader) ||
                   leader.N("elapsed_seconds")!=row.N("elapsed_seconds") ||
                   leader.N("arrived_day")!=row.N("arrived_day") ||
                   leader.N("stopped_seconds")!=row.N("stopped_seconds")))
                    throw new InvalidDataException("Split chartered party");
                int leg=(int)row.N("leg");
                string edge=leg<pool.Route.Count?pool.Route[leg]:"";
                long start=row.N("sent_day"),end=row.N("arrived_day");
                long total=pool.Route.Count==0?1:pool.Route.Sum(id=>opening.Routes[id].TravelDays);
                long elapsed=pool.Route.Count==0?(end==0?0:1):
                    pool.Route.Take(leg).Sum(id=>opening.Routes[id].TravelDays)+row.N("leg_days");
                if(start<1 || start>state.Day || end<0 || end>state.Day || end!=0 && end<start)
                    throw new InvalidDataException("Invalid freight interval");
                var pos=Position(pool.Route,CloseAt(start),CloseAt(end==0?state.Day:end),row);
                if(pos.Elapsed!=row.N("elapsed_seconds") || pos.Lost!=row.N("stopped_seconds") ||
                   pos.LegWork!=row.N("leg_seconds") || pos.Arrival!=row.N("arrived_at") ||
                   pos.Leg!=leg || DaysRequired(pos.Remaining)!=row.N("remaining_days") ||
                   (end>0 && DaysRequired(pos.Arrival)!=end) || row.N("days_stopped")<0 ||
                   (end==0?state.Day:end)-start!=elapsed+row.N("days_stopped") ||
                   row.N("remaining_days")!=total-elapsed || row.N("elapsed_days")!=elapsed ||
                   edge!=row.S("edge") || row.N("leg_days")<0 ||
                   row.N("leg_days")>=(edge==""?1:opening.Routes[edge].TravelDays) ||
                   (end==0?(pool.Status!="in_transit" || elapsed>=total ||
                       row.S("state")!="in_transit" && row.S("state")!="stopped"):
                       (pool.Status!="settled" || row.S("state")!="settled" || elapsed!=total ||
                       pool.SettledMonth!=BusinessMonthForDay((int)end))))
                    throw new InvalidDataException("Inconsistent freight travel");
            }
            if(state.FlowPools.Values.Any(f=>(f.Status=="in_transit" || f.SettledMonth>state.Month) &&
                !frame.Rows.ContainsKey(FreightLine+f.Id)))
                throw new InvalidDataException("Missing freight custody");
        }
    }
}
