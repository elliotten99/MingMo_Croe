using System;

namespace MingMo.Core.Continuity
{
    // The local office receives an order and a separate, locally filed return.
    // Neither an assessment in the economic ledger nor a cabinet vote is mail.
    public static class LevyOffice
    {
        internal const string Topic="civil_levy_order";

        internal static bool Delivered(Observation note,int day)
        {
            if(note==null || note.Status!="received" || note.SourceMonth!=(day-1)/30 ||
               note.ReceivedMonth!=note.SourceMonth+1)return false;
            long receipt=note.Values.N("post_received_day");
            return note.Values.N("post_sent_day")==30L*note.SourceMonth &&
                receipt>30L*note.SourceMonth && receipt<day && note.Values.N("post_readable_day")==receipt+1 &&
                day<=note.Values.N("post_expires_day",long.MaxValue);
        }

        // Revalidate at use as well as at filing. A reinstated authority
        // cannot silently inherit a mandate from an earlier tenure.
        public static bool Authorized(Observation order,Jurisdiction authority,int day)
        {
            if(day<1 || authority==null || !Delivered(order,day) || order.Topic!=Topic)return false;
            var v=order.Values;
            int period=order.SourceMonth+1;
            return order.Recipient=="region:"+authority.Region && order.Source=="polity:"+authority.Collector &&
                v.S("region")==authority.Region && v.S("controller")==authority.Controller &&
                v.S("collector")==authority.Collector && v.N("collector_since",-1)==authority.CollectorSince &&
                v.N("controller_since",-1)==authority.ControllerSince && v.N("effective_from")==period &&
                v.N("valid_until")==period && v.N("limit")>0 && v.S("purpose")=="civil_levy" &&
                v.S("basis").Length!=0 && v.Refs.Count==1;
        }

        internal static bool Filed(Observation report,Observation order)
        {
            var v=report.Values;
            return report.Topic=="regional_return" && report.Source==order.Recipient &&
                report.Recipient==report.Source && report.BatchId==order.BatchId &&
                v.S("region")==order.Values.S("region") && v.S("controller")==order.Values.S("controller") &&
                v.S("collector")==order.Values.S("collector") && v.N("as_of")==report.SourceMonth;
        }

        // Qualified public staff are already held out of household output.
        // The canal books its own crew, but also occupies a local office seat.
        // Remaining light-duty attendance is bounded by the shared health cut.
        internal static void Staff(Record desk,Record local,Account residents,long seats,
            long civic,long market,long specialty,long appointments,bool useClerks)
        {
            long fit=Math.Max(0,local.N("house_light_limit", local.N("house_light_fit"))-local.N("house_work_cap")-local.N("house_care_hold"));
            long assigned=Math.Min(residents.QualifiedServiceWorkers,local.N("house_qualified_present"));
            long present=Math.Min(Math.Min(seats,assigned),fit);
            long reserved=checked(civic+market+appointments+local.N("canal_office"));
            long free=Math.Max(0,present-reserved);
            long available=Math.Min(free,Math.Max(0,residents.ClericalServiceWorkers-specialty));
            desk.Numbers["available_clerical"]=available;
            long clerks=useClerks?available:0;
            // Same synthetic ordinary/specialty distinction as Economy.Assess.
            long general=Math.Min(free,checked(free/3+(free%3==0?0:1)+residents.CivilCapacityBonus));
            var n=desk.Numbers;
            n["assigned"]=assigned;
            n["present"]=present;
            n["civic"]=civic;
            n["market"]=market;
            n["appointments"]=appointments;
            n["canal"]=local.N("canal_office");
            n["free"]=free;
            n["general"]=general;
            n["clerical"]=Math.Min(free-general,clerks);
        }

        // A synthetic monetary unit takes a review shift and a subsequent
        // service shift. Yesterday's reviewed cases take precedence. No new
        // review may also be served on this cut, even with spare staff.
        internal static void Schedule(Record desk,int day,long seconds,long limit=long.MaxValue)
        {
            long capacity=Math.Min(limit,desk.N("general")+desk.N("clerical"));
            long waiting=desk.N("verified")-desk.N("served");
            long serve=Math.Min(waiting,capacity);
            long verify=Math.Min(desk.N("target")-desk.N("verified"),capacity-serve);
            long used=checked(verify+serve);
            if(verify<0 || serve<0 || used>desk.N("free"))throw new InvalidOperationException("Invalid levy shift");
            var n=desk.Numbers;
            n["review_today"]=verify;
            n["service_today"]=serve;
            n["clerical_today"]=Math.Max(0,used-desk.N("general"));
            n["verified"]+=verify;
            n["served"]+=serve;
            n["worked_seconds"]=checked(n["worked_seconds"]+used*seconds);
            if(verify>0)n["review_day"]=day;
            if(serve>0)n["service_day"]=day;
            desk.Text["status"]=used!=0?"working":desk.N("served")==desk.N("target")?"awaiting_settlement":"no_shift";
        }
    }
}
