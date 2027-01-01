namespace MingMo.People.Agency.Living
{
    public sealed partial class Resident
    {
        // Only a boundary still attainable on the worker's own clock can
        // make this reply the reason for missing it.
        public bool CanPauseToReply(Proposal active, long now, long speakingSeconds, long place = 0)
        {
            if (speakingSeconds <= 0) return true;
            if (place > 0 || earned.Count != 0 || undertakings.Count > 1)
            {
                var ways = ReplyWork(now, place, active);
                if (ways != null && ways.Count != 0 &&
                    JointWork.Starts(now, ways, free, seen, validUntil)?.Count > 0 &&
                    (now > long.MaxValue - speakingSeconds ||
                     JointWork.Starts(now + speakingSeconds, ways, free, seen, validUntil)?.Count == 0))
                    return false;
            }
            if (active?.Step == null ||
                !(active.ExpectedFinish is long finish) || finish <= now) return true;

            foreach (var aim in active.Concerns)
            {
                var key = (aim.Object, aim.Property);
                if (!seen.TryGetValue(key, out long quantity) || aim.Reached(quantity)) continue;
                // ExpectedFinish already accounts for the actor's own effort
                // on the first step. Protect the remaining steps of this aim
                // without granting that credit a second time.
                long tail = 0;
                active.TailSeconds?.TryGetValue(aim, out tail);
                bool WouldMiss(long limit) => finish <= limit && tail <= limit - finish &&
                    speakingSeconds > limit - finish - tail;

                if (closes.TryGetValue(key, out long close) && WouldMiss(close)) return false;
                foreach (var term in undertakings)
                {
                    var goal = term.Goal;
                    if (term.From <= now && term.Until != long.MaxValue &&
                        goal.Object == aim.Object && goal.Property == aim.Property &&
                        goal.Effect == aim.Effect && goal.Range == aim.Range && WouldMiss(term.Until))
                        return false;
                }
            }
            return true;
        }
    }
}
