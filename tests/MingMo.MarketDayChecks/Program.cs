using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core;

internal static class Program
{
    private const string Seller="songjiang", Buyer="southeast";
    private const string Forward=Seller+">"+Buyer, Reverse=Buyer+">"+Seller;
    private const string Board="trade/market/"+Seller, Offer="trade/offer/"+Seller,
        Post="trade/post/"+Forward, Diary="trade/buyer/"+Buyer;
    private static int checks;
    private static void Check(bool condition,string message)
    {
        if(!condition)throw new InvalidOperationException(message);
        checks++;
    }

    private static void Main(string[] args)
    {
        var groups=new Dictionary<string,Action>{
            {"opening",OpeningTrade},{"ordinary",Ordinary},{"price",Price},{"refusal",Refusal},
            {"capacity",Capacity},{"boundary",Boundary},{"return",LateReturn},{"special",Special}
        };
        foreach(string group in args.Length==0?groups.Keys.ToArray():args)
        {
            groups[group]();
            Console.WriteLine("PASS market day "+group);
        }
        Console.WriteLine("PASS "+checks+" daily trade checks");
    }

    // Keep all production, settlement and geography rules. For controlled
    // contrasts change finite initial assets, contacts or direct sailing time.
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
        private readonly long silver,cloth;

        internal Run(Action<Opening,WorldOptions> scenario=null)
        {
            Options=Game.PrepareNewOptions(new WorldOptions{StartYear=1627},Game.WorldBaseline);
            // This controlled fixture supplies its own travel times.
            Options.Parameters["v5/atlas"].Numbers["enabled"]=0;
            Opening=Geography.Create(Options);
            scenario?.Invoke(Opening,Options);
            World=scenario==null?Game.Open(Options):new World(Opening,Options,Rules());
            var first=World.Conservation();
            silver=first.N("silver");
            cloth=first.N("cloth");
        }

        internal WorldState At(int day)
        {
            while(World.Day<day)
            {
                World.AdvanceTo(World.Day+1);
                var total=World.Conservation();
                Check(total.N("silver")==silver,"silver including holds on day "+World.Day);
                Check(total.N("cloth")+total.N("cloth_used")==cloth+total.N("cloth_produced"),
                    "cloth including held and travelling pieces on day "+World.Day);
            }
            var state=World.State;
            foreach(var region in Opening.Regions.Keys)
            {
                var row=state.Domains["nonfarm"].Rows[region];
                long projected=new[]{"unknown","coarse","fine","named"}.Sum(g=>row.N("v5/cloth/"+g));
                Check(projected==state.Accounts[region].Cloth,"grade projection "+region+" day "+day);
            }
            return state;
        }

        internal Record Read(int day,string key) => At(day).Domains[World.DayFrame].Rows[key];
    }

    private static void OpeningTrade()
    {
        var world=Game.OpenNew(new WorldOptions(),Game.WorldBaseline);
        var map=world.ReadWorldMap().Rows;
        Check(map["map"].N("enabled")==1,"opening requires terrain schedules");
        var initial=world.Conservation();
        var dispatched=new Dictionary<string,Record>();
        int paid=0;
        // Observe the first quarter, including the issue after the first sale window.
        for(int day=1;day<=3*30;day++)
        {
            world.AdvanceTo(day);
            var now=world.Conservation();
            Check(now.N("silver")==initial.N("silver") &&
                now.N("cloth")+now.N("cloth_used")==initial.N("cloth")+now.N("cloth_produced"),
                "opening custody on day "+day);
            var rows=world.ReadWorldDay().Rows;
            Check(!rows.Any(p=>p.Key.StartsWith("trade/",StringComparison.Ordinal) && p.Value.S("grade")=="named"),
                "no opening place-name premium");
            foreach(var post in rows.Where(p=>p.Key.StartsWith("trade/post/",StringComparison.Ordinal) &&
                p.Value.N("departed_day")==day).Select(p=>p.Value))
            {
                Check(post.N("days")==map["edge/"+post.S("out")].N("service_days") &&
                    post.N("back_days")==map["edge/"+post.S("back")].N("service_days") &&
                    post.N("sent_day")>0 && post.N("heard_day")>=post.N("sent_day")+post.N("days") &&
                    post.N("ordered_day")>post.N("heard_day") &&
                    post.N("broker_day")>=post.N("ordered_day")+post.N("back_days") &&
                    day>post.N("broker_day") && post.N("escrow")==post.N("ask")+post.N("fee") &&
                    post.N("ask")>0 && rows["trade/offer/"+post.S("seller")].N("cloth")==1,
                    "unfunded or premature shipment "+post.S("version"));
                dispatched.Add(post.S("version"),post);
            }
            var receipts=rows.Where(p=>p.Key.StartsWith("trade/use/",StringComparison.Ordinal)).Select(p=>p.Value).ToArray();
            foreach(var item in receipts)
            {
                var post=dispatched[item.S("version")];
                Check(item.S("buyer")==post.S("buyer") && item.S("seller")==post.S("seller") &&
                    item.N("total")==post.N("escrow") && item.N("fee")==post.N("fee") &&
                    item.N("accepted_day")>=post.N("departed_day")+post.N("days") && item.N("accepted_day")<=day &&
                    (item.N("used_day")==0 || item.N("used_day")>=item.N("accepted_day")),
                    "unmatched acceptance "+item.S("version"));
                if(item.N("paid_day")==0)continue;
                Check(item.N("paid_day")>item.N("accepted_day")+post.N("back_days") &&
                    item.N("paid_day")<=day,"premature remittance");
                if(item.N("paid_day")!=day)continue;
                paid++;
                Console.WriteLine($"Sale {item.S("version")} to {item.S("buyer")} D{post.N("departed_day")} / D{item.N("accepted_day")} / D{day}, {item.N("total")} silver");
            }
            foreach(var group in receipts.GroupBy(x=>x.S("buyer")))
                Check(rows["trade/buyer/"+group.Key].N("total_accepted")==group.Count(),
                    "buyer receipts "+group.Key);
            foreach(var group in receipts.GroupBy(x=>x.S("seller")))
            {
                var board=rows["trade/market/"+group.Key];
                var settled=group.Where(x=>x.N("paid_day")>0 && x.N("paid_day")<=day);
                Check(board.N("total_paid")==settled.Sum(x=>x.N("total")) &&
                    board.N("total_freight")==settled.Sum(x=>x.N("fee")),"seller receipts "+group.Key);
            }
        }
        Check(paid>0,"no ordinary paid trade in the opening quarter");
    }

    private static void Ordinary()
    {
        var run=new Run();
        var stock=run.At(30);
        Check(stock.Domains["nonfarm"].Rows[Seller].N("v5/sale/unknown")==1,"real opening surplus");
        long wallet=stock.Accounts[Buyer].Silver;
        long seller=stock.Accounts[Seller].Silver;
        var ready=run.At(31);
        Check(ready.Accounts[Seller].Cloth==stock.Accounts[Seller].Cloth-1 &&
            ready.Accounts[Seller].Silver==seller-1,"one piece and one bond despite several recipients");
        var frame=ready.Domains[World.DayFrame].Rows;
        Check(frame[Offer].N("cloth")==1 && frame[Offer].N("bond")==1 &&
            frame[Post].S("grade")=="unknown" && frame[Post].N("remaining")==4,"ordinary consignment");
        Check(frame["road/"+Forward].N("new_load")>0,"mail occupies real corridor");
        Check(run.Read(32,"road/"+Forward).N("load")>0,"prior letter retains space");
        var heard=run.At(35);
        Check(heard.Accounts[Buyer].Silver==wallet && heard.Domains[World.DayFrame].Rows[Post].N("heard_day")==35,
            "receipt does not authorize a same-day purchase");
        var escrow=run.Read(36,Post);
        var evidence=run.Read(36,Diary);
        Check(evidence.S("reference_kind")=="Quote" && evidence.N("reference_received")==35 &&
            evidence.S("reference_source")==escrow.S("version"),"local reference tied to the delivered generic quote");
        Check(escrow.N("escrow")==6 && escrow.S("tier")=="L1" &&
            run.World.State.Accounts[Buyer].Silver==wallet-6,"authorized basic purchase");
        Check(escrow.Numbers.Keys.All(k=>!k.Contains("willing") && !k.Contains("limit") && !k.Contains("budget")),
            "broker did not receive private willingness");
        Check(run.Read(40,Post).N("broker_day")==40,"actual return letter");
        var cargo=run.Read(43,Post);
        Check(cargo.S("stage")=="cargo" && cargo.N("departed_day")==43,"broker releases the unique piece");
        string pre=run.World.DayPhaseToken();
        var first=run.World.CommitDayPhase(44,"P1",pre);
        Check(run.World.CommitDayPhase(44,"P1",pre).ResultToken==first.ResultToken,"P1 repeat");
        var resume=Game.Restore(run.World.Save());
        var second=resume.CommitDayPhase(44,"P2",first.ResultToken);
        Check(resume.CommitDayPhase(44,"P2",first.ResultToken).ResultToken==second.ResultToken,"P2 repeat");
        Check(run.At(46).Accounts[Buyer].Cloth==0,"no early credit");
        var delivery=run.At(47);
        Check(delivery.Accounts[Buyer].Cloth==1 && delivery.Accounts[Seller].Silver==seller-1 &&
            delivery.Domains["nonfarm"].Rows[Buyer].N("v5/sale/unknown")==0,"inspection before access, no resale");
        Check(run.Read(48,Post).S("stage")=="remit" && run.Read(51,Board).N("total_paid")==0,
            "return consumes a separate trip");
        var paid=run.At(52);
        Check(paid.Accounts[Seller].Silver==seller+6 && paid.Domains[World.DayFrame].Rows[Board].N("total_freight")==1,
            "one receipt releases the bond and pays the regional carrier");
        var surplus=run.Read(57,"trade/buyer/middle_yangtze");
        Check(surplus.N("total_refunded")==6,"last losing hold returned before the ticket was retired");
        var use=run.Read(60,"trade/use/songjiang/31");
        Check(use.N("used_day")==60 && use.S("used_for")=="home" && use.N("accepted_day")==47 &&
            use.N("paid_day")==52,"receipt used only in later monthly issue");
        resume.AdvanceTo(60);
        Check(run.World.StateHash()==resume.StateHash(),"checkpoint recovery during cargo");
        var later=run.At(91);
        Check(later.Domains[World.DayFrame].Rows.Values.Any(r=>r.S("grade")=="coarse" &&
            r.N("quoted_day")==91),"new weaving entered a later sale window");
    }

    private static void OneRoute(Opening opening,int days)
    {
        var site=opening.Regions[Seller];
        site.MarketContacts.Clear();
        site.MarketContacts.Add(Buyer);
        opening.Routes[Forward].TravelDays=opening.Routes[Reverse].TravelDays=days;
        opening.Regions["nanjing"].Cloth=opening.Regions["suzhou"].Cloth=2;
    }

    private static void Price()
    {
        Run Case(long report) => new Run((opening,options)=>{
            OneRoute(opening,4);
            opening.Regions[Seller].MarketContacts.Add("jianghuai");
            opening.Regions[Seller].Cloth=5;
            options.Parameters["v5/trade/"+Seller]=new Record { Numbers={["report_excess"]=report} };
        });
        var full=Case(1);
        var blind=Case(0);
        foreach(var run in new[]{full,blind})
        {
            var awarded=run.At(43).Domains[World.DayFrame].Rows;
            Check(awarded[Offer].S("consignee")=="jianghuai" && awarded[Post].N("escrow")==6,
                "two funded orders, one winner");
            Check(run.Read(53,Board).N("step/ordinary")==0,"no early repricing");
            Check(run.Read(54,Board).N("total_paid")==6 && run.Read(54,Board).N("step/ordinary")==0,
                "receipt cannot reset the price on its own day");
        }
        var next=full.Read(55,Board);
        Check(next.N("review_excess_day")==44 && next.N("review_receipt_day")==54 &&
            next.N("review_day")==55 && next.N("ask")==6,"received scarcity and settlement change the new ask");
        Check(blind.Read(55,Board).N("ask")==5,"withheld excess report leaves the ask unchanged");
    }

    private static void Refusal()
    {
        var poor=new Run((o,v)=>{
            OneRoute(o,4);
            v.Parameters["v5/trade/"+Buyer]=new Record {Numbers={["spending_limit"]=5}};
        });
        long cash=poor.At(30).Accounts[Buyer].Silver;
        Check(poor.Read(36,Diary).S("result")=="CannotPay" && poor.Read(36,Post).N("escrow")==0,
            "buyer refuses an unaffordable delivered price");
        var expired=poor.At(41);
        Check(expired.Accounts[Buyer].Silver==cash && expired.Accounts[Seller].Cloth==1 &&
            expired.Domains[World.DayFrame].Rows[Board].S("result")=="Declined","unaccepted piece returned to stock");
        var blocked=new Run((o,v)=>{OneRoute(o,4);v.BlockedRoutes.Add(Reverse);});
        Check(blocked.Read(31,Board).S("result")=="NoRoute" && blocked.World.State.Accounts[Seller].Cloth==1,
            "no contract without a route back");
        var noBond=new Run((o,v)=>{OneRoute(o,4);o.Regions[Seller].Silver=0;});
        Check(noBond.Read(31,Board).S("result")=="NoBond","unfunded guarantee");
    }

    private static void Capacity()
    {
        // Opposing letters try to board the same craft on the same day.
        var run=new Run((o,v)=>{
            foreach(var pair in new[]{(Seller,"suzhou"),("suzhou",Seller)})
            {
                var region=o.Regions[pair.Item1];
                region.MarketContacts.Clear();
                region.MarketContacts.Add(pair.Item2);
                o.Routes[pair.Item1+">"+pair.Item2].Capacity=1;
            }
            o.Regions["nanjing"].Cloth=2;
        });
        const string outward="road/songjiang>suzhou",reverse="road/suzhou>songjiang";
        for(int d=31;d<=33;d++)
        {
            var rows=run.At(d).Domains[World.DayFrame].Rows;
            long Load(string key,string name) => rows.TryGetValue(key,out var x)?x.N(name):0;
            Check(Load(outward,"load")+Load(reverse,"load")== (d==33?0:1) &&
                Load(outward,"new_load")+Load(reverse,"new_load")== (d==31?1:0),
                "one physical berth shared through the arrival day");
            Check(!rows.ContainsKey("trade/offer/suzhou"),"counterflow cannot take occupied capacity");
        }
        Check(run.Read(34,"trade/offer/suzhou").N("quoted_day")==34,"berth available after completed delivery");
    }

    private static void Boundary()
    {
        var run=new Run((o,v)=>OneRoute(o,9));
        var pre=run.At(59);
        Check(pre.Domains[World.DayFrame].Rows[Post].N("remaining")==1,"cargo one day before cutoff");
        var p1=run.World.CommitDayPhase(60,"P1",run.World.DayPhaseToken());
        var copy=World.Load(run.World.Save(),run.Opening,run.Options,Rules());
        Check(copy.OpenDayPhase==60 && copy.State.Accounts[Buyer].Cloth==0,"cutoff recovery preserves custody");
        copy.CommitDayPhase(60,"P2",p1.ResultToken);
        var end=run.At(60);
        Check(end.Batches[2].OpeningBalances[Buyer].Cloth==0 &&
            end.Accounts[Buyer].Cloth==end.Batches[2].Industry[Buyer].ClothProduced+1 &&
            end.Domains[World.DayFrame].Rows[Post].N("accepted_day")==60,"delivery after the monthly batch");
        Check(run.Read(70,Board).N("total_paid")==7,"return crosses a month without early credit");
        copy.AdvanceTo(70);
        Check(copy.StateHash()==run.World.StateHash(),"materialized P1 on the monthly boundary");
    }

    private static void LateReturn()
    {
        var run=new Run((o,v)=>{
            OneRoute(o,10);
            v.Parameters["corridor_closure/"+o.Routes[Forward].Corridor]=new Record
                {Numbers={["first_month"]=3,["last_month"]=3}};
        });
        var sailing=run.Read(60,Post);
        var stalled=run.Read(65,Post);
        Check(sailing.N("leg_days")==10 && sailing.N("leg_start_day")==53 &&
            sailing.N("remaining")==3 && stalled.N("remaining")==3 && stalled.N("leg_stalled_days")==5,
            "closure stops a dispatched piece");
        var hold=run.At(66).Domains[World.DayFrame].Rows;
        Check(hold[Post].N("refund")==7 && hold[Post].N("escrow")==0 &&
            hold[Offer].N("cloth")==1 && hold["road/"+Forward].N("load")>0,"expiry releases only the local hold");
        var refused=run.Read(93,Post);
        Check(refused.N("stalled_days")==30 && refused.N("rejected_day")==93 &&
            refused.N("compensation")==1 && refused.N("accepted_day")==0,"late inspection forfeits seller bond");
        Check(run.Read(94,Post).S("stage")=="return","physical return waits for transport");
        var returned=run.At(104);
        Check(returned.Domains[World.DayFrame].Rows[Offer].N("returned_day")==104 &&
            returned.Domains[World.DayFrame].Rows[Board].N("total_paid")==0,"rejected shipment cannot earn payment");
        Check(!returned.Domains[World.DayFrame].Rows.ContainsKey("trade/use/songjiang/31"),
            "no consumption or endorsement of a rejected piece");
    }

    private static void Special()
    {
        var run=new Run((o,v)=>{
            var site=o.Regions[Seller];
            site.Fiber=4;
            site.Yarn=0;
            site.Numbers["sector_enabled"]=0;
            o.Regions[Buyer].Numbers["textile_frames"]=0;
            v.Parameters["v5/trade/lingnan"]=new Record {Numbers={["recognizes"]=0}};
            v.Parameters["v5/textile/songjiang"]=new Record
                {Text={["locality"]="synthetic_probe"},Numbers={["qualified"]=1}};
        });
        var spun=run.At(60).Domains["nonfarm"].Rows[Seller];
        Check(spun.N("v5/yarn/cotton")==4 && spun.N("v5/woven/named")==0,"cotton is still yarn");
        var woven=run.At(90).Domains["nonfarm"].Rows[Seller];
        Check(woven.N("v5/woven/named")==1 && woven.N("v5/finishing_labor")==1 &&
            woven.N("v5/sale/named")==0,"qualified finishing, no current resale");
        Check(run.At(120).Domains["nonfarm"].Rows[Seller].N("v5/sale/named")==1,"named surplus after prior use");
        var allocation=run.At(133).Domains[World.DayFrame].Rows;
        Check(allocation[Post].S("tier")=="L1" && allocation[Post].S("stage")=="cargo" &&
            allocation["trade/post/songjiang>jianghuai"].S("tier")=="L3","L1 and L3 share one named piece");
        const string review="trade/review/songjiang/121/songjiang";
        Check(!run.At(149).Domains[World.DayFrame].Rows.ContainsKey(review),"no review merely for receiving goods");
        var used=run.Read(150,"trade/use/songjiang/121");
        Check(used.S("used_for")=="home" && used.N("paid_day")==142,"verified household use after payment");
        Check(run.Read(151,review).N("sent_day")==151 && run.Read(154,review).N("received_day")==0 &&
            run.Read(155,review).N("received_day")==155,"actual use report travels to an addressed neighbour");
        var received=run.At(158).Domains[World.DayFrame].Rows;
        Check(received["trade/review/songjiang/121/middle_yangtze"].N("received_day")==158 &&
            received["trade/review/songjiang/121/lingnan"].N("received_day")==158 &&
            (!received.TryGetValue("trade/buyer/middle_yangtze",out var today) || today.N("known_bp")==0),
            "same-day reviews cannot explain earlier choices");
        var knowledge=run.At(159).Domains[World.DayFrame].Rows;
        Check(knowledge["trade/buyer/middle_yangtze"].N("known_bp")==1000 &&
            knowledge["trade/buyer/lingnan"].N("last_report_day")==158 &&
            knowledge["trade/buyer/lingnan"].N("known_bp")==0,"delivered use history requires recognition");
    }
}
