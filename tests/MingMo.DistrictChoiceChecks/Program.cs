using MingMo.Core;
using MingMo.Core.Continuity;

internal static class Program
{
    const string R="district", Store="recovery/"+R, Profile="v5/member/"+R+"/clerk/2";
    static void Check(bool ok,string why)
    {
        if(!ok)throw new InvalidOperationException(why);
    }

    static MonthInput Start(bool whole=false,bool legacy=false)
    {
        var i=new MonthInput{Month=1,Day=30,Options=whole?WholeWorld.Prepare(new WorldOptions()):
            Game.PrepareNewOptions(new WorldOptions(),Game.WorldBaseline)};
        if(legacy)i.Options.Parameters["v5/autonomy"]=new Record{Numbers={["enabled"]=0}};
        i.Options.Parameters[Profile]=new Record{Text={["id"]="lin"}};
        i.Opening.Metadata=Geography.Create(i.Options).Metadata;
        i.Opening.Regions[R]=new RegionSpec{Id=R,Controller="a",LegalPolity="a",People=100};
        i.Accounts[R]=new Account{Id=R,People=100,AbleWorkers=50,QualifiedWorkers=8,QualifiedServiceWorkers=2};
        i.Jurisdictions[R]=new Jurisdiction{Region=R,Controller="a",Collector="a",LegalPolity="a"};
        i.State=PublicWorks.Initial(i.Opening);
        i.State=PublicWorks.Plan(i).State;
        return i;
    }

    static DomainPlan Next(MonthInput i,long care=0,long arrivals=0,long damage=0,long cloth=0,long kits=0,
        long staff=0,long risk=0,long hungry=0,long workers=50)
    {
        int prior=i.Month++;
        i.Day=i.Month*30;
        Fact Notice(string topic)=>new Fact{Topic=topic,Subject=R,Basis=topic+"/"+R+"/"+prior,Numbers={["month"]=prior}};
        var social=Notice("region_social_settled");
        social.Numbers["care_waiting"]=care;
        social.Numbers["migration_in"]=arrivals;
        social.Numbers["working_age"]=workers;
        social.Numbers["people"]=100;
        social.Numbers["public_labor_used"]=staff;
        social.Numbers["qualified"]=8;
        var pressure=Notice("group_pressure");
        pressure.Numbers["people_at_risk"]=risk;
        pressure.Numbers["distress_months"]=risk>0?3:0;
        pressure.Numbers["recovery_backlog"]=damage;
        var weather=Notice("region_environment_settled");
        weather.Numbers["hunger_shortfall"]=hungry;
        i.PreviousFacts["environment"]=new(){social,pressure,weather};
        var fabric=Notice("cloth_provided");
        fabric.Numbers["amount"]=cloth;
        var goods=Notice("regional_supplies_delivered");
        goods.Numbers["tools"]=goods.Numbers["building_material"]=kits;
        i.PreviousFacts["nonfarm"]=new(){fabric,goods};
        var p=PublicWorks.Plan(i);
        i.State=p.State;
        return p;
    }

    static void Grant(MonthInput i,string purpose="recovery_service",int when=2)
    {
        i.Known["grant"]=new Observation{Id="grant",Topic="relief_arrived",Recipient="region:"+R,
            Source="treasury:a",Status="received",SourceMonth=1,ReceivedMonth=when,
            Values=new Record{Text={["purpose"]=purpose,["region"]=R,["polity"]="a"},
                Numbers={["amount"]=3},Refs={"paid"}}};
    }

    static Fact Choice(DomainPlan p)=>p.Facts.Single(f=>f.Topic=="local_service_choice");
    static Fact Done(DomainPlan p)=>p.Facts.SingleOrDefault(f=>f.Topic=="local_recovery_completed");
    static long Call(DomainPlan p)=>p.State.Rows[R].N("public_labor");

    static void Authority()
    {
        foreach(string change in new[]{"controller","collector","returned","law","none"})
        {
            var i=Start();
            Grant(i);
            Check(Call(Next(i,care:3))==3,"No original funding");
            Check(Call(Next(i,care:3))==0,"Already promised");
            var j=i.Jurisdictions[R];
            if(change=="controller")j.Controller="b";
            if(change=="collector")j.CollectorSince=3;
            if(change=="returned")j.ControllerSince=3;
            if(change=="law")j.LegalPolity="b";
            var result=Next(i,care:3,staff:3);
            var balance=result.State.Rows["recovery_grant/grant"];
            if(change=="none")
                Check(Done(result)?.N("care_units")==3 && Done(result).Refs.Contains("paid") &&
                    balance.N("remaining")==0 && Call(result)==0,"Failed to use grant once");
            else
                Check(Done(result)==null && balance.N("remaining")==3 && Call(result)==0 &&
                    result.State.Rows[Store].N("unused_work")==3,"Old shift spent after "+change);
        }
        Console.WriteLine("PASS office terms, unused work and exact debit");
    }

    static void Priorities()
    {
        foreach(bool whole in new[]{false,true})
        {
            var i=Start(whole);
            var live=Next(i,care:7,arrivals:1,damage:2,cloth:6,kits:2);
            var old=Next(Start(whole,legacy:true),care:7,arrivals:1,damage:2,cloth:6,kits:2);
            Check(Call(live)==3 && Call(old)==1 && old.OfficeHoursUsed[R]==0,"No departure from arrival-first call");
            var vote=Choice(live);
            Check(vote.S("actor")=="local/lin" && vote.S("choice")=="care" &&
                vote.S("reason:reception")=="lower_score" && vote.S("reason:reconstruction")=="lower_score" &&
                vote.Refs.Contains("region_social_settled/district/1") && vote.Refs.Contains(vote.S("permit")) &&
                vote.N("requested")==3 && live.OfficeHoursUsed[R]==1 && Done(live)==null,"Missing decision or premature work");
            var busy=Next(i,care:7);
            Check(Choice(busy).N("gap/care")==4 && Call(busy)==3,"Same workers pledged against same case twice");
            var later=Next(i,care:7,staff:3);
            var done=Done(later);
            Check(done?.N("care_units")==3 && done.N("cloth_used")==3 && done.N("workers_used")==3 &&
                done.S("actor")==vote.S("actor") && done.Refs.Contains(vote.Basis) && Call(later)==0 &&
                later.State.Rows[R].N("cloth_stock")==3,"Premature, missing or duplicated issue");
            var hosted=Start(whole);
            Check(Choice(Next(hosted,arrivals:3,cloth:3)).S("choice")=="reception","No intake");
            Next(hosted);
            Check(Done(Next(hosted,staff:3))?.N("reception_units")==3,"No real reception");
            var fixedRoad=Start(whole);
            Check(Choice(Next(fixedRoad,damage:4,kits:2)).S("choice")=="reconstruction","No repair");
            Check(Call(Next(fixedRoad,damage:4))==0,"Double promised kit");
            var repair=Done(Next(fixedRoad,damage:4,staff:2));
            Check(repair?.N("tools_used")==2 && repair.N("building_material_used")==2 &&
                repair.N("reconstruction_units")==2,"Unbacked repair");
        }
        Console.WriteLine("PASS ordinary and whole service competition, posted work, cloth and kits");
    }

    static void Refusal()
    {
        foreach(string reason in new[]{"no_gap","no_stock","no_people","no_desk","review","unread","wrong_use","off","wrong_tenure"})
        {
            var i=Start();
            if(reason=="no_desk")i.Accounts[R].QualifiedServiceWorkers=0;
            if(reason=="review")i.Known["note"]=new Observation{Id="note",Topic="regional_recovery_assessment",
                Recipient="region:"+R,Source="region:"+R,Status="received",SourceMonth=1,ReceivedMonth=2,
                Values=new Record{Text={["region"]=R,["stage"]="recovered"}}};
            if(reason=="unread")Grant(i,when:3);
            if(reason=="wrong_use")Grant(i,purpose:"food_relief");
            if(reason=="off")i.Options.Parameters["local_recovery"]=new Record{Numbers={["service_enabled"]=0}};
            if(reason=="wrong_tenure")i.State.Rows["selection/"+R].Numbers["controller_since"]=13;
            var p=Next(i,care:reason=="no_gap"?0:3,risk:1,workers:reason=="no_people"?0:40,
                cloth:reason is "no_stock" or "unread" or "wrong_use"?0:4);
            Check(Call(p)==0 && !p.State.Rows.Keys.Any(k=>k.StartsWith("member/")) &&
                !p.Facts.Any(f=>f.Topic=="local_service_choice"),"Invalid actor or request: "+reason);
        }
        foreach(string reason in new[]{"risk","care","household"})
        {
            var i=Start();
            if(reason=="household")
                i.Environment.Rows["local/"+R]=new Record{Numbers={["day"]=59,["house_care_gap"]=3,["house_care_pool"]=2}};
            else i.Options.Parameters[Profile].Numbers[reason]=100;
            var held=Next(i,care:4,cloth:4);
            Check(Choice(held).S("choice")=="retain" && Call(held)==0 &&
                held.State.Rows[R].N("cloth_stock")==4 && held.OfficeHoursUsed[R]==0,"Forced release: "+reason);
        }
        var cover=Start();
        cover.Environment.Rows["local/"+R]=new Record{Numbers={["day"]=59,["house_care_gap"]=8,["house_care_pool"]=25}};
        cover.State.Rows[Store].Numbers["withholding"]=1;
        Grant(cover);
        var paid=Next(cover,care:4,cloth:8);
        Check(Call(paid)==1 && Choice(paid).N("substitutes")==1,"Assigned the whole district backlog to the clerk");
        Next(cover,care:4);
        var receipt=Done(Next(cover,care:4,staff:1));
        Check(receipt.N("volunteer_workers")==0 && receipt.N("substitutes_worked")==1 &&
            receipt.N("grant_sessions")==1,"Substitute was not paid out of the grant");
        var refusal=Start();
        Next(refusal,care:6,cloth:6,risk:2,hungry:1);
        var refused=Next(refusal,care:6,risk:2,hungry:1);
        Check(Call(refused)==0 && refused.State.Rows[Store].N("volunteer_hours_declined")==3 &&
            Choice(refused).N("requested")==0,"Overruled local refusal");
        Console.WriteLine("PASS no fictional actor, ineligible funds, review, family and assembly refusals");
    }

    static void Feedback()
    {
        foreach(long present in new long[]{0,3})
        {
            var i=Start();
            var proposal=Choice(Next(i,care:3,cloth:9));
            Next(i,care:3);
            var feedback=Next(i,care:6,staff:present,damage:3,kits:6);
            var choice=Choice(feedback);
            var holder=feedback.State.Rows[proposal.S("seat")];
            Check(holder.N("served")==present && holder.N("missed")==3-present &&
                choice.S("choice")==(present==3?"care":"reconstruction"),"No response to actual attendance");
            i.Jurisdictions[R].ControllerSince=i.Month;
            Check(Call(Next(i,care:3))==0,"New authority issued before registration");
            var successor=Next(i,care:3);
            var incoming=Choice(successor);
            Check(incoming.S("actor")!="local/lin" && incoming.S("seat")!=proposal.S("seat") &&
                successor.State.Rows[incoming.S("seat")].N("served")==0 && Done(successor)==null,
                "Successor inherited predecessor's work");
        }
        Console.WriteLine("PASS attendance changes priority and stays with the holder");
    }

    static void Budgets()
    {
        var frozen=Start();
        Grant(frozen);
        Next(frozen,care:6,cloth:6,risk:2,hungry:1);
        var second=Next(frozen,care:6,risk:2,hungry:1);
        Check(Choice(second).N("credits")==0 && Call(second)==0 &&
            second.State.Rows[Store].N("substitute_hours_requested")==0,"Reused pledged grant for a substitute");

        var pledged=Start();
        var group=pledged.Environment.Row("mutual/"+R);
        group.Text["state"]="active";
        group.Text["authority"]="a";
        group.Text["service"]="care";
        group.Text["mandate"]="vote";
        group.Numbers["until"]=180;
        Next(pledged,care:6,cloth:6);
        var repeated=Next(pledged,care:6);
        Check(Call(repeated)==2 && Choice(repeated).N("requested")==2 &&
            repeated.Facts.Single(f=>f.Topic=="mutual_attendance").N("withdrawn")==1,
            "Repeated pledge overrode withdrawal");

        var late=Start();
        Grant(late,when:4);
        Next(late,care:3,cloth:3);
        Next(late,care:3);
        var settled=Next(late,care:3,staff:3);
        Check(Done(settled).N("cloth_used")==3 && settled.State.Rows[Store].N("credits")==3,
            "Backdated later cash into original issue");

        var low=Start();
        var preserved=Next(low,care:1,cloth:1);
        Check(Choice(preserved).S("choice")=="retain" && Call(preserved)==0,"No reserve for last cloth");
        var returned=Next(low,care:1);
        Check(Choice(returned).N("waiting/care")==2 && Call(returned)==1,"Persistent case forgotten");

        var stolen=Start();
        Grant(stolen);
        Next(stolen,care:3);
        stolen.State.Rows["recovery_shift/"+R+"/0"].Text["actor"]="unrelated";
        Next(stolen,care:3);
        var fraud=Next(stolen,care:3,staff:3);
        Check(Done(fraud)==null && fraud.State.Rows[Store].N("credits")==3,"No incumbent signature");

        var project=Start(whole:true);
        Grant(project);
        project.Known["grant"].Values.Numbers["amount"]=1;
        project.Assets[R+"/public_service"]=new AssetStock{Region=R,Family="public_service",CapacityPerUnit=2,Damaged=1};
        var shared=Next(project,care:3,kits:2,cloth:3);
        Check(shared.State.Rows["asset_office/"+R].N("builder_call")==1 && Call(shared)==3 &&
            Choice(shared).N("grant_limit")==0 && Choice(shared).N("material_limit")==2 &&
            shared.OfficeHoursUsed[R]==2,"Building and service claimed the same credit");
        var follow=Next(project,care:5);
        Check(Choice(follow).N("credits")==0,"Outstanding building grant released early");
        Grant(project,when:4);
        project.Known["grant"].Id="next-grant";
        project.Known["grant"].SourceMonth=3;
        project.Known["grant"].Values.Refs[0]="later-payment";
        var front=Next(project,care:7,staff:2);
        Check(Call(front)==1 && !front.Facts.Any(f=>f.Topic=="local_service_choice"),"Skipped a pledged first grant in payment order");

        var review=Start();
        review.Accounts[R].QualifiedServiceWorkers=1;
        var docket=review.State.Rows[Store];
        docket.Text["review_authority"]="a";
        docket.Numbers["review_pending"]=1;
        var crowded=Next(review,care:4,cloth:3);
        Check(crowded.Facts.Any(f=>f.Topic=="local_review_resolved") && crowded.OfficeHoursUsed[R]==1 &&
            Call(crowded)==0 && !crowded.Facts.Any(f=>f.Topic=="local_service_choice"),
            "Signer reused the only qualified hour after review");
        Console.WriteLine("PASS pending grants, delayed money, prior pledges, retention, forgery and shared projects");
    }

    static void Live(bool whole,bool disabled=false)
    {
        var o=new WorldOptions();
        if(disabled)o.Parameters["v5/autonomy"]=new Record{Numbers={["enabled"]=0}};
        var w=whole?Game.OpenWorld(o):Game.OpenNew(o,Game.WorldBaseline);
        var start=w.Conservation();
        w.AdvanceTo(121);
        var end=w.Conservation();
        Check(end.N("people")+end.N("deaths")-end.N("births")==start.N("people") &&
            end.N("grain")+end.N("consumed")-end.N("produced")==start.N("grain") &&
            end.N("silver")==start.N("silver"),"Global conservation failed");
        var state=w.State;
        var facts=state.Batches.Values.SelectMany(b=>b.Facts["public"]).ToArray();
        var choices=facts.Where(f=>f.Topic=="local_service_choice").ToArray();
        var done=facts.Where(f=>f.Topic=="local_recovery_completed").ToArray();
        var frame=w.ReadWorldDay().Rows;
        long aid=frame.Where(pair=>pair.Key.StartsWith("treatment/")).Sum(pair=>pair.Value.N("aid_capacity"));
        Check(aid==done.Where(f=>f.N("as_of")==4).Sum(f=>f.N("care_units")),"Treatment did not read completed care");
        var people=state.Batches.Values.SelectMany(b=>b.Facts["environment"]).Where(f=>f.Topic=="region_social_settled");
        Console.WriteLine($"D121 whole={whole} disabled={disabled} choices={choices.Length} holds={choices.Count(c=>c.S("choice")=="retain")} " +
            $"hours={choices.Sum(c=>c.N("office_hours"))} requested={choices.Sum(c=>c.N("requested"))} " +
            $"workdays={people.Sum(s=>s.N("public_days"))} care={done.Sum(d=>d.N("care_units"))} " +
            $"hosted={done.Sum(d=>d.N("reception_units"))} repaired={done.Sum(d=>d.N("reconstruction_units"))} " +
            $"next_window_aid={aid} cloth={done.Sum(d=>d.N("cloth_used"))} credits={done.Sum(d=>d.N("grant_sessions"))}");
        if(disabled)Check(choices.Length==0,"Autonomy disabled");
        else
        {
            Check(choices.Length>0 && done.Length>0 && aid>0,"No real choices or treatment handoff");
            foreach(var completion in done)
                Check(choices.Any(f=>f.Subject==completion.Subject && completion.Refs.Contains(f.Basis) &&
                    f.S("choice")==completion.S("service") && f.S("actor")==completion.S("actor") &&
                    f.N("requested")>=completion.N("service_units") && f.N("day")==30*(completion.N("labor_month")-1)),
                    "Completion without signed choice");
        }
    }

    static void Main(string[] args)
    {
        Authority();
        Priorities();
        Refusal();
        Feedback();
        Budgets();
        if(args.Contains("live"))
        {
            Live(false);
            Live(true);
        }
        if(args.Contains("control"))
        {
            Live(false,true);
            Live(true,true);
        }
    }
}
