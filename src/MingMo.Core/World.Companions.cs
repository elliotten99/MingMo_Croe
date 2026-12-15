using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // A received firsthand report can be paired with a local, already
        // signed manifest. Never project a later order, closure or acceptance.
        private static long Outstanding(Record r)=>Math.Max(0,r.N("silver")-r.N("funded"));

        private static long NearObligations(DomainState at,string home,int day)
        {
            return WithPrefix(at,DebtLine).Where(p=>p.Value.S("from")==home &&
                p.Value.N("sent_day")==0 && p.Value.N("due_day")<=day+2L).Sum(p=>Outstanding(p.Value));
        }

        private static void PairManifest(DomainState at,Record quote,int day,long places)
        {
            if(quote.Refs.Count!=1 || places<=1)return;
            string edge=quote.S("service"),home=quote.S("origin");
            // Day of receipt, one actual preparation shift, then the first
            // contracted departure. Its principal remains the payer's money.
            var entries=WithPrefix(at,DebtLine).Where(p=>p.Value.S("from")==home &&
                p.Value.S("route")==edge && p.Value.N("sent_day")==0 && p.Value.N("due_day")==day+2L)
                .OrderBy(p=>DispatchTime(p.Value)).ThenBy(p=>p.Key,StringComparer.Ordinal);
            foreach(var p in entries)
            {
                int second=DispatchTime(p.Value);
                if(quote.N("expected_units")>=places-1 ||
                   quote.N("expected_units")>0 && second!=quote.N("muster_second"))break;
                quote.Numbers["muster_second"]=second;
                quote.Numbers["departure_at"]=checked(CloseAt(day+1)+second);
                long i=quote.N("expected_units");
                quote.Text["manifest/"+Number(i)]=p.Key;
                Add(quote,"expected_units",1);
                Add(quote,"expected_silver",p.Value.N("silver"));
                Add(quote,"expected_work",HandlingCost.Seconds("money"));
            }
        }

        // At the dispatch cut, only physically launched consignments count.
        // An unfunded or cancelled promise cannot create an arrival or a fee.
        private static void MatchCompanions(int day,DomainState plan,Record crew)
        {
            long when=crew.N("departure_at");
            if(when<=CloseAt(day-1) || when>CloseAt(day))return;
            string edge=crew.S("service");
            for(long i=0;i<crew.N("expected_units");i++)
            {
                string key=crew.S("manifest/"+Number(i));
                var ticket=plan.Rows[key];
                if(ticket.S("route")!=edge || ticket.N("sent_day")!=day ||
                    CloseAt(day-1)+DispatchTime(ticket)!=when)continue;
                ticket.Text["accompanied_by"]=Outstation+edge;
                ticket.Numbers["accompanied_at"]=when;
                crew.Text["joined/"+Number(crew.N("joined_units"))]=key;
                Add(crew,"joined_units",1);
            }
        }

        private static void CheckCompanions(DomainState frame,Record crew,long now)
        {
            long count=crew.N("expected_units"),start=crew.N("departure_at");
            if(count<0 || count>frame.Rows.Count || crew.N("joined_units")<0 || crew.N("joined_units")>count ||
                (count==0?start!=0:start!=crew.N("started_at")+crew.N("muster_second")))
                throw new InvalidDataException("Invalid companion reservation");
            var keys=new HashSet<string>(StringComparer.Ordinal);
            long actual=0,value=0;
            for(long i=0;i<count;i++)
            {
                string key=crew.S("manifest/"+Number(i));
                if(!keys.Add(key) || !key.StartsWith(DebtLine,StringComparison.Ordinal) ||
                    !frame.Rows.TryGetValue(key,out var row) || row.S("route")!=crew.S("service") ||
                    CloseAt(row.N("due_day")-1)+DispatchTime(row)!=start)
                    throw new InvalidDataException("Invalid accompanying manifest");
                value=checked(value+row.N("silver"));
                if(start>now || row.N("sent_day")!=row.N("due_day"))continue;
                if(crew.S("joined/"+Number(actual))!=key || row.N("accompanied_at")!=start ||
                   row.S("accompanied_by")!=Outstation+crew.S("service"))
                    throw new InvalidDataException("Unverified travelling companion");
                actual++;
            }
            if(actual!=crew.N("joined_units") || value!=crew.N("expected_silver"))
                throw new InvalidDataException("Mismatched accompanying principal");
        }

        // A foreman's knowledge changes at the counter, or on physical return.
        // Staff labour at a distant station is not an instant remote report.
        private static void ReceiveService(DomainState frame,Record job,long at,bool travelling)
        {
            var manager=frame.Rows[job.S("sponsor_seat")];
            if(manager.S("id")!=job.S("manager") || manager.S("region")!=job.S("employer"))
                throw new InvalidOperationException("Service has no responsible sponsor");
            long served=job.N("helped");
            Add(manager,"service_units",served);
            Add(manager,"spent_wages",job.N("paid"));
            Add(manager,served>0?"helped":"failed",1);
            manager.Numbers["last_receipt_at"]=at;
            manager.Numbers["last_completed_units"]=served;
            manager.Text["last_result"]=served==0?"no_service":"served";
            manager.Text["last_channel"]=travelling?"returning_party":"local_shift";
            manager.Text["last_site"]=job.S("site");
        }

        private static void RememberInterview(DomainState frame,Record shift,int day)
        {
            var manager=frame.Rows[shift.S("sponsor_seat")];
            long declined=0;
            for(long i=1;i<=shift.N("offered");i++)
            {
                long slot=shift.N("slot/"+Number(i));
                string key=Member+Key(shift.S("employer"),"household",Number(slot));
                if(!frame.Rows.TryGetValue(Recruitment+key,out var answer) || answer.S("choice")=="join")continue;
                Add(manager,"declined",1);
                declined++;
                manager.Numbers["refused/"+Number(slot)]=day;
            }
            if(declined>0)manager.Numbers["last_refusal"]=day;
            if(shift.N("hands")==0 && declined>0)
            {
                manager.Text["last_result"]="refused";
                manager.Numbers["last_receipt_at"]=CloseAt(day);
                manager.Text["last_site"]=shift.S("site");
            }
        }
    }
}
