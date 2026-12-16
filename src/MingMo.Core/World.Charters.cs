using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string Homeward="homeward/";

        // A charter belongs to the dispatching households. A buyer sending
        // the price back uses the same charter; delivery does not notify its
        // owner's home office or release equipment there.
        private Dictionary<string,long> OriginBookings(WorldState book,DomainState frame)
        {
            var held=new Dictionary<string,long>(StringComparer.Ordinal);
            void Keep(string edge,long amount)
            {
                if(amount==0)return;
                held.TryGetValue(edge,out long n);
                held[edge]=checked(n+amount);
            }
            foreach(var pool in book.FlowPools.Values.Where(x=>x.Status=="in_transit" && x.Route.Count>0))
            {
                var outbound=ReturningPayment(pool)?book.FlowPools[pool.Basis]:pool;
                long places=outbound.Kind=="migration"?
                    frame.Rows[FreightLine+outbound.Id].N("charter_units",outbound.Load):outbound.Load;
                Keep(outbound.Route[0],places);
            }
            foreach(var pair in WithPrefix(frame,DailyRoad))
                Keep(pair.Key.Substring(DailyRoad.Length),pair.Value.N("load"));
            foreach(var pair in WithPrefix(frame,Homeward))
                Keep(pair.Value.S("charter"),pair.Value.N("places"));
            foreach(var pair in WithPrefix(frame,WorkOffer))
                Keep(pair.Value.S("service"),pair.Value.N("places"));
            foreach(var pair in WithPrefix(frame,Outstation))
                if(pair.Value.S("phase")!="home")
                    Keep(pair.Value.S("service"),pair.Value.N("places"));
            return held;
        }

        private static bool ReturningPayment(FlowPool f)=>f.Kind=="payment" || f.Kind=="repair_payment";

        private Dictionary<string,long> HeldLines(WorldState book,DomainState frame)
        {
            var held=new Dictionary<string,long>(StringComparer.Ordinal);
            void Occupy(string edge,long count)
            {
                string line=opening.Routes[edge].Corridor;
                held.TryGetValue(line,out long n);
                held[line]=checked(n+count);
            }
            if(atlas!=null)
            {
                foreach(var item in OriginBookings(book,frame))Occupy(item.Key,item.Value);
                return held;
            }
            foreach(var pool in book.FlowPools.Values.Where(p=>p.Status=="in_transit"))
            {
                int passed=checked((int)frame.Rows[FreightLine+pool.Id].N("leg"));
                foreach(string edge in pool.Route.Skip(passed))Occupy(edge,pool.Load);
                if(IsTrade(pool.Kind)||pool.Kind=="repair_purchase")
                    foreach(string edge in pool.ReturnRoute)Occupy(edge,1);
            }
            foreach(var pair in WithPrefix(frame,DailyRoad))
                Occupy(pair.Key.Substring(DailyRoad.Length),pair.Value.N("load"));
            return held;
        }

        private string[] ReturnLegs(IEnumerable<string> route)=>route.Reverse().Select(edge=>
        {
            var leg=opening.Routes[edge];
            return leg.Destination+">"+leg.Origin;
        }).ToArray();

        private void ReturnCharter(DomainState plan,string ticket,IReadOnlyList<string> route,long places,long at)
        {
            if(places<=0 || route.Count==0)return;
            var row=new Record { Text={["charter"]=route[0],["ticket"]=ticket},
                Numbers={["places"]=places,["left_at"]=at} };
            row.Refs.AddRange(ReturnLegs(route));
            plan.Rows.Add(Homeward+Key(ticket,Number(at)),row);
        }

        private void ResumeCharters(int day,DomainState prior,DomainState plan)
        {
            foreach(var item in WithPrefix(prior,Homeward))
            {
                var row=item.Value;
                var progress=Position(row.Refs,row.N("left_at"),CloseAt(day));
                if(progress.Remaining!=0)plan.Rows.Add(item.Key,row);
                else Add(plan.Row("returned/"+row.S("charter")),"places",row.N("places"));
            }
        }

        private void ReadCharters(DomainState view)
        {
            foreach(var item in WithPrefix(LatestClose.Domains[DayFrame],Homeward))
            {
                var row=EnvironmentRules.CloneRecord(item.Value);
                DescribePassage(row,Position(row.Refs,row.N("left_at"),ElapsedSeconds));
                view.Rows.Add(item.Key,row);
            }
        }
    }
}
