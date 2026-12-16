using MingMo.Core;

internal static class TenderChecks
{
    const string Site="lingnan", Other="southeast", Broker="private:"+Site+":port_merchants";
    const string Ticket="tender/lot/residents", Debt="due/festival", Counter="tender/counter/"+Site;
    const int Day=World.SecondsPerDay, Hour=3600;
    static void Check(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException(message);
    }

    static readonly World Original=Game.OpenNew(new WorldOptions{StartYear=1627},Game.WorldBaseline);
    static readonly long Opening=Original.State.Accounts[Site].Silver;

    // Synthetic whole-lot quotes. The same existing regional principal,
    // merchant and old debt are used on either side of each comparison.
    static WorldOptions Scenario(string mode="base")
    {
        var o=Game.PrepareNewOptions(new WorldOptions { StartYear=1627 },Game.WorldBaseline);
        o.Parameters["v5/debt/old"]=new Record {
            Text={["from"]=Site,["to"]=Other,["claim"]="festival",["route"]=Site+">"+Other},
            Numbers={["silver"]=Opening-3,["due_day"]=1} };
        if(mode=="plain")return o;
        var lot=o.Parameters["v5/"+Ticket]=new Record {
            Text={["owner"]=Site,["medium"]="copper"},
            Numbers={["face"]=10,["units"]=100,["minimum"]=5} };
        if(mode=="unquoted")return o;
        var tariff=o.Parameters["v5/"+Counter]=new Record {
            Text={["merchant"]=Broker,["medium"]="copper"},
            Numbers={["from"]=1,["until"]=20,["rate_num"]=8,["rate_den"]=100,["fee"]=1} };
        if(mode=="foreign")
        {
            o.Parameters.Remove("v5/"+Counter);
            tariff.Text["merchant"]="private:"+Other+":port_merchants";
            o.Parameters["v5/tender/counter/"+Other]=tariff;
        }
        if(mode=="short")tariff.Numbers["rate_num"]=10;
        if(mode=="expired")tariff.Numbers["until"]=3;
        if(mode=="delayed")tariff.Numbers["from"]=3;
        if(mode=="voluntary")lot.Numbers["minimum"]=8;
        if(mode=="free")tariff.Numbers["fee"]=0;
        if(mode=="alloy" || mode=="fine" || mode=="base_metal" || mode=="unsupported")
        {
            lot.Text["medium"]="bullion";
            lot.Numbers["units"]=10;
            lot.Numbers["fineness"]=mode=="base_metal"?500:mode=="alloy"?750:800;
            if(mode!="unsupported")
            {
                tariff.Text["medium"]="bullion";
                tariff.Numbers["min_fineness"]=600;
                tariff.Numbers["rate_num"]=tariff.Numbers["rate_den"]=1;
            }
        }
        if(mode=="repeat")
            o.Parameters["v5/debt/second"]=new Record {
                Text={["from"]=Site,["to"]=Other,["claim"]="second",["route"]=Site+">"+Other},
                Numbers={["silver"]=1,["due_day"]=13} };
        if(mode=="two")
            o.Parameters["v5/tender/lot/second"]=new Record {
                Text={["owner"]=Site,["medium"]="copper"}, Numbers={["face"]=10,["units"]=100,["minimum"]=5} };
        if(mode=="storm")
            o.Parameters["v5/weather/stop"]=new Record {
                Text={["kind"]="gale",["region"]=Site},
                Numbers={["from"]=2L*Day+10*Hour+17,["until"]=2L*Day+14*Hour,["rain_per_hour"]=0} };
        return o;
    }

    static World Run(string mode="base",int day=0)
    {
        var w=Game.Open(Scenario(mode));
        w.AdvanceTo(day);
        return w;
    }

    static Record Lot(World w) => w.ReadWorldDay().Rows[Ticket];
    static Record Now(World w) => w.ReadWorldTime().Rows[Ticket];
    static Record Due(World w) => w.ReadWorldDay().Rows[Debt];

    static void Conserved(World w,long coin,long face=10,long fine=0)
    {
        var r=w.Conservation();
        Check(r.N("silver")==Original.Conservation().N("silver")-face && r.N("tender_face")==face &&
            r.N("tender_copper")==coin && r.N("tender_copper_merchant")+r.N("tender_copper_resident")==coin &&
            r.N("tender_bullion")==(fine==0?0:10) && r.N("tender_fine_milli")==fine,
            "metal, nominal value, or standard silver was lost or minted");
    }

    static void Payment()
    {
        var control=Run("plain",1);
        var w=Run();
        var a=control.State.Accounts[Site];
        var b=w.State.Accounts[Site];
        long lender=Original.State.Accounts[Other].Silver;
        Check(a.N(Ticket)==0 && control.Conservation().N("tender_face")==0 &&
            Due(control).N("sent_day")==1,"plain opening acquired tender or failed to fund its debt");
        Check(w.State.Accounts[Broker].Silver==10 && b.N(Ticket)==100 && b.Silver==Opening-10,"wrong opening split");
        Conserved(w,100);
        w.AdvanceToSecond(Day-1);
        Check(w.ReadWorldTime().Rows[Counter].N("remaining")==1 && Now(w).N("presented_day")==0,
            "local publication skipped its handover");
        w.AdvanceTo(1);
        var ticket=Due(w);
        Console.WriteLine($"D1 original {Opening}, face 10, 100 coins. Due {ticket.N("silver")}, held {ticket.N("held")}, dispatched {ticket.N("sent_day")}.");
        Check(ticket.N("sent_day")==0 && ticket.N("held")==b.Silver &&
            w.ReadWorldDay().Rows[Counter].N("readable_day")==2 && Lot(w).N("presented_day")==0,
            "unassayed nominal payment spent as old-debt silver");
        w.AdvanceTo(2);
        Check(Lot(w).N("presented_day")==2 && Lot(w).N("worked")==0,"inspect before local application");
        w.AdvanceToSecond(2L*Day+12*Hour);
        var clock=w.ReadWorldTime().Rows;
        var noon=clock[Ticket];
        Check(noon.S("session")=="recess" && noon.N("worked_today")==4*Hour && noon.N("gross")==0 &&
            clock["labour/"+Site].N("tender_seconds")==4*Hour,"midday time or quote leak");
        w=Game.Restore(w.Save());
        w.AdvanceToSecond(2L*Day+17*Hour-1);
        Check(Now(w).N("remaining")==1 && Now(w).N("gross")==0,"assay completed early");
        w.AdvanceToSecond(2L*Day+17*Hour);
        Check(Now(w).N("gross")==8 && Now(w).N("net")==7 && w.State.Accounts[Site].Silver==0,"quote was cash");
        w.AdvanceToSecond(3L*Day+17*Hour-1);
        Check(w.State.Accounts[Site].N(Ticket)==100 && w.State.Accounts[Broker].Silver==10 &&
            Now(w).N("paid_silver")==0,"dealer acquired the physical lot before funding it");
        w.AdvanceToSecond(3L*Day+17*Hour);
        var r=Now(w);
        var accounts=w.State.Accounts;
        Check(accounts[Broker].N(Ticket)==100 && accounts[Site].N(Ticket)==0 &&
            accounts[Broker].Silver==3 && accounts[Site].Silver==7 && r.N("paid_silver")==7 &&
            r.N("fee_retained")==1 && r.N("paid_at")==w.ElapsedSeconds && Due(w).N("sent_day")==0,
            "payment, fee or ownership mismatch");
        Conserved(w,100);
        w=Game.Restore(w.Save());
        w.AdvanceTo(5);
        Check(Due(w).N("sent_day")==5 && Due(w).N("held")==Opening-3 && w.State.Accounts[Site].Silver==0,
            "next day's real obligation did not consume the proceeds");
        w.AdvanceTo(11);
        Check(w.State.Accounts[Other].Silver==lender && Due(w).N("paid_day")==0,"lender credited before delivery");
        var edge=w.ReadWorldMap().Rows["edge/"+Site+">"+Other];
        long arrival=4L*Day+8*Hour+edge.N("scheduled_seconds");
        Check(edge.N("service_days")==23 && arrival==27L*Day+8*Hour,"unexpected atlas schedule");
        w.AdvanceToSecond(arrival-1);
        var moving=w.ReadWorldTime().Rows["journey/"+Debt];
        Check(moving.N("remaining")==1 && moving.N("spendable")==0 &&
            Due(w).N("held")==Opening-3 && Due(w).N("paid_day")==0 &&
            w.State.Accounts[Other].Silver==lender,"principal escaped transit");
        Conserved(w,100);
        w.AdvanceToSecond(arrival);
        var received=w.ReadWorldTime().Rows["journey/"+Debt];
        Check(received.N("delivered_at")==arrival && received.N("spendable")==0 &&
            w.State.Accounts[Other].Silver==lender,"desk receipt spent before close");
        Conserved(w,100);
        w.AdvanceTo(28);
        Check(w.State.Accounts[Other].Silver==lender+Opening-3 && Due(w).N("paid_day")==28 &&
            Due(w).N("held")==0 && Due(w).N("arrived_at")==arrival,
            "old obligation not paid on delivery");
        Conserved(w,100);
        w.AdvanceTo(31);
        Check(Lot(w).N("paid_day")==4 && w.Conservation().N("tender_copper_merchant")==100,
            "period close exchanged the lot again");
        Conserved(w,100);
        Check(w.StateHash()==Run("base",31).StateHash(),"two interrupted checkpoints changed outcomes");
        Console.WriteLine("D3 assay 28800s, gross 8. D4 17h net 7 paid, fee 1 withheld. D5 funded, D28 creditor received. D31 replay equal.");
    }
    static void Controls()
    {
        foreach(var pair in new[]{("foreign","held"),("unquoted","held"),("free","held"),
            ("voluntary","holder_declined"),("expired","expired"),("short","dealer_short"),
            ("unsupported","not_accepted"),("base_metal","rejected_assay")})
        {
            var w=Run(pair.Item1,6);
            var r=Lot(w);
            bool coin=r.S("medium")=="copper";
            Check(r.S("state")==pair.Item2 && r.N("paid_day")==0 && r.N("paid_silver")==0 &&
                w.State.Accounts[Site].N(Ticket)==r.N("units") && w.State.Accounts[Broker].Silver==10 &&
                Due(w).N("sent_day")==0 && Due(w).N("held")==Opening-10,"refusal failed "+pair.Item1);
            if(pair.Item1=="foreign")
                Check(w.ReadWorldDay().Rows["tender/counter/"+Other].N("posted_day")==1 &&
                    r.N("presented_day")==0,"a real offer from another region leaked");
            if(pair.Item1=="short")
                Check(r.N("net")==9,"merchant ignored protected working reserve");
            Conserved(w,coin?100:0,fine:coin?0:10*r.N("fineness"));
            Console.WriteLine($"{pair.Item1} {r.S("state")}, old debt not sent.");
        }
        var alloy=Run("alloy",7);
        var fine=Run("fine",7);
        var low=Lot(alloy);
        Check(low.N("measured_units")==Lot(fine).N("measured_units") && low.N("paid_silver")==6 &&
            low.N("remainder")==500 && low.N("divisor")==1000 && Lot(fine).N("paid_silver")==7 &&
            Due(alloy).N("sent_day")==0 && Due(fine).N("sent_day")==5,
            "weight, grade, rounding, or residual balance lost");
        Conserved(alloy,0,fine:7500);
        Conserved(fine,0,fine:8000);
        Console.WriteLine("Same weight 10: 750/1000 net 6, 500/1000 discount, still 1 short. 800/1000 net 7, fully funded.");
        var two=Run("two",9);
        var later=two.ReadWorldDay().Rows["tender/lot/second"];
        Check(Lot(two).N("paid_day")==4 && later.N("presented_day")==5 &&
            later.S("state")=="dealer_short" && two.State.Accounts[Broker].Silver==3 &&
            two.Conservation().N("tender_copper_merchant")==100,"second lot spent the same dealer silver");
        Conserved(two,200,20);
        var repeat=Run("repeat",16);
        Check(Lot(repeat).N("paid_day")==4 && repeat.ReadWorldDay().Rows["due/second"].S("state")=="short_funds" &&
            repeat.State.Accounts[Broker].Silver==3,"old coins exchanged again");
        var delayed=Run("delayed",8);
        Check(Lot(delayed).N("presented_day")==4 && Lot(delayed).N("paid_day")==6 &&
            Due(delayed).N("sent_day")==7,"received a quote before its real local publication");
    }

    static void Weather()
    {
        var w=Run("storm");
        w.AdvanceToSecond(2L*Day+10*Hour+16);
        Check(Now(w).N("stopped_today")==0 && Now(w).N("worked_today")==2*Hour+16,"future hold applied early");
        w.AdvanceToSecond(2L*Day+11*Hour);
        Check(Now(w).S("session")=="stopped" && Now(w).N("stopped_today")==Hour-17 &&
            Now(w).N("worked_today")==2*Hour+17,"time credited through a hold");
        w=Game.Restore(w.Save());
        w.AdvanceTo(3);
        var lot=Lot(w);
        Check(lot.N("stopped_today")==3*Hour-17 && lot.N("worked")==5*Hour+17 && lot.N("assay_day")==0,
            "incomplete private assay certified");
        w.AdvanceToSecond(3L*Day+17*Hour);
        Check(w.ReadWorldTime().Rows["labour/"+Site].N("tender_idle_seconds")==5*Hour+17,
            "spare time after completion double booked");
        w.AdvanceTo(6);
        Check(Lot(w).N("worked")==8*Hour && Lot(w).N("assay_day")==4 &&
            Lot(w).N("paid_day")==5 && Due(w).N("sent_day")==6,"carryover lost or hold did not delay service");
        Conserved(w,100);
        Console.WriteLine("Partial storm: assay lost 10783s, signed D4 after resumption, old debt sent D6.");
    }

    static void Inputs()
    {
        void Invalid(Action<WorldOptions> change)
        {
            var o=Scenario();
            change(o);
            try { Game.Open(o); }
            catch(ArgumentException) { return; }
            throw new InvalidOperationException("invalid or unfunded opening accepted");
        }
        // The local opening contains the port merchant's own ten units.
        // Those units have already been split off before regional conversion.
        Invalid(o=>o.Parameters["v5/"+Ticket].Numbers["face"]=Opening+1);
        Invalid(o=>o.Parameters["v5/"+Ticket].Numbers.Remove("units"));
        Invalid(o=>o.Parameters["v5/"+Counter].Text["merchant"]="private:"+Other+":port_merchants");
        Invalid(o=>o.Parameters["v5/"+Counter].Numbers["rate_den"]=0);
        Invalid(o=>o.Parameters["v5/"+Counter].Numbers["fee"]=-1);
        Invalid(o=>o.Parameters["v5/"+Counter].Numbers.Remove("from"));
        var funded=Scenario();
        funded.Parameters["v5/debt/old"].Numbers["silver"]=1;
        var w=Game.Open(funded);
        w.AdvanceTo(8);
        Check(Due(w).N("sent_day")==1 && Lot(w).N("presented_day")==0 && w.State.Accounts[Broker].Silver==10,
            "tariff automatically exchanged property without a need");
    }

    static void Main()
    {
        Payment();
        Inputs();
        Controls();
        Weather();
        Console.WriteLine("PASS licensed local tender, real assay, custody and old-debt settlement");
    }
}
