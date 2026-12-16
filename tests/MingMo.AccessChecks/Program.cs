using MingMo.Core;

const long D=World.SecondsPerDay;
const string edge="nanjing>jianghuai", segment="river:nanjing:zhenjiang", corridor="jianghuai:nanjing";
static void Expect(bool ok, string why)
{
    if (!ok) throw new InvalidDataException(why);
}

// The monthly announcement, route interval and interrupted first section
// describe the same outbound obstacle. Never override an existing commitment.
foreach(string mode in new[]{"entry","route","monthly","release","in_transit"})
{
    var request=new WorldOptions{StartYear=1627};
    long from=mode=="in_transit"?30*D+1:0;
    long until=mode=="release"?30*D:360*D;
    if(mode=="monthly")
        request.Parameters.Add("corridor_closure/"+corridor,new Record { Numbers={["first_month"]=1,["last_month"]=12} });
    else if(mode=="route")
        request.Parameters.Add("v5/closure/sample",new Record { Text={["corridor"]=corridor}, Numbers={["from"]=from,["until"]=until} });
    else
        request.Parameters.Add("v5/linkstop/sample",new Record { Text={["segment"]=segment}, Numbers={["from"]=from,["until"]=until} });

    var w=Game.OpenWorld(request);
    w.AdvanceTo(30);
    var quote=w.ReadMapRoute("nanjing","jianghuai");
    bool blocked=from<=30*D && 30*D<until;
    var map=w.ReadWorldMap().Rows;
    var cut=w.ReadWorldDay().Rows;
    var bag=cut.Single(x=>x.Key.StartsWith("post/bag/1/nanjing/jianghuai/",StringComparison.Ordinal)).Value;
    Expect(bag.Refs.Count>0 && quote.N("reachable")==1 && quote.Refs.Count==(blocked?2:1),"missing known service");
    Expect(quote.Refs.SequenceEqual(Enumerable.Range(0,(int)bag.N("legs")).Select(k=>"edge/"+bag.S("post_edge/"+k))),
           "actual mail ignored the route available at dispatch "+mode);
    Expect(map.ContainsKey("closed/"+edge)==blocked && map["edge/"+edge].N("closed_at_entry")== (blocked?1:0),
           "different entry conditions on map and clock");
    var copy=Game.Restore(w.Save());
    w.AdvanceTo(31);
    var order=w.ReadWorldDay().Rows;
    Expect(order.ContainsKey("trade/post/"+edge)==(mode=="release"),"cloth booked an inaccessible departure "+mode);
    if(mode=="in_transit")
    {
        var p=w.ReadWorldMap().Rows.Single(k=>k.Key.StartsWith("route/post/bag/1/nanjing/jianghuai/",StringComparison.Ordinal)).Value;
        Expect(p.S("route")==edge && p.N("stopped")==D-1 && p.N("elapsed")==1 && p.S("state")=="stopped",
               "the in-flight carrier knew a future interruption");
    }
    else
    {
        int due=checked((int)(30+quote.N("service_days")));
        w.AdvanceTo(due-1);
        var before=w.State;
        Expect(bag.Refs.All(id=>before.SignalPools[id].Status=="pending"),"early mail");
        w.AdvanceTo(due);
        var after=w.State;
        Expect(bag.Refs.All(id=>after.SignalPools[id].Values.N("post_received_day")==due),"missing diverted receipts");
    }
    copy.AdvanceTo(w.Day);
    Expect(copy.StateHash()==w.StateHash(),"restore lost active departure policy");
    Console.WriteLine($"PASS {mode} legs={bag.N("legs")} service={quote.N("service_days")} letters={bag.Refs.Count}");
}

// With no usable detour, the desk retains a posted bag. A temporary
// obstruction cannot be treated as a permanently disconnected sender.
{
    var request=new WorldOptions{ StartYear=1627 };
    foreach(var route in Geography.Create(request).Routes.Values.Where(r=>r.Origin=="nanjing"))
        request.Parameters.Add("v5/closure/"+route.Id,new Record {
            Text={["corridor"]=route.Corridor},Numbers={["from"]=29*D,["until"]=35*D} });
    var w=Game.OpenWorld(request);
    w.AdvanceTo(30);
    var letter=w.ReadWorldDay().Rows.SingleOrDefault(p=>
        p.Key.StartsWith("post/bag/1/nanjing/jianghuai/",StringComparison.Ordinal));
    Expect(letter.Value!=null && letter.Value.Refs.Count>0,"temporary isolation discarded an undelivered bag");
    var key="route/"+letter.Key;
    w.AdvanceToSecond(35*D-1);
    var line=w.ReadWorldMap().Rows[key];
    Expect(line.S("state")=="stopped" && line.N("elapsed")==0 && line.N("stopped")==5*D-1 &&
           line.N("waiting_at_origin")==1,"bag lost its place at the origin");
    var copy=Game.Restore(w.Save());
    w.AdvanceTo(35);
    Expect(w.ReadWorldMap().Rows[key].S("state")=="moving","the reopened service was not used");
    long duration=w.ReadWorldMap().Rows["edge/"+edge].N("scheduled_seconds");
    w.AdvanceToSecond(35*D+duration-1);
    var prior=w.State;
    Expect(letter.Value.Refs.All(id=>prior.SignalPools[id].Status=="pending"),"held mail arrived early");
    w.AdvanceToSecond(35*D+duration);
    copy.AdvanceToSecond(w.ElapsedSeconds);
    var after=w.State;
    Expect(w.StateHash()==copy.StateHash() && letter.Value.Refs.All(id=>
           after.SignalPools[id].Values.N("post_arrived_at")==35*D+duration &&
           after.SignalPools[id].Values.N("post_stopped_seconds")==5*D),"mail duplicated or failed to arrive after isolation");
    Console.WriteLine("PASS waiting at the origin and delivery after isolation");
}
