using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string AtCounter="landing/", Waybill="landing_mail/", HeardAtHome="heard_at_home/";

        // The messenger retraces the travelled prefix only. A call inland
        // cannot start at the far port. A messenger has no freight to unload.
        private Passage StationPassage(Record address,bool back,long departure,long now)
        {
            if(now<departure || address.Refs.Count==0)throw new InvalidDataException("Invalid station journey");
            var p=new Passage {Start=departure,Edge=""};
            long wall=departure;
            var parts=new List<(string Edge,Spatial.Atlas.Step Step)>();
            for(int j=0;j<address.Refs.Count;j++)
            {
                string edge=address.Refs[j];
                var path=atlas.Routes[edge];
                int n=j+1==address.Refs.Count?checked((int)address.N("step")+1):path.Steps.Length;
                if(n<1 || n>path.Steps.Length || j+1==address.Refs.Count && path.Steps[n-1].End!=address.S("site"))
                    throw new InvalidDataException("Unreachable station");
                for(int i=0;i<n;i++)parts.Add((edge,path.Steps[i]));
            }
            if(back)
            {
                parts.Reverse();
                for(int i=0;i<parts.Count;i++)
                {
                    var part=parts[i];
                    var e=opening.Routes[part.Edge];
                    string reverse=e.Destination+">"+e.Origin;
                    var r=atlas.Routes[reverse].Steps.Single(s=>s.Link==part.Step.Link && s.Start==part.Step.End);
                    parts[i]=(reverse,r);
                }
            }
            p.Remaining=parts.Sum(x=>(long)x.Step.Seconds);
            string prior="";
            foreach(var part in parts)
            {
                if(prior!=part.Edge)
                {
                    if(prior!="")p.Leg++;
                    p.LegWork=atlas.Routes[part.Edge].Steps.TakeWhile(s=>s.Link!=part.Step.Link).Sum(s=>(long)s.Seconds);
                    prior=part.Edge;
                }
                closedAt.TryGetValue(part.Edge,out var corridor);
                segmentStops.TryGetValue(part.Step.Link,out var link);
                long ran=Through(departure,now,part.Step.Seconds,corridor,link,ref wall,ref p.Lost,out bool stopped);
                p.LegWork+=ran;
                p.Elapsed+=ran;
                p.Remaining-=ran;
                if(ran<part.Step.Seconds)
                {
                    p.Edge=part.Edge;
                    p.Waiting=stopped;
                    return p;
                }
            }
            p.Leg++;
            p.LegWork=0;
            return p;
        }

        private static string StationAddress(Record r)=>Key(r.S("site"),string.Join(",",r.Refs));

        // Only the declared contents of the waiting consignment enter
        // this quotation. There is no access to the recipient's wealth.
        private long DeclaredStake(Record visit,DomainState frame)
        {
            var ticket=frame.Rows[visit.S("ticket")];
            long units=visit.N("waiting");
            long value=ticket.N("silver");
            if(visit.S("ticket").StartsWith(FreightLine,StringComparison.Ordinal))
            {
                var f=state.FlowPools[ticket.Refs[0]];
                value=Math.Max(value,f.Silver);
            }
            long remaining=checked(value*units/Math.Max(1,visit.N("units")));
            return Math.Max(units,remaining);
        }

        private void CloseLandingMail(int day,DomainState prior,DomainState frame)
        {
            long now=CloseAt(day);
            foreach(var pair in WithPrefix(prior,HeardAtHome))
            {
                var heard=pair.Value;
                if(heard.N("expires_at")>=now)frame.Rows.Add(pair.Key,heard);
            }
            foreach(var pair in WithPrefix(prior,Waybill))
            {
                var packet=pair.Value;
                var pos=StationPassage(packet,true,packet.N("sent_at"),now);
                if(pos.Remaining!=0)
                {
                    frame.Rows.Add(pair.Key,packet);
                    continue;
                }
                string key=HeardAtHome+StationAddress(packet);
                if(frame.Rows.TryGetValue(key,out var recent) && recent.N("sent_at")>=packet.N("sent_at"))continue;
                var copy=EnvironmentRules.CloneRecord(packet);
                copy.Numbers["delivered_at"]=pos.Arrival;
                copy.Numbers["delivery_stop"]=pos.Lost;
                copy.Numbers["read_day"]=day+1;
                // An old report is evidence of past trouble only. A reply
                // window follows the observed journey, not a calendar year.
                copy.Numbers["expires_at"]=checked(pos.Arrival+2*pos.Elapsed+SecondsPerDay);
                frame.Rows[key]=copy;
            }

            // Only the people actually waiting there observe a shortage.
            // They can send a notice on the separate post; later clearance
            // must make a second physical journey, including any interruption.
            var open=WithPrefix(frame,WaitingLine).Where(x=>x.Value.N("waiting")>0)
                .GroupBy(x=>StationAddress(x.Value),StringComparer.Ordinal);
            foreach(var g in open)
            {
                var sample=g.First().Value;
                var r=new Record {Text={
                        ["site"]=sample.S("site"),["region"]=sample.S("region"),["origin"]=sample.S("origin"),
                        ["service"]=sample.Refs[0],["source"]=g.First().Key,["state"]="stranded"},
                    Numbers={["step"]=sample.N("step"),["observed_at"]=g.Min(x=>x.Value.N("observed_at")),
                        ["waiting"]=g.Sum(x=>x.Value.N("waiting"))}};
                r.Refs.AddRange(sample.Refs);
                r.Numbers["handling_seconds"]=g.Sum(x=>checked(HandlingCost.Seconds(x.Value.S("kind"))*x.Value.N("waiting")));
                r.Numbers["declared_stake"]=g.Sum(x=>DeclaredStake(x.Value,frame));
                r.Numbers["ordinary_available"]=frame.Rows[StationBook+sample.S("region")].N("opening");
                if(prior.Rows.TryGetValue(AtCounter+g.Key,out var last))
                {
                    r.Numbers["sent_at"]=last.N("sent_at");
                    r.Numbers["next_review"]=last.N("next_review");
                }
                if(last==null || now>=r.N("next_review") || last.N("waiting")!=r.N("waiting"))
                {
                    long length=StationPassage(r,true,now,now).Remaining;
                    r.Numbers["sent_at"]=now;
                    r.Numbers["next_review"]=checked(now+length*2);
                    frame.Rows.Add(Waybill+g.Key+"/"+Number(day),EnvironmentRules.CloneRecord(r));
                }
                frame.Rows.Add(AtCounter+g.Key,r);
            }
            foreach(var pair in WithPrefix(prior,AtCounter))
            {
                if(frame.Rows.ContainsKey(pair.Key))continue;
                var done=EnvironmentRules.CloneRecord(pair.Value);
                done.Text["state"]="cleared";
                done.Numbers["waiting"]=0;
                done.Numbers["observed_at"]=done.Numbers["sent_at"]=now;
                frame.Rows.Add(Waybill+StationAddress(done)+"/"+Number(day),done);
            }
        }

        private void ReadStationMail(DomainState view)
        {
            var closed=LatestClose.Domains[DayFrame];
            foreach(string prefix in new[]{WaitingLine,StationBook,AtCounter,HeardAtHome})
                foreach(var pair in WithPrefix(closed,prefix))
                    view.Rows.Add(pair.Key,EnvironmentRules.CloneRecord(pair.Value));
            foreach(var pair in WithPrefix(closed,Waybill))
            {
                var r=EnvironmentRules.CloneRecord(pair.Value);
                string status=r.S("state");
                var pos=StationPassage(r,true,r.N("sent_at"),ElapsedSeconds);
                DescribePassage(r,pos);
                r.Text["reported"]=status;
                if(pos.Remaining==0)r.Text["state"]="await_receipt";
                view.Rows.Add(pair.Key,r);
            }
        }
    }
}
