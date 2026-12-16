using MingMo.Core;
using MingMo.Core.People.Nature;

internal static class ArrivalOfficeReviewChecks
{
    private static void Check(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException(detail);
    }

    internal static void Run()
    {
        const string a = "fixture:a", b = "fixture:b";
        var state = ArrivalJointPresenceChecks.Case(thirdCanBeAffected: false);
        var joint = ResidentArrivalPresence.ReadJoint(state, new[] { a, b }, 8)!;
        var first = joint.Members[a];
        var second = joint.Members[b];
        Check(joint.Lower == 17 && first.Lower == 8 && second.Lower == 8 &&
            first.HistoricalQualification["qualification_unknown"] == 9,
            "Need independent individual and joint presence with no inferred qualifications.");

        Fact Verified(ResidentArrivalPresence cohort)
        {
            var proof = new Fact { Topic = "arrival_verification_performed",
                Subject = cohort.Region, Basis = "fixture:original-verification/" + cohort.Ticket };
            proof.Text["ticket"] = cohort.Ticket;
            proof.Numbers["day"] = 240;
            proof.Numbers["people"] = 9;
            proof.Refs.Add("fixture:actual-request");
            return proof;
        }

        var verification = Verified(first);
        var otherVerification = Verified(second);
        var atBest = ResidentArrivalOfficeReview.Plan(verification, first, 9, 3, 1, 1, null!);
        Check(atBest?.OfficeHours == 1 && atBest.People == 8 && atBest.Ticket == a,
            "The one authorized case did not use the individual lower bound or exceeded its office-hour cost.");
        Check(ResidentArrivalOfficeReview.Plan(verification, second, 9, 3, 1, 1, null!) == null &&
            ResidentArrivalOfficeReview.Plan(otherVerification, second, 10, 3, 1, 1, null!) == null,
            "A verification transferred between tickets or stale presence was used.");
        Check(ResidentArrivalOfficeReview.Plan(verification, first, 9, 3, 2, 1, null!) == null &&
            ResidentArrivalOfficeReview.Plan(verification, first, 9, 3, 1, 3, null!) == null &&
            ResidentArrivalOfficeReview.Plan(verification, first, 9, 3, -1, 1, null!) == null,
            "A review was planned without valid certified remainder.");

        long usedByPublic = 1 + atBest!.OfficeHours;
        Check(ResidentArrivalOfficeReview.Plan(otherVerification, second, 9, 3, usedByPublic, 1, null!) == null,
            "A second ticket spent the same residual hour.");

        var performed = new Fact { Topic = ResidentArrivalOfficeReview.PerformedTopic,
            Subject = first.Region, Basis = "fixture:one-actual-review" };
        performed.Text["ticket"] = a;
        performed.Numbers["day"] = 270;
        performed.Numbers["people"] = 7;
        performed.Numbers["office_hours"] = 1;
        performed.Refs.Add(verification.Basis);
        var replay = ResidentArrivalOfficeReview.Plan(verification, first, 9, 3, usedByPublic, 1, performed);
        Check(replay?.OfficeHours == 0 && replay.PriorReceipt == performed.Basis && replay.People == 7,
            "Duplication either re-spent the hour or expanded the previously established result.");
        performed.Refs.Clear();
        performed.Refs.Add("fixture:receipt-from-a-different-change");
        Check(ResidentArrivalOfficeReview.Plan(verification, first, 9, 3, 1, 1, performed) == null &&
            ResidentArrivalOfficeReview.Plan(otherVerification, second, 9, 3, 1, 1, performed) == null,
            "A mismatched performed receipt could obtain a fresh or replayed review.");
        Console.WriteLine("Two 8..9 groups, jointly 17. 3 certified office hours minus public 1 and market 1: one actual review, at most 8 on its own ticket, no second charge.");
        Console.WriteLine("Existing same-ticket same-change review reprises seven confirmed with zero office hours; wrong, expired, cross-ticket and no office budget refused.");
    }
}
