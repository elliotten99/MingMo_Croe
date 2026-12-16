using MingMo.Core;
using MingMo.Core.People.Nature;

internal static class ArrivalOfficeBookingChecks
{
    private static void Require(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException(detail);
    }

    internal static void Run()
    {
        var state = ArrivalJointPresenceChecks.Case(thirdCanBeAffected: false);
        var joint = ResidentArrivalPresence.ReadJoint(state, new[] { "fixture:a", "fixture:b" }, 8)!;
        var first = joint.Members["fixture:a"];
        var second = joint.Members["fixture:b"];
        const int month = 8;
        string region = first.Region;

        OfficeReviewBookingRequest Request(string ticket, string suffix, int received = month) =>
            new(ticket, region, "change/" + suffix, "verification/" + ticket, "request/" + suffix, received, 10);

        Fact Verify(ResidentArrivalPresence group)
        {
            var fact = new Fact { Topic = "arrival_verification_performed", Subject = region,
                Basis = "verification/" + group.Ticket };
            fact.Text["ticket"] = group.Ticket;
            fact.Numbers["day"] = month * 30;
            fact.Numbers["people"] = 9;
            fact.Refs.Add("received/original");
            return fact;
        }

        var a = Request(first.Ticket, "a");
        var b = Request(second.Ticket, "b");
        var excess = Request("fixture:other", "z");
        var duplicate = new OfficeReviewBookingRequest(a.Ticket, region, a.Change, a.Verification,
            "request/duplicate", month, 10);
        var requestReusedForAnotherCase = new OfficeReviewBookingRequest("fixture:other", region,
            "change/copied", "verification/other", a.Request, month, 10);
        var candidates = new[] { b, duplicate, excess, a, requestReusedForAnotherCase, Request("fixture:future", "x", 9) };
        var none = Array.Empty<OfficeReviewBooking>();
        var holds = ResidentArrivalOfficeBooking.Reserve(region, month, 4, 1, 1, candidates, none);
        var reversed = ResidentArrivalOfficeBooking.Reserve(region, month, 4, 1, 1, candidates.Reverse(), none);
        Require(holds.Select(h => h.Request.Request).SequenceEqual(new[] { a.Request, b.Request }) &&
            reversed.Select(h => h.Request.Request).SequenceEqual(holds.Select(h => h.Request.Request)) &&
            holds.All(h => h.DueMonth == month + 1), "Ordering, scope, or shared bound changed on reverse input.");
        Require(ResidentArrivalOfficeBooking.Reserve(region, month, 4, 1, 1, candidates, holds.Concat(holds)).Count == 0,
            "Replaying requests or duplicating a booking permitted a new hold.");

        var holdA = holds[0];
        var holdB = holds[1];
        var verifiedA = Verify(first);
        var verifiedB = Verify(second);
        var pending = ResidentArrivalOfficeBooking.Resolve(holdA, verifiedA, first, month, 4, 1, 1, null!);
        var released = ResidentArrivalOfficeBooking.Resolve(holdA, verifiedA, null!, month + 1, 4, 1, 1, null!);
        var work = ResidentArrivalOfficeBooking.Resolve(holdB, verifiedB, second, month + 1, 4, 1, 1, null!);
        Require(pending.Status == OfficeReviewBookingStatus.Pending && pending.Review == null &&
            released.Status == OfficeReviewBookingStatus.Released && released.Review == null &&
            work.Status == OfficeReviewBookingStatus.Performed && work.Review?.OfficeHours == 1 &&
            work.Review.People == second.Lower && 4 - (1 + work.Review.OfficeHours) - 1 == 1 && joint.Lower == 17,
            "An unperformed hold spent time or the other ticket used people beyond its own lower bound.");
        Require(ResidentArrivalOfficeBooking.Resolve(holdB, verifiedB, second, month + 1, 2, 1, 1, null!).Status ==
            OfficeReviewBookingStatus.Released, "Lost staffing failed to release the hold.");

        var partial = ResidentArrivalOfficeBooking.Resolve(holdA, verifiedA, first, month + 1, 3, 1, 1,
            null!, actualDeathsSincePresence: 1);
        Require(partial.Status == OfficeReviewBookingStatus.Performed && partial.Review?.People == 7 &&
            partial.Review.GuaranteedPresent == 7 && partial.Review.OfficeHours == 1 &&
            verifiedA.N("people") == 9 && first.Lower == 8 && joint.Lower == 17,
            "Post-cutoff loss did not tighten the execution bound or rewrote historical people.");
        var noGuarantee = ResidentArrivalOfficeBooking.Resolve(holdA, verifiedA, first, month + 1, 3, 1, 1,
            null!, actualDeathsSincePresence: 8);
        Require(noGuarantee.Status == OfficeReviewBookingStatus.Released && noGuarantee.Review == null &&
            ResidentArrivalOfficeReview.Plan(verifiedA, first, month + 1, 3, 1, 1, null!, -1) == null,
            "An exhausted guarantee or invalid mortality posting still used the hour.");
        var unequal = ResidentArrivalPresence.ReadMany(
            ArrivalJointPresenceChecks.Case(thirdCanBeAffected: false, secondPeople: 10),
            new[] { first.Ticket, second.Ticket }, month);
        var waitingA = unequal[first.Ticket];
        var waitingB = unequal[second.Ticket];
        var firstDue = ResidentArrivalOfficeBooking.Resolve(holdA, verifiedA, waitingA, month + 1, 3, 1, 1,
            null!, actualDeathsSincePresence: 8);
        var following = ResidentArrivalOfficeReview.Plan(verifiedB, waitingB, month + 1, 3, 1, 1, null!,
            actualDeathsSincePresence: 8);
        Require(waitingA.Lower == 8 && waitingB.Lower == 9 && firstDue.Status == OfficeReviewBookingStatus.Released &&
            firstDue.Review == null && following?.OfficeHours == 1 && following.People == 1,
            "At the same actual loss and office ceiling, an independently entitled candidate could not use the hour.");
        Require(ResidentArrivalOfficeReview.Plan(verifiedA, first, month + 1, 3, 1, 1, null!, 1)?.People == 7,
            "The unbooked candidate path skipped the same execution bound.");

        var receipt = new Fact { Topic = ResidentArrivalOfficeReview.PerformedTopic, Subject = region,
            Basis = "receipt/actual" };
        receipt.Text["ticket"] = second.Ticket;
        receipt.Text["change"] = b.Change;
        receipt.Numbers["day"] = (month + 1) * 30;
        receipt.Numbers["people"] = second.Lower;
        receipt.Numbers["office_hours"] = 1;
        receipt.Refs.Add(verifiedB.Basis);
        var restored = new OfficeReviewBooking(b, month);
        var replay = ResidentArrivalOfficeBooking.Resolve(restored, verifiedB, second, month + 1, 4, 2, 1, receipt);
        Require(replay.Status == OfficeReviewBookingStatus.Reused && replay.Review?.OfficeHours == 0 &&
            replay.Review.PriorReceipt == receipt.Basis, "Archived same-change receipt recharged or lost its result.");
        receipt.Text["change"] = a.Change;
        Require(ResidentArrivalOfficeBooking.Resolve(holdB, verifiedB, second, month + 1, 4, 2, 1, receipt).Status ==
            OfficeReviewBookingStatus.Released, "A receipt for a different change was reusable.");
        Require(ResidentArrivalOfficeBooking.Resolve(holdA, verifiedA, first, month + 2, 4, 1, 1, null!).Status ==
            OfficeReviewBookingStatus.Released, "An expired hold produced a late charge.");
        Require(ResidentArrivalOfficeBooking.Reserve(region, month + 1, 3, 1, 1, candidates, holds).Single().Request ==
            excess, "An old hold rebooked itself or occupied the next available period.");
        Console.WriteLine("Synthetic same-office docket: 4 certified minus 1 public and 1 market = 2 holds; reverse identical.");
        Console.WriteLine("Lost authority release: 0 hours; other case: 1 hour, 8 people on its own ticket; 1 hour remains.");
        Console.WriteLine("Receipt replay: 0 hours; changed receipt/late settlement fails; old holds leave next period available.");
        Console.WriteLine("After evidence cutoff: a new actual regional death tightens the 8-person guarantee to 7; eight exhaust it and release with zero hours. Earlier verification remains nine.");
        Console.WriteLine("At that same eight-person loss, a separate nine-person guarantee leaves one provable person and can take the unused office hour.");
    }
}
