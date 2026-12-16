using MingMo.Core;
using MingMo.Core.Continuity;

// Controlled domain inputs exercise decisions independently of wars, demand,
// cash shortages and correspondence delays in a particular full-world run.
internal static class YearTail
{
    const string Region = "songjiang";
    const string Address = "region:" + Region;
    const string Basis = "ming_huidian_registers";

    static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidDataException(reason);
    }

    static void Period(MonthInput input, int month)
    {
        var date = SeasonalWindow.At(input.Opening, month);
        input.Month = month;
        input.Day = month * 30;
        input.Year = date.Year;
        input.MonthOfYear = date.Season;
    }

    static void Receive(MonthInput input, string topic, Record values, string source = Address)
    {
        input.Known[topic] = new Observation { Id = topic, Topic = topic, Status = "received",
            Source = source, Recipient = Address, SourceMonth = input.Month - 1,
            ReceivedMonth = input.Month, Values = values };
    }

    // Optional full-engine run from January 1643, without fixture receipts.
    public static void Campaign()
    {
        var options = new WorldOptions { StartYear = 1643 };
        var world = Game.OpenNew(options, Game.WorldBaseline);
        int first = SeasonalWindow.First(Geography.Create(options), 1645, 1);
        var initial = world.Conservation();
        foreach (int m in new[] { 1, 12, first - 1, first })
        {
            world.AdvanceTo(m * 30);
            var state = world.State;
            var total = world.Conservation();
            Check(total.N("people") + total.N("deaths") - total.N("births") == initial.N("people"), "Campaign population");
            foreach (string region in new[] { Region, "nanjing" })
            {
                var j = state.Jurisdictions[region];
                var tax = state.Domains["economy"].Rows["tax/" + region];
                Console.WriteLine($"Campaign D{state.Day} {region} {j.LegalPolity}/{j.Controller} authoritySince={tax.N("register_authority_since")} registered={tax.N("registered_people")} reported={tax.N("reported_people/" + m, -1)}");
                Check(j.LegalPolity == "ming" && j.Controller == "ming" && tax.S("register_basis") == Basis &&
                    tax.N("register_authority_since") == 1 && tax.Numbers.ContainsKey("reported_people/1") &&
                    tax.Numbers.ContainsKey("reported_people/" + m), "Missing live register for " + region);
            }
        }
    }

    public static void Run()
    {
        var options = Game.PrepareNewOptions(new WorldOptions { StartYear = 1643 }, Game.WorldBaseline);
        var opening = Geography.Create(options);
        var state = Game.Open(options).State;
        var input = new MonthInput { Opening = opening, Options = options, Accounts = state.Accounts,
            Jurisdictions = state.Jurisdictions, State = state.Domains["economy"] };
        int first = SeasonalWindow.First(opening, 1645, 1);
        var owner = opening.PrivateHolders.Values.Single(h => h.Region == Region && h.Role == "land_title");
        input.Accounts[owner.Id].Silver = 5;
        input.Accounts[Region].Silver = 0;
        for (int m = 1; m < first; m++)
        {
            Period(input, m);
            if (m == first - 2)
                Receive(input, "rent_settled", new Record {
                    Text = { ["region"] = Region, ["payee"] = owner.Id, ["payer"] = Region, ["obligation_id"] = "lease" },
                    Numbers = { ["paid"] = 3 }, Refs = { "receipt" } });
            var plan = Economy.Plan(input);
            input.State = plan.State;
            if (m == first - 2)
            {
                var quote = plan.Signals.Single(s => s.Topic == "credit_terms" && s.Values.S("lender") == owner.Id);
                Period(input, m + 1);
                Receive(input, quote.Topic, quote.Values);
                Receive(input, "working_capital_request", new Record { Numbers = { ["limit"] = 3 } });
            }
            if (m == first - 1)
            {
                var request = plan.Signals.Single(s => s.Topic == "credit_request" && s.Values.S("lender") == owner.Id);
                Period(input, first);
                Receive(input, request.Topic, request.Values);
            }
        }

        var old = input.State.Rows["tax/" + Region];
        Check(old.S("register_basis") == Basis && old.N("register_authority_since") == 1, "Missing 1643 register");
        input.Accounts[Region].People += 84;
        var current = Economy.Plan(input);
        var row = current.State.Rows["tax/" + Region];
        bool active = row.S("register_basis") == Basis && row.N("register_authority_since") == 1 &&
            row.N("reported_people/1") == old.N("reported_people/1") &&
            row.N("reported_people/" + first) == input.Accounts[Region].People &&
            row.N("assessed") - old.N("assessed") == old.N("registered_people") / 42 &&
            current.Signals.Any(s => s.Topic == "regional_assessment_return" && s.Sender == Address);
        long Proposed(DomainPlan plan) => plan.Flows.Where(f => f.Kind == "loan" && f.Origin == owner.Id &&
            f.Destination == Region && f.Purpose == "working_capital").Sum(f => f.Silver);
        bool funded = Proposed(current) == 3 && current.Signals.Any(s => s.Topic == "credit_terms" &&
            s.Values.S("lender") == owner.Id && s.Values.N("limit") == 3);
        bool auditOnly = Comparison(opening, Game.WorldBaseline);
        Console.WriteLine($"Controlled 1643–1645 M{first} register={active} loanProposal={funded} comparisonAuditOnly={auditOnly}");
        Check(active && funded && auditOnly, "A historical window changed a live V5 decision");

        foreach (var loss in new[] { "controller", "legal_polity" })
        {
            var j = input.Jurisdictions[Region];
            if (loss == "controller") j.Controller = "southern_court";
            else j.LegalPolity = "southern_court";
            var lost = Economy.Plan(input);
            Check(!lost.Signals.Any(s => s.Topic == "regional_assessment_return" && s.Sender == Address) &&
                lost.State.Rows["tax/" + Region].N("assessed") - old.N("assessed") == input.Accounts[Region].People / 42,
                "Register survived loss of " + loss);
            j.Controller = j.LegalPolity = "ming";
        }
        input.Accounts[owner.Id].Silver = 1;
        Check(Proposed(Economy.Plan(input)) == 0, "Lent the reserve");
        input.Accounts[owner.Id].Silver = 5;
        options.Parameters["economy"] = new Record { Numbers = { ["local_seasonal_credit_enabled"] = 0 } };
        Check(Proposed(Economy.Plan(input)) == 0, "Reopened a disabled credit facility");
        options.Parameters.Remove("economy");
        Compatibility(input, first);
        input.Known.Remove("rent_settled");
        Check(Proposed(Economy.Plan(input)) == 0, "Lent without a paid rent receipt");
        Office(input, first);
        Console.WriteLine("Controlled checks passed for loss of authority, credit limits, legacy profiles and certificate expiry");
    }

    static void Compatibility(MonthInput source, int first)
    {
        bool refused = false;
        try { OpeningEvidence.Query(source.Opening, Region, 1645); }
        catch (ArgumentOutOfRangeException) { refused = true; }
        Check(refused && source.Opening.Regions[Region].N("dues_register_last_year") == 1644,
            "Scenario continuation extended the historical catalogue");
        foreach (var profile in new[] { Game.LegacyBaseline, Game.CurrentBaseline, Game.QualificationBaseline, Game.EmploymentBaseline })
        {
            var options = Game.PrepareNewOptions(new WorldOptions { StartYear = 1643 }, profile);
            var opening = Geography.Create(options);
            var input = new MonthInput { Opening = opening, Options = options, Accounts = source.Accounts,
                Jurisdictions = source.Jurisdictions, Known = source.Known, State = Economy.Initial(opening) };
            Period(input, first);
            input.State.Row("assessment_period").Numbers["month"] = first - 1;
            var plan = Economy.Plan(input);
            Check(!plan.Signals.Any(s => s.Topic == "regional_assessment_return" ||
                s.Values.S("facility") == "rent_funded_seasonal_working_capital"), profile + " acquired V5 rules");
            Check(!Comparison(opening, profile), profile + " lost its original comparison report");
        }
    }

    // A funded mandate is issued in the last season. Supply the two local
    // acceptances here so this check isolates expiry from daily attendance.
    static void Office(MonthInput source, int first)
    {
        var i = new MonthInput { Opening = source.Opening, Options = source.Options, Accounts = source.Accounts,
            Jurisdictions = source.Jurisdictions, State = PublicWorks.Initial(source.Opening) };
        i.Accounts[Region].QualifiedServiceWorkers = 2;
        Period(i, first - 2);
        i.State = PublicWorks.Plan(i).State;
        for (int m = first - 1; m <= first + 2; m++)
        {
            Period(i, m);
            if (m == first - 1)
                Receive(i, "investment_settled", new Record {
                    Text = { ["region"] = Region, ["purpose"] = "register_review", ["polity"] = "ming" },
                    Numbers = { ["amount"] = 2 } }, "treasury:ming");
            Receive(i, "regional_assessment_return", new Record {
                Text = { ["region"] = Region, ["controller"] = "ming", ["collector"] = "ming" },
                Numbers = { ["as_of"] = m - 1, ["register_due"] = 1, ["people"] = 205, ["births"] = 0,
                    ["deaths"] = 0, ["migration_in"] = 0, ["migration_out"] = 0 } });
            if (m == first)
            {
                var j = i.Jurisdictions[Region];
                j.Controller = "southern_court";
                var lost = PublicWorks.Plan(i);
                Check(lost.Facts.Any(f => f.Topic == "register_session_lapsed" && f.Subject == Region &&
                    f.S("reason") == "jurisdiction") && lost.State.Rows["register/" + Region].N("credits") == 0,
                    "A former authority's funded session survived a change of control");
                j.Controller = "ming";
            }
            var plan = PublicWorks.Plan(i);
            i.State = plan.State;
            var office = i.State.Rows["register/" + Region];
            if (m == first - 1 || m == first + 1)
            {
                var session = i.State.Rows["appointment_case/" + office.S("session")];
                Check(session.N("valid_until", long.MaxValue) > m, "Register mandate expired on issue");
                session.Text["state"] = "accepted";
            }
            if (m == first) Check(office.S("phase") == "surveyed", "Year boundary invalidated a live mandate");
            if (m == first + 2)
                Check(office.S("phase") == "certified" && office.N("spent") == 2 &&
                    office.N("valid_until") == m + 6, "Incorrect certification term");
        }
        Period(i, first + 9);
        Check(PublicWorks.Plan(i).State.Rows["register/" + Region].S("phase") == "expired",
            "The independent six-period certificate did not expire");
    }

    static bool Comparison(Opening opening, string profile)
    {
        foreach (bool enabled in new[] { false, true })
        foreach (bool shock in new[] { false, true })
        {
            var options = Game.PrepareNewOptions(new WorldOptions {
                StartYear = opening.StartYear, HistoryEnabled = enabled, Shock = shock }, profile);
            var i = new MonthInput { Opening = opening, Options = options, State = History.Initial(opening) };
            Period(i, SeasonalWindow.First(opening, 1644, 1));
            i.Jurisdictions["shuntian"] = new Jurisdiction { Controller = "later_jin" };
            var plan = History.Plan(i);
            Check(plan.State.Rows["evaluation/beijing.1644.v1"].S("comparison_result") == "different_successor_observed" &&
                plan.Jurisdictions.Count == 0, "Missing independent comparison");
            if (plan.Signals.Any(s => s.Topic == "historical_comparison_report")) return false;
        }
        return true;
    }
}
