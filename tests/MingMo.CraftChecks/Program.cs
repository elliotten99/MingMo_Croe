using MingMo.Core;
using MingMo.Core.Continuity;

internal static class Program
{
    private const string Source = "songjiang", Buyer = "southeast";
    private const string Letter = "trade/post/songjiang>southeast";
    private const string Lot = "trade/craft/lot/songjiang/90";
    private const string Site = "trade/craft/site/";
    private const string Purchase = "trade/use/songjiang/121";
    private const string Review = "trade/review/songjiang/121/";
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
            // These synthetic lessons depend on fixed receipt days and weaving windows.
            Options.Parameters["v5/atlas"].Numbers["enabled"] = 0;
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

    private static void Trial(Opening o, WorldOptions v)
    {
        var site = o.Regions[Source];
        site.Fiber = 4;
        site.Yarn = 0;
        site.Numbers["sector_enabled"] = 0;
        o.Regions[Buyer].Numbers["textile_frames"] = 0;
        v.Parameters["v5/trade/lingnan"] = new Record {Numbers = {["recognizes"]=0}};
        v.Parameters["v5/textile/songjiang"] = new Record
            {Text = {["locality"]="synthetic_probe"}, Numbers = {["qualified"]=1}};
    }

    // Finite inventories and an idle frame. A quote can arrive during the
    // first local cotton shift. No opening skill or price is supplied here.
    private static void Learners(Opening o, WorldOptions v, bool machine)
    {
        Trial(o,v);
        var j = o.Regions["jianghuai"];
        j.MarketContacts.Clear();
        j.Fiber = 1;
        j.Yarn = 0;
        j.Cloth = 5 * (1 + TradeRules.Need(j.People)) + 1;
        j.Numbers["textile_frames"] = 1;
        j.Numbers["sector_enabled"] = 0;
        var k = o.Regions[Buyer];
        k.Fiber = k.Yarn = k.BastFiber = 0;
        k.Numbers["bast_crop_enabled"] = 0;
        k.Numbers["textile_frames"] = machine ? 1 : 0;
        k.Numbers["sector_enabled"] = 0;
        v.Parameters["nonfarm"] = new Record {Numbers = {["bast_spinning_enabled"]=0}};
    }

    private static void Trace()
    {
        var run = new Run((o,v)=>Learners(o,v,false));
        var spun = run.At(60);
        Check(spun.Domains["nonfarm"].Rows[Source].N("v5/yarn/cotton") == 4 &&
            !spun.Domains[World.DayFrame].Rows.ContainsKey(Lot), "spinning is not finishing");
        var woven = run.At(90);
        var stock = woven.Domains["nonfarm"].Rows[Source];
        Check(stock.N("v5/woven/named") == 1 && stock.N("v5/cotton_used") == 4 &&
            stock.N("v5/finishing_labor") == 1 && stock.N("v5/sale/named") == 0, "real finished piece");
        Check(woven.Domains[World.DayFrame].Rows.TryGetValue(Lot,out var lot) &&
            lot.S("craft_batch") == woven.Batches[3].Id, "the prepared piece has no actual batch of origin");
        Check(run.Frame(120).Rows[Lot].N("eligible_day") == 120, "old piece made available");
        var issued = run.Frame(121).Rows;
        var quote = issued[Letter];
        Check(quote.S("craft_lot") == lot.S("craft_lot") && !issued.ContainsKey(Lot) &&
            issued["trade/offer/"+Source].S("craft_lot") == lot.S("craft_lot"), "single piece attached to quote");
        Check(run.Frame(125).Rows[Site+Buyer].N("heard_day") == 0, "same-day quote unavailable to earlier decisions");
        var heard = run.Frame(126).Rows[Site+Buyer];
        Check(heard.N("heard_day") == 125 && heard.N("sample_day") == 0 && heard.N("trials") == 0 &&
            heard.S("heard_lot") == lot.S("craft_lot"), "heard only after physical delivery");
        var accepted = run.Frame(141).Rows;
        Check(accepted[Purchase].N("accepted_day") > 0 && accepted[Site+Source].N("accepted_total") == 0 &&
            !accepted.ContainsKey(Review+Buyer), "inspection does not tell the distant seller or create a review");
        var prior = run.Frame(149).Rows;
        Check(prior[Site+Source].N("accepted_total") == 1 && !prior.ContainsKey(Review+Buyer) &&
            prior[Purchase].N("used_day") == 0, "seller has return receipt, still no use");
        run.World.AdvanceToSecond(150L * World.SecondsPerDay - 1);
        var resumed = World.Load(run.World.Save(),run.Opening,run.Options,Rules());
        Check(resumed.StateHash() == run.World.StateHash() &&
            !resumed.ReadWorldDay().Rows.ContainsKey(Review+Buyer), "save before use has no endorsement");
        var used = run.Frame(150).Rows;
        var use = used[Purchase];
        Check(used[Review+Buyer].S("craft_lot") == lot.S("craft_lot") &&
            used[Review+Buyer].S("use_basis") == use.S("use_basis") && use.N("sound_on_use") == 10,
            "use and production identify the same piece");
        Check(used[Site+Buyer].N("sample_day") == 150 && used[Site+Buyer].N("trials") == 0 &&
            used[Site+Source].N("interrupted") == 1 && used[Site+Source].N("last_success") == 90,
            "old inventory circulates through a two-period supply interruption");
        Check(run.Frame(154).Rows[Review+Source].N("received_day") == 0, "review still in transit");
        var arrival = run.Frame(158).Rows;
        const string middle = "middle_yangtze";
        Check(arrival[Review+middle].N("received_day") == 158 &&
            (!arrival.TryGetValue("trade/buyer/"+middle,out var today) || CraftRules.Known(today,quote) == 0),
            "no earlier bid can use today's report");
        var informed = run.Frame(159).Rows;
        var diary = informed["trade/buyer/"+middle];
        Check(CraftRules.Known(diary,quote) == 1000 &&
            CraftRules.Known(informed["trade/buyer/lingnan"],quote) == 0, "same testimony, recognition required");
        var word = informed["trade/craft/word/"+Source+"/"+CraftRules.Attribution(quote)];
        Check(word.N("contacts") == 1 && word.N("repeat_contacts") == 0 && word.S("local_usage") == "",
            "one successful dialogue cannot establish a local name");
        resumed.AdvanceTo(159);
        Check(resumed.StateHash() == run.World.StateHash(), "use, mail and provenance survive cutoff restore");
        Check(run.Frame(180).Rows[Site+Buyer].S("result") == "no_frame" &&
            run.Frame(180).Rows[Site+Buyer].N("first_success") == 0, "sample alone cannot operate a missing frame");
        var speech = informed["trade/craft/speech/"+Buyer+"/"+CraftRules.Attribution(quote)];
        Check(speech.S("speaker") == Buyer && speech.N("repeats") == 0 &&
            speech.S("craft_lot") == use.S("craft_lot"), "domestic usage identifies its own speaker and sample");
        Contrasts(quote, use, informed[Review+Source],diary,speech);
        Console.WriteLine("PASS batch, custody, recognition, interruption and restore");
    }

    private static Record Copy(Record x) => new Record
    {
        Numbers = new SortedDictionary<string,long>(x.Numbers,StringComparer.Ordinal),
        Text = new SortedDictionary<string,string>(x.Text,StringComparer.Ordinal)
    };

    private static void Contrasts(Record quote, Record use, Record report, Record diary, Record speech)
    {
        var reorder = Copy(use);
        reorder.Text["craft_lot"] = Source + "/120";
        foreach (string field in new[] {"used_day","accepted_day","departed_day","craft_made_day"})
            reorder.Numbers[field] += 30;
        Check(CraftRules.Recalls(speech,reorder) && !CraftRules.Recalls(speech,use),
            "a matched second batch can prompt active reuse, a duplicated sample cannot");
        reorder.Text["buyer"] = "different";
        Check(!CraftRules.Recalls(speech,reorder), "one speaker cannot remember another speaker's use");
        var disguised = Copy(use);
        disguised.Text["grade"] = disguised.Text["craft_grade"] = "fine";
        disguised.Text["craft_word"] = "";
        Check(CraftRules.Inspect(disguised) == CraftRules.Inspect(use) &&
            CraftRules.Known(diary,disguised) == 0, "blind test keeps physical result");
        var bare = new Record {Text={["grade"]="named"}};
        Check(CraftRules.Known(diary,bare) == 0 && CraftRules.Inspect(bare).ScoreBp == 0, "unsupported label");
        foreach (string key in new[] {"craft_maker","craft_method","craft_origin"})
        {
            var other = Copy(quote);
            other.Text[key] = "other";
            Check(CraftRules.Known(diary,other) == 0, "no recognition borrowed by another " + key);
        }
        var publicUse = Copy(use);
        publicUse.Text["used_for"] = "public";
        Check(CraftRules.Inspect(publicUse).ScoreBp == 0, "office issue is no home trial");
        var old = Copy(use);
        old.Numbers["used_day"] = 210;
        Check(CraftRules.Inspect(old).ScoreBp == 0, "downstream storage is not a shop defect");
        old.Numbers["departed_day"] = 190;
        old.Numbers["accepted_day"] = 195;
        Check(CraftRules.Inspect(old).ScoreBp == -1000, "same named grade, defect before shipment");
        string maker = CraftRules.Attribution(quote);
        long Score(int day, params Record[] observations) =>
            CraftRules.Reputation(observations,Source,maker,day,true);
        Check(Score(155,report) == 0 && Score(156,report,report) == 1000 && Score(181,report) == 800 &&
            Score(241,report) == 0, "strict receipt, copy suppression, decay, expiry");
        var second = Copy(report);
        second.Text["craft_lot"] = Source + "/120";
        second.Numbers["craft_made_day"] = 120;
        Check(Score(156,report,second) == 1000, "repeated uses by one witness");
        second.Text["source"] = "independent";
        Check(Score(156,report,second) == 2000, "two independently attributable reports");
        Check(CraftRules.MatchingReply(report,Source,quote.S("craft_word"),156) &&
            !CraftRules.MatchingReply(report,Source,"different",156) &&
            !CraftRules.MatchingReply(report,Buyer,quote.S("craft_word"),156),
            "only a correctly matched return closes the name dialogue");
    }

    private static void Replication(bool hidden)
    {
        var run = new Run((o,v) => {
            Learners(o,v,true);
            if (hidden) v.Parameters["v5/trade/"+Buyer] = new Record {Numbers={["recognizes"]=0}};
        });
        var sample = run.At(150);
        var frame = sample.Domains[World.DayFrame].Rows;
        var use = frame[Purchase];
        Check(use.N("sound_on_use") == 10 && use.N("attributed") == (hidden ? 0 : 1) &&
            frame[Site+Buyer].N("first_success") == 0 && frame[Site+Buyer].N("sample_day") == 150 &&
            sample.Domains["nonfarm"].Rows[Buyer].N("v5/yarn/cotton") == 0 &&
            frame["local/"+Buyer].N("prod_ready/spin") == 1 && sample.Batches[5].Industry[Buyer].YarnProduced == 0,
            "the real sample cannot supply yarn or post a merely prepared spinning shift");
        // No hired spinner completed the fifth batch. The next self-spun
        // cotton is closing inventory and cannot be woven in that same batch.
        var spun = run.At(180);
        Check(spun.Domains["nonfarm"].Rows[Buyer].N("v5/yarn/cotton") == 1 &&
            spun.Batches[6].Industry[Buyer].YarnProduced == 1 &&
            spun.Batches[6].Industry[Buyer].ClothProduced == 0 &&
            CraftRules.Known(spun.Domains[World.DayFrame].Rows["trade/buyer/"+Buyer],use) == (hidden ? 0 : 800),
            "spinning is distinct from weaving and prior reports age independently");
        var retried = run.At(210);
        var made = retried.Domains["nonfarm"].Rows[Buyer];
        var local = retried.Domains[World.DayFrame].Rows;
        var own = local["trade/craft/lot/"+Buyer+"/210"];
        Check(made.N("v5/woven/fine") == 1 && made.N("v5/woven/named") == 0 &&
            made.N("v5/cotton_used") == 1 && made.N("v5/finishing_labor") == 1 &&
            local[Site+Buyer].S("first_basis") == "sample" && own.S("craft_origin") == Buyer &&
            own.S("craft_maker") != use.S("craft_maker") && own.S("craft_method") == use.S("craft_method"),
            "first successful local copy uses its own crew and cotton");
        var diary = local["trade/buyer/"+Buyer];
        Check(local.ContainsKey("trade/craft/speech/"+Buyer+"/"+CraftRules.Attribution(use)) != hidden &&
            CraftRules.Known(diary,own) == 0 && CraftRules.Known(diary,use) == (hidden ? 0 : 640) &&
            local.ContainsKey(Review+Source) != hidden, "no inherited reputation or public attribution when blind");
        Console.WriteLine("PASS real sample with recognition " + !hidden + ", D210 separate local batch");
    }

    private static Run Domestic(long yarn) =>
        new Run((o,v) => {
            Learners(o,v,true);
            v.Parameters.Remove("v5/textile/songjiang");
            var site = o.Regions[Source];
            site.Yarn = yarn;
            site.People = 158;
            site.Cloth = 3;
            // A local ordinary sale supplies a still usable price reference.
            var seller = o.Regions["lingnan"];
            seller.MarketContacts.Clear();
            seller.MarketContacts.Add(Buyer);
            seller.Cloth = 16;
        });

    private static void Ordinary()
    {
        // With one opening yarn the workshop spins two units early. Both
        // pieces left at D120 are issued by D150, leaving nothing to quote.
        var shortRun = Domestic(1);
        var empty = shortRun.At(150);
        Check(empty.Domains["nonfarm"].Rows[Source].N("v5/public/fine") == 1 &&
            empty.Accounts[Source].Cloth == 0 && !shortRun.Frame(151).Rows.ContainsKey(Letter),
            "publicly issued fine cloth must not be quoted");
        // One additional ungraded yarn occupies the early weaving slot,
        // leaving three cotton units to weave together in the fourth batch.
        var run = Domestic(2);
        var made = run.At(120);
        var origin = made.Domains[World.DayFrame].Rows[Site+Source];
        Check(made.Batches[4].Industry[Source].YarnUsed == 3 && origin.S("first_basis") == "prior_weave" &&
            origin.N("qualified_total") == 2 && origin.N("continuity_evidence") == 0 &&
            made.Domains["nonfarm"].Rows[Source].N("v5/woven/fine") == 1,
            "independent domestic trials without an inspection probe");
        Check(run.Frame(151).Rows[Letter].S("grade") == "fine", "unbranded quotation");
        var result = run.At(180);
        var rows = result.Domains[World.DayFrame].Rows;
        var use = rows["trade/use/songjiang/151"];
        Check(use.N("used_day") == 180 && use.N("score_bp") == 1000 &&
            use.S("craft_batch") == made.Batches[4].Id && rows[Site+Buyer].N("heard_day") == 155,
            "ordinary fine cloth earns a verified use report");
        Check(result.Domains["nonfarm"].Rows[Buyer].N("v5/finishing_labor") == 0 &&
            rows[Site+Buyer].N("sample_day") == 180, "no retroactive trial based on mid-window hearing");
        var later = run.At(240);
        var shop = later.Domains[World.DayFrame].Rows[Site+"jianghuai"];
        var hand = later.Domains["nonfarm"].Rows["jianghuai"];
        Check(shop.N("heard_day") == 156 && shop.N("sample_day") == 0 && shop.N("failed_trials") == 1 &&
            hand.N("v5/finishing_labor") == 1 && hand.N("v5/cotton_used") == 1 &&
            hand.N("v5/woven/coarse") == 1 && hand.N("v5/woven/fine") == 0 &&
            shop.N("qualified_total") == 0, "a rumour permits a costly unsuccessful first trial");
        Console.WriteLine("PASS ordinary fine cloth D120, household trial D180, rumour-only failure D240");
    }

    private static void Withdrawal()
    {
        var run = new Run((o,v) => {
            Trial(o,v);
            foreach (string id in o.Regions[Source].MarketContacts)
                v.Parameters["v5/trade/"+id] = new Record {Numbers={["spending_limit"]=0}};
        });
        string lot = run.Frame(121).Rows[Letter].S("craft_lot");
        var back = run.Frame(133).Rows;
        Check(back[Lot].S("craft_lot") == lot && back[Lot].N("eligible_day") == 0 &&
            !back.ContainsKey(Purchase), "declined piece returned exactly once");
        var final = run.Frame(150).Rows;
        Check(!final.ContainsKey(Lot) && !final.ContainsKey(Review+Source) &&
            final[Site+Source].S("last_issued_lot") == lot, "returned piece issued locally without buyer review");
        Console.WriteLine("PASS withdrawal and domestic issue");
    }

    private static void Windows()
    {
        long made = 0, accepted = 0;
        for (int month=1; month<=17; month++)
        {
            bool completed = month%6 == 5;
            made = CraftRules.Advance(made,completed);
            accepted = CraftRules.Advance(accepted,false);
            if (completed) accepted = CraftRules.Accepted(made,accepted,month*30,month*30);
            Check(CraftRules.Recent(accepted) <= 1, "infrequent production cannot qualify by skipping windows");
        }
        made = accepted = 0;
        for (int i=1; i<=6; i++) made = CraftRules.Advance(made,i%2 == 0);
        foreach (int day in new[] {60,120,120}) accepted = CraftRules.Accepted(made,accepted,180,day);
        Check(CraftRules.Recent(accepted) == 2, "duplicate remittance cannot prove a third start");
        accepted = CraftRules.Accepted(made,accepted,180,180);
        Check(CraftRules.Recent(accepted) == 3 && CraftRules.Recent(CraftRules.Advance(accepted,false)) == 3,
            "three independent completed and accepted starts");
        Check(CraftRules.Recent(CraftRules.Advance(CraftRules.Advance(accepted,false),false)) == 2,
            "evidence expires while skills can remain");
    }

    private static void Legacy()
    {
        foreach (string profile in new[] {Game.LegacyBaseline,Game.CurrentBaseline,Game.QualificationBaseline,Game.EmploymentBaseline})
        {
            var world = Game.OpenNew(new WorldOptions(),profile);
            world.AdvanceTo(180);
            var state = world.State;
            Check(!state.Domains.ContainsKey(World.DayFrame) && state.Domains["nonfarm"].Rows.Values.All(r =>
                !r.Numbers.Keys.Any(k => k.StartsWith("v5/",StringComparison.Ordinal))), "legacy " + profile);
            Console.WriteLine(profile + " " + state.Batches[6].Id);
        }
    }

    private static void Main(string[] args)
    {
        var tests = new Dictionary<string,Action>
        {
            ["windows"] = Windows, ["trace"] = Trace, ["ordinary"] = Ordinary, ["receipt"] = () => Replication(false),
            ["blind"] = () => Replication(true), ["withdrawal"] = Withdrawal, ["legacy"] = Legacy
        };
        foreach (var key in args.Length == 0 ? tests.Keys.ToArray() : args) tests[key]();
        Console.WriteLine("PASS " + checks + " craft checks");
    }
}
