using System;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.Livelihood;
using LivelihoodView = MingMo.Core.People.Livelihood.View;

internal static partial class Program
{
    private static int checks;

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
        ++checks;
    }

    private static void FoodAndWork()
    {
        var view = new LivelihoodView
        {
            Actor = "synthetic/worker", Holder = "synthetic/payee", Address = "synthetic/inbox",
            DecisionDay = 12, Need = 7, Consumed = 2, SpendableSilver = 1, FreeWorkUnits = 2
        };
        var food = new Opportunity
        {
            Id = "synthetic/food-offer", Recipient = view.Address,
            ReceivedDay = 10, ValidUntilDay = 12, Quantity = 8, UnitPrice = 2
        };
        var work = new Opportunity
        {
            Id = "synthetic/work-offer", Recipient = view.Address,
            ReceivedDay = 10, ValidUntilDay = 12, Quantity = 4
        };
        var shortOfCash = Planner.Decide(view, food, work);
        Check(shortOfCash.Action == ActionKind.OfferWork && shortOfCash.Units == 2 && shortOfCash.FoodGap == 5,
            "Actual need does not buy if current silver is insufficient; work uses only the free share.");

        view.SpendableSilver = 5;
        var affordable = Planner.Decide(view, food, work);
        Check(affordable.Action == ActionKind.RequestFoodPurchase && affordable.Units == 2
            && affordable.Basis == food.Id && view.Consumed == 2 && view.SpendableSilver == 5,
            "An affordable purchase intent consumes neither food nor silver.");

        food.ReceivedDay = view.DecisionDay;
        Check(Planner.Decide(view, food, work).Action == ActionKind.OfferWork,
            "An offer delivered at the same unresolved cutoff cannot be used early.");
        food.ReceivedDay = 10;
        food.ValidUntilDay = 11;
        Check(Planner.Decide(view, food, work).Action == ActionKind.OfferWork, "An expired quote cannot buy.");
        food.ValidUntilDay = 12;
        food.Recipient = "synthetic/other";
        Check(Planner.Decide(view, food, work).Action == ActionKind.OfferWork, "No cross-address offer authority.");

        view.UsableStock = 1;
        Check(Planner.Decide(view, food, work).Action == ActionKind.UseStock && view.UsableStock == 1,
            "Scoped stock is proposed without a second deduction or phantom eater.");
        view.Consumed = 7;
        view.FreeWorkUnits = 0;
        Check(Planner.Decide(view, food, work).Action == ActionKind.Wait, "A filled need does not schedule consumption.");
    }

    private static void ActualCourtReceipt()
    {
        var world = Game.Open(new WorldOptions { Seed = 0, StartYear = 1640, HistoryEnabled = false });
        world.AdvanceTo(960);
        var state = world.State;
        var match = (from receipt in state.SignalPools.Values
                     where receipt.Topic == "court_collection_settled" && receipt.Status == "received"
                           && receipt.Values.N("cumulative_repaid") == receipt.Values.N("principal")
                     from id in receipt.Values.Refs
                     where state.FlowPools.ContainsKey(id)
                     let flow = state.FlowPools[id]
                     where flow.Kind == "court_collection" && flow.Status == "settled" && flow.Silver > 0
                           && flow.Silver == receipt.Values.N("amount") && flow.Destination == receipt.Values.S("creditor")
                           && state.Accounts.ContainsKey(flow.Destination)
                           && receipt.Recipient == "region:" + state.Accounts[flow.Destination].Location
                           && state.Credits.ContainsKey(flow.Basis)
                           && state.Batches[flow.SettledMonth].SettledFlows.Contains(flow.Id)
                     orderby receipt.ReceivedMonth, flow.Id
                     select new { receipt, flow }).FirstOrDefault();
        Check(match != null, "Fixed ordinary seed must produce a settled non-grain World collection and receipt.");
        var legal = state.Credits[match.flow.Basis];
        var claim = new Claim
        {
            Id = legal.Id, Creditor = legal.Lender, DueDay = legal.DueMonth * 30,
            Principal = legal.Principal, PreviouslyKnownRepaid = legal.Principal - match.flow.Silver
        };
        var view = new LivelihoodView
        {
            // Only the source of the collection and the region holder are native.
            // This local decision fixture explicitly supplies a synthetic actor binding.
            Actor = "synthetic/regional-creditor-observer", Holder = legal.Lender, Address = match.receipt.Recipient,
            DecisionDay = match.receipt.ReceivedMonth * 30 + 1, FreeWorkUnits = 1
        };
        var work = new Opportunity
        {
            Id = "synthetic/unrelated-day-work", Recipient = view.Address, Quantity = 1,
            ReceivedDay = view.DecisionDay - 1, ValidUntilDay = view.DecisionDay
        };
        var proof = new Collection { Transfer = match.flow, Receipt = match.receipt };
        var originalHash = world.StateHash();
        var notDelivered = Planner.Decide(view, work: work, claim: claim);
        var delivered = Planner.Decide(view, work: work, claim: claim, collections: new[] { proof, proof });
        Check(notDelivered.Action == ActionKind.CheckClaim && notDelivered.Units == match.flow.Silver,
            "Without the actual addressed receipt the actor follows up the known remainder.");
        Check(delivered.Action == ActionKind.OfferWork && delivered.PriorOutcome == match.receipt.Id,
            "Real collection and lawful notice close the follow-up and let another action take priority.");
        Check(delivered.Units == 1 && view.SpendableSilver == 0 && world.StateHash() == originalHash,
            "A duplicated receipt cannot mint silver, add work hours or alter the real World.");

        --view.DecisionDay;
        Check(Planner.Decide(view, claim: claim, collections: new[] { proof }).Action == ActionKind.CheckClaim,
            "Settlement observed only at this decision cutoff cannot be used before close.");
        ++view.DecisionDay;
        view.Address += "/other";
        Check(Planner.Decide(view, claim: claim, collections: new[] { proof }).Action == ActionKind.CheckClaim,
            "Receipt sitting in another inbox cannot extinguish the actor's follow-up.");
        view.Address = match.receipt.Recipient;
        var inTransit = new Collection
        {
            Receipt = match.receipt,
            Transfer = new FlowPool
            {
                Id = match.flow.Id, Basis = match.flow.Basis, Destination = match.flow.Destination,
                Origin = match.flow.Origin, Kind = match.flow.Kind, Status = "in_transit", Silver = match.flow.Silver
            }
        };
        Check(Planner.Decide(view, claim: claim, collections: new[] { inTransit }).Action == ActionKind.CheckClaim,
            "A ruling or in-transit payment cannot stand in for a World settlement.");
        Console.WriteLine($"Actual court flow {match.flow.Id} creditor {legal.Lender} silver {match.flow.Silver}");
        Console.WriteLine($"Actual receipt {match.receipt.Id} M{match.receipt.ReceivedMonth}, test decision D{view.DecisionDay}");
    }

    public static void Main(string[] args)
    {
        if (args.SequenceEqual(new[] { "--addressed-payroll-daily" }))
        {
            AddressedPayrollDailyChecks.Run();
            return;
        }
        if (args.Length == 2 && args[0] == "--posted-trial")
        {
            PostedTrialChecks.Run(args[1]);
            return;
        }
        if (args.Length == 1 && args[0] == "--funded-placement")
        {
            RegionalShiftOfferChecks.Placement();
            return;
        }
        if (args.Length == 1 && args[0] == "--wage-group")
        {
            WageGroup();
            NativeWageReceipt();
        }
        else if (args.Length == 2 && args[0] == "--public-funding-use")
        {
            PublicFundingUseChecks.Run(args[1]);
            return;
        }
        else if (args.Length == 2 && args[0] == "--public-funding-request")
        {
            PublicFundingUseChecks.RunRequest(args[1]);
            return;
        }
        else if (args.Length == 2 && args[0] == "--public-funding-request-window")
        {
            PublicFundingUseChecks.RunRequestWindow(args[1]);
            return;
        }
        else if (args.Length == 2 && args[0] == "--clerical-arrival-short")
        {
            ClericalArrivalShortChecks.Run(args[1]);
            return;
        }
        else if (args.Length == 3 && args[0] == "--recruitment-audit")
        {
            RecruitmentAudit.Run(args[1], args[2]);
            return;
        }
        else if (args.Length == 1 && args[0] == "--regional-shift-offer")
        {
            RegionalShiftOfferChecks.Run();
            return;
        }
        else if (args.Length == 1 && args[0] == "--wage-payment-notice")
        {
            WagePaymentNoticeChecks.Run();
            return;
        }
        else if (args.Length == 1 && args[0] == "--settled-wage-food-lot")
        {
            WageFoodLotChecks.Run();
            return;
        }
        else if (args.Length == 1 && args[0] == "--addressed-payroll-receipt")
        {
            AddressedPayrollReceiptChecks.Run();
            return;
        }
        else if (args.Length == 2 && args[0] == "--addressed-payroll-settlement")
        {
            AddressedPayrollChecks.Run(args[1]);
            return;
        }
        else if (args.Length == 1 && args[0] == "--addressed-paid-work")
        {
            AddressedPaidWorkChecks.Run();
            return;
        }
        else if (args.Length == 1 && args[0] == "--ration-reserve")
            RationReserveAfterCommittedFood();
        else if (args.Length == 1 && args[0] == "--rent-next")
            RentCreditAndOwnFood();
        else if (args.Length == 1 && args[0] == "--tenure-rent")
            ActualTenureRent();
        else if (args.Length == 1 && args[0] == "--inheritance-title-evidence")
            InheritanceNeedsIdentifiedTitleHolder();
        else if (args.Length == 1 && args[0] == "--inheritance-warrant-provenance")
            InheritanceWarrantProvenance();
        else if (args.Length == 1 && args[0] == "--private-rent-choice")
            PrivateRentChoice();
        else if (args.Length == 1 && args[0] == "--operating-term-funds")
            OperatingTermFunds();
        else if (args.Length == 1 && args[0] == "--housing-return-continuity")
            HousingReturnContinuity();
        else if (args.Length == 1 && args[0] == "--building-ordinary-mobility")
            BuildingOrdinaryMobility();
        else
        {
            FoodAndWork();
            ActualCourtReceipt();
        }
        Console.WriteLine($"PM-ECO passed {checks} checks");
    }
}
