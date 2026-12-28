using System.Reflection;
using MingMo.Core;
using MingMo.Core.Continuity;

internal static class Program
{
    private const string Site = "trade/craft/site/", Lot = "trade/craft/lot/";
    private const string Letter = "trade/post/suzhou>songjiang", Purchase = "trade/use/suzhou/121";
    private const string Review = "trade/review/suzhou/121/";
    private static int checks;

    private static void Check(bool test, string message)
    {
        if (!test) throw new InvalidOperationException(message);
        checks++;
    }

    private static IEnumerable<DomainRule> Rules()
    {
        yield return new DomainRule("land","tenure/1",LandTenure.Initial,LandTenure.Plan);
        yield return new DomainRule("nonfarm","textiles/2",Nonfarm.Initial,Nonfarm.Plan);
        yield return new DomainRule("environment","environment/1",EnvironmentRules.Initial,EnvironmentRules.Plan);
        yield return new DomainRule("history","history/1",History.Initial,History.Plan);
        yield return new DomainRule("polities","polities/2",Polities.Initial,Polities.Plan);
        yield return new DomainRule("economy","economy/1",Economy.Initial,Economy.Plan);
        yield return new DomainRule("public","public/1",PublicWorks.Initial,PublicWorks.Plan);
    }

    private sealed class Run
    {
        internal readonly World World;
        internal readonly Opening Opening;
        internal readonly WorldOptions Options;
        private readonly long silver, cloth;

        internal Run(Action<Opening,WorldOptions> scenario = null)
        {
            Options = Game.PrepareNewOptions(new WorldOptions{StartYear=1627},Game.WorldBaseline);
            Options.Parameters["v5/atlas"]=new Record {Numbers={["enabled"]=1}};
            Opening = Geography.Create(Options);
            scenario?.Invoke(Opening,Options);
            World = new World(Opening,Options,Rules());
            silver = World.Conservation().N("silver");
            cloth = World.Conservation().N("cloth");
        }

        internal WorldState At(int day)
        {
            World.AdvanceTo(day);
            var funds = World.Conservation();
            Check(silver == funds.N("silver") &&
                cloth + funds.N("cloth_produced") == funds.N("cloth") + funds.N("cloth_used"), "custody at " + day);
            return World.State;
        }

        internal DomainState Frame(int day) => At(day).Domains[World.DayFrame];
    }


    private static Record Probe(long qualified = 1) => new Record
    {
        Text = { ["locality"] = "synthetic_probe" }, Numbers = { ["qualified"] = qualified }
    };

    private static void Registration()
    {
        void Reject(string id, Record row)
        {
            var options = Game.PrepareNewOptions(new WorldOptions(),Game.WorldBaseline);
            options.Parameters["v5/textile/" + id] = row;
            try { Game.Open(options); }
            catch (ArgumentException) { checks++; return; }
            throw new InvalidOperationException("Invalid textile declaration accepted at " + id);
        }
        Reject("missing",Probe());
        Reject("suzhou/extra",Probe());
        Reject("suzhou",Probe(2));
        var claim = Probe();
        claim.Text["locality"] = "historical";
        Reject("suzhou",claim);

        // Give each registered location, and one new id, identical real
        // resources in the planning cut. A probe is not a source of skill.
        var input = new MonthInput { Month=1, MonthOfYear=1,
            Options=Game.PrepareNewOptions(new WorldOptions(),Game.WorldBaseline) };
        foreach (string id in Geography.Create(input.Options).Regions.Keys.Append("new_mill"))
        {
            input.Opening.Regions.Add(id,new RegionSpec { Id=id, People=160, Label="same",
                Numbers={["textile_frames"]=1} });
            input.Options.Parameters["v5/textile/"+id] = Probe();
            input.Accounts[id] = new Account { Id=id, Location=id, People=160, NonfarmWorkers=2, Fiber=1 };
        }
        var ids = input.Opening.Regions.Keys;
        var catalog = ClothCatalog.ForSites(ids.Reverse());
        ClothCatalog.Validate(catalog,ids.Count+4,ids.Count,false,regions:ids);
        Check(catalog.Skip(4).Select(item => item.Region).SequenceEqual(ids),"registered variants");
        input.State = Nonfarm.Initial(input.Opening);
        var spun = Nonfarm.Plan(input);
        foreach (var pair in input.Accounts)
        {
            Check(spun.State.Rows[pair.Key].N("v5/weaving_experience")==0 &&
                spun.Industry[pair.Key].YarnProduced==1, "spinning cannot teach weaving");
            pair.Value.Fiber=0;
            pair.Value.Yarn=1;
        }
        input.Month=input.MonthOfYear=2;
        input.State=spun.State;
        var woven = Nonfarm.Plan(input);
        foreach (var pair in woven.Industry)
            Check(woven.State.Rows[pair.Key].N("v5/woven/named")==1 && pair.Value.YarnUsed==1 &&
                pair.Value.WorkersUsed==2 && pair.Value.ClothProduced==1, "same process at "+pair.Key);
        input.Accounts["xian"].NonfarmWorkers=1;
        input.Opening.Regions["sichuan"].Numbers["textile_frames"]=0;
        input.State.Rows["shanxi"].Numbers["v5/yarn/cotton"]=0;
        input.Options.Parameters["v5/textile/new_mill"]=Probe(0);
        var limited=Nonfarm.Plan(input);
        foreach (var id in new[]{"xian","sichuan","shanxi","new_mill"})
            Check(limited.State.Rows[id].N("v5/woven/named")==0,"missing input or inspection "+id);
        Console.WriteLine($"PASS {woven.Industry.Count} sites including a new region, labor, frame and yarn controls");
    }

    private static void Main()
    {
        Registration();
        int places=Reports(0);
        Reports(places-1);
    }

    private static int Reports(int debts)
    {
        // Same displayed label, two inspected domestic production sites.
        // Other shops have an ordinary weave, no inspection declaration.
        var run = new Run((o,v) => {
            // The D153 closure stops a D151 traveller en route. To force
            // separate bookings, leave just one place after old remittances.
            for(int i=0;i<debts;i++)
                v.Parameters["v5/debt/report"+i]=new Record {
                    Text={["from"]="songjiang",["to"]="suzhou",["claim"]="report"+i,["route"]="songjiang>suzhou"},
                    Numbers={["silver"]=1,["due_day"]=151,["start_second"]=i+1}
                };
            v.Parameters["v5/closure/review"]=new Record {
                Text={["corridor"]="songjiang:suzhou"},
                Numbers={["from"]=152L*World.SecondsPerDay,["until"]=153L*World.SecondsPerDay}
            };
            v.Parameters["v5/trade/jianghuai"]=new Record { Numbers={["recognizes"]=0} };
            foreach(string id in new[]{"suzhou","nanjing","jianghuai","xian","middle_yangtze"})
            {
                var r=o.Regions[id];
                r.Numbers["sector_enabled"]=0;
                r.Numbers["textile_frames"]=5;
                r.Fiber=4;
                r.Yarn=0;
                r.Cloth=4;
                r.Label="same";
                r.MarketContacts.Clear();
                if (id=="suzhou"||id=="nanjing")
                    v.Parameters["v5/textile/"+id]=Probe();
                else { r.Yarn=1; r.Numbers["textile_frames"]=1; }
            }
            // Provision the Wuxi transfer district and the receiving desk through D180.
            o.Regions["nanjing"].Grain=o.Regions["jianghuai"].Grain=3000;
            o.Regions["suzhou"].MarketContacts.Add("songjiang");
            var b=o.Regions["songjiang"];
            b.Numbers["textile_frames"]=0;
            b.Cloth=1;
            var seller=o.Regions["southeast"];
            seller.MarketContacts.Clear();
            seller.MarketContacts.Add("songjiang");
            seller.Cloth=6;
        });

        var made=run.At(90);
        var rows=made.Domains[World.DayFrame].Rows;
        var source=rows[Lot+"suzhou/90"];
        var other=rows[Lot+"nanjing/90"];
        foreach (var piece in new[]{source,other})
        {
            string id=piece.S("craft_origin");
            var industry=made.Domains["nonfarm"].Rows[id];
            Check(piece.S("craft_grade")=="named" && piece.S("craft_basis")=="inspection_probe" &&
                piece.S("craft_batch")==made.Batches[3].Id && industry.N("v5/cotton_used")>0 &&
                industry.N("v5/finishing_labor")==1 && industry.N("v5/sale/named")==0,"new inspected piece "+id);
        }
        Check(source.S("craft_word")==other.S("craft_word") &&
            CraftRules.Attribution(source)!=CraftRules.Attribution(other),"equal names, distinct shops");
        var trial=rows[Lot+"middle_yangtze/90"];
        Check(trial.S("craft_grade")=="fine" && trial.S("craft_basis")=="prior_weave","first local trial");
        var issued=run.Frame(120).Rows;
        Check(issued[Site+"middle_yangtze"].S("verified_lot")==trial.S("craft_lot") &&
            issued[Site+"middle_yangtze"].S("verified_via")=="home","actual domestic issue");
        var quote=run.Frame(121).Rows[Letter];
        Check(quote.S("craft_lot")==source.S("craft_lot") && quote.N("ask")==TradeRules.Ask(4,0).Ceiling(),
            "signed piece at opening price");
        // The buyer cut proposes an order. Only the signed reply debits the purse.
        var heard=run.At(123);
        var signed=run.At(124);
        var order=signed.Domains[World.DayFrame].Rows;
        var buyer=order["trade/buyer/songjiang"];
        long price=quote.N("total");
        Check(heard.Domains[World.DayFrame].Rows[Letter].N("escrow")==0 &&
            order[Letter].N("ordered_day")==124 && order[Letter].N("escrow")==price && price>0 &&
            buyer.S("result")=="Ordered" && buyer.S("authority/basis")==quote.S("version") &&
            buyer.S("authority/purpose")=="cloth_bid" && buyer.N("authority/amount")==price &&
            heard.Accounts["songjiang"].Silver-signed.Accounts["songjiang"].Silver==price &&
            heard.Domains[World.DayFrame].Rows["local/songjiang"].N("available_cash")-
                order["local/songjiang"].N("available_cash")==price,"one signed order and one debit");
        var delivered=run.Frame(130).Rows;
        var purchase=delivered[Purchase];
        Check(quote.N("days")==2 && purchase.N("accepted_day")>purchase.N("departed_day") &&
            purchase.N("paid_day")==0 && delivered[Site+"suzhou"].N("verified_day")==0 &&
            !delivered.ContainsKey(Review+"suzhou"),"receipt cannot precede remittance or stand in for use");

        var next=run.At(150);
        var used=next.Domains[World.DayFrame].Rows;
        // The first production close after the D120 home issue can sign
        // the new batch. A later finishing trial may yield ordinary cloth.
        var local=used[Lot+"middle_yangtze/150"];
        Check(local.S("craft_grade")=="named" && local.S("craft_source_lot")==trial.S("craft_lot") &&
            local.N("craft_verified_day")==120 && CraftRules.Attribution(local)!="" &&
            local.S("craft_batch")==next.Batches[5].Id,"new signed batch from prior local practice");
        var use=used[Purchase];
        Check(use.N("paid_day")==132 && use.N("used_day")==150 && use.N("sound_on_use")==10 &&
            used[Site+"suzhou"].N("verified_day")==132 && used[Site+"suzhou"].S("verified_via")=="receipt" &&
            used[Site+"songjiang"].S("sample_lot")==source.S("craft_lot"),"home use and matched sample");
        Check(use.S("use_basis")==next.Batches[5].Id && used[Review+"songjiang"].S("use_basis")==use.S("use_basis"),
            "local report from this use");
        int places=checked((int)run.World.ReadWorldMap().Rows["relay/songjiang"].N("free_at_close"));
        Check(places>=3 && (debts==0 || places==debts+1),"opening relay capacity for three copies");
        int sent=debts==0 ? 151 : 154;
        int coast=debts==0 ? 151 : 153;
        int arrival=debts==0 ? 154 : 156;
        int decision=arrival+1;
        World copy=null;
        for(int day=150;day<=coast+10+1;day++)
        {
            rows=run.Frame(day).Rows;
            CheckReview(rows,day,"jianghuai",151,9,160,quote,other);
            CheckReview(rows,day,"southeast",coast,10,coast+10,quote,other);
            CheckReview(rows,day,"suzhou",sent,2,arrival,quote,other);
            if(day==151)
            {
                long booked=run.World.ReadWorldMap().Rows["relay/songjiang"].N("reserved_at_close");
                Check(booked==(debts==0 ? 3 : places) &&
                    rows["road/songjiang>suzhou"].N("new_load")==(debts==0 ? 1 : debts) &&
                    next.Accounts["songjiang"].Silver-run.World.State.Accounts["songjiang"].Silver==debts,
                    "each remittance and each dispatched copy occupies one place");
            }
            if(day==151 || day==154)
                for(int i=0;i<debts;i++)
                {
                    var due=rows["due/report"+i];
                    Check(due.S("claim")=="report"+i && due.N("funded")==1 && due.N("sent_day")==151 &&
                        (day==151 ? due.N("held")==1 && due.N("paid_day")==0 :
                            due.N("held")==0 && due.N("paid_day")==154 && due.N("deliver_today")==1),
                        "old remittance "+i+" D"+day);
                }
            if(day==sent+1)copy=World.Load(run.World.Save(),run.Opening,run.Options,Rules());
            if(day==decision)
            {
                copy.AdvanceTo(day);
                Check(copy.StateHash()==run.World.StateHash(),"restore in transit");
                var diary=rows["trade/buyer/suzhou"];
                Contrast(diary,quote,use,other);
                CompetingOffers(decision,diary,quote,other);
            }
        }
        var closed=run.At(180);
        copy.AdvanceTo(180);
        Check(copy.StateHash()==run.World.StateHash(),"all reports after restore");
        rows=closed.Domains[World.DayFrame].Rows;
        Check(Delivered(rows[Review+"jianghuai"],151,9) && CraftRules.Known(rows["trade/buyer/jianghuai"],quote)==0 &&
            rows[Site+"songjiang"].N("qualified_total")==0,"recognition disabled and sample without frames");
        Console.WriteLine($"PASS {checks} checks. D90 two origins, D132 receipt, D150 use and local signing without probe, " +
            $"{debts}/{places} prior bookings, Suzhou D{sent} to D{arrival}, recognition D{decision}, " +
            "Jianghuai D151 to D160, D180 controls after restore.");
        return places;
    }

    private static void CheckReview(SortedDictionary<string,Record> rows,int day,string recipient,
        int sent,int days,int arrival,Record quote,Record other)
    {
        if(day>arrival+1)return;
        var report=rows[Review+recipient];
        string edge="songjiang>"+recipient;
        string label=recipient+" D"+day;
        Check(report.S("edge")==edge && report.S("source")=="songjiang" && report.S("recipient")==recipient &&
            report.S("version")==quote.S("version") && report.N("used_day")==150 &&
            report.S("use_basis")==rows[Review+"songjiang"].S("use_basis"),"same use "+label);
        // Only a D151 departure for Suzhou encounters the full D153 closure.
        int stopped=arrival-sent-days;
        int pause=day>=153 ? stopped : 0;
        int elapsed=day-sent-pause;
        if(day<sent)
            Check(report.N("sent_day")==0 && report.N("remaining")==0 && report.N("received_day")==0,"queued "+label);
        else if(day<arrival)
            Check(report.N("sent_day")==sent && report.N("leg_days")==days && report.N("remaining")==days-elapsed &&
                report.N("received_day")==0 && report.N("leg_stopped_seconds")==pause*World.SecondsPerDay,
                "in transit "+label);
        else
            Check(Delivered(report,sent,days) && report.N("received_day")==arrival &&
                report.N("leg_stopped_seconds")==stopped*World.SecondsPerDay,"delivered "+label);
        if(day==sent)Check(rows["road/"+edge].N("new_load")==1,"booked "+label);
        rows.TryGetValue("trade/buyer/"+recipient,out var diary);
        if(day<=arrival)
            Check(diary==null || diary.N("last_report_day")==0 && CraftRules.Known(diary,quote)==0,"unread "+label);
        else
            Check(diary!=null && diary.N("last_report_day")==arrival &&
                CraftRules.Known(diary,quote)==(recipient=="jianghuai" ? 0 : 1000) &&
                CraftRules.Known(diary,other)==0,"read and recognize only the reported maker "+label);
    }

    private static bool Delivered(Record report,long sent,int days)
    {
        long stopped=report.N("leg_stopped_seconds");
        long arrival=(sent+days)*World.SecondsPerDay+stopped;
        return report.N("sent_day")==sent && report.N("leg_start_day")==sent &&
            report.N("leg_days")==days && stopped>=0 && report.N("remaining")==0 &&
            report.N("leg_arrived_at")==arrival &&
            report.N("received_day")==1+(arrival-1)/World.SecondsPerDay;
    }

    private static Record Copy(Record source) => new Record
    {
        Text=new SortedDictionary<string,string>(source.Text,StringComparer.Ordinal),
        Numbers=new SortedDictionary<string,long>(source.Numbers,StringComparer.Ordinal)
    };

    // Replay the buyer cut alone with equivalent offers from two independent
    // shops, equal freight and one purse. Only recognition changes.
    private static void CompetingOffers(int decision, Record diary, Record quote, Record other)
    {
        var demand=typeof(Game).Assembly.GetType("MingMo.Core.Continuity.ClothDemand",true);
        var decide=demand.GetMethod("Decide",BindingFlags.NonPublic|BindingFlags.Static)
            .CreateDelegate<Func<int,Account,Record,Record,Record,Record[],Record[],long,bool,(Record bid,long authorized)>>();
        var ordinary=new Record { Text={["grade"]="coarse",["version"]="sale"},
            Numbers={["accepted_day"]=150,["total"]=quote.N("total")} };
        foreach (int recognizes in new[]{0,1})
        {
            var a=Copy(quote);
            var b=Copy(other);
            b.Text["seller"]="nanjing";
            b.Text["grade"]="named";
            b.Text["version"]="nanjing/121";
            foreach (string term in new[]{"ask","fee","total","days","heard_day"}) b.Numbers[term]=a.N(term);
            var wallet=new Record { Numbers={["available_cash"]=40} };
            var policy=new Record { Numbers={["recognizes"]=recognizes} };
            var (chosen,authorized)=decide(decision,new Account { Id="listener", People=160 },wallet,policy,Copy(diary),new[]{b,a},
                new[]{ordinary},0,false);
            Check(ReferenceEquals(chosen,recognizes==1 ? a : b) && authorized==40-2 &&
                chosen.N("total")>0 && chosen.N("total")<=authorized && a.N("escrow")==0 && b.N("escrow")==0 &&
                wallet.N("available_cash")==40,"one proposal, equal price, recognition "+recognizes);
        }
    }

    private static void Contrast(Record diary, Record quote, Record use, Record other)
    {
        foreach (string key in new[]{"craft_lot","craft_origin","craft_maker","seller","craft_method","craft_grade"})
        {
            var falseClaim=Copy(quote);
            falseClaim.Text[key]=other.S(key,"nanjing");
            if (falseClaim.S(key)==quote.S(key)) falseClaim.Text[key]="other";
            Check(CraftRules.Attribution(falseClaim)=="" && CraftRules.Known(diary,falseClaim)==0,"mixed "+key);
        }
        var blind=Copy(use);
        blind.Text["craft_word"]="";
        Check(CraftRules.Inspect(blind)==CraftRules.Inspect(use) && CraftRules.Known(diary,blind)==0,
            "masking preserves the physical result");
        var renamed=Copy(quote);
        renamed.Text["craft_word"]="new description";
        Check(CraftRules.Attribution(renamed)==CraftRules.Attribution(quote),"spelling is not identity");
    }
}
