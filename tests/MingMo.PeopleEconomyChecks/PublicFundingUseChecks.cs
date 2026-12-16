using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using MingMo.Core;

internal static class PublicFundingUseChecks
{
    const string Region = "nanjing";
    const string Office = "region:nanjing";
    const string Treasury = "treasury:ming";
    const string Topic = "investment_settled";

    static void Check(bool valid, string detail)
    {
        if (!valid) throw new InvalidOperationException(detail);
    }

    internal static void Run(string directory)
    {
        // Use the existing autonomous register opening and its published test
        // profile. The world generates the petition, payment and invoice itself.
        var normal = Game.Open(RegisterRoleChecks.Options(true));
        Observation invoice = null;
        while (normal.State.Month < 13 && invoice == null)
        {
            normal.AdvanceTo((normal.State.Month + 1) * 30);
            invoice = normal.State.SignalPools.Values.FirstOrDefault(o => o.Status == "pending"
                && o.Source == Treasury && o.Recipient == Office && o.Topic == Topic
                && o.Values.S("purpose") == "register_review" && o.Values.N("amount") > 0);
        }
        Check(invoice != null && invoice.Values.Refs.Count == 1, "No single settled local register investment receipt.");
        string flowId = invoice.Values.Refs.Single();
        var opening = normal.State;
        var payment = opening.FlowPools[flowId];
        int paidMonth = payment.SettledMonth;
        Check(payment.Kind == "investment" && payment.Origin == Treasury && payment.Destination == Region
            && payment.Status == "settled" && payment.Silver == invoice.Values.N("amount")
            && opening.Batches[paidMonth].SettledFlows.Contains(flowId)
            && opening.Batches[payment.StartMonth].PostedFlows.Contains(flowId),
            "The staged experiment must start after an actual treasury payment into the local account.");
        var dispatch = opening.Batches[payment.StartMonth];
        var appropriation = dispatch.Facts["public"].Single(f => f.Topic == "public_appropriation_proposed"
            && f.Subject == Region && f.Basis == payment.Basis && f.S("purpose") == "register_review");
        Check(appropriation.N("amount") == payment.Silver,
            "Appropriation amount must match the actual dispatched and settled silver.");

        string prefix = normal.Save();
        var withheld = Game.Restore(prefix);
        Check(withheld.Save() == prefix, "The native checkpoint did not round-trip.");
        withheld.WithholdStatistic(invoice.Id, "eco-nanjing-register-funding-preserve-silver");
        int workMonth = invoice.DueMonth + 1;
        normal.AdvanceTo(workMonth * 30);
        withheld.AdvanceTo(workMonth * 30);

        var controlState = normal.State;
        var withheldState = withheld.State;
        var receipt = controlState.SignalPools[invoice.Id];
        var missing = withheldState.SignalPools[invoice.Id];
        var controlCut = controlState.Batches[workMonth];
        var withheldCut = withheldState.Batches[workMonth];
        Check(receipt.Status == "received" && receipt.ReceivedMonth == invoice.DueMonth
            && controlState.Batches[receipt.ReceivedMonth].ReachedStatistics.Contains(invoice.Id)
            && missing.Status == "withheld"
            && !withheldState.Batches[receipt.ReceivedMonth].ReachedStatistics.Contains(invoice.Id),
            "Only the original recipient's knowledge should change.");
        Check(withheldState.FlowPools[flowId].Status == "settled"
            && withheldState.FlowPools[flowId].Silver == payment.Silver
            && withheldState.FlowPools[flowId].Destination == Region
            && withheldState.Batches[paidMonth].SettledFlows.Contains(flowId),
            "The missing receipt did not cancel the booked silver movement.");
        Check(controlCut.OpeningBalances[Region].Silver == withheldCut.OpeningBalances[Region].Silver,
            "Branch comparison must see equal local opening silver at first eligible work.");

        var survey = controlCut.Facts["public"].Single(f => f.Subject == Region
            && f.Topic == "regional_register_surveyed" && f.Refs.Contains(invoice.Id));
        var choice = controlCut.Facts["public"].Single(f => f.Subject == Region
            && f.Topic == "local_register_role_choice");
        Check(choice.S("read_commit") == controlState.Batches[receipt.ReceivedMonth].Id
            && survey.S("signer_role") == "commissioned_survey_clerks"
            && survey.N("held_service_hours") == 1 && survey.N("clerical_hours") == 1 && controlCut.OfficeHoursUsed[Region] >= 1,
            "The funded role actually completed a specialist session after the real read cutoff.");
        Check(!withheldCut.Facts["public"].Any(f => f.Subject == Region && f.Topic == survey.Topic),
            "A local balance without the original receipt did not authorize a survey.");
        var book = controlState.Domains["public"].Rows["register/" + Region];
        var heldBook = withheldState.Domains["public"].Rows["register/" + Region];
        var sessions = controlState.Domains["public"].Rows["register_sessions/" + invoice.Id];
        Check(sessions.N("bought") == payment.Silver && sessions.N("available") == payment.Silver - 1
            && book.N("spent") == heldBook.N("spent") + 1
            && !withheldState.Domains["public"].Rows.ContainsKey("register_sessions/" + invoice.Id),
            "Exactly one traceable funded session was used; no claim on the withheld arm.");

        normal.AdvanceTo((workMonth + 1) * 30);
        withheld.AdvanceTo((workMonth + 1) * 30);
        var next = normal.State.Batches[workMonth + 1];
        var wait = next.Facts["public"].Single(f => f.Subject == Region && f.Topic == "local_register_role_choice"
            && f.S("prior_survey_intent") == choice.S("intent"));
        Check(wait.S("action") == "wait" && wait.S("duty") == "certify_register"
            && !next.Facts["public"].Any(f => f.Subject == Region && f.Topic == "regional_register_certified"),
            "The subsequent decision reads the actual survey while holding certification for the authorized principal.");

        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "common.mms"), prefix);
        File.WriteAllText(Path.Combine(directory, "control.mms"), normal.Save());
        File.WriteAllText(Path.Combine(directory, "withheld.mms"), withheld.Save());
        var result = new
        {
            commonDay = opening.Day, paidMonth, payment, appropriation, invoice = receipt, withheldInvoice = missing,
            treasuryOpeningAtDispatch = dispatch.OpeningBalances[Treasury].Silver,
            localOpeningAtArrival = opening.Batches[paidMonth].OpeningBalances[Region].Silver,
            localCloseAfterPayment = opening.Accounts[Region].Silver,
            localOpeningAtWorkControl = controlCut.OpeningBalances[Region].Silver,
            localOpeningAtWorkWithheld = withheldCut.OpeningBalances[Region].Silver,
            workMonth, choice, survey, sessions, book, heldBook,
            nextMonth = next.Month, nextChoice = wait, controlFinalState = normal.StateHash(),
            withheldFinalState = withheld.StateHash()
        };
        File.WriteAllText(Path.Combine(directory, "receipt.json"),
            JsonSerializer.Serialize(result, new JsonSerializerOptions { IncludeFields = true, WriteIndented = true }));
        Console.WriteLine($"PASS public funding use: {Region} settled silver {payment.Silver} in both; survey M{workMonth} 1/0; next choice {wait.S("action")}");
    }

    internal static void RunRequest(string directory)
    {
        var control = Game.Open(RegisterRoleChecks.Options(true));
        control.AdvanceTo(150);
        var before = control.State;
        var request = before.SignalPools.Values.Single(o => o.Topic == "regional_register_petition"
            && o.Source == Office && o.Recipient == "polity:ming" && o.SourceMonth == before.Month);
        Check(request.Status == "pending" && request.DueMonth > before.Month && request.Values.N("units") > 0
            && !before.FlowPools.Values.Any(f => f.Kind == "investment" && f.Basis == request.Id),
            "The original request must still be in flight before any payment.");

        string common = control.Save();
        var withheld = Game.Restore(common);
        Check(withheld.Save() == common, "The pre-delivery native checkpoint must round-trip.");
        withheld.WithholdStatistic(request.Id, "eco-nanjing-withhold-original-register-petition");
        control.AdvanceTo(330);
        withheld.AdvanceTo(330);
        var original = control.State;
        var without = withheld.State;

        Check(original.SignalPools[request.Id].Status == "received"
            && original.Batches[request.DueMonth].ReachedStatistics.Contains(request.Id)
            && without.SignalPools[request.Id].Status == "withheld"
            && !without.Batches[request.DueMonth].ReachedStatistics.Contains(request.Id),
            "The intervention must only suppress the selected original request.");
        Check(without.Interventions.Count == before.Interventions.Count + 1 &&
            without.Interventions.Last().PoolId == request.Id && without.Interventions.Last().Day == before.Day,
            "Exactly one pending petition was withheld on the shared cutoff.");
        var payment = original.FlowPools.Values.Single(f => f.Kind == "investment" && f.Origin == Treasury
            && f.Destination == Region && f.Purpose == "register_review" && f.Basis == request.Id);
        Check(payment.Silver > 0 && payment.Status == "settled"
            && original.Batches[payment.StartMonth].PostedFlows.Contains(payment.Id)
            && original.Batches[payment.SettledMonth].SettledFlows.Contains(payment.Id)
            && !without.FlowPools.Values.Any(f => f.Kind == "investment" && f.Basis == request.Id),
            "The original application must explain both actual silver legs only in the control.");
        var receipt = original.SignalPools.Values.Single(o => o.Topic == Topic && o.Recipient == Office
            && o.Values.Refs.Contains(payment.Id));
        var survey = original.Batches.Values.SelectMany(b => b.Facts["public"]).Single(f =>
            f.Topic == "regional_register_surveyed" && f.Subject == Region && f.Refs.Contains(receipt.Id));
        Check(receipt.Status == "received" && receipt.Values.N("amount") == payment.Silver
            && survey.N("held_service_hours") == 1 && survey.N("clerical_hours") == 1
            && !without.SignalPools.Values.Any(o => o.Topic == Topic && o.Values.Refs.Contains(payment.Id)),
            "The linked survey needs a genuinely received payment message; the other branch gets no fabricated notice.");

        var result = new
        {
            prefixDay = before.Day, endDay = original.Day, request, originalPayment = payment,
            linkedOriginalNotice = receipt, originalSurvey = survey, control = FundingTrace(original, payment.StartMonth),
            withheld = FundingTrace(without, payment.StartMonth)
        };
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "common.mms"), common);
        File.WriteAllText(Path.Combine(directory, "control.mms"), control.Save());
        File.WriteAllText(Path.Combine(directory, "withheld.mms"), withheld.Save());
        File.WriteAllText(Path.Combine(directory, "receipt.json"),
            JsonSerializer.Serialize(result, new JsonSerializerOptions { IncludeFields = true, WriteIndented = true }));
        Console.WriteLine($"PASS public funding request: {request.Id}, real original payment {payment.Silver}/0, control survey linked.");
    }

    internal static void RunRequestWindow(string directory)
    {
        const int lastMonth = 11;
        var control = Game.Open(RegisterRoleChecks.Options(true));
        control.AdvanceTo(60);
        var prefix = control.State;
        string common = control.Save();
        bool IsPetition(Observation o) => o.Topic == "regional_register_petition"
            && o.Source == Office && o.Recipient == "polity:ming";
        Check(!prefix.SignalPools.Values.Any(o => IsPetition(o) && o.Status == "received"),
            "The prefix must precede any usable local register application.");
        var withheld = Game.Restore(common);
        Check(withheld.Save() == common, "The common native prefix must round-trip.");
        var removed = new List<Observation>();
        for (int month = prefix.Month; month < lastMonth; month++)
        {
            var cut = withheld.State;
            foreach (var pending in cut.SignalPools.Values.Where(o =>
                IsPetition(o) && o.Status == "pending" && o.DueMonth == month + 1))
            {
                withheld.WithholdStatistic(pending.Id, "eco-p08-register-request/" + pending.Id);
                removed.Add(pending);
            }
            withheld.AdvanceTo((month + 1) * 30);
        }
        control.AdvanceTo(lastMonth * 30);
        var original = control.State;
        var alternate = withheld.State;

        bool IsPayment(FlowPool f) => f.Origin == Treasury && f.Destination == Region
            && f.Kind == "investment" && f.Purpose == "register_review";
        bool IsActualSurvey(Fact f) => f.Topic == "regional_register_surveyed" && f.Subject == Region;
        var controlPayment = original.FlowPools.Values.Single(f => IsPayment(f) && f.Status == "settled");
        var controlNotice = original.SignalPools.Values.Single(o => o.Source == Treasury && o.Recipient == Office
            && o.Topic == Topic && o.Status == "received" && o.Values.Refs.Contains(controlPayment.Id));
        var surveyBatch = original.Batches.Values.Single(b => b.Facts["public"].Any(f =>
            IsActualSurvey(f) && f.Refs.Contains(controlNotice.Id) && f.N("held_service_hours") == 1));

        Check(controlPayment.Silver > 0 && removed.Any(o => o.Id == controlPayment.Basis)
            && removed.Any(o => o.SourceMonth == 4) && removed.Any(o => o.SourceMonth == 5),
            "Both prior and later register applications should be removed before delivery.");
        Check(alternate.Interventions.Count == prefix.Interventions.Count + removed.Count
            && removed.All(o => alternate.SignalPools[o.Id].Status == "withheld")
            && !alternate.SignalPools.Values.Any(o => IsPetition(o) && o.Status == "received"),
            "The branch may withhold only the exact pending applications to the original recipient.");
        Check(!alternate.FlowPools.Values.Any(IsPayment)
            && !alternate.Batches.Values.Any(b => b.Facts["public"].Any(IsActualSurvey)),
            "An alternative path funded or performed the same local register service during the cutoff.");
        Check(original.Batches[surveyBatch.Month+1].Facts["public"].Any(f =>
            f.Subject == Region && f.Topic == "local_register_role_choice"
            && f.S("action") == "wait" && f.S("duty") == "certify_register" && f.S("prior_survey_intent").Length > 0),
            "The successful survey must produce an actual later certification case.");

        var result = new
        {
            commonDay = prefix.Day, endDay = original.Day, removed, controlPayment, controlNotice,
            payrollScope = "office capacity; no named wage payments",
            controlSurveyMonth = surveyBatch.Month, control = FundingTrace(original, 4),
            withheld = FundingTrace(alternate, 4)
        };
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "common.mms"), common);
        File.WriteAllText(Path.Combine(directory, "control.mms"), control.Save());
        File.WriteAllText(Path.Combine(directory, "withheld.mms"), withheld.Save());
        File.WriteAllText(Path.Combine(directory, "receipt.json"),
            JsonSerializer.Serialize(result, new JsonSerializerOptions { IncludeFields = true, WriteIndented = true }));
        Console.WriteLine($"PASS P08: withheld {removed.Count} genuine local petitions; actual local payment {controlPayment.Silver}/0; survey M{surveyBatch.Month} 1/0.");
    }

    static Fact[] RegisterWork(Batch batch, string region) => batch.Facts["public"].Where(f => f.Subject == region
        && (f.Topic == "local_register_role_choice" || f.Topic == "regional_register_surveyed"
        || f.Topic == "regional_register_certified")).ToArray();

    static object FundingTrace(WorldState world, int firstDispatch)
    {
        var payments = world.FlowPools.Values.Where(f => f.Kind == "investment" && f.Origin == Treasury
            && f.StartMonth >= firstDispatch).ToArray();
        return new
        {
            treasuryPayments = payments,
            localFundingNotices = world.SignalPools.Values.Where(o => o.Topic == Topic && o.Source == Treasury
                && payments.Any(f => o.Values.Refs.Contains(f.Id))).ToArray(),
            months = world.Batches.Values.Where(b => b.Month >= firstDispatch - 1).Select(b => new
            {
                month = b.Month,
                openingTreasurySilver = b.OpeningBalances[Treasury].Silver,
                openingNanjingSilver = b.OpeningBalances[Region].Silver,
                appropriations = b.Facts["public"].Where(f => f.Topic == "public_appropriation_proposed"
                    && f.S("polity") == "ming").ToArray(),
                nanjingWork = RegisterWork(b, Region),
                songjiangWork = RegisterWork(b, "songjiang"),
                officeHours = b.OfficeHoursUsed,
                clericalHours = b.ClericalHoursUsed,
                alternateWork = b.Facts["public"].Where(f => f.Subject != Region && payments.Any(p =>
                    p.Destination == f.Subject && f.Refs.Any(id => id == p.Id
                        || world.SignalPools.TryGetValue(id, out var note) && note.Values.Refs.Contains(p.Id)))).ToArray()
            }).ToArray()
        };
    }
}
