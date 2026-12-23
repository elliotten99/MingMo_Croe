using MingMo.Core;
using System.Reflection;

internal static class ReplyWindow
{
    private const string From="suzhou", To="songjiang", Edge=From+">"+To;
    private const string Party="outstation/"+Edge, Offer="work_offer/"+From;
    private const long D=World.SecondsPerDay;

    // A funded shipment reaches an unstaffed counter. This buyer already
    // ordered by regular post and has no second subscription to give away.
    private static World Open(string save=null,int risk=1,int stewardRisk=0,long stop=0,long delay=0)
    {
        var options=Game.PrepareNewOptions(new WorldOptions(),Game.WorldBaseline);
        var opening=Geography.Create(options);
        foreach(var region in opening.Regions.Values)region.MarketContacts.Clear();
        var a=opening.Regions[From];
        var b=opening.Regions[To];
        a.Grain=350;
        b.Grain=0;
        b.Numbers["dependent_share_bp"]=10000-3*10000/b.People;
        a.MarketContacts.Add(To);
        b.MarketContacts.Add(From);
        options.Parameters["v5/member/"+From+"/household/1"]=new Record {
            Text={["id"]="loader"},Numbers={["risk"]=risk}
        };
        options.Parameters["v5/member/"+From+"/steward/1"]=new Record {
            Text={["id"]="sponsor"},Numbers={["risk"]=stewardRisk}
        };
        if(stop>0)options.Parameters["v5/closure/hold"]=new Record {
            Text={["corridor"]=opening.Routes[Edge].Corridor},Numbers={["from"]=stop,["until"]=stop+delay}
        };
        var rules=(IEnumerable<DomainRule>)typeof(Game).GetMethod("Rules",BindingFlags.NonPublic|BindingFlags.Static)!
            .Invoke(null,null)!;
        return save==null?new World(opening,options,rules):World.Load(save,opening,options,rules);
    }

    private static void Need(bool ok,string why)
    {
        if(!ok)throw new InvalidOperationException(why);
    }

    public static void Check()
    {
        var w=Open();
        var before=w.Conservation();
        Record offer=null,crew=null;
        while(w.Day<28)
        {
            w.AdvanceTo(w.Day+1);
            var rows=w.ReadWorldDay().Rows;
            if(rows.TryGetValue(Offer,out var bid))offer=bid;
            if(rows.TryGetValue(Party,out crew) && crew.N("helped")==4)break;
        }
        int released=w.Day;
        Need(offer!=null && offer.S("desk_authority")!="" && crew.S("phase")=="on_site" &&
            crew.N("desk_opened")==released && crew.S("desk_assent/0")!="" &&
            crew.N("desk_received")==0 && crew.N("post_held")==0,
            "No authorized wait after physical release");
        string seat=crew.S("member/0");
        long used=crew.N("eaten_parts"),work=w.ReadWorldDay().Rows[seat].N("completed_seconds");
        w.AdvanceToSecond(released*D+D/2);
        var replay=Open(w.Save());
        w.AdvanceTo(released+1);
        var at=w.ReadWorldDay().Rows;
        Need(at[Party].N("desk_received")==w.Day && at[Party].N("eaten_parts")>used &&
            at[Party].N("held")==offer.N("escrow") && at[Party].N("post_held")==0 &&
            at[Party].S("phase")=="on_site" && at["local/"+From].N("crew_away")==1 &&
            at["local/"+To].N("closing_grain")==4 && at["local/"+To].N("eaten")==0,
            "Handover, pay or pack posted early");
        w.AdvanceTo(released+2);
        at=w.ReadWorldDay().Rows;
        Need(at["local/"+To].N("eaten")>0 && at[Party].S("phase")=="on_site","No meal opportunity");
        w.AdvanceTo(released+3);
        at=w.ReadWorldDay().Rows;
        Need(at[Party].S("phase")=="returning" && at[Party].N("post_held")==0 &&
            at[Party].S("desk_result")=="window_closed" && at[seat].N("completed_seconds")==work,
            "Fictitious post, practice or open-ended stay");
        while(w.Day<32 && w.ReadWorldDay().Rows[Party].S("phase")!="home")w.AdvanceTo(w.Day+1);
        replay.AdvanceTo(w.Day);
        var end=w.Conservation();
        Need(w.ReadWorldDay().Rows[seat].N("savings")==offer.N("escrow") && replay.StateHash()==w.StateHash() &&
            before.N("silver")==end.N("silver") && before.N("grain")+end.N("produced")==end.N("grain")+end.N("consumed"),
            "Standby pay, stock or replay diverged");
        var prompt=Open(stewardRisk:1);
        prompt.AdvanceTo(released);
        var unapproved=prompt.ReadWorldDay().Rows[Party];
        Need(unapproved.N("helped")==4 && unapproved.S("desk_choice")=="leave" &&
            unapproved.S("desk_authority")=="" && unapproved.S("phase")=="returning",
            "Crew extended without the sponsor's consent");
        var wary=Open(risk:2);
        wary.AdvanceTo(released);
        var early=wary.ReadWorldDay().Rows[Party];
        Need(early.S("phase")=="returning" && early.S("desk_result")=="declined" &&
            early.N("helped")==4 && early.N("post_held")==0,"Crew refusal ignored");
        long back=(w.ReadWorldMap().Rows["edge/"+To+">"+From].N("model_movement_seconds")+D-1)/D;
        int delay=(int)(offer.N("desk_home_by")-released-back-1);
        var slow=Open(stop:crew.N("started_at")+1,delay:delay*D);
        slow.AdvanceTo(released+delay+1);
        var last=slow.ReadWorldDay().Rows[Party];
        Need(last.S("phase")=="returning" && last.N("desk_days")==1 &&
            last.S("desk_result")=="paid_time" && last.N("post_held")==0,
            "Delayed crew waited beyond its paid return allowance");
        Console.WriteLine($"PASS grain released D{released}, receipt, meal and signature window, refusal, no second order, replay");
    }
}
