using MingMo.Core;
using System.Reflection;

internal static class JusticeContinuityChecks
{
    const string R="lingnan";
    static int checks;
    static void Check(bool result,string message)
    {
        if(!result)throw new InvalidOperationException(message);
        checks++;
    }

    static MonthInput Open(int month)
    {
        var options=Game.PrepareNewOptions(new WorldOptions {StartYear=1640,Seed=0},Game.EmploymentBaseline);
        var input=new MonthInput {Month=month,Year=1640,MonthOfYear=month,Options=options,Opening=Geography.Create(options)};
        input.State=PublicWorks.Initial(input.Opening);
        foreach(var region in input.Opening.Regions.Values)
        {
            input.Accounts[region.Id]=new Account {Id=region.Id,Location=region.Id,People=region.People,
                QualifiedServiceWorkers=4,AbleWorkers=25};
            input.Jurisdictions[region.Id]=new Jurisdiction {Region=region.Id,Controller=region.Controller,
                Collector=region.Controller,LegalPolity=region.LegalPolity,ControllerSince=1};
        }
        foreach(var p in input.Opening.Polities.Keys)input.Accounts["treasury:"+p]=new Account();
        foreach(var h in input.Opening.PrivateHolders.Values)
            input.Accounts[h.Id]=new Account { Id=h.Id,Location=h.Region };
        return input;
    }

    static Observation Notice(string id,string topic,string source,int month,Record values) =>
        new Observation { Id=id,Topic=topic,Source=source,Recipient="region:"+R,BatchId="batch/"+month,
            Status="received",SourceMonth=month,ReceivedMonth=month+1,DueMonth=month+1,Values=values };

    static void ReturnedAuthority()
    {
        var i=Open(12);
        var j=i.Jurisdictions[R];
        j.ControllerSince=7;
        var c=i.State.Row("case/debt");
        c.Text["region"]=R;c.Text["kind"]="debt";c.Text["claimant"]="southeast";c.Text["respondent"]=R;
        c.Text["stage"]="authorized";c.Text["petition_id"]="petition";
        c.Text["authorized_controller"]=c.Text["decided_controller"]=j.Controller;
        c.Numbers["authorized_month"]=9;
        c.Numbers["awarded"]=c.Numbers["claimed"]=c.Numbers["confirmed_principal"]=5;
        c.Numbers["executed_before_warrant"]=c.Numbers["executed"]=c.Numbers["known_repaid"]=2;
        foreach(string id in new[]{"old","new"})
            i.Known[id]=Notice(id,"justice_award","region:"+R,id=="old"?4:9,new Record {
                Text={["claim"]="debt",["jurisdiction"]=j.Controller},Refs={"petition"}});
        var receipt=new Record { Text={["claim"]="debt",["creditor"]="southeast",["debtor"]=R,["authorization"]="old"},
            Numbers={["amount"]=1,["cumulative_collected"]=3,["cumulative_repaid"]=3,["principal"]=5},Refs={"in-transit"}};
        i.Known["late"]=Notice("late","court_collection_settled","region:southeast",10,receipt);
        var plan=PublicWorks.Plan(i);
        var after=plan.State.Row("case/debt");
        Check(after.N("executed")==2 && after.N("known_repaid")==3 && after.S("stage")=="authorized",
            "Prior term's returning receipt consumed the successor warrant");
    }

    static void Wages()
    {
        var i=Open(1);
        var world=Game.OpenNew(new WorldOptions {StartYear=1640},Game.EmploymentBaseline);
        var draft=world.State;
        string person="private:"+R+":land_heir";
        var payer=draft.Accounts[R];var worker=draft.Accounts[person];
        long before=payer.Silver+worker.Silver,held=worker.Silver;
        var post=typeof(World).GetMethod("PostInstallment",BindingFlags.NonPublic|BindingFlags.Static)!
            .CreateDelegate<Func<WorldState,Fact,int,int,long,long,bool,Fact>>();
        var publish=typeof(World).GetMethod("PublishWageDisputes",BindingFlags.NonPublic|BindingFlags.Instance)!
            .CreateDelegate<Action<WorldState,Batch>>(world);
        var earned=new Fact {Topic="employment_earned",Subject=R,Basis="controlled/work",
            Text={["employer"]=R,["recipient"]=person,["pay_basis"]="piece"},
            Numbers={["worked_hours"]=3,["fiber_used"]=3,["output_units"]=3,["unit_wage"]=1}};
        payer.Silver-=3;
        var first=post(draft,earned,1,30,3,1,true);
        var batch=new Batch{Id="batch/1",Month=1,CutoffExclusive=30};
        batch.Facts["settlement"]=new List<Fact>{earned,first};
        draft.Batches[1]=batch;
        publish(draft,batch);
        Check(!draft.SignalPools.Values.Any(o=>o.Topic=="wage_dispute"),"unseen shortage opened a case");
        first.Text["knowledge"]="received_in_person";
        worker.Text["received_in_person"]=first.Basis;
        publish(draft,batch);
        var letter=draft.SignalPools.Values.Single(o=>o.Topic=="wage_dispute");
        Check(letter.DueMonth==2 && letter.Status=="pending" && letter.Values.N("remaining")==2,"wage claim delivery");
        i.Accounts[R]=payer;
        payer.QualifiedServiceWorkers=3;
        i.State.Row(R).Numbers["justice_credits"]=3;
        const string key="case/wage/controlled/work";
        i.Month=2;
        Check(!PublicWorks.Plan(i).State.Rows.ContainsKey(key),"unreceived filing");
        i.Month=3;
        letter.Status="received";letter.ReceivedMonth=2;
        i.Known[letter.Id]=letter;
        letter.Values.Numbers["remaining"]=3;
        letter.Values.Numbers["due"]=4;
        Check(!PublicWorks.Plan(i).State.Rows.ContainsKey(key),"forged payment disputed");
        letter.Values.Numbers["remaining"]=2;
        letter.Values.Numbers["due"]=3;
        foreach(string stage in new[]{"filed","accepted","decided","authorized","authorized","authorized","satisfied_by_payroll"})
        {
            var plan=PublicWorks.Plan(i);
            var docket=plan.State.Rows[key];
            Check(docket.S("stage")==stage && docket.S("work")==earned.Basis && docket.S("claimant")==person,
                "payroll case at month "+i.Month+" "+docket.S("stage"));
            Check(!plan.Signals.Any(o=>o.Topic=="justice_award" || o.Topic=="inheritance_warrant"),"crossed legal registers");
            draft.Domains["public"]=i.State=plan.State;
            var month=new Batch {Id="batch/"+i.Month,Month=i.Month,CutoffExclusive=30*i.Month};
            publish(draft,month);
            if(i.Month==7)
            {
                var receipt=month.Facts["settlement"].Single();
                Check(receipt.N("paid_silver")==2 && receipt.N("arrears_silver")==0 &&
                    receipt.S("court_order")==key,"wrong order or payment");
            }
            if(i.Month==8)
            {
                var update=draft.SignalPools.Values.Single(o=>o.Topic=="wage_dispute" && o.SourceMonth==7);
                update.Status="received";update.ReceivedMonth=8;
                i.Known.Clear();i.Known[update.Id]=update;
            }
            Check(worker.Silver==held+(i.Month>=7?3:1) &&
                payer.Silver+worker.Silver+payer.N("employment_locked_silver")==before,"unpaired or repeated wage payment");
            i.Month++;
        }
        Check(i.State.Row(R).N("justice_spent")==3,"court effort");
    }

    static void Land()
    {
        var i=Open(1);
        var cfg=i.Opening.Regions[R];
        cfg.Numbers["operating_term_months"]=3;
        i.State=LandTenure.Initial(i.Opening);
        var policy=i.Options.Parameters["land"]=new Record { Numbers={
            [LandTenure.SyntheticRegionalDeathInheritance]=1,["inheritance_confirm_enabled"]=0}};
        i.Accounts[R].Deaths=cfg.N("succession_death_threshold");
        var plan=LandTenure.Plan(i);
        var request=plan.Signals.Single(o=>o.Topic=="inheritance_petition" && o.Sender=="region:"+R);
        var petition=request.Values;
        i.Known["petition"]=Notice("petition",request.Topic,request.Sender,1,petition);
        var order=new Record { Text={["jurisdiction"]=i.Jurisdictions[R].Controller},
            Numbers={["limit"]=petition.N("area"),["area"]=petition.N("area"),
                ["expected_version"]=petition.N("expected_version"),["decided_month"]=3},Refs={"petition"}};
        foreach(var pair in petition.Text)order.Text[pair.Key]=pair.Value;
        i.Known["warrant"]=Notice("warrant","inheritance_warrant","region:"+R,4,order);
        for(i.Month=2;i.Month<=10;++i.Month)
        {
            i.MonthOfYear=i.Month;
            i.State=plan.State;
            if(i.Month==9)policy.Numbers["inheritance_confirm_enabled"]=1;
            i.PreviousFacts["environment"]=new List<Fact> {new Fact { Topic="region_environment_settled",Subject=R,
                Numbers={["harvest"]=i.Month>=9?1:0,["month"]=i.Month-1}}};
            plan=LandTenure.Plan(i);
            var land=plan.Land[R];
            bool interim=i.Month>=4 && i.Month<9;
            long area=petition.N("area");
            Check(land.N("case_operating_units")== (interim?area*cfg.N("interim_operating_bp")/10000:area),"area");
            Check(plan.Facts.Any(f=>f.Topic=="land_interim_reviewed")== (i.Month==4 || i.Month==7),"review term");
            Check(plan.Facts.Any(f=>f.Topic=="land_interim_closed")== (i.Month==9),"interim close");
            Check(land.S("title_owner")==petition.S(i.Month<9?"from":"to"),"unproved inheritance transfer");
            if(i.Month>=9)
            {
                var rent=plan.Facts.Single(f=>f.Topic=="land_rent_assessed" && f.S("region")==R);
                Check(rent.S("payee")==petition.S(i.Month==9?"from":"to"),"late title rewrote harvest rent");
            }
        }
    }

    static void Funding()
    {
        var world=Game.OpenNew(new WorldOptions {StartYear=1640},Game.EmploymentBaseline);
        var clear=typeof(World).GetMethod("Clear",BindingFlags.NonPublic|BindingFlags.Instance)!
            .CreateDelegate<Action<WorldState,Batch,SortedDictionary<string,DomainPlan>,SortedDictionary<string,long>,
                Dictionary<string,long>>>(world);
        foreach(int sent in new[]{0,1,2})
        {
            var i=Open(3);
            foreach(var r in i.Opening.Routes)i.RouteRoom[r.Key]=r.Value.Capacity;
            i.Accounts["treasury:ming"].Silver=i.Accounts["treasury:joseon"].Silver=40;
            var application=Notice("register","regional_register_petition","region:"+R,1,
                new Record { Text={["controller"]="ming",["collector"]="ming",["region"]=R},
                    Numbers={["register_due"]=3,["units"]=2},Refs={"survey"}});
            application.Recipient="polity:ming";
            i.Known[application.Id]=application;
            var office=PublicWorks.Plan(i);
            Check(office.Flows.Any(f=>f.Purpose=="register_review" && f.Destination==R && f.Silver==2),"register proposal");
            var draft=world.State;
            var batch=new Batch {Month=3,Id="review/3",OpeningBalances=world.State.Accounts};
            batch.Facts["public"]=new List<Fact>(office.Facts);
            draft.Domains["public"]=office.State;
            // A stale report survives a change of authority at physical clearing.
            if(sent==0)draft.Jurisdictions[R].Controller=draft.Jurisdictions[R].Collector="steppe";
            if(sent==1)draft.Accounts["treasury:ming"].Silver=i.Opening.Polities["ming"].N("reserve")+1;
            var before=draft.Accounts["treasury:ming"].Silver;
            clear(draft,batch,new SortedDictionary<string,DomainPlan>(StringComparer.Ordinal)
                { ["public"]=office, ["polities"]=new DomainPlan() },i.RouteRoom,new Dictionary<string,long>());
            var result=batch.Facts["public"].Single(f=>f.Topic=="appropriation_disposition" && f.Subject==R);
            var budget=draft.Domains["public"].Row("budget/ming");
            Check(result.N("dispatched")==sent && result.N("returned")==2-sent &&
                before-draft.Accounts["treasury:ming"].Silver==sent,"mixed treasury dispatch");
            Check(budget.N("month")== (sent>0?3:0) && budget.N("register_allocation/"+R)==budget.N("month"),
                "rejected request spent a funding turn");
            Check(budget.N("register_waiting_since/"+R)== (sent>0?0:1),"waiting age lost");
            Check(draft.Domains["public"].Row("budget/joseon").N("month")==3,"unrelated budget rolled back");
            i.Month=4;i.State=draft.Domains["public"];
            foreach(var r in i.Opening.Routes)i.RouteRoom[r.Key]=r.Value.Capacity;
            var next=PublicWorks.Plan(i);
            Check(next.Flows.Any(f=>f.Purpose=="register_review" && f.Destination==R)== (sent==0),
                "unfunded application should compete again after authority returns");
        }
    }

    static void Diplomacy()
    {
        const string key="relation/ming/joseon";
        foreach(string baseline in new[]{Game.CurrentBaseline,Game.QualificationBaseline,Game.EmploymentBaseline})
        {
            bool modern=baseline==Game.EmploymentBaseline;
            foreach(int until in new[]{11,12,13,18})
            {
                var i=Open(12);
                i.Options=Game.PrepareNewOptions(new WorldOptions{StartYear=1640},baseline);
                i.Opening.Metadata.Text["strategic_scope"]="macro-regions/1";
                i.State=Polities.Initial(i.Opening);
                var prior=i.State.Row(key);
                prior.Text["sent_offer"]="ming/joseon/"+(until-10);
                prior.Numbers["truce_until"]=16;
                var reply=Notice("reply","diplomatic_reply","polity:joseon",Math.Max(7,until-8),
                    new Record {Text={["proposal"]=prior.S("sent_offer"),["decision"]="agree"},
                        Numbers={["until"]=until},Refs={"sent"}});
                reply.Recipient="polity:ming";
                reply.ReceivedMonth=11;
                i.Known[reply.Id]=reply;
                var response=Polities.Plan(i);
                var current=response.State.Rows[key];
                Check(current.S("read_reply")==reply.Id,"reply not seen");
                Check(response.Facts.Count(f=>f.Topic=="regional_compact_acknowledged")== (modern && until<12?0:1),
                    "expired reply renewed a compact");
                Check(response.Facts.Count(f=>f.Topic=="regional_compact_reply_expired" &&
                    f.Basis==reply.Id && f.N("until")==until)==(modern && until<12?1:0),"expiry audit");
                Check(current.N("truce_until")== (modern?Math.Max(until,16):until),"reply shortened active term");
                i.State=response.State;i.Month++;
                Check(!Polities.Plan(i).Facts.Any(f=>f.Topic=="regional_compact_acknowledged"),"reply applied twice");
            }
            var j=Open(12);
            j.Options=Game.PrepareNewOptions(new WorldOptions{StartYear=1640},baseline);
            j.Opening.Metadata.Text["strategic_scope"]="macro-regions/1";
            j.State=Polities.Initial(j.Opening);
            j.State.Row(key).Numbers["truce_until"]=20;
            var offer=Notice("offer","diplomatic_offer","polity:joseon",8,
                new Record {Text={["proposal"]="joseon/ming/8"},Numbers={["until"]=18}});
            var home=Notice("report","regional_return","region:"+R,10,
                new Record {Text={["controller"]="ming",["region"]=R}});
            offer.Recipient=home.Recipient="polity:ming";
            j.Known[offer.Id]=offer;j.Known[home.Id]=home;
            var answer=Polities.Plan(j);
            Check(answer.Signals.Any(s=>s.Topic=="diplomatic_reply" && s.Values.S("decision")=="agree"),"no bilateral response");
            Check(answer.State.Rows[key].N("truce_until")== (modern?20:18),"incoming offer shortened active term");
        }
    }

    public static void Run()
    {
        ReturnedAuthority();
        Wages();
        Land();
        Funding();
        Diplomacy();
        Console.WriteLine($"PASS employment-justice checks={checks}");
    }
}
