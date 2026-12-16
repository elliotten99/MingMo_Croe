using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using MingMo.Core;
using MingMo.Core.People.Decisions;

internal static class WageContinuationChecks
{
    internal static void Run(Action<bool,string> check, string[] args)
    {
        const string region = "a", holder = "wage:a:textile_workers";
        const string purchaseKey = "worker-food-bid/a/10", priorIntent = "prior-wage-intent";
        var closure = new DecisionReadPoint("local-test", "m10", 10, 300, DecisionReadPhase.DayClosed);
        var delivered = new DecisionReadPoint("local-test", "m11", 11, 330, DecisionReadPhase.DayClosed);
        var previous = new Fact { Topic = "wage_group_food_decision", Subject = region, Basis = "decision/a/10" };
        previous.Text["holder"] = holder; previous.Text["action"] = "request_wage_group_food";
        previous.Text["intent"] = priorIntent; previous.Numbers["settlement_day"] = 300;
        previous.Numbers["units_requested"] = 1;
        var actual = new Fact { Topic = "worker_food_purchased", Subject = region, Basis = "group-purchase/a/10" };
        actual.Text["buyer"] = holder; actual.Text["seller"] = region; actual.Text["business_key"] = purchaseKey;
        actual.Text["group_intent"] = priorIntent; actual.Numbers["as_of"] = 10; actual.Numbers["grain"] = 1;
        actual.Numbers["silver"] = 1; actual.Refs.Add(purchaseKey);
        var mail = new Observation { Id = "purchase-receipt", BatchId = closure.CommitId, Source = "region:a",
            Recipient = "group:" + holder, Topic = "wage_group_food_outcome", Status = "received",
            SourceMonth = 10, DueMonth = 11, ReceivedMonth = 11 };
        mail.Values.Text["buyer"] = holder; mail.Values.Text["observation_key"] = actual.Topic;
        mail.Values.Text["intent"] = priorIntent; mail.Values.Text["business_key"] = purchaseKey;
        mail.Values.Numbers["as_of"] = 10; mail.Values.Numbers["grain"] = 1; mail.Values.Numbers["silver"] = 1;
        mail.Values.Refs.Add(actual.Basis);

        // Optional private capture. The payloads are the original production
        // facts. Only the alternate planning cut and retained stock below are fixtures.
        if (args.Length == 1)
        {
            var fields = new JsonSerializerOptions { IncludeFields = true };
            using var document = JsonDocument.Parse(File.ReadAllBytes(args[0]));
            var root = document.RootElement;
            previous = root.GetProperty("decision").Deserialize<Fact>(fields);
            actual = root.GetProperty("purchase").Deserialize<Fact>(fields);
            mail = root.GetProperty("known").Deserialize<Observation[]>(fields).Single(o => o.Topic == mail.Topic);
            closure = new DecisionReadPoint("local-test", mail.BatchId, 10, 300, DecisionReadPhase.DayClosed);
            check(actual.Refs.Contains(actual.S("business_key")) && previous.S("intent") == actual.S("group_intent"),
                "original controlled World capture provides an exact prior intent and matching realized purchase");
        }
        var request = new Fact { Topic = "worker_food_use", Subject = region, Basis = "worker-food-use/a/12" };
        request.Text["buyer"] = holder; request.Numbers["as_of"] = 12; request.Numbers["grain"] = 1;
        var actor = new PersonDecisionContext { ActorId = holder, ActorKind = DecisionActorKind.Group,
            Address = "group:" + holder, Day = 330, Resolution = "wage-group" };
        var use = new DecisionOpportunity { Id = request.Basis, BusinessKey = request.Basis,
            Action = "use_wage_group_stock", TargetId = holder, PlaceId = region,
            Approach = "own_wage_holder", FromDay = 330, ThroughDay = 360, Utility = 1 };
        var wait = new DecisionOpportunity { Id = "wait/a/12", Action = "wait", TargetId = holder, PlaceId = region,
            Approach = "no_food_request", FromDay = 330, ThroughDay = 360 };
        WageFoodConfirmation Project(long available) => WageFoodContinuation.Project(mail, actual, previous,
            request, available, region, holder, closure, delivered, 360);
        DecisionResult Choose(params CommittedDecisionNotice[] known) =>
            DecisionCutoff.Bind(actor, delivered, delivered, new[] { closure }, known).Select(delivered, new[] { wait, use });

        var confirmed = Project(1);
        use.Confirmation = confirmed;
        check(confirmed != null, "original subject, purchase, intention and business key reconcile with the receipt");
        var aware = Choose(confirmed.Receipt).Intent;
        var unaware = Choose().Intent;
        check(aware.Action == unaware.Action && aware.BusinessKey == unaware.BusinessKey &&
            aware.Approach == "confirmed_owned_stock" && unaware.Approach == "own_wage_holder" &&
            aware.BasisIds.Contains(mail.Id) && aware.PriorPurchase == actual.Basis &&
            aware.PriorPurchaseBusinessKey == actual.S("business_key") && unaware.PriorPurchase.Length == 0,
            "a received purchase changes the selected approach and reasons without making owned food conditional on mail");
        check(Choose(confirmed.Receipt, confirmed.Receipt).Intent.Id == aware.Id,
            "repeated delivery does not create a second action or source quantity");
        var other = new DecisionReadPoint("local-test", "other-m11", 11, 330, DecisionReadPhase.DayClosed);
        var anotherBranch = new CommittedDecisionNotice(other, confirmed.Receipt.Notice);
        check(DecisionCutoff.Bind(actor, other, other, new[] { closure }, new[] { anotherBranch })
            .Select(other, new[] { wait, use }).Intent.PriorPurchase.Length == 0,
            "a matching payload on a different committed branch cannot confirm an earlier choice");

        mail.Recipient = "group:wage:b:textile_workers";
        check(Project(1) == null && Choose().Intent.Id == unaware.Id,
            "another group's receipt cannot transfer knowledge, food or authority");
        mail.Recipient = actor.Address;
        mail.ReceivedMonth = 12;
        check(Project(1) == null && Choose().Intent.Id == unaware.Id,
            "same transaction, later receipt cannot backfill the old cutoff");
        mail.ReceivedMonth = 11;
        string key = mail.Values.S("business_key");
        mail.Values.Text["business_key"] = request.Basis;
        check(Project(1) == null, "a valid-looking receipt for a different business does not confirm the prior purchase");
        mail.Values.Text["business_key"] = key;
        check(Project(0) == null && Project(2) == null,
            "no owned stock or unidentified extra stock cannot gain confirmation from an old purchase");
        request.Numbers["grain"] = 0;
        check(Project(1) == null &&
            DecisionCutoff.Bind(actor, delivered, delivered, new[] { closure }, new[] { confirmed.Receipt })
                .Select(delivered, new[] { wait }).Intent.Action == "wait",
            "a received purchase cannot reopen an eliminated current need or candidate");
    }
}
