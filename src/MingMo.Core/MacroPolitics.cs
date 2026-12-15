using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    // District and cabinet decisions on separate, already delivered aggregate returns.
    internal static class MacroPolitics
    {
        private static int Freshness(MonthInput input, Observation o) => input.Month-o.SourceMonth;

        private static IEnumerable<Observation> Received(MonthInput input,string address,string topic)
        {
            return input.Observations(address,topic).Where(o=>o.Status=="received" &&
                o.SourceMonth<input.Month && o.ReceivedMonth>o.SourceMonth && o.ReceivedMonth<input.Month);
        }

        internal static bool Enabled(MonthInput input) =>
            input.Opening.Metadata.S("strategic_scope")=="macro-regions/1" &&
            (!input.Options.Parameters.TryGetValue("strategic",out var limits)||limits.N("provision_enabled",1)==1);

        internal static bool Resolve(MonthInput input,DomainPlan plan,string rid,Record district)
        {
            if(!Enabled(input)) return false;
            // Both changes of administration and contested successions start a new term.
            long since=Game.IsEmploymentBaseline(input.Options)
                ? Math.Max(district.N("assumed_month"),district.N("contested_since")) : long.MinValue;
            var notices=Received(input,"region:"+rid,"muster_ready").Where(o=>
                o.Values.S("target")==rid && o.Values.N("units")>0 && Freshness(input,o)<=5 &&
                o.Source=="polity:"+o.Values.S("polity") &&
                input.Opening.Regions[rid].Claimants.Contains(o.Values.S("polity")))
                .OrderBy(o=>o.Id,StringComparer.Ordinal).ToList();
            foreach(var expired in notices.Where(o=>o.SourceMonth<since))
            {
                string returned="returned_mandate/"+expired.Id;
                if(district.Numbers.ContainsKey(returned))continue;
                district.Numbers[returned]=input.Month;
                var rejection=new Fact {Topic="mandate_returned",Subject=rid,Basis=expired.Id};
                rejection.Text["reason"]="preceding_term";
                rejection.Numbers["term_start"]=since;
                rejection.Numbers["source_month"]=expired.SourceMonth;
                rejection.Refs.AddRange(expired.Values.Refs);
                plan.Facts.Add(rejection);
            }
            notices.RemoveAll(o=>o.SourceMonth<since);
            string incumbent=district.S("controller");
            var work=Received(input,"region:"+rid,"service_performed").Where(o=>
                o.SourceMonth>=since && o.Values.S("target")==rid && o.Values.N("units")>0 && Freshness(input,o)<=5).ToList();
            long Effective(Observation notice)
            {
                var id=notice.Values.Refs.FirstOrDefault();
                if(id==null)return 0;
                long staffed=work.Where(o=>o.Values.S("service_id")==id).Sum(o=>o.Values.N("units"));
                return Math.Min(staffed,notice.Values.N("units"));
            }
            long held=notices.Where(o=>o.Values.S("polity")==incumbent).Sum(Effective);
            // Local recognition of a different collector consumes administrative capacity.
            long continuity=district.S("collector")==incumbent?2:1;
            var strongest=notices.Where(o=>o.Values.S("posture")=="press_claim" && o.Values.S("polity")!=incumbent &&
                    o.SourceMonth>district.N("last_contest_source",-1))
                .GroupBy(o=>o.Values.S("polity"),StringComparer.Ordinal)
                .Select(g=>new {Polity=g.Key,Points=g.Sum(Effective),Reports=g.ToList()})
                .OrderByDescending(g=>g.Points).ThenBy(g=>g.Polity,StringComparer.Ordinal).FirstOrDefault();
            district.Numbers["outstanding_pressure"]=strongest?.Points??0;
            district.Numbers["maintained_guard"]=held;
            if(strongest==null || strongest.Points<=held+continuity ||
               input.Month-district.N("contested_since",-10)<3) return false;

            var fact=new Fact{Topic="aggregate_contested_control",Subject=rid,Basis=strongest.Reports[0].Id};
            fact.Text["former"]=incumbent; fact.Text["polity"]=strongest.Polity;
            fact.Numbers["support"]=strongest.Points; fact.Numbers["local_continuity"]=continuity;
            fact.Numbers["guard"]=held; fact.Numbers["effective_month"]=input.Month;
            fact.Refs.AddRange(strongest.Reports.Select(o=>o.Id));
            fact.Refs.AddRange(notices.Where(o=>o.Values.S("polity")==incumbent).Select(o=>o.Id));
            var staffedIds=new HashSet<string>(strongest.Reports.SelectMany(o=>o.Values.Refs),StringComparer.Ordinal);
            fact.Refs.AddRange(work.Where(o=>staffedIds.Contains(o.Values.S("service_id"))).Select(o=>o.Id));
            district.Text["controller"]=strongest.Polity;
            district.Text["basis"]=fact.Basis;
            district.Numbers["contested_since"]=input.Month;
            district.Numbers["last_contest_source"]=notices.Max(o=>o.SourceMonth);
            plan.Facts.Add(fact);
            return true;
        }

        internal static long Choose(MonthInput input,DomainPlan plan,PolitySpec spec,Record cabinet,long budget)
        {
            if(!Enabled(input) || cabinet.N("active")==0) return 0;
            string pid=spec.Id,address="polity:"+pid;
            var surveys=Received(input,address,"regional_return").Where(o=>Freshness(input,o)<=5 &&
                    input.Opening.Regions.ContainsKey(o.Values.S("region")) && o.Source=="region:"+o.Values.S("region"))
                .GroupBy(o=>o.Source).Select(g=>g.OrderByDescending(o=>o.SourceMonth).First()).ToList();
            var source=surveys.Where(o=>o.Values.S("controller")==pid && o.Values.N("grain")>o.Values.N("need"))
                .OrderByDescending(o=>o.Values.N("grain")-o.Values.N("need")).ThenBy(o=>o.Source,StringComparer.Ordinal).FirstOrDefault();
            var seats=surveys.Where(o=>input.Opening.Regions[o.Values.S("region")].Claimants.Count>1 &&
                input.Opening.Regions[o.Values.S("region")].Claimants.Contains(pid)).ToList();
            var news=Received(input,address,"civil_alignment").Where(o=>Freshness(input,o)<=5)
                .GroupBy(o=>o.Values.S("region")).ToDictionary(g=>g.Key,g=>g.OrderByDescending(o=>o.SourceMonth).First());
            long Pressure(Observation o) => news.TryGetValue(o.Values.S("region"),out var n)?n.Values.N("strategic_pressure"):0;
            var guarded=seats.Where(o=>o.Values.S("controller")==pid && Pressure(o)>0)
                .OrderByDescending(Pressure).ThenBy(o=>o.Source,StringComparer.Ordinal).FirstOrDefault();
            var challenger=seats.Where(o=>o.Values.S("controller")!=pid &&
                    !MacroDiplomacy.Restrained(plan.State,pid,o.Values.S("controller"),input.Month))
                .OrderByDescending(o=>o.Values.S("region")==cabinet.S("last_target") && input.Month-cabinet.N("last_order")<=4)
                .ThenBy(o=>o.Source,StringComparer.Ordinal).FirstOrDefault();
            var exposed=seats.Where(o=>o.Values.S("controller")==pid).OrderByDescending(o=>o.Values.N("food_need"))
                .ThenBy(o=>o.Source,StringComparer.Ordinal).FirstOrDefault();
            var recovery=Received(input,address,"local_recovery_return").Where(o=>Freshness(input,o)<=4 &&
                    o.Values.N("recovery_need")>0).OrderByDescending(o=>o.SourceMonth).FirstOrDefault();
            bool scarce=source==null || budget<2;
            bool suspend=scarce || recovery!=null && budget<=3 && guarded==null;
            bool pressing=!suspend && guarded==null && spec.S("priority")=="seek_commissions" && challenger!=null;
            var selected=guarded??(pressing?challenger:exposed);
            string stance=suspend?"preserve_supply":selected==null?"maintain_civil_links":pressing?"press_claim":"stand_guard";
            string previous=cabinet.S("strategic_posture");
            if(previous!=stance)
            {
                var change=new Fact{Topic="strategic_posture_changed",Subject=pid,Basis=source?.Id??recovery?.Id??"no-available-return"};
                change.Text["from"]=previous; change.Text["to"]=stance; change.Numbers["available_budget"]=budget;
                if(selected!=null) change.Refs.Add(selected.Id);
                if(recovery!=null) change.Refs.Add(recovery.Id);
                plan.Facts.Add(change);
            }
            cabinet.Text["strategic_posture"]=stance;
            if(suspend||selected==null||input.Month-cabinet.N("last_order",-5)<3) return 0;
            long cost=Math.Min(3,Math.Min(budget,source.Values.N("grain")-source.Values.N("need")));
            if(cost<2)return 0;
            var target=selected.Values.S("region");
            var last=Received(input,address,"muster_ready").FirstOrDefault(o=>o.Values.S("polity")==pid &&
                o.Values.S("target")==target && o.Values.S("posture")==stance && o.Values.N("renewal_due_month")==input.Month);
            if(last!=null)
            {
                var priorSource=surveys.FirstOrDefault(o=>o.Values.S("region")==last.Values.S("source_region") &&
                    o.Values.S("controller")==pid && o.Values.N("grain")-o.Values.N("need")>=cost);
                if(priorSource!=null)source=priorSource;else last=null;
            }
            var stoppage=Received(input,address,"service_suspended").Where(o=>o.Values.S("target")==target &&
                o.Values.S("source_region")==source.Values.S("region") && Freshness(input,o)<=3)
                .OrderByDescending(o=>o.SourceMonth).FirstOrDefault();
            if(stoppage!=null && last==null)
            {
                cabinet.Text["last_suspension"]=stoppage.Id;
                return 0;
            }
            plan.Provisions.Add(new ProvisionOrder{Polity=pid,Region=source.Values.S("region"),Target=target,
                Posture=stance,Basis=source.Id,Grain=cost,Silver=cost,TermMonths=pressing?1:3,
                PledgeRenewal=!pressing,RenewalOf=last?.Values.Refs.FirstOrDefault()??""});
            cabinet.Numbers["last_order"]=input.Month;
            cabinet.Text["last_target"]=target;
            return cost;
        }
    }
}
