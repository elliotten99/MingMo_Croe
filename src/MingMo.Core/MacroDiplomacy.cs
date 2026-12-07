using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    internal static class MacroDiplomacy
    {
        private static bool Recent(MonthInput i,Observation o) =>
            o.Status=="received" && o.ReceivedMonth<i.Month && i.Month-o.SourceMonth<=6;

        internal static void Consider(MonthInput i,DomainPlan p,PolitySpec spec,Record cabinet,long cash)
        {
            if(i.Opening.Metadata.S("strategic_scope")!="macro-regions/1" ||
                i.Options.Parameters.TryGetValue("diplomacy",out var scope)&&scope.N("negotiation_enabled",1)==0)return;
            string local="polity:"+spec.Id;
            foreach(var reply in i.Observations(local,"diplomatic_reply").Where(o=>Recent(i,o)).OrderBy(o=>o.Id,StringComparer.Ordinal))
            {
                string partner=reply.Source.Substring("polity:".Length);
                if(!i.Opening.Polities.ContainsKey(partner)||reply.Values.Refs.Count==0)continue;
                var relation=p.State.Row("relation/"+spec.Id+"/"+partner);
                if(relation.S("sent_offer")!=reply.Values.S("proposal") || reply.Id==relation.S("read_reply"))continue;
                relation.Text["read_reply"]=reply.Id; relation.Text["decision"]=reply.Values.S("decision");
                if(reply.Values.S("decision")!="agree")continue;
                relation.Numbers["truce_until"]=reply.Values.N("until");
                var joined=new Fact{Topic="regional_compact_acknowledged",Subject=spec.Id,Basis=reply.Id};
                joined.Text["partner"]=partner;joined.Numbers["until"]=reply.Values.N("until");
                joined.Refs.AddRange(reply.Values.Refs);p.Facts.Add(joined);
            }
            foreach(var incoming in i.Observations(local,"diplomatic_offer").Where(o=>Recent(i,o)).OrderBy(o=>o.Id,StringComparer.Ordinal))
            {
                string partner=incoming.Source.Substring("polity:".Length);
                if(!i.Opening.Polities.ContainsKey(partner))continue;
                var relation=p.State.Row("relation/"+spec.Id+"/"+partner);
                if(relation.N("answered_month",-1)>=incoming.SourceMonth || incoming.Values.N("until")<=i.Month+1)continue;
                var home=i.Observations(local,"regional_return").Where(o=>Recent(i,o)&&o.Values.S("controller")==spec.Id).ToList();
                if(home.Count==0)continue;
                var priorTarget=cabinet.S("last_target");
                bool conflictingMandate=cabinet.S("strategic_posture")=="press_claim" &&
                    i.Month-cabinet.N("last_order",-20)<=5 &&
                    i.Observations(local,"regional_return").Any(o=>Recent(i,o) && o.Values.S("region")==priorTarget &&
                        o.Values.S("controller")==partner);
                bool preserve=!conflictingMandate &&
                    (spec.S("priority")!="seek_commissions" || cash<2*spec.N("reserve") ||
                     home.Any(o=>o.Values.N("grain")<o.Values.N("need")));
                var reply=new Signal{Sender=local,Recipient=incoming.Source,Topic="diplomatic_reply"};
                reply.Values.Text["proposal"]=incoming.Values.S("proposal");
                reply.Values.Text["decision"]=preserve?"agree":"decline";
                reply.Values.Numbers["until"]=incoming.Values.N("until");reply.Values.Refs.Add(incoming.Id);
                p.Signals.Add(reply);relation.Numbers["answered_month"]=incoming.SourceMonth;
                if(preserve)relation.Numbers["truce_until"]=incoming.Values.N("until");
            }
            if(cash<=0||i.Month-cabinet.N("last_contact",-9)<4)return;
            var known=i.Observations(local,"regional_return").Where(o=>Recent(i,o)).ToList();
            var others=known.Select(o=>o.Values.S("controller")).Concat(i.Opening.Regions[spec.Seat].MarketContacts
                .Select(r=>i.Opening.Regions[r].LegalPolity)).Where(k=>k!=spec.Id&&i.Opening.Polities.ContainsKey(k))
                .Distinct(StringComparer.Ordinal).Where(k=>!Restrained(p.State,spec.Id,k,i.Month))
                .OrderBy(k=>p.State.Row("relation/"+spec.Id+"/"+k).N("last_offer")).ThenBy(k=>k,StringComparer.Ordinal);
            string other=others.FirstOrDefault();
            if(other==null||known.Count==0)return;
            var track=p.State.Row("relation/"+spec.Id+"/"+other);
            string proposal=spec.Id+"/"+other+"/"+i.Month.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var offer=new Signal{Sender=local,Recipient="polity:"+other,Topic="diplomatic_offer"};
            offer.Values.Text["proposal"]=proposal;offer.Values.Numbers["until"]=i.Month+10;
            offer.Values.Refs.Add(known.OrderByDescending(o=>o.SourceMonth).ThenBy(o=>o.Id,StringComparer.Ordinal).First().Id);
            p.Signals.Add(offer);track.Text["sent_offer"]=proposal;track.Numbers["last_offer"]=i.Month;
            cabinet.Numbers["last_contact"]=i.Month;
        }

        internal static bool Restrained(DomainState state,string pid,string other,int month) =>
            state.Rows.TryGetValue("relation/"+pid+"/"+other,out var treaty) && treaty.N("truce_until")>=month;
    }
}
