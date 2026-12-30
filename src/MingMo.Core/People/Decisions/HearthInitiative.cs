namespace MingMo.Core.People.Decisions
{
    // One synthetic co-resident's view. Neither the pool of free workers
    // nor another resident's ballot is an input to the plan.
    internal readonly struct HearthInitiative
    {
        internal readonly string Goal, Basis;
        internal readonly bool ConsiderWork;
        internal readonly long Persistence;

        internal HearthInitiative(string goal, string basis, bool considerWork, long persistence = 0)
        {
            Goal = goal;
            Basis = basis;
            ConsiderWork = considerWork;
            Persistence = persistence;
        }

        // A directly heard request for time can outweigh the attraction
        // of a new home. The speaker's credibility is specific to this pair.
        internal static bool DeferToPartner(long priority, long trust, long caution, long unsettled) =>
            trust > 0 && priority <= trust * (caution + unsettled);

        internal static HearthInitiative Consider(long independence, long resolve, long caution,
            long duty, bool ward, bool primaryCarer, bool agreed, bool reviewing, string experience, long delayRemaining)
        {
            if (!agreed && independence == 0)
                return new HearthInitiative("keep_household", "prefer_shared_home", false);

            const string goal = "own_hearth";
            if (!agreed && delayRemaining > 0)
                return new HearthInitiative(goal, "weigh_start", false);
            // A resident who sees themselves as the primary carer will
            // not rely on an untried arrangement just to move out.
            bool carer = ward && (primaryCarer || duty > independence + resolve);
            if (carer && experience != "kept_handoff")
                return new HearthInitiative(goal, "care_first", false);
            if (experience == "missed_handoff" && reviewing && resolve <= caution)
                return new HearthInitiative(goal, experience, false);

            long stake = independence + resolve;
            if (!agreed && caution > stake)
                return new HearthInitiative(goal, "avoid_exposure", false);
            string basis = agreed ? experience : caution > independence ? "accept_exposure" : "seek_independence";
            return new HearthInitiative(goal, basis, true, resolve);
        }
    }

    public static partial class PersonContinuity
    {
        // The partner's actual visit is the delivery. A private preference,
        // a ballot without attendance or today's pending answer cannot count.
        internal static bool HeardDeferral(int day, long visit, string shift, string answer) =>
            visit > 0 && visit < day && shift == "answer" && answer == "wait";

        // Direct experience on this agreement only. Do not treat a current
        // allocation failure as knowledge available at the morning ballot.
        internal static string HearthExperience(int day, long handedOver, long missed)
        {
            long kept = handedOver < day ? handedOver : 0;
            long broken = missed < day ? missed : 0;
            if (broken > kept) return "missed_handoff";
            return kept > 0 ? "kept_handoff" : "joint_agreement";
        }
    }
}
