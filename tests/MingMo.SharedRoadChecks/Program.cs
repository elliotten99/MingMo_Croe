using MingMo.Core;

const string Crossing="segment/ferry:yangzhou:zhenjiang";
const long D=World.SecondsPerDay,Delay=210000;
static void Check(bool ok,string why)
{
    if(!ok)throw new InvalidOperationException(why);
}

// Forty authenticated obligations use three services across a single
// crossing. A distant letter must remain independent of this queue.
static World Open(bool physical,bool reverse=false)
{
    var o=new WorldOptions { StartYear=1627 };
    if(!physical)o.Parameters.Add("v5/atlas",new Record { Numbers={["enabled"]=0} });
    var claims=new List<(string Key,Record Value)>();
    foreach(var (from,to,count) in new[]{
        ("nanjing","jianghuai",16),("jianghuai","songjiang",12),("suzhou","jianghuai",12),("lingnan","southeast",1)})
        for(int i=0;i<count;i++)
        {
            string id=from=="lingnan"?"other":"batch"+claims.Count.ToString("D2");
            claims.Add(("v5/debt/"+id,new Record {
                Text={["from"]=from,["to"]=to,["route"]=from+">"+to,["claim"]=id},
                Numbers={["due_day"]=1,["silver"]=1,["start_second"]=123+count-i}
            }));
        }
    // Delay only Nanjing's first section. Its smaller ticket IDs will
    // reach Huai after the Suzhou batch. IDs also run backwards in each batch.
    if(physical)o.Parameters["v5/linkstop/river"]=new Record {
        Text={["segment"]="river:nanjing:zhenjiang"},Numbers={["from"]=500,["until"]=500+Delay}
    };
    if(reverse)claims.Reverse();
    foreach(var c in claims)o.Parameters.Add(c.Key,c.Value);
    return Game.OpenWorld(o);
}

static Record[] Tickets(World w) => w.ReadWorldDay().Rows
    .Where(p=>p.Key.StartsWith("due/batch",StringComparison.Ordinal))
    .Select(p=>p.Value).ToArray();

var legacy=Open(false);
legacy.AdvanceTo(1);
Check(Tickets(legacy).Count(r=>r.N("sent_day")==1)==40,"control did not exercise the three separate ceilings");
var w=Open(true);
var total=w.Conservation().N("silver");
w.AdvanceToSecond(122);
var opening=w.ReadWorldMap().Rows;
var corridors=opening[Crossing].Refs.Select(k=>opening[k].S("corridor")).Distinct().ToArray();
Check(opening["map"].N("enabled")==1 && corridors.Length==3 &&
      opening[Crossing].N("receiving_places")==Math.Min(opening["relay/nanjing"].N("booking_limit"),
                                                        opening["relay/jianghuai"].N("booking_limit")),
      "missing shared ferry or staffed shores");
var restored=Game.Restore(w.Save());
w.AdvanceTo(1);
var tickets=Tickets(w);
Check(tickets.Length==40 && tickets.All(x=>x.N("sent_day")==1 && x.N("held")==1),
      "a remote landing restricted departure or spent the principal");
Check(w.ReadWorldDay().Rows["due/other"].N("sent_day")==1,"unrelated sailing denied");
var first=w.ReadWorldMap().Rows;
Check(first[Crossing].N("chartered_on_services")==40 && opening[Crossing].N("chartered_on_services")==0,
      "map is early or inconsistent with charters");
foreach(var batch in tickets.GroupBy(t=>t.S("route")))
    Check(first["edge/"+batch.Key].N("reserved_at_close")==batch.Count(),"missing charter "+batch.Key);
var shuffled=Open(true,true);
shuffled.AdvanceTo(1);
Check(w.StateHash()==shuffled.StateHash(),"input order biased departures");

// Calculate each physical arrival independently of the planner's queue.
// Terminal work comes after a place is obtained, before money can be paid.
long Contact(Record r)=>r.N("start_second")+opening["edge/"+r.S("route")].N("model_movement_seconds")+
    (r.S("from")=="nanjing"?Delay:0);
var calls=tickets.Where(r=>r.S("to")=="jianghuai").OrderBy(Contact).ToArray();
Check(calls.Length==28 && calls.All(r=>Contact(r)/D==7) &&
      calls.Take(12).All(r=>r.S("from")=="suzhou") && calls.Skip(12).All(r=>r.S("from")=="nanjing"),
      "expected both services on D8");
const int Through=45;
const long Resume=8*D+8*3600;
int capacity=0;
for(int day=2;day<=Through;day++)
{
    if(day==8)
    {
        capacity=checked((int)w.ReadWorldMap().Rows["relay/jianghuai"].N("booking_limit"));
        Check(capacity>16 && capacity<calls.Length,"each line must fit alone and overflow together");
        long contact=Contact(calls[capacity]);
        string key="journey/due/"+calls[capacity].S("claim");
        w.AdvanceToSecond(contact-1);
        Check(w.ReadWorldTime().Rows[key].S("state")=="moving","wait before physical contact");
        w.AdvanceToSecond(contact);
        var leg=w.ReadWorldMap().Rows[key];
        Check(leg.S("waiting_site")=="huai" && leg.S("map_stage")=="await_handlers" &&
              leg.N("at_site_since")==contact && leg.N("handling_wait")==0,"missing stop at contact");
        restored.AdvanceToSecond(contact+1);
        restored=Game.Restore(restored.Save());
    }
    if(day==9)
    {
        string key="journey/due/"+calls[capacity].S("claim");
        w.AdvanceToSecond(Resume-1);
        var held=w.ReadWorldTime().Rows[key];
        Check(held.S("waiting_site")=="huai" && held.N("spendable")==0 &&
              held.N("handling_wait")==Resume-1-Contact(calls[capacity]),"overnight hold lost");
        w.AdvanceToSecond(Resume);
        Check(w.ReadWorldTime().Rows[key].S("map_stage")=="terminal_handover","missed morning shift");
    }
    w.AdvanceTo(day);
    var map=w.ReadWorldMap().Rows;
    var frame=w.ReadWorldDay().Rows;
    if(day==8)
    {
        shuffled.AdvanceTo(day);
        Check(shuffled.StateHash()==w.StateHash(),"input order biased the landing queue");
        var desk=frame["handling/jianghuai"];
        int overflow=calls.Length-capacity;
        Check(desk.N("opening")==capacity && desk.N("arrived")==calls.Length &&
              desk.N("ordinary")==capacity && desk.N("unserved")==overflow,"two independent receiving limits");
        var queue=frame.Where(p=>p.Key.StartsWith("waiting/") && p.Value.S("region")=="jianghuai")
            .ToDictionary(p=>p.Value.S("ticket"),p=>p.Value);
        Check(queue.Count==overflow,"missing or phantom waiting ticket");
        foreach(var r in calls.Skip(capacity))
        {
            string id="due/"+r.S("claim");
            var visit=queue[id];
            Check(visit.S("service")==r.S("route") && visit.S("site")=="huai" && visit.N("waiting")==1 &&
                  visit.N("observed_at")==Contact(r) && frame[id].N("held")==1 && frame[id].S("state")=="stopped" &&
                  map["journey/"+id].N("handling_wait")==day*D-Contact(r),"incorrect priority or custody "+id);
        }
        Check(map[Crossing].N("chartered_on_services")==40,"handover released a distant charter");
    }
    if(day==9)
    {
        var desk=frame["handling/jianghuai"];
        Check(desk.N("carried")==calls.Length-capacity && desk.N("ordinary")==desk.N("carried") &&
              desk.N("unserved")==0,"carry-over not served once");
        for(int i=0;i<calls.Length;i++)
        {
            var r=calls[i];
            long handover=opening["edge/"+r.S("route")].N("model_handover_seconds");
            long expected=(i<capacity?Contact(r):Resume)+handover;
            var paid=frame["due/"+r.S("claim")];
            Check(paid.N("arrived_at")==expected && paid.N("paid_day")==1+(expected-1)/D &&
                  paid.N("held")==0,"unloading or payment time "+r.S("claim"));
        }
    }
    // Until the month cut these are the ferry's only charters. Payment
    // starts the empty return trip. Advance one full reverse itinerary.
    if(day<30)
    {
        foreach(var batch in tickets.GroupBy(t=>t.S("route")))
        {
            var ticket=batch.First();
            long back=opening["edge/"+ticket.S("to")+">"+ticket.S("from")].N("scheduled_seconds");
            int away=batch.Count(t=>{
                long paidAt=frame["due/"+t.S("claim")].N("arrived_at");
                return paidAt==0 || paidAt+back>day*D;
            });
            Check(back>0 && map["edge/"+batch.Key].N("reserved_at_close")==away,
                  "charter return "+batch.Key+" D"+day);
        }
    }
    int joined=0;
    foreach(var (key,row) in map.Where(x=>x.Key.StartsWith("segment/",StringComparison.Ordinal)))
    {
        var lines=row.Refs.Select(k=>map[k].S("corridor")).Distinct().ToArray();
        if(lines.Length<2)continue;
        joined++;
        long booked=lines.Sum(k=>map["corridor/"+k].N("booked_at_close"));
        Check(row.N("services")==lines.Length && row.N("chartered_on_services")==booked &&
              row.Refs.Sum(k=>map[k].N("reserved_at_close"))==booked,"shared charters "+key+" D"+day);
    }
    var edges=map.Where(p=>p.Key.StartsWith("edge/")).Select(p=>p.Value);
    foreach(var group in edges.GroupBy(r=>r.S("origin")))
    {
        var relay=map["relay/"+group.Key];
        long booked=group.Sum(r=>r.N("reserved_at_close")),limit=relay.N("booking_limit");
        Check(relay.N("reserved_at_close")==booked && relay.N("overhang")==Math.Max(0,booked-limit) &&
              relay.N("free_at_close")==Math.Max(0,limit-booked),"origin balance "+group.Key+" D"+day);
    }
    Check(joined>0 && w.Conservation().N("silver")==total,"shared resources missing or silver drift");
    foreach(var t in tickets)
    {
        var row=frame["due/"+t.S("claim")];
        Check(row.N("funded")==1 && row.N("held")== (row.N("paid_day")==0?1:0),
            "lost principal "+t.S("claim")+" D"+day);
    }
    if(day==4)
    {
        restored.AdvanceToSecond(3*D+124);
        restored=Game.Restore(restored.Save());
    }
}
restored.AdvanceTo(Through);
Check(w.StateHash()==restored.StateHash(),"read or restore reallocated capacity");
var settled=Tickets(w);
var other=w.ReadWorldDay().Rows["due/other"];
Check(settled.Length==40 && settled.All(x=>x.N("paid_day")>x.N("sent_day") && x.N("held")==0 &&
      x.N("funded")==1 && x.S("state")=="paid") && other.N("held")==0 &&
      other.N("arrived_at")==other.N("start_second")+opening["edge/"+other.S("route")].N("scheduled_seconds"),
      "missing payment or unrelated sailing delayed");
Console.WriteLine($"PASS 40 departed D1, Huai D8 received {capacity}/28, {28-capacity} waited until D9, last batch payment D{settled.Max(x=>x.N("paid_day"))}");
