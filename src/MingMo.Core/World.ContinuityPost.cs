using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string PostBag="post/bag/";
        private static bool IsPost(Observation o) => o.Values.N("post_sent_day")>0 &&
            o.Id.StartsWith("stat/",StringComparison.Ordinal);

        private static bool PostCurrent(Observation o,int day) =>
            !IsPost(o) || day<=o.Values.N("post_expires_day",long.MaxValue);

        // This is the date of publication of a completed aggregate. The
        // underlying occurrences are only dated to their source window.
        private void DispatchPost(Observation o,Batch batch,Signal signal,string from,string to,int days)
        {
            if(IsDailyMigrationReport(o) || IsArrivalMail(o.Topic) || IsControlledTitleMail(o) ||
                IsScopedContact(o.Source,o.Recipient,o.Topic) || IsDailyRecruitment(o) ||
                IsTrialMail(o) || IsDailyWagePayment(o))return;

            var v=o.Values;
            // A quotation can cite older mail, but never inherit its receipt.
            foreach(var key in new[]{"post_sent_day","post_received_day","post_readable_day","post_arrived_day",
                "post_stopped_days","post_stopped_seconds","post_arrived_at","post_expires_day"})v.Numbers.Remove(key);
            foreach(var key in v.Text.Keys.Where(k=>k.StartsWith("post_edge/",StringComparison.Ordinal)).ToArray())
                v.Text.Remove(key);
            int sent=batch.CutoffExclusive;
            v.Numbers["post_window_start"]=sent-29;
            v.Numbers["post_window_end"]=sent;
            v.Text["post_from"]=from;
            v.Text["post_to"]=to;
            // History publishes with an explicit lag_months policy. Market
            // reports use Lag for rounded transit and other rules default to 1.
            // Keep any longer unexplained embargo as a lower bound, in parallel
            // with transit. A missing path cannot be cured by a timer.
            bool hold=signal.Lag>Math.Max(1,(days+29)/30) ||
                o.Topic=="historical_condition_report" || o.Topic=="historical_comparison_report" ||
                o.Topic=="regional_crisis_assessment" || o.Topic=="regional_recovery_assessment";
            v.Numbers["post_not_before_day"]=hold?checked(sent+30L*signal.Lag):sent;
            v.Text["post_wait_rule"]=hold?"publication_lag":from==to?"local_handover":"route";
            if(v.Numbers.TryGetValue("valid_until",out long until))
                v.Numbers["post_expires_day"]=checked(until*30);
        }

        // Aggregate reporting already uses administrative routes (positive
        // capacity, outside the commodity ledger). Envelopes with the same
        // itinerary share progress, never their payload or recipient.
        private void QueuePost(Batch batch,DomainState plan)
        {
            var roads=PostRoads(batch.CutoffExclusive);
            // Freight may have contributed provisional rows during the
            // period. Only the final batch can issue a dispatch receipt.
            foreach(var prior in state.SignalPools.Values.Where(o=>o.SourceMonth==batch.Month &&
                o.BatchId==batch.Id && (o.Status=="pending" || o.Status=="undeliverable") &&
                o.Values.N("post_window_end")==batch.CutoffExclusive).ToArray())
            {
                var o=WorldSave.Copy(prior);
                state.SignalPools[o.Id]=o;
                QueuePostLetter(o,batch.CutoffExclusive,plan,roads,Number(batch.Month));
                OpenCompact(plan,o);
            }
        }

        // Only access at dispatch is knowable. Already departed bags keep
        // their itinerary and accrue actual waiting seconds via Position.
        private Func<string,string,Economy.Path> PostRoads(int day)
        {
            Economy.Roads Network(bool includeSuspended) => new Economy.Roads(opening.Routes.Where(e=>
                    e.Value.Listed && (includeSuspended || atlas!=null ? !options.BlockedRoutes.Contains(e.Key) :
                        !IsClosed(e.Key,CloseAt(day))))
                .Select(e=>(e.Key,e.Value.Origin,e.Value.Destination,e.Value.TravelDays)),
                    !includeSuspended && atlas!=null?(Func<string,bool>)(id=>!IsClosed(id,CloseAt(day))):null);
            var open=Network(false);
            Economy.Roads nominal=null;
            // Prefer an available detour. If all alternatives are suspended,
            // deposit the letter for the ordinary service without learning a
            // future reopening date. Permanent exclusions remain impassable.
            return (from,to)=>open.Find(from,to) ?? (nominal??=Network(true)).Find(from,to);
        }

        private static void QueuePostLetter(Observation o,int sent,DomainState plan,Func<string,string,Economy.Path> roads,string keyPrefix)
        {
            var v=o.Values;
            string from=v.S("post_from"),to=v.S("post_to");
            var route=roads(from,to);
            if(route==null)
            {
                o.Status="undeliverable";
                return;
            }
            o.Status="pending";
            v.Numbers["post_sent_day"]=sent;
            var key=PostBag+keyPrefix+"/"+Key(from,to,Number(v.N("post_not_before_day")));
            var bag=plan.Row(key);
            bag.Refs.Add(o.Id);
            if(bag.Refs.Count!=1)return;
            bag.Numbers["earliest"]=v.N("post_not_before_day");
            bag.Numbers["sent"]=sent;
            bag.Numbers["remaining"]=Math.Max(LocalHandoverDays,route.Days);
            bag.Numbers["legs"]=route.Edges.Length;
            for(int i=0;i<route.Edges.Length;i++)
                bag.Text["post_edge/"+Number(i)]=route.Edges[i];
        }

        private void PlanPostDay(int day,WorldState closed,DomainState plan)
        {
            if(day%30==0)plan.Row("clock").Numbers["post_decision_cut_day"]=closed.Month*30L;
            SelectCorridorAccess(BusinessMonthForDay(day));
            try
            {
                foreach(var pair in WithPrefix(closed.Domains[DayFrame],PostBag))
                {
                    var bag=WorldSave.Copy(pair.Value);
                    bag.Refs.RemoveAll(id=>closed.SignalPools[id].Status=="withheld");
                    if(bag.Refs.Count==0)continue;
                    plan.Rows.Add(pair.Key,bag);
                    if(bag.N("remaining")>0)
                    {
                        var pos=TravelToday(plan,day,PostPath(bag),CloseAt(bag.N("sent")),bag.N("stopped_seconds"),"post");
                        bag.Numbers["remaining"]=DaysRequired(pos.Remaining);
                        bag.Numbers["leg"]=pos.Leg;
                        bag.Numbers["leg_elapsed"]=pos.LegWork/SecondsPerDay;
                        bag.Numbers["stopped"]=DaysRequired(pos.Lost);
                        bag.Numbers["stopped_seconds"]=pos.Lost;
                        if(pos.Remaining==0)
                        {
                            bag.Numbers["arrived_at"]=pos.Arrival;
                            bag.Numbers["arrived"]=day;
                        }
                    }
                    if(bag.N("remaining")==0 && day>=bag.N("earliest") &&
                       !Continuity.CompoundExperiment.Hold(options,day,closed,bag))bag.Numbers["deliver"]=day;
                }
            }
            finally { SelectCorridorAccess(closed.Month); }
        }

        private static string PostGroup(Observation o) =>
            o.Topic=="investment_settled" || o.Topic=="relief_arrived"?o.Values.S("purpose"):o.Values.S("observation_key");

        private static string PostKey(Observation o) => Key(o.Recipient,o.Topic,o.Source,PostGroup(o));

        private static void RememberPost(WorldState w,Observation o)
        {
            string key=PostKey(o);
            if(!w.Known.TryGetValue(key,out var old) || old.SourceMonth<o.SourceMonth)w.Known[key]=o;
        }

        private void ApplyPostDay(int day,WorldState closed,DomainState plan)
        {
            var batch=day%30==0?state.Batches[day/30]:null;
            var index=PostsAt(closed);
            // plan is a fresh P2 frame. If this close fails, it cannot be the
            // next opening and the speculative index will be discarded.
            index.Cut=plan;
            foreach(var pair in WithPrefix(plan,PostBag).Where(p=>p.Value.N("deliver")==day).ToArray())
            {
                var bag=pair.Value;
                if(ReferenceEquals(state.SignalPools,closed.SignalPools))state.SignalPools=Table(state.SignalPools);
                if(ReferenceEquals(state.Known,closed.Known))state.Known=Table(state.Known);
                foreach(string id in bag.Refs)
                {
                    var prior=state.SignalPools[id];
                    if(prior.Status!="pending" || prior.Values.N("post_sent_day")!=bag.N("sent"))
                        throw new InvalidOperationException("Unexpected postal custody for "+id);
                    var note=WorldSave.Copy(prior);
                    note.Status="received";
                    note.ReceivedMonth=BusinessMonthForDay(day);
                    var v=note.Values;
                    foreach(var field in bag.Text)v.Text[field.Key]=field.Value;
                    v.Numbers["post_stopped_days"]=bag.N("stopped");
                    v.Numbers["post_arrived_day"]=bag.N("arrived");
                    v.Numbers["post_arrived_at"]=bag.N("arrived_at");
                    v.Numbers["post_stopped_seconds"]=bag.N("stopped_seconds");
                    v.Numbers["post_received_day"]=day;
                    v.Numbers["post_readable_day"]=day+1L;
                    state.SignalPools[id]=note;
                    RememberPost(state,note);
                    if(IsPost(note))index.Received.Add(id);
                    batch?.ReachedStatistics.Add(id);
                }
                plan.Rows.Remove(pair.Key);
            }
            if(batch!=null)
            {
                QueuePost(batch,plan);
                foreach(string id in index.Received)index.File(state,state.SignalPools[id]);
                index.Received.Clear();
            }
        }

        // The monthly planners still execute commitments made at the prior
        // close. Restore only the affected inbox slots in the detached daily
        // working state. The delivery journal itself is never rewound.
        private void PrepareMonthlyPost(int month)
        {
            var updated=new HashSet<string>(state.Known.Where(kv=>kv.Value.ReceivedMonth==month && IsPost(kv.Value))
                .Select(kv=>kv.Key),StringComparer.Ordinal);
            if(updated.Count==0)return;
            state.Known=Table(state.Known);
            var index=PostsAt(state);
            foreach(var key in updated)
            {
                if(index.Prior.TryGetValue(key,out string id))state.Known[key]=state.SignalPools[id];
                else state.Known.Remove(key);
            }
        }

        // WorkerKnowledge selects the holder's food notices for the household
        // planner. Pay and hiring channels remain private to their recipients.
        private static bool ExcludeWorkerMail(Observation o,string domain) =>
            IsDailyWagePayment(o) || IsDailyRecruitment(o) || IsTrialMail(o) ||
            domain!="environment" && o.Recipient.StartsWith("group:wage:",StringComparison.Ordinal);

        private static void ProjectPostTerms(MonthInput input,string domain)
        {
            foreach(var entry in input.Known.ToArray())
            {
                var o=entry.Value;
                if(ExcludeWorkerMail(o,domain))
                {
                    input.Known.Remove(entry.Key);
                    continue;
                }
                if(PostCurrent(o,input.Day))continue;
                // Reconfirmation compares a lapsed quotation to the original
                // filing. It must still obtain fresh consent to procure.
                if(domain=="public" && (o.Topic=="public_material_offer" || o.Topic=="public_material_request"))continue;
                input.Known.Remove(entry.Key);
            }
        }

        private void IndexPostReceipts(WorldState draft,Batch batch)
        {
            batch.Facts.Add("post",new List<Fact>{new Fact { Topic="post_decision_cut",Basis=batch.Id,
                Numbers={["decision_cut_day"]=batch.CutoffExclusive-30} }});
            foreach(string id in PostsAt(state).Received)
            {
                var o=draft.SignalPools[id];
                if(o.ReceivedMonth!=batch.Month || o.Status!="received" || !IsPost(o))
                    throw new InvalidOperationException("Invalid current postal receipt for "+id);
                batch.ReachedStatistics.Add(id);
                RememberPost(draft,o);
            }
        }
    }
}
