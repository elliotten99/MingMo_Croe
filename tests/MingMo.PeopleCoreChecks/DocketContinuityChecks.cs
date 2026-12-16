using MingMo.Core;
using System.Reflection;

internal static class DocketContinuityChecks
{
    private const string Experience="arrival_personal_experience", Contact="arrival_local_handover",
        Formal="arrival_encounter", Closed="arrival_status_review_closed", Disposition="arrival_status_review_booking_disposition";
    private static int checks;
    static void Check(bool ok,string why)
    {
        checks++;
        if(!ok)throw new InvalidOperationException(why);
    }

    // Detached docket. One existing booking released, one office success,
    // one never booked, a withheld request, and one delivered on the cutoff.
    private static void Deadlines()
    {
        var w=Game.OpenNew(new WorldOptions {StartYear=1640,Seed=0},Game.EmploymentBaseline);
        const BindingFlags flags=BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        object Call(string name,params object[] args)=>typeof(World).GetMethod(name,flags)!.Invoke(w,args);
        var state=(WorldState)typeof(World).GetField("state",flags)!.GetValue(w);
        state.Day=300;
        state.Month=10;
        for(int i=1;i<=10;i++)state.Batches.Add(i,new Batch{Month=i,Id="b"+i,CutoffExclusive=30*i});
        var close=state.Batches[10];
        const string area="jianghuai",host="region:"+area,requestTopic="arrival_status_review_request";
        string Actor(string ticket)=>"group:arrival/"+ticket;
        string Id(string ticket,string from,string to,string topic)=>"stat/10/"+Uri.EscapeDataString(from)+"/"+
            Uri.EscapeDataString(to)+"/"+topic+"/"+ticket;
        var arrivals=state.Batches[1].Facts["resident_arrival_group"]=new List<Fact>();
        foreach(var ticket in new[]{"released","performed","waiting","held","cutoff"})
        {
            arrivals.Add(new Fact {Text={["ticket"]=ticket}});
            state.FlowPools.Add(ticket,new FlowPool {Id=ticket,Kind="migration",Status="settled",
                SettledMonth=1,Destination=area,People=1});
            string id=Id(ticket,Actor(ticket),host,requestTopic);
            int day=ticket=="cutoff"?299:272;
            state.SignalPools.Add(id,new Observation {Id=id,SourceMonth=10,ReceivedMonth=10,BatchId="sent",
                Status=ticket=="held"?"withheld":"received",Source=Actor(ticket),Recipient=host,Topic=requestTopic,
                Values=new Record {Text={["ticket"]=ticket,["change"]="c",["region"]=area,
                    ["controller"]=state.Jurisdictions[area].Controller,["source_day_commit"]="sent",["received_commit"]="delivered"},
                    Numbers={["through_month"]=10,["sent_day"]=day,["received_day"]=day+1}}});
        }
        var dispositions=close.Facts[Disposition]=new List<Fact>{
            new Fact{Topic=Disposition,Subject=area,Basis=Disposition+"/released/c",
                Text={["status"]="released",["ticket"]="released",["change"]="c",["reason"]="insufficient_actual_hours"},
                Numbers={["day"]=300,["office_hours"]=0}}};
        string positive=Id("performed",host,Actor("performed"),"arrival_status_review_result");
        state.SignalPools.Add(positive,new Observation{Id=positive,SourceMonth=10,Status="pending"});
        Call("CloseArrivalDockets",state,close);
        Check(dispositions.Count==3 && dispositions.Sum(f=>f.N("office_hours"))==0 &&
            dispositions.Count(f=>f.S("status")=="expired")==2,"Wrong expired or released count");
        Check(!dispositions.Any(f=>f.S("ticket")=="held" || f.S("ticket")=="performed"),"Silent request treated as denial");
        var notices=state.SignalPools.Values.Where(o=>o.Topic==Closed).ToDictionary(o=>o.Values.S("ticket"));
        Check(notices.Count==3 && notices.Values.All(n=>n.Status=="pending" && n.Values.N("due_day")==301) &&
            !state.Known.Any(kv=>kv.Value.Topic==Closed),"Outcome leaked at cutoff");
        notices["waiting"].Status="withheld";
        notices["cutoff"].Values.Text["reason"]="forged";
        var changes=Activator.CreateInstance(typeof(World).GetNestedType("DailyArrivalUpdates",flags)!,true);
        Call("StageArrivalContinuity",301,close,changes);
        Call("CommitDailyArrivalStatusMail",state,changes);
        state.Day=301;
        var received=state.Known.Values.Single(o=>o.Topic==Closed);
        Check(received.Recipient==Actor("released") && received.Values.N("received_day")==301 &&
            received.Values.S("response")=="released" && received.Values.S("reason")=="insufficient_actual_hours" &&
            received.Values.S("performed")=="","Failure conferred success or arrived at wrong address");
        Check(state.SignalPools[notices["cutoff"].Id].Status=="expired","Forged notice delivered");
        var cases=((System.Collections.IEnumerable)Call("DailyArrivalCopyCases",302)).Cast<object>().ToArray();
        object Case(string ticket)=>cases.Single(c=>((FlowPool)c.GetType().GetField("Ticket",flags)!.GetValue(c)).Id==ticket);
        Check(Call("ChooseDailyArrivalInquiry",302,Case("released"))==null,"Known release reopened");
        var ask=(Observation)Call("ChooseDailyArrivalInquiry",302,Case("waiting"));
        Check(ask!=null && ask.Values.S("response")=="" && ask.Values.N("sent_day")==302,"Lost notice not queried");
        state.Day=303;
        ask.Status="received";
        ask.Values.Numbers["received_day"]=303;
        state.SignalPools.Add(ask.Id,ask);
        var copy=(Observation)Call("BuildDailyArrivalCopy",304,Case("waiting"),ask,0);
        Check(copy.Topic==Closed && copy.Values.S("response")=="expired" && copy.Values.N("due_day")==305 &&
            copy.Values.S("original_closure")==notices["waiting"].Id && dispositions.Count==3,
            "Receipt copy changed outcome or repeated service");
    }

    public static void Run()
    {
        Deadlines();
        var options=new WorldOptions {StartYear=1640,Seed=0};
        options.Parameters[World.DailyPhaseCheckpointOption]=new Record {Numbers={["enabled"]=1}};
        var world=Game.OpenNew(options,Game.EmploymentBaseline);
        world.AdvanceTo(210);
        var at=world.State;
        var ticket=at.FlowPools.Values.Single(f=>f.Kind=="migration" && f.SettledMonth==7 &&
            f.Origin=="central_plains" && f.Destination=="middle_yangtze");
        string actor="group:arrival/"+Uri.EscapeDataString(ticket.Id);
        var own=world.View(actor).SingleOrDefault(o=>o.Topic==Experience);
        Check(own!=null && own.Source==actor && own.Values.N("day")==210 && own.Values.S("ticket")==ticket.Id,
            "Settled group lacks its own arrival experience");
        Check(!world.View(actor).Any(o=>o.Topic==Contact || o.Topic==Formal),"Read uncommitted contact");
        var receipt=world.CommitDayPhase(211,"P1",world.DayPhaseToken());
        var replay=Game.Restore(world.Save());
        Check(replay.DayPhaseToken()==receipt.ResultToken,"Resumed wrong phase");
        world.AdvanceTo(211);
        replay.AdvanceTo(211);
        Check(replay.StateHash()==world.StateHash(),"Handover diverged");
        Check(world.View(actor).Single(o=>o.Topic==Contact).Values.N("received_day")==211 &&
            !world.View(actor).Any(o=>o.Topic==Formal),"Local handover was mistaken for a certificate");
        var formal=at.SignalPools.Values.Single(o=>o.Topic==Formal && o.Recipient==actor);
        replay.WithholdStatistic(formal.Id,"hold-registration");
        world.AdvanceTo(241);
        replay.AdvanceTo(241);
        bool Filed(World w)=>w.State.SignalPools.Values.Any(o=>o.Topic=="arrival_verification_request" && o.Source==actor);
        Check(world.View(actor).Any(o=>o.Id==formal.Id) && Filed(world),"Missing registration and filing");
        Check(!Filed(replay) && replay.View(actor).Any(o=>o.Topic==Experience) &&
            replay.View(actor).Any(o=>o.Topic==Contact),"Withholding formal registration changed experience");
        Console.WriteLine($"PASS employment-docket checks={checks} own=210 local=211 formal=240 filing=241 released=1 expired=2 inquiry=302 copy_due=305");
    }
}
