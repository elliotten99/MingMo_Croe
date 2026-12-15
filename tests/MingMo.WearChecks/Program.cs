using MingMo.Core;
using MingMo.Core.Continuity;

static class WearChecks
{
    const string Option = "v5/wear";
    const string Buyer = "southeast", Seller = "songjiang";
    static readonly string[] Grades = {"unknown", "coarse", "fine", "named"};
    static int checks;
    static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
        checks++;
    }

    static World New(long? enabled=1, bool whole=false)
    {
        var options = new WorldOptions {StartYear=1627};
        if (enabled.HasValue) options.Parameters.Add(Option, new Record {Numbers={["enabled"]=enabled.Value}});
        if (whole) options = WholeWorld.Prepare(options);
        return Game.OpenNew(options, Game.WorldBaseline);
    }

    static void Capture()
    {
        foreach (var profile in new[] {Game.LegacyBaseline, Game.CurrentBaseline, Game.QualificationBaseline,
            Game.EmploymentBaseline, Game.WorldBaseline})
        {
            var w = profile == Game.WorldBaseline ? New(null, true) :
                Game.OpenNew(new WorldOptions {StartYear=1627}, profile);
            foreach (int day in new[] {0,30,60})
            {
                w.AdvanceTo(day);
                Console.WriteLine($"{profile} {day} {w.StateHash()}");
            }
        }
    }

    // Controlled stock and grade probes. Fine and named cloth must be woven
    // by an experienced workshop from one traced unit of cotton yarn.
    static World Trial(long units, string grade="unknown", bool enabled=true)
    {
        var options = Game.PrepareNewOptions(new WorldOptions {StartYear=1627},Game.WorldBaseline);
        options.Parameters.Add(Option,new Record {Numbers={["enabled"]=enabled?1:0}});
        var opening = Geography.Create(options);
        opening.Regions[Buyer].Cloth = units;
        bool finishing = grade=="fine" || grade=="named";
        if (finishing)
        {
            var site = opening.Regions[Seller];
            site.Cloth = site.Fiber = 0;
            site.Yarn = 1;
            site.Numbers["sector_enabled"] = 0;
            options.Parameters["v5/trade/"+Seller] = new Record {Numbers={["spending_limit"]=0}};
            options.Parameters["v5/textile/"+Seller] = new Record {Text={["locality"]="synthetic_probe"},
                Numbers={["qualified"]=grade=="named"?1:0}};
        }
        DomainState Initial(Opening o)
        {
            var ledger = Nonfarm.Initial(o);
            if (finishing)
            {
                ledger.Rows[Seller].Numbers["v5/yarn/cotton"] = 1;
                ledger.Rows[Seller].Numbers["v5/weaving_experience"] = 1;
            }
            else ledger.Rows[Buyer].Numbers["v5/cloth/"+grade] = units;
            return ledger;
        }
        return new World(opening,options,new[] {
            new DomainRule("land","tenure/1",LandTenure.Initial,LandTenure.Plan),
            new DomainRule("nonfarm","textiles/2",Initial,Nonfarm.Plan) {ImplementationId="controlled/"+grade+"/"+units},
            new DomainRule("environment","environment/1",EnvironmentRules.Initial,EnvironmentRules.Plan),
            new DomainRule("history","history/1",History.Initial,History.Plan),
            new DomainRule("polities","polities/2",Polities.Initial,Polities.Plan),
            new DomainRule("economy","economy/1",Economy.Initial,Economy.Plan),
            new DomainRule("public","public/1",PublicWorks.Initial,PublicWorks.Plan)
        });
    }

    static void Market()
    {
        const string Post = "trade/post/"+Seller+">"+Buyer;
        var enough = Trial(2);
        var shortOne = Trial(1);
        long total = shortOne.Conservation().N("cloth");
        var map = shortOne.ReadWorldMap().Rows;
        int outward = (int)map["edge/"+Seller+">"+Buyer].N("service_days");
        int back = (int)map["edge/"+Buyer+">"+Seller].N("service_days");
        int ordered = 31 + outward + 1;
        int accepted = ordered + back + 1 + outward;
        int issue = (accepted / 30 + 1) * 30;
        foreach (var w in new[] {enough,shortOne}) w.AdvanceTo(ordered);
        var full = enough.State.Domains[World.DayFrame].Rows;
        var shortage = shortOne.State.Domains[World.DayFrame].Rows;
        Check(full["wear/"+Buyer].N("gap")==0 && shortage["wear/"+Buyer].N("gap")>0 &&
            full[Post].N("escrow")==0 && shortage[Post].N("escrow")>0 &&
            shortage[Post].N("ordered_day")==ordered && shortage[Post].S("tier")=="L1","one less opening bundle should change an actual funded order");
        // Local weaving closes before the cargo arrives. Isolate the imported unit.
        shortOne.AdvanceTo(accepted-1);
        var prior = shortOne.State;
        Check(prior.Batches[2].Industry[Buyer].ClothProduced==1 && prior.Accounts[Buyer].Cloth==1 &&
            prior.Domains[World.DayFrame].Rows["wear/"+Buyer].N("total_issued")==1,
            "one local bundle should be in stock before delivery");
        shortOne.AdvanceTo(accepted);
        var arrived = shortOne.State;
        Check(arrived.Accounts[Buyer].Cloth==prior.Accounts[Buyer].Cloth+1 &&
            arrived.Domains[World.DayFrame].Rows["wear/"+Buyer].N("total_issued")==1,
            "accepted cargo should be cloth stock only");
        shortOne.AdvanceTo(issue);
        var rows = shortOne.State.Domains[World.DayFrame].Rows;
        var lot = rows["wear/lot/"+Buyer+"/"+issue+"/unknown"];
        var receipt = rows[lot.Refs.Single()];
        Check(receipt.N("accepted_day")==accepted && receipt.N("used_day")==issue && receipt.S("used_for")=="home" &&
            receipt.S("use_basis")==lot.S("batch") && lot.N("used")==0,"imported issue needs its actual invoice");
        shortOne.AdvanceTo(issue+1);
        var was = shortOne.ReadWorldTime().Rows;
        Check(was["wear/lot/"+Buyer+"/"+issue+"/unknown"].N("used")>0 && was["wear/"+Buyer].N("gap")==0,
            "delivered replacement should cover real users");
        var end = shortOne.Conservation();
        Check(end.N("cloth")+end.N("cloth_used")-end.N("cloth_produced")==total,
            "imported cloth was consumed twice");
    }

    static void GradesAndSupply()
    {
        foreach (var grade in Grades)
        {
            var w = Trial(2,grade);
            if (grade=="fine" || grade=="named")
            {
                w.AdvanceTo(60);
                var made = w.State.Domains["nonfarm"].Rows[Seller];
                Check(made.N("v5/woven/"+grade)==1,"missing real finish for "+grade);
                w.AdvanceTo(91);
                var issued = w.ReadWorldTime().Rows["wear/lot/"+Seller+"/90/"+grade];
                Check(issued.N("used")==160 && issued.N("remaining")==160*179,"equal service for "+grade);
                continue;
            }
            w.AdvanceTo(31);
            var rows = w.ReadWorldTime().Rows;
            long people = rows["wear/"+Buyer].N("people");
            var lot = rows["wear/lot/"+Buyer+"/30/"+grade];
            Check(lot.N("used")==2*people && lot.N("remaining")==2*160*180-2*people &&
                lot.N("life/180")==320-people && lot.N("life/178")==people,
                "equal warmth and idle reserve for "+grade);
        }

        foreach (bool enabled in new[] {true,false})
        {
            var w = Trial(6,enabled:enabled);
            w.AdvanceTo(60);
            var s = w.State;
            var row = s.Domains["nonfarm"].Rows[Buyer];
            Check(s.Domains[World.DayFrame].Rows.ContainsKey("wear/"+Buyer)==enabled,"opt-out");
            Check(s.Batches[2].Industry[Buyer].ClothProduced==(enabled?0:1) &&
                row.N("labor_requested")==(enabled?3:7),"replacement should affect weaving and future work");
            Console.WriteLine($"trial {enabled} household={row.N("household_cloth")} workers={row.N("labor_requested")} produced={s.Batches[2].Industry[Buyer].ClothProduced} cloth={s.Accounts[Buyer].Cloth}");
            Check(row.N("household_cloth")== (enabled?0:2),"covered households must stop drawing a monthly quota");
        }
    }

    static void Calendar()
    {
        const int Last = 181;
        var w = New(1,true);
        var view = w.ReadWorldTime().Rows;
        Check(view.ContainsKey("wear/"+Buyer), "missing regional clothing ledger");
        Check(!view.Keys.Any(k=>k.StartsWith("wear/lot/")) && view["wear/"+Buyer].N("remaining")==0,
            "no clothing before actual issue");
        var initial = w.Conservation();
        long retired = 0, replaced = 0;
        bool renewed = false;
        var previous = new Dictionary<string,long>();
        for (int day=1;day<=Last;day++)
        {
            if (day==30 || day==31 || day==61 || day==180)
            {
                const int mid=43201;
                w.AdvanceToSecond((day-1L)*World.SecondsPerDay+mid);
                var live=w.ReadWorldTime().Rows;
                var clock=live["clothing/"+Buyer];
                Check(clock.N("elapsed")==mid && clock.N("day")==day &&
                    clock.N("served_person_seconds")+clock.N("unserved_person_seconds")==
                    w.State.Accounts[Buyer].People*mid,"missing live service coverage");
                Check(clock.N("active_users")<=live["wear/"+Buyer].N("places") &&
                    clock.N("served_person_seconds")<=mid*live["wear/"+Buyer].N("places"),
                    "consumer used a future issue");
                if(day==30)Check(clock.N("served_person_seconds")==0,"unissued stock already worn");
                if(day==31)Check(live.Values.Any(r=>r.N("served_person_seconds")>0),
                    "yesterday's actual issues supplied no service");
                var replay=Game.Restore(w.Save());
                Check(replay.ReadWorldTime().Rows["clothing/"+Buyer].N("served_person_seconds")==
                    clock.N("served_person_seconds"),"different elapsed service after restore");
                w.AdvanceToSecond(day*(long)World.SecondsPerDay-1);
                var visible = w.ReadWorldTime().Rows;
                Check(visible["wear/"+Buyer].N("day")==day-1 &&
                    !visible.Keys.Any(k=>k.StartsWith($"wear/lot/{Buyer}/{day}/")),"unposted issue at "+day);
                visible["wear/"+Buyer].Numbers.Clear();
                string h = w.StateHash();
                w = Game.Restore(w.Save());
                Check(w.StateHash()==h,"lost wear state before close "+day);
            }
            w.AdvanceToSecond(day*(long)World.SecondsPerDay);
            var totals = w.Conservation();
            Check(totals.N("cloth")+totals.N("cloth_used")-totals.N("cloth_produced")==initial.N("cloth") &&
                totals.N("silver")==initial.N("silver"),"cloth or money at "+day);
            var state = w.State;
            var rows = state.Domains[World.DayFrame].Rows;
            foreach (var (id,industry) in state.Domains["nonfarm"].Rows)
            {
                var book = rows["wear/"+id];
                long n = book.N("issued");
                if (day>1) Check(book.N("requested")==previous[id],"demand was not from the previous close");
                previous[id] = book.N("next_need");
                Check(book.N("next_need")==TradeRules.Need(Math.Max(0,state.Accounts[id].People-book.N("durable"))),
                    "local holdings should reflect the new census");
                if (day==181 && book.N("total_retired")>0)
                    renewed |= Grades.Any(g=>rows.TryGetValue($"wear/lot/{id}/180/{g}",out var lot) && lot.N("used")>0);
                Check(book.N("day")==day && book.N("people")==rows["local/"+id].N("opened_people") &&
                    book.N("total_issued")==industry.N("total_household_cloth"),"wrong regional cut "+id);
                Check(book.N("remaining")==book.N("opening")-book.N("used")+n*160*180 &&
                    book.N("remaining")==book.N("total_issued")*160*180-book.N("total_used") &&
                    book.N("rate")*book.N("people")==book.N("used")+book.N("gap"),"service at "+day);
                if (day%30==0)
                {
                    Check(n==industry.N("household_cloth") && n+industry.N("cloth_unmet")==book.N("requested") &&
                        n+industry.N("cloth_provided")==state.Batches[state.Month].Industry[id].ClothUsed,
                        "public/private stock at "+day);
                    foreach (string grade in Grades)
                    {
                        rows.TryGetValue($"wear/lot/{id}/{day}/{grade}",out var lot);
                        Check((lot?.N("units")??0)==industry.N("v5/home/"+grade) &&
                            (lot==null || lot.S("batch")==state.Batches[state.Month].Id && lot.N("used")==0),
                            "wrong batch, grade or same-day use "+id);
                    }
                }
                else Check(n==0,"non-issue day");
                if (day<=30) Check(book.N("used")==0,"unissued cloth in use");
                if (day==31 || day==61) Check(book.N("rate")== (day==31?2:1),"wrong season");
                retired += book.N("retired");
                if (day>=180) replaced += n;
            }
        }
        Check(retired>0 && replaced>0 && renewed,"the first cohort must wear out and trigger replacement");
        var direct = New(1,true);
        direct.AdvanceTo(Last);
        Check(direct.StateHash()==w.StateHash(),"interrupted and direct histories diverge");
        Console.WriteLine($"day {Last}, retired places {retired}, D180 issues {replaced}");
    }

    static void Main(string[] args)
    {
        if (args.Contains("capture")) { Capture(); return; }
        bool invalid = false;
        try { New(2); } catch (ArgumentException) { invalid = true; }
        Check(invalid,"invalid switch");
        Check(!New(null).ReadWorldTime().Rows.Keys.Any(k=>k.StartsWith("wear/")),"unset switch");
        if (args.Length==0 || args.Contains("market")) Market();
        if (args.Length==0 || args.Contains("supply")) GradesAndSupply();
        if (args.Length==0 || args.Contains("calendar")) Calendar();
        Console.WriteLine($"PASS {checks} wear checks");
    }
}
