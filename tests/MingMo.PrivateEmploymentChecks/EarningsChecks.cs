using MingMo.Core;

internal static class EarningsChecks
{
    const string Firm = "private:port:port_merchants";

    static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidDataException(reason);
    }

    static void Enable(MonthInput input, string key)
    {
        var option = new Record();
        option.Numbers["enabled"] = 1;
        input.Options.Parameters[key] = option;
    }

    static Observation Notice(MonthInput input, string topic, string id, string from, string to, int sourceMonth = 4)
    {
        var note = new Observation { Id=id, BatchId="batch/"+id, Topic=topic, Source="region:"+from,
            Recipient="region:"+to, SourceMonth=sourceMonth, ReceivedMonth=sourceMonth+1, Status="received" };
        input.Known[id] = note;
        return note;
    }

    static MonthInput Market()
    {
        var i = new MonthInput { Month=6,Day=180,Year=1644,MonthOfYear=6 };
        Enable(i,"private_employment"); Enable(i,"earned_livelihood");
        foreach (var id in new[] {"supplier","port","customer"})
        {
            var r = new RegionSpec { Id=id, Polity="p", LegalPolity="p", Controller="p", People=30,NeedPerMonth=10,SaleReserveMonths=2 };
            r.MarketContacts.AddRange(new[] {"supplier","port","customer"}.Where(x=>x!=id));
            i.Opening.Regions.Add(id,r);
            i.Accounts.Add(id,new Account {Id=id,Location=id,People=30,Need=10,Silver=10,Grain=id=="supplier"?70:20});
            i.Jurisdictions.Add(id,new Jurisdiction {Region=id,Collector="p",Controller="p"});
        }
        i.Opening.Polities.Add("p",new PolitySpec {Id="p",Seat="port"});
        i.Accounts.Add("treasury:p",new Account{Id="treasury:p",Location="port"});
        foreach(var pair in new[]{("supplier","port"),("port","supplier"),("port","customer"),("customer","port")})
        {
            var edge=new RouteSpec{Id=pair.Item1+">"+pair.Item2,Origin=pair.Item1,Destination=pair.Item2,TravelDays=4,Capacity=20};
            edge.Text["route_transport_class"]="sea";
            i.Opening.Routes[edge.Id]=edge;i.RouteRoom[edge.Id]=20;
        }
        i.Opening.PrivateHolders[Firm]=new PrivateHolder{Id=Firm,Role="port_merchants",Region="port",OpeningSilver=12};
        i.Accounts[Firm]=new Account{Id=Firm,Location="port",Silver=12};
        var offer=Notice(i,"regional_offer","seller-quote","supplier","port");
        offer.Values.Text["region"]="supplier";offer.Values.Numbers["grain"]=10;offer.Values.Numbers["unit_price"]=2;
        var wants=Notice(i,"regional_offer","demand","customer","port");
        wants.Values.Text["region"]="customer";wants.Values.Numbers["food_need"]=10;wants.Values.Numbers["buying_budget"]=10;
        foreach(var id in new[]{"profit-a","profit-b"})
        {
            var note=Notice(i,"merchant_payment_received",id,"customer","port",id=="profit-a"?2:3);
            note.Values.Text["origin"]=Firm;note.Values.Text["destination"]="customer";note.Values.Text["merchant"]=Firm;
            note.Values.Numbers["grain"]=1;note.Values.Numbers["silver"]=3;note.Values.Refs.Add("returned/"+id);
            i.Accounts[Firm].Numbers["earned_receipt/"+id]=1;
        }
        i.Accounts[Firm].Numbers["earned_reinvestment_budget"]=2;
        i.State=Economy.Initial(i.Opening);i.State.Row("assessment_period").Numbers["month"]=5;
        return i;
    }

    static DomainPlan Plan(Action<MonthInput> change)
    {
        var i=Market();change(i);
        var planned=Economy.Plan(i);
        PrivateEmployment.OfferWorkerFood(i,planned);
        return planned;
    }

    public static void Run()
    {
        var on=Plan(_=>{});
        var flow=on.Flows.Single(f=>f.Destination==Firm);
        var cash=on.Facts.Single(f=>f.Topic=="merchant_reinvestment_authorized");
        Check(flow.Purpose=="port_reinvestment" && flow.Basis=="profit-a" && flow.Authorization=="seller-quote","wrong financing authority");
        Check(flow.Grain==4 && flow.Silver==8 && cash.N("funding/profit-a")==1 && cash.N("funding/profit-b")==1 &&
              cash.Refs.SequenceEqual(new[]{"profit-a","profit-b","seller-quote"}),"two one-silver margins plus six principal buy four actual priced units");
        var original=Plan(i=>i.Options.Parameters["earned_livelihood"].Numbers["enabled"]=0).Flows.Single(f=>f.Destination==Firm);
        Check(original.Purpose=="port_procurement" && original.Silver==flow.Silver&&original.Grain==flow.Grain,
            "a known margin suppressed an otherwise affordable order");
        var whole=Plan(i=>i.Accounts[Firm].Silver=5);
        var one=whole.Flows.Single(f=>f.Destination==Firm);
        var fully=whole.Facts.Single(f=>f.Topic=="merchant_reinvestment_authorized");
        Check(one.Grain==1 && one.Silver==2 && fully.N("funding/profit-a")+fully.N("funding/profit-b")==2,
            "two receipts of one silver could not jointly cover the minimum order");
        var foreign=Plan(i=>i.Known["profit-b"].Values.Text["origin"]="private:other:port_merchants");
        var restricted=foreign.Facts.Single(f=>f.Topic=="merchant_reinvestment_authorized");
        Check(restricted.N("funding/profit-b")==0 && restricted.N("funding/profit-a")==1,
            "the buyer claimed another holder's profit");
        var late=Plan(i=>{i.Known["profit-a"].ReceivedMonth=6;i.Known["profit-b"].Status="withheld";});
        Check(late.Flows.Single(f=>f.Destination==Firm).Purpose=="port_procurement" &&
              !late.Facts.Any(f=>f.Topic=="merchant_reinvestment_authorized"),"unread income was claimed");
        var poor=Plan(i=>i.Accounts[Firm].Silver=4); // three reserved; the unit price is two
        Check(!poor.Flows.Any(f=>f.Destination==Firm),"sub-price cash consumed the firm's reserve");
        var due=Plan(i=>i.Accounts[Firm].Numbers["due_cash_reserve"]=8);
        Check(!due.Flows.Any(f=>f.Destination==Firm),"an eight-silver matured claim was spent as new purchasing capital");
        var noDemand=Plan(i=>i.Known["demand"].Values.Numbers["food_need"]=0);
        Check(!noDemand.Flows.Any(f=>f.Destination==Firm),"cash manufactured retail demand");

        var sell=on.Facts.Single(f=>f.Topic=="worker_food_offer" && f.Subject=="supplier");
        var shown=on.Signals.Single(s=>s.Topic=="worker_food_offer" && s.Sender=="region:supplier");
        Check(sell.N("grain")>0 && sell.N("grain")<=46 && sell.N("unit_price")>0 && shown.Recipient==shown.Sender &&
              shown.Lag==1 && shown.Values.N("valid_until")==9 && shown.Values.Refs.Single()==sell.Basis &&
              shown.Values.S("buyer")=="wage:supplier:textile_workers","own unallocated stock must back a local, expiring offer");
        var noStock=Plan(i=>i.Accounts["supplier"].Grain=20);
        Check(!noStock.Facts.Any(f=>f.Topic=="worker_food_offer" && f.Subject=="supplier"),"residents' two-month reserve was offered");
        var noSale=Plan(i=>i.Options.Parameters["earned_livelihood"].Numbers["grain_purchase_enabled"]=0);
        Check(noSale.Signals.Single(s=>s.Topic=="worker_food_offer" && s.Sender=="region:supplier").Values.N("grain")==sell.N("grain"),
              "a buyer-only refusal erased the seller’s independent offer");
        var noMarket=Plan(i=>{Enable(i,"economy");i.Options.Parameters["economy"].Numbers["market_reports_enabled"]=0;});
        Check(!noMarket.Signals.Any(s=>s.Topic=="worker_food_offer"),"inactive market offered local food");
        var ware=Plan(i=>{Enable(i,"building_assets");i.Assets["supplier/granary"]=new AssetStock{Region="supplier",
            Family="granary",Sound=1,CapacityPerUnit=20};});
        Check(!ware.Facts.Any(f=>f.Topic=="worker_food_offer"&&f.Subject=="supplier"),"inaccessible bulk stock was offered");
        var account=Market();
        var region=account.Accounts["port"];
        region.NonfarmWorkers=3;region.Fiber=3;region.Cloth=0;region.Yarn=0;
        account.Opening.Regions["port"].Numbers["textile_frames"]=3;
        account.State.Row("port").Numbers["labor_requested"]=3;
        region.Numbers["earned_wage_budget"]=1;
        var receipt=Notice(account,"trade_paid","actual-sale","customer","port",3);
        receipt.Values.Text["origin"]="port";receipt.Values.Text["destination"]="customer";
        receipt.Values.Numbers["grain"]=2;receipt.Values.Numbers["silver"]=6;receipt.Values.Refs.Add("returned/goods");
        region.Numbers["earned_wage_receipt/actual-sale"]=1;
        var work=new DomainPlan();PrivateEmployment.Plan(account,work);
        Check(work.Facts.Single().N("hours")==1&&work.Facts.Single().Refs.SequenceEqual(new[]{"actual-sale"}),
            "the employer must use its one residual silver rather than all six gross");
        region.Numbers["earned_wage_receipt/actual-sale"]=0;
        var spent=new DomainPlan();PrivateEmployment.Plan(account,spent);
        Check(!spent.Facts.Any(),"the gross sale generated wages after the margin was used");
        Console.WriteLine("Operating income: aggregate costs, cash reserve, ownership, receipt timing, voluntary demand, remaining sale stock and wages passed.");
    }
}
