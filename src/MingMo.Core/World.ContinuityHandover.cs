using System;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private void CheckDossier(WorldState draft,Batch batch,string domain,Signal s)
        {
            var v=s.Values;
            string rid=v.S("region"),id=v.S("claim"),key="case/"+id;
            var book=draft.Domains["public"];
            if(!UsesWorldDay || domain!="public" || s.Sender!="region:"+rid || s.Sender!=s.Recipient ||
                !draft.Jurisdictions.TryGetValue(rid,out var j) || !JusticeBook.Current(v,j) ||
                !state.Domains["public"].Rows.TryGetValue(key,out var prior) ||
                !book.Rows.TryGetValue(key,out var c) || prior.S("kind")!="debt" || prior.S("region")!=rid ||
                !CaseCustody.Required(options,book,prior,j) || prior.S("commission")!=v.S("former") ||
                prior.S("court")!=v.S("former_court") || prior.N("court_since")!=v.N("former_since") ||
                prior.S("petition_id")!=c.S("petition_id") || prior.S("claim")!=id || c.S("claim")!=id ||
                c.S("commission")!=v.S("former") || c.S("stage")!=v.S("stage") ||
                c.S("dossier_to")!=v.S("successor") || v.S("observation_key")!=id ||
                c.N("dossier_month")!=batch.Month || v.N("dossier_month")!=batch.Month ||
                !CaseCustody.Matches(v,c,CaseCustody.Successor(book,j,batch.CutoffExclusive)) ||
                !batch.Facts["public"].Any(f=>f.Topic==CaseCustody.Dispatch && f.Subject==rid && f.Basis==id &&
                    f.S("former")==v.S("former") && f.S("successor")==v.S("successor") &&
                    f.N("day")==batch.CutoffExclusive && f.Refs.SequenceEqual(v.Refs)))
                throw new InvalidOperationException("Unbacked civil dossier transfer");
        }

        private static bool PrepareHandover(WorldState closed,DomainState plan,Record c,Record work,int day)
        {
            string rid=c.S("region"),address="region:"+rid,id=c.S("claim");
            var j=closed.Jurisdictions[rid];
            var successor=CaseCustody.Successor(closed.Domains["public"],j,day,plan);
            if(successor==null){work.Text["waiting_for"]="vacancy";return false;}
            long month=c.N("dossier_month");
            if(month==0 || c.S("dossier_to")!=successor.S("id") ||
                !closed.Known.TryGetValue(Key(address,CaseCustody.Mail,address,id),out var mail) ||
                mail.Id!=Key("stat",Number(month),address,address,CaseCustody.Mail,id) ||
                mail.SourceMonth!=month || !closed.Batches.TryGetValue(mail.SourceMonth,out var batch) ||
                mail.BatchId!=batch.Id || !CivilDelivery(mail,day) || !JusticeBook.Current(mail.Values,j) ||
                mail.Values.N("post_sent_day")!=month*30 || mail.Values.N("post_received_day")<=month*30 ||
                mail.Values.S("former")!=c.S("commission") || mail.Values.S("successor")!=successor.S("id") ||
                mail.Values.N("report_day")!=successor.N("report_day") ||
                !mail.Values.Refs.Contains(successor.S("report_notice")) || !mail.Values.Refs.Contains(c.S("petition_id")))
            {work.Text["waiting_for"]="dossier";return false;}
            work.Text["notice"]=mail.Id;
            work.Text["successor_order"]=successor.S("report_notice");
            work.Numbers["successor_report_day"]=successor.N("report_day");
            work.Numbers["dossier_received_day"]=mail.Values.N("post_received_day");
            return true;
        }
    }
}
