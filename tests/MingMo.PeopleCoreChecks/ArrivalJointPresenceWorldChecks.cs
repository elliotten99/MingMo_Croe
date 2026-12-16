using MingMo.Core;
using MingMo.Core.People.Nature;

internal static class ArrivalJointPresenceWorldChecks
{
    internal static void Run()
    {
        const string host="suzhou";
        var world=Game.OpenNew(new WorldOptions {StartYear=1640,Seed=0});
        world.AdvanceTo(240);
        var arrival=world.State;
        var allArrivals=arrival.Batches[8].SettledFlows.Select(id=>arrival.FlowPools[id])
            .Where(p=>p.Kind=="migration" && p.Status=="settled" && p.Destination==host).ToArray();
        var fromNanjing=allArrivals.Single(p=>p.Origin=="nanjing" && p.People==9);
        var fromSongjiang=allArrivals.Single(p=>p.Origin=="songjiang" && p.People==10);
        var tickets=new[]{fromNanjing.Id,fromSongjiang.Id};
        var starting=ResidentArrivalPresence.ReadJoint(arrival,tickets,8);
        Check(starting!=null && starting.Lower==19 && starting.Upper==19,
            "Both original arrivals must enter the same closed custody position.");
        var native=world.Save();
        var resumed=Game.Restore(native);
        Check(resumed.Save()==native,"D240 did not round-trip as the same original scenario.");
        world.AdvanceTo(270);
        resumed.AdvanceTo(270);
        Check(world.Save()==resumed.Save(),"The D240 to D270 continuation diverged after native restore.");
        var closed=resumed.State;
        var cutoff=closed.Batches[9];
        var departures=cutoff.PostedFlows.Select(id=>closed.FlowPools[id])
            .Where(p=>p.Kind=="migration" && p.Origin==host).Sum(p=>p.People);
        Check(cutoff.Regions[host].Deaths==1 && cutoff.OpeningBalances[host].People>19 && departures==0,
            "The fixture must have one anonymous death, no departure, and other residents who could bear the loss.");
        Check(!cutoff.Facts.TryGetValue(ResidentArrivalPresence.DirectedDepartureTopic,out var attribution) ||
            !attribution.Any(f=>f.S("region")==host),"The ordinary case unexpectedly assigned a departure to a particular arrival.");
        var left=ResidentArrivalPresence.Read(closed,fromNanjing.Id,9);
        var right=ResidentArrivalPresence.Read(closed,fromSongjiang.Id,9);
        Check(left.Lower==8 && left.Upper==9 && right.Lower==9 && right.Upper==10 &&
            left.HistoricalQualification.Count==1 && left.HistoricalQualification["qualification_unknown"]==9 &&
            right.HistoricalQualification.Count==1 && right.HistoricalQualification["qualification_unknown"]==10,
            "Each ticket must retain its genuine bounds and historical unknown qualification.");
        var before=resumed.StateHash();
        var joint=ResidentArrivalPresence.ReadJoint(closed,tickets,9);
        var reverse=ResidentArrivalPresence.ReadJoint(resumed.State,tickets.Reverse(),9);
        Check(joint!=null && reverse!=null && joint.AtMonth==9 && joint.Cutoff==cutoff.Id && joint.Region==host &&
            joint.Members.Keys.OrderBy(id=>id,StringComparer.Ordinal).SequenceEqual(tickets.OrderBy(id=>id,StringComparer.Ordinal)) &&
            joint.Lower==18 && joint.Upper==19 &&
            reverse.Lower==joint.Lower && reverse.Upper==joint.Upper && reverse.Cutoff==joint.Cutoff,
            "The joint lower bound double-charged one death or depended on enumeration order.");
        Check(resumed.StateHash()==before,"The evidentiary view consumed a resource or rewrote the World.");
        Console.WriteLine($"M8 Suzhou: {string.Join(", ",allArrivals.OrderBy(p=>p.Origin,StringComparer.Ordinal).Select(p=>p.Origin+" "+p.People))}.");
        Console.WriteLine($"M9 one anonymous death among {cutoff.OpeningBalances[host].People} opening residents; Nanjing 8–9, Songjiang 9–10, joint 18–19; all ticket qualifications unknown. Same after reverse ordering and D240 native restore; no resource posted.");
    }

    private static void Check(bool condition,string message)
    {
        if(!condition)throw new InvalidOperationException(message);
    }
}
