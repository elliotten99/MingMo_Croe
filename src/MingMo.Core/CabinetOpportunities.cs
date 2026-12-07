using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    // Candidate fiscal policy. Only delivered local and cabinet records enter the ranking.
    internal static class CabinetOpportunities
    {
        internal sealed class Interest
        {
            public int Imports, Arrivals, Fiscal, Service;
            public readonly SortedSet<string> Basis = new SortedSet<string>(StringComparer.Ordinal);
            public int Points => Imports + Arrivals + Fiscal + Service;
        }

        internal static bool Enabled(MonthInput i) =>
            i.Options.Parameters.TryGetValue("cabinet_opportunity",out var option) && option.N("enabled")==1;

        private static bool Fresh(Observation report,int month,int maxAge) =>
            report!=null && report.Status=="received" && report.SourceMonth>0 &&
            report.ReceivedMonth>report.SourceMonth && report.ReceivedMonth<month && month-report.SourceMonth<=maxAge;

        // A pressed importing/receiving district tells its own administration what actually arrived.
        internal static void AttachLocalReceipts(MonthInput i,Signal alignment)
        {
            string rid=alignment.Values.S("region"), pid=alignment.Values.S("controller");
            if(alignment.Recipient!="polity:"+pid)return;
            string address="region:"+rid;
            var local=i.Observations(address,"regional_return").FirstOrDefault(r=>r.Source==address && Fresh(r,i.Month,3));
            if(local==null || local.Values.S("controller")!=pid || local.Values.N("food_need")<=0)return;
            void Attach(string topic,string field,string measure)
            {
                foreach(var r in i.Observations(address,topic))
                {
                    string from=r.Values.S("origin");
                    long units=r.Values.N(measure);
                    if(!Fresh(r,i.Month,4)||units<=0||from==rid||!i.Opening.Regions.ContainsKey(from)||
                       r.Source!="region:"+from||r.Values.S("destination")!=rid||r.Values.Refs.Count==0)continue;
                    string key=field+"/"+from;
                    alignment.Values.Numbers[key]=units;
                    alignment.Values.Numbers[key+"/month"]=r.SourceMonth;
                    alignment.Values.Text[key]=r.Id;
                    alignment.Values.Refs.Add(r.Id);
                }
            }
            Attach("trade_received","import","grain");
            Attach("migration_arrived","arrivals","people");
            if(alignment.Values.Refs.Count>0)
            {
                alignment.Values.Text["local_need_basis"]=local.Id;
                alignment.Values.Refs.Add(local.Id);
            }
        }

        internal static void ValidateRelay(Signal signal,int month,Func<string,string,string,int,Observation> received)
        {
            var v=signal.Values;
            var fields=v.Text.Keys.Where(k=>k.StartsWith("import/",StringComparison.Ordinal)||
                k.StartsWith("arrivals/",StringComparison.Ordinal)).ToList();
            if(fields.Count==0 && v.S("local_need_basis")=="")return;
            string buyer=v.S("region"), pid=v.S("controller");
            var local=received(v.S("local_need_basis"),"regional_return",signal.Sender,month);
            if(fields.Count==0 || signal.Recipient!="polity:"+pid || !Fresh(local,month,3)||
                local.Source!=signal.Sender || local.Values.S("controller")!=pid || local.Values.N("food_need")<=0)
                throw new InvalidOperationException("Local supply interest requires a prior local shortage return.");
            var basis=new HashSet<string>(StringComparer.Ordinal){local.Id};
            foreach(string key in fields)
            {
                bool goods=key.StartsWith("import/",StringComparison.Ordinal);
                string origin=key.Substring(key.IndexOf('/')+1);
                var receipt=received(v.S(key),goods?"trade_received":"migration_arrived",signal.Sender,month);
                if(!Fresh(receipt,month,4)||origin==buyer||receipt.Source!="region:"+origin||
                    receipt.Values.S("origin")!=origin || receipt.Values.S("destination")!=buyer||
                    receipt.Values.Refs.Count==0 || v.N(key)<=0 || v.N(key)!=receipt.Values.N(goods?"grain":"people")||
                    v.N(key+"/month")!=receipt.SourceMonth || !basis.Add(receipt.Id))
                    throw new InvalidOperationException("Supply exposure must cite a delivered local physical receipt.");
            }
            if(!basis.SetEquals(v.Refs))throw new InvalidOperationException("Supply exposure references differ.");
        }

        // Only regional acknowledgements delivered to the payer can break a fiscal tie.
        // Ongoing work, needs, mandates and the cabinet's own policy keep their existing priority.
        internal static Dictionary<(string,string),Observation> LastPayments(MonthInput input,string polity)
        {
            var result=new Dictionary<(string,string),Observation>();
            foreach(var receipt in input.Observations("polity:"+polity,"relief_arrived"))
            {
                var v=receipt.Values;
                string region=v.S("region"),purpose=v.S("purpose");
                if(receipt.Status!="received" || receipt.SourceMonth<=0 || receipt.SourceMonth>=receipt.ReceivedMonth ||
                    receipt.ReceivedMonth>=input.Month || receipt.Source!="region:"+region ||
                    v.S("polity")!=polity || v.S("origin")!="treasury:"+polity || v.S("destination")!=region ||
                    v.N("silver")<=0 || v.Refs.Count==0 || (purpose!="recovery_service" && purpose!="food_relief"))continue;
                var key=(region,purpose);
                if(!result.TryGetValue(key,out var previous) || receipt.SourceMonth>previous.SourceMonth ||
                    (receipt.SourceMonth==previous.SourceMonth && StringComparer.Ordinal.Compare(receipt.Id,previous.Id)<0))
                    result[key]=receipt;
            }
            return result;
        }

        internal static Dictionary<string,Interest> Read(MonthInput i,string pid)
        {
            var result=new Dictionary<string,Interest>(StringComparer.Ordinal);
            string address="polity:"+pid;
            Interest For(string rid)
            {
                if(!result.TryGetValue(rid,out var value))result[rid]=value=new Interest();
                return value;
            }
            // Superseded control reports and an old receipt reprinted in a new report cannot prolong its life.
            var surveys=i.Observations(address,"regional_return").Where(r=>Fresh(r,i.Month,3))
                .ToDictionary(r=>r.Source,r=>r,StringComparer.Ordinal);
            foreach(var relay in i.Observations(address,"civil_alignment").Where(r=>Fresh(r,i.Month,3)))
            {
                if(relay.Values.S("controller")!=pid || !surveys.TryGetValue(relay.Source,out var survey) ||
                    survey.Values.S("controller")!=pid || survey.Values.N("food_need")<=0)continue;
                foreach(var item in relay.Values.Text)
                {
                    bool goods=item.Key.StartsWith("import/",StringComparison.Ordinal);
                    if(!goods && !item.Key.StartsWith("arrivals/",StringComparison.Ordinal))continue;
                    long stamp=relay.Values.N(item.Key+"/month"), units=relay.Values.N(item.Key);
                    if(stamp<=0 || stamp>=relay.SourceMonth || i.Month-stamp>6 || units<=0)continue;
                    var interest=For(item.Key.Substring(item.Key.IndexOf('/')+1));
                    // Ordinal policy weights, never silver, grain, or population postings.
                    int points=1+(int)Math.Min(3L,units);
                    if(goods)interest.Imports=Math.Max(interest.Imports,points);
                    else interest.Arrivals=Math.Max(interest.Arrivals,points);
                    interest.Basis.Add(relay.Id);
                    interest.Basis.Add(survey.Id);
                }
            }
            foreach(var report in i.Observations(address,"tax_arrived").Where(r=>Fresh(r,i.Month,4)))
            {
                string rid=report.Values.S("region");
                if(report.Source!="region:"+rid || report.Values.S("polity")!=pid ||
                    report.Values.N("amount")<=0 || report.Values.Refs.Count==0)continue;
                var interest=For(rid);
                interest.Fiscal=1;
                interest.Basis.Add(report.Id);
            }
            foreach(var report in i.Observations(address,"service_performed").Where(r=>Fresh(r,i.Month,4)))
            {
                string rid=report.Values.S("target");
                if(report.Source!="region:"+rid || report.Values.S("polity")!=pid ||
                    report.Values.N("units")<=0 || report.Values.N("through_month")<i.Month || report.Values.Refs.Count==0)continue;
                var interest=For(rid);
                interest.Service=2;
                interest.Basis.Add(report.Id);
            }
            return result;
        }
    }
}
