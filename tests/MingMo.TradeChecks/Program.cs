using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.Continuity;
using static MingMo.Core.Continuity.TradeRules;
using Price = MingMo.Core.Continuity.TradePrice;

internal static partial class Program
{
    private static int checks;
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
        checks++;
    }

    private static void Invalid(Action act, string message)
    {
        try { act(); }
        catch (ArgumentException) { checks++; return; }
        throw new Exception(message);
    }

    private static void Main()
    {
        Payment();
        Workshop();
        MonthlyPlan();
        WorldPost();
        Preference();
        Market();
        Catalog();
        Console.WriteLine($"PASS {checks} trade operator checks");
    }

    private static TradeBuyer Buyer(string holder, int units, Price willingness, long fees=0,
        bool joint=true, bool perItem=false, long cash=3, long authorized=3, long maxGoods=3, bool partial=true)
        => new TradeBuyer(holder, cash, authorized, maxGoods, fees, Enumerable.Repeat(willingness, units),
            joint, perItem, partial);

    private static void Payment()
    {
        var lot = new TradeLot(4, 5, 5);
        var low = new Price(13, 10);
        var high = new Price(3, 2);
        var a = Buyer("a", 2, high);
        var b = Buyer("b", 2, high);
        var cheap = Buyer("a", 2, low);
        Check(Settle(lot, new[]{cheap, Buyer("b",2,low)}).Status == TradeStatus.CannotPay, "T05 2+2 cannot cover 5");
        Check(Settle(lot, new[]{a, Buyer("b",2,high,joint:false)}).Status == TradeStatus.Unauthorized, "joint assent");
        var all = Settle(lot, new[]{b,a});
        Check(all.Status == TradeStatus.Filled && all.Payments["a"] == 3 && all.Payments["b"] == 2, "largest remainder");
        var freight = Settle(lot, new[]{Buyer("a",2,high,1), b});
        Check(freight.Payments["a"] == 2 && freight.Payments["b"] == 3, "freight constrains rounding");
        Check(Settle(lot, new[]{Buyer("a",2,high,1), Buyer("b",2,high,1)}).Status == TradeStatus.CannotPay, "both pay freight");
        Check(Settle(lot, new[]{Buyer("a",2,high,perItem:true), Buyer("b",2,high,perItem:true)}).Status == TradeStatus.CannotPay, "per piece assent");
        var asym = Settle(new TradeLot(2,2,3),new[]{Buyer("a",1,high), Buyer("b",1,new Price(2))});
        Check(asym.Payments["a"] == 1 && asym.Payments["b"] == 2, "asymmetric caps");
        var first = Settle(lot, new[]{a});
        var last = Settle(first.Remainder, new[]{b});
        Check(first.Price == 3 && last.Price == 2 && first.Cost + last.Cost == 5, "2+2 prefixes");
        Check(last.Remainder.Delivered == 4 && first.Payments["a"] == 3, "refund uses actual payment, parent cursor retained");
        Check(Settle(lot,new[]{cheap}).Status == TradeStatus.CannotPay, "T07 1.3 cannot cover first 2");
        Check(Settle(lot,new[]{Buyer("a",1,high)}).Status == TradeStatus.CannotPay, "first single requires 2");
        Check(Settle(new TradeLot(4,5,5,retail:false),new[]{a}).Status == TradeStatus.CannotPay, "wholesale");
        Check(Settle(lot,new[]{Buyer("a",2,high,authorized:2)}).Status == TradeStatus.CannotPay, "authorization");
        Check(Settle(lot,new[]{Buyer("a",2,high,cash:2)}).Status == TradeStatus.CannotPay, "cash");
        Check(Settle(lot,new[]{Buyer("a",2,high,maxGoods:2)}).Status == TradeStatus.CannotPay, "goods cap");
        Invalid(()=>Settle(lot,new[]{a,a}), "duplicate payer");
        var accepted = new Dictionary<string,int>{{"a",1},{"b",1}};
        Check(SettleShort(lot,new[]{a,b},accepted).Status == TradeStatus.CannotPay, "unaffordable short");
        accepted["a"]=2; accepted["b"]=0;
        Check(SettleShort(lot,new[]{a,b},accepted).Price == 3, "authorized short");
        accepted["a"]=0; accepted["b"]=2;
        Check(SettleShort(lot,new[]{a,b},accepted).Status == TradeStatus.CannotPay, "cannot exceed frozen amount");
        Check(SettleShort(lot,new[]{Buyer("a",2,high,partial:false),b},accepted).Status == TradeStatus.Unauthorized, "no partial");
        for(int n=1;n<=16;n++)
        for(int price=n;price<3*n;price++)
        for(int split=1;split<=n;split++)
        {
            var parent = new TradeLot(n,price-1,price);
            long paid=0, cost=0;
            while(parent.Delivered<n)
            {
                int units=(int)Math.Min(split,n-parent.Delivered);
                var part=Settle(parent,new[]{Buyer("a",units,new Price(5),cash:100,authorized:100,maxGoods:100)});
                paid+=part.Price; cost+=part.Cost;
                parent=part.Remainder;
                Check(part.Status==TradeStatus.Filled && part.Price>0 && paid==(price*parent.Delivered+n-1)/n, "prefix conservation");
            }
            Check(cost==price-1 && paid==price,"parent conserved");
        }
        var huge=Settle(new TradeLot(long.MaxValue,long.MaxValue,long.MaxValue,long.MaxValue-2),new[]{a});
        Check(huge.Price==2 && huge.Cost==2, "wide intermediate");
    }

    private static void Workshop()
    {
        Check(Need(0)==0 && Need(80+80)==1 && Need(230)==2, "T09 aggregate before ceiling");
        Check(Need(long.MaxValue,1)==long.MaxValue, "safe ceiling");
        var use=Demand(5,1,1,1,1);
        Check(use.Unmet==2 && use.ToOrder==1, "in transit is not use");
        Check(Demand(2,1,1,3,0).TransfersUsed==0, "no duplicate consumption");
        Check(OptionalBudget(100,10,30,0,5000,5000)==15 && OptionalBudget(100,0,0,1,5000,10000)==0, "one reserve, stress and L1 veto");
        var spool=Spin(2,5,5,10,1);
        Check(spool.Cotton==2 && spool.Bast==1 && spool.LaborUsed==4,"bast needs water and extra work");
        var empty=Weave(0,0,0,1,1,1,0,false);
        Check(empty.Units==0,"T11 current spinning cannot supply weaving");
        var run=Weave(1,2,1,4,5,4,1,true);
        Check(run.Named==1 && run.Coarse==3 && run.Fine==0 && run.LaborUsed==5 && run.Units==4, "exclusive output");
        Check(Weave(0,2,1,3,5,3,2,true).Named==0 && Weave(1,0,0,1,2,1,1,false).Fine==1, "qualification and cotton provenance");
        Check(Weave(1,1,1,3,1,1,1,true).Coarse==1, "one worker can still weave coarse");
        var old = new ClothStock(0,1,1);
        var flow = old.Reserve(1,1,0);
        Check(flow.Household.Fine==1 && flow.PublicPending.Named==1 && flow.ForSale.Units==0, "T10 household, public, no resale");
        Check(flow.ForSale.Add(new ClothStock(1,0,0)).Units==1,"one closing unit after production");
        Check(ArrivalUse(3,2,1,true,true)==1 && ArrivalUse(3,2,2,true,true)==0 &&
            ArrivalUse(3,2,0,false,true)==0 && ArrivalUse(3,2,0,true,false)==0,"pre-existing beneficiary only");
        Invalid(()=>Weave(-1,0,0,1,1,1,1,true),"negative stock");
    }

    private static void Preference()
    {
        var first = Willingness(new Price(1),600,400,10000,10000,0,2000,0,3000);
        Check(first==new Price(13,10) && first<new Price(131,100),"T04 no truncation");
        var repeat = Marginal(new Price(13),1000,1,2);
        Check(repeat[0]==new Price(117,10) && repeat[1]==new Price(1053,100), "same window decay");
        Check(Willingness(new Price(10),600,400,10000,0,-200,0,0,3000)==new Price(52,5), "functional buyer");
        Check(Willingness(new Price(10),600,400,10000,10000,500,2000,0,3000)==new Price(13), "capped");
        Invalid(()=>Willingness(new Price(0),600,400,10000,10000,0,2000,0,3000),"T06 no free reference");
        var seen = new[]{
            new TradeReview("a","east","v",1,2,1000),
            new TradeReview("a","east","v",1,4,1000),
            new TradeReview("b","east","v",1,2,1000),
            new TradeReview("c","west","v",1,2,-1000),
            new TradeReview("d","east","other",1,2,-1000)};
        long Score(int window,bool recognized=true) => KnownReviews(seen,"east","v",window,recognized,6,8000,2000);
        Check(Score(2)==0 && Score(3)==2000 && Score(7)==1600 && Score(7,false)==0, "T14 address, time, replay, recognition");
    }

    private static void Market()
    {
        foreach (var branch in new[]{"full","hidden","no report","fixed"})
        {
            int step=0;
            long revenue=0;
            for(int round=0;round<3;round++)
            {
                var ask=Ask(8,step);
                var claims=new List<TradeClaim>();
                foreach(var holder in new[]{"a","b"})
                {
                    int weight=holder=="a"?10000:5000;
                    var ceiling=Willingness(new Price(10),600,400,weight,weight,0,branch=="hidden"?0:2000,0,3000);
                    if (ceiling>=ask+new Price(1)) claims.Add(new TradeClaim(holder,holder,31,1));
                }
                var shares=Allocate(1,claims,round);
                Check(shares.Single(x=>x.Value==1).Key==(branch!="hidden" && round==1?"b":"a"), "tie rotation");
                int expected=branch=="hidden" || (branch=="full" && round==2)?1:2;
                Check(claims.Count==expected,"eligible orders");
                if(branch!="fixed") step=NextStep(step,true,true,true,branch!="no report" && claims.Count>1,true);
                revenue+=ask.Ceiling();
            }
            Check(revenue==(branch=="full"?33:30),"three rounds "+branch);
        }
        Check(NextStep(1,true,false,true,true,true)==1 && NextStep(1,true,true,false,true,true)==1 &&
            NextStep(1,false,false,false,false,false)==1 && NextStep(1,false,false,false,false,true)==0,
            "only delivered evidence");
        var l1 = new TradeClaim("1","basic",21,1);
        var pool = new[]{new TradeClaim("2","office",30,1),l1,new TradeClaim("3","gift",31,1),l1};
        Check(Allocate(1,pool)["basic"]==1 && Allocate(1,pool.Reverse())["basic"]==1,"T12 priority");
        var split=new[]{new TradeClaim("1","a",21,2),new TradeClaim("2","a",21,2),new TradeClaim("3","b",21,4)};
        Check(Allocate(4,split)["a"]==2 && Allocate(4,split.Reverse())["b"]==2, "split order gives no advantage");
        Invalid(()=>Allocate(2,new[]{l1,new TradeClaim("1","fake",21,1)}),"conflicting id");
        Invalid(()=>Allocate(2,new[]{new TradeClaim("id","fake",21,0)}),"empty claim");
        var opening=new TradeReference("start",ReferenceKind.Opening, new Price(10),1,0,5);
        var sold=new TradeReference("sale",ReferenceKind.Sale,new Price(9),3,1,6);
        var quote=new TradeReference("ask",ReferenceKind.Quote,new Price(7),2,2,9);
        var refs=new[]{opening,quote,sold,new TradeReference("b",ReferenceKind.Sale,new Price(11),2,1,6),
            new TradeReference("gift",ReferenceKind.Gift,new Price(1),99,1,20)};
        Check(Reference(refs,1)==new Price(10) && Reference(refs,3)==new Price(9) &&
            Reference(refs,7)==new Price(7) && Reference(refs,10)==null,"T08 weighted median, validity, cold start");
        var coarse = new TradeOption("coarse",new Price(1),new Price(1),0,1);
        var fine = new TradeOption("fine",new Price(1),new Price(13,10),3000,1);
        Check(Choose(new[]{coarse,fine},1,1).Item=="fine","T04 equal ask, positive surplus");
        Check(Choose(new[]{fine},1,1).Status==TradeStatus.Filled,"cold start");
        Check(Choose(new[]{fine},1,0).Status==TradeStatus.CannotPay &&
              Choose(new[]{fine},0,1).Status==TradeStatus.NoDemand &&
              Choose(Array.Empty<TradeOption>(),1,1).Status==TradeStatus.NoOffer &&
              Choose(new[]{new TradeOption("none",new Price(1),null,0,0)},1,1).Status==TradeStatus.NoSurplus &&
              Choose(new[]{new TradeOption("none",new Price(1),null,0,1)},1,1).Status==TradeStatus.NoReference,"T08 distinct causes");
        Invalid(()=>Choose(new[]{coarse,coarse},1,1),"T06 same market item");
    }

    private static void Catalog()
    {
        var items=ClothCatalog.Initial;
        ClothCatalog.Validate(items,5,1,false);
        Invalid(()=>ClothCatalog.Validate(items,4,1,false),"T21 total cap");
        Invalid(()=>ClothCatalog.Validate(items,5,0,false),"variant cap");
        Invalid(()=>ClothCatalog.Validate(items,5,1,true),"unbound historical opening");
        Invalid(()=>ClothCatalog.Validate(items.Concat(items),10,2,false),"duplicate keys");
        Invalid(()=>ClothCatalog.Validate(items.Append(new ClothItem("raw",ClothTier.Input,"fiber")),6,1,false),"duplicate legacy");
        Invalid(()=>ClothCatalog.Validate(items.Append(new ClothItem("bad",ClothTier.Fine,null,"cloth_coarse")),6,2,false),"tier conflict");
        Invalid(()=>ClothCatalog.Validate(items.Append(new ClothItem("bad",ClothTier.Fine,null,"missing")),6,2,false),"reference");
        Invalid(()=>ClothCatalog.Validate(items,5,1,false,new[]{"yarn"}),"input consumer");
    }
}
