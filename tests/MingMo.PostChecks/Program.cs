using MingMo.Core;
using System.Reflection;

internal static class Program
{
    const string Song="region:songjiang", Su="region:suzhou", Ming="polity:ming";
    const string Offer="regional_offer", Fiscal="regional_return";
    static void Check(bool ok,string failure)
    {
        if(!ok)throw new Exception(failure);
    }

    static Observation Letter(World world,string topic,string recipient,int source=1) =>
        world.State.SignalPools.Values.Single(o=>o.SourceMonth==source && o.Source==Song &&
            o.Topic==topic && o.Recipient==recipient);

    static WorldOptions Closure(string corridor,long until) => new WorldOptions {
        // Fixed 5+12 day journey and nine-day detour in the interruption controls.
        Parameters={["v5/atlas"]=new Record{Numbers={["enabled"]=0}},
            // Start one second after dispatch. Later bags may choose a detour.
            ["v5/closure/post"]=new Record{Text={["corridor"]=corridor},
                Numbers={["from"]=30L*World.SecondsPerDay+1,["until"]=until}}}
    };

    static void Receipt()
    {
        const string group="group:wage:songjiang:textile_workers";
        var ordinary=Game.OpenNew(new WorldOptions(),Game.WorldBaseline);
        ordinary.AdvanceTo(31);
        Check(ordinary.ReadWorldDay().Rows["local/songjiang"].N("harvest_gap")>0 &&
            !ordinary.View(group).Any(o=>o.Topic=="worker_food_offer"),"reserved grain was advertised for private sale");
        // Isolate delivery from the ordinary opening's seasonal reserve.
        // This paired seller has actual grain above the fixed reserve.
        var source=new WorldOptions();
        source.Parameters.Add("v5/grain/horizon",new Record{Numbers={["enabled"]=0}});
        var world=Game.OpenNew(source,Game.WorldBaseline);
        world.AdvanceTo(30);
        var offer=Letter(world,Offer,Su);
        string id=offer.Id;
        var other=Letter(world,"fiber_offer",Su);
        world.WithholdStatistic(other.Id,"withhold-fiber");
        world.AdvanceTo(31);
        Check(!world.View(Su).Any(o=>o.Id==id),"two days of travel required");
        Check(world.View(Song).Any(o=>o.Topic==Fiscal && o.Source==Song),"one-day local handover missing");
        var privateOffer=world.View(group).Single(o=>o.Topic=="worker_food_offer");
        Check(!world.View(Song).Any(o=>o.Id==privateOffer.Id) &&
            !world.Recall(Song,2,null).Any(o=>o.Id==privateOffer.Id),"direct offer leaked");
        var token=world.CommitDayPhase(32,"P1",world.DayPhaseToken()).ResultToken;
        var resumed=Game.Restore(world.Save());
        Check(!resumed.View(Su).Any(o=>o.Id==id) && !resumed.Recall(Su,2,null).Any(o=>o.Id==id),
            "P1 exposed arrival");
        resumed.CommitDayPhase(32,"P2",token);
        resumed.CommitDayPhase(32,"P2",token);
        world.AdvanceTo(32);
        Check(world.StateHash()==resumed.StateHash(),"receipt checkpoint or duplicate P2");
        var receipt=world.View(Su).Single(o=>o.Id==id);
        var v=receipt.Values;
        Check(receipt.ReceivedMonth==2 && v.N("post_sent_day")==30 && v.N("post_received_day")==32 &&
            v.N("post_readable_day")==33 && v.N("post_window_start")==1 && v.N("post_window_end")==30 &&
            v.S("post_edge/0")=="songjiang>suzhou","receipt times or edge");
        Check(world.Recall(Su,2,Offer).Single(o=>o.Id==id).Values.N("post_received_day")==32 &&
            !world.Recall(Su,1,null).Any(o=>o.Id==id) && !world.View(Song).Any(o=>o.Id==id),
            "rolling recall or address");
        world.AdvanceTo(60);
        var closed=world.State;
        Check(closed.Batches[2].ReachedStatistics.Count(k=>k==id)==1 &&
            closed.SignalPools[id].Values.N("post_received_day")==32 && closed.SignalPools[other.Id].Status=="withheld" &&
            !closed.Batches[2].ReachedStatistics.Contains(other.Id),"monthly index replayed or invented a receipt");
    }

    static void Unreachable()
    {
        var options=new WorldOptions();
        options.BlockedRoutes.AddRange(new[]{"songjiang>suzhou","songjiang>jianghuai","songjiang>southeast"});
        var w=Game.OpenNew(options,Game.WorldBaseline);
        w.AdvanceTo(60);
        var notice=Letter(w,"civil_alignment",Ming);
        Check(notice.Status=="undeliverable" && notice.Values.N("post_sent_day")==0 &&
            !w.View(Ming).Any(o=>o.Id==notice.Id),"invented dispatch without any outgoing road");
    }

    static void Interrupt()
    {
        // Songjiang to Jianghuai takes 5 days. The next leg to Shuntian
        // is shut until day 60, then requires its full remaining 12 days.
        var w=Game.OpenNew(Closure("jianghuai:shuntian",60L*World.SecondsPerDay),Game.WorldBaseline);
        w.AdvanceTo(60);
        var report=Letter(w,Fiscal,Ming);
        Check(report.Status=="pending" && !w.View(Ming).Any(o=>o.Id==report.Id) &&
            !w.State.Batches[2].ReachedStatistics.Contains(report.Id),"month-end bypassed blocked second leg");
        w.AdvanceTo(71);
        Check(!w.Recall(Ming,3,Fiscal).Any(o=>o.Id==report.Id),"partial journey counted twice");
        var resumed=Game.Restore(w.Save());
        resumed.AdvanceTo(72);
        var arrived=resumed.Recall(Ming,3,Fiscal).Single(o=>o.Id==report.Id);
        Check(arrived.ReceivedMonth==3 && arrived.Values.N("post_stopped_days")==25 &&
            arrived.Values.N("post_stopped_seconds")==25L*World.SecondsPerDay &&
            arrived.Values.N("post_received_day")==72,"lost segment or closure days");
    }

    static void Late()
    {
        var w=Game.OpenNew(Closure("songjiang:suzhou",120L*World.SecondsPerDay+1),Game.WorldBaseline);
        w.AdvanceTo(121);
        var first=Letter(w,Offer,Su);
        var fresh=w.View(Su).Single(o=>o.Topic==Offer && o.Source==Song);
        Check(first.Status=="pending" && fresh.SourceMonth==3 && fresh.Values.N("post_received_day")==99,"later dispatch did not take open detour");
        w.AdvanceTo(122);
        Check(w.View(Su).Single(o=>o.Topic==Offer && o.Source==Song).Id==fresh.Id &&
            w.Recall(Su,5,Offer).Single(o=>o.Id==first.Id).Values.N("post_received_day")==122,
            "older receipt displaced a fresher version or was lost");
    }

    static void Decisions()
    {
        var options=Game.PrepareNewOptions(new WorldOptions(),Game.WorldBaseline);
        var original=(IEnumerable<DomainRule>)typeof(Game).GetMethod("Rules",BindingFlags.Static|BindingFlags.NonPublic)
            .Invoke(null,null);
        var seen=new Dictionary<int,int>();
        bool staleUsed=false,groupLeaked=false;
        var rules=original.Select(rule=>rule.Id!="economy"?rule:
            new DomainRule(rule.Id,rule.Version,rule.Initial,input=>{
                groupLeaked|=input.Known.Values.Any(o=>o.Recipient.StartsWith("group:wage:",StringComparison.Ordinal));
                var notices=input.Observations(Su,Offer).Where(o=>o.Source==Song).ToArray();
                seen[input.Month]=notices.SingleOrDefault()?.SourceMonth??0;
                staleUsed|=input.Observations("region:southeast",Offer).Any(o=>o.Source==Song && o.SourceMonth==1);
                var result=rule.Plan(input);
                if(input.Month==1)
                {
                    var q=result.Signals.Single(s=>s.Topic==Offer && s.Sender==Song && s.Recipient=="region:southeast");
                    q.Values.Numbers["valid_until"]=1;
                    var delayed=result.Signals.Single(s=>s.Topic==Offer && s.Sender==Song && s.Recipient=="region:jianghuai");
                    delayed.Lag=2;
                }
                return result;
            }){ImplementationId="post-check/1"});
        var opening=Geography.Create(options);
        var w=new World(opening,options,rules);
        // Observe the expired copy at the end of its actual journey.
        w.AdvanceTo(30+opening.Routes["songjiang>southeast"].TravelDays);
        var expired=w.Recall("region:southeast",2,Offer).Single(o=>o.Source==Song);
        Check(expired.Values.N("post_expires_day")==30 && !w.View("region:southeast").Any(o=>o.Id==expired.Id),
            "expired offer was lost or remained actionable");
        w.AdvanceTo(89);
        var held=Letter(w,Offer,"region:jianghuai");
        Check(held.Status=="pending" && held.Values.N("post_not_before_day")==90,
            "explicit hold ignored after travel");
        w.AdvanceTo(90);
        var waiting=w.Recall("region:jianghuai",3,Offer).Single(o=>o.Id==held.Id);
        Check(waiting.Values.N("post_received_day")==90 &&
            w.State.Batches[3].ReachedStatistics.Count(id=>id==waiting.Id)==1,"missing boundary arrival");
        Check(!groupLeaked,"the market planner saw the private inbox of a wage group");
        Check(!staleUsed,"expired terms leaked into the next market decision");
        Check(seen[1]==0 && seen[2]==0 && seen[3]==1 &&
            w.State.Domains[World.DayFrame].Rows["clock"].N("post_decision_cut_day")==60 &&
            w.State.Batches[2].Facts["post"].Single().N("decision_cut_day")==30,
            "locked monthly plan was revised after its cutoff");
    }

    static void Dedicated()
    {
        var w=Game.OpenNew(new WorldOptions{StartYear=1644,Seed=0,HistoryEnabled=false},Game.WorldBaseline);
        w.AdvanceTo(210);
        var state=w.State;
        var direct=state.SignalPools.Values.Where(o=>o.Status=="received" &&
            o.Recipient.StartsWith("group:",StringComparison.Ordinal) && o.Values.N("sent_day")>0).ToList();
        Check(direct.Count>0,"missing dedicated group mail in fixture");
        foreach(var o in direct)
        {
            Check(o.Values.N("post_sent_day")==0 && o.Values.N("received_day")>o.Values.N("sent_day") &&
                !state.Batches.Values.Any(b=>b.ReachedStatistics.Contains(o.Id)),"specialized day mail reprocessed");
            Check(!w.View(Song).Any(v=>v.Id==o.Id) && !w.Recall(Su,7,null).Any(v=>v.Id==o.Id),
                "specialized day mail escaped its recipient");
        }
    }

    static void Legacy()
    {
        foreach(string profile in new[]{Game.LegacyBaseline,Game.CurrentBaseline,Game.QualificationBaseline,Game.EmploymentBaseline})
        {
            var world=Game.OpenNew(new WorldOptions(),profile);
            world.AdvanceTo(59);
            var note=Letter(world,Offer,Su);
            Check(note.Status=="pending" && note.Values.N("post_sent_day")==0,profile+" adopted V5 mail");
            world.AdvanceTo(60);
            Check(world.View(Su).Any(o=>o.Id==note.Id && o.ReceivedMonth==2),profile+" lost monthly receipt");
        }
    }

    static void Main(string[] args)
    {
        var cases=new Dictionary<string,Action>{{"unreachable",Unreachable},{"interrupt",Interrupt},{"receipt",Receipt},{"late",Late},
            {"decisions",Decisions},{"legacy",Legacy},{"dedicated",Dedicated}};
        int failures=0;
        foreach(var c in cases.Where(p=>args.Length==0 || args.Contains(p.Key)))
        {
            try { c.Value(); Console.WriteLine("PASS "+c.Key); }
            catch(Exception e){ Console.Error.WriteLine("FAIL "+c.Key+" "+e); failures++; }
        }
        Environment.ExitCode=failures==0?0:1;
    }
}
