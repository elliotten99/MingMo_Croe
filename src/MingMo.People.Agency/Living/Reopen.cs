using System.Collections.Generic;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    public sealed partial class Resident
    {
        // Only the original speaker can supply the words that were missing.
        // What is offered now depends on their present reasons and means.
        public ReplyPlan RevisitRequest(HearingRecord question, IEnumerable<Utterance> ownWords,
            long now, long place)
        {
            if (question.To != Person || question.ListenerId != Person ||
                question.Kind != Saying.Clarify || !question.Target.HasValue) return null;
            var words = ownWords.Where(w => w.Speaker == Person && w.To == question.Speaker &&
                w.At < now && w.Kind == Saying.Ask).ToArray();
            var original = words.SingleOrDefault(w => w.Id == question.Reference);
            // On returning, I may already have asked afresh while the other
            // person was asking about the fragment. My own completed words
            // are enough to avoid making the same request a second time.
            if (original != null && words.Any(w => w.Complete && w.At > original.At &&
                w.Target == original.Target && w.Action == original.Action)) return null;
            var intent = Consider(now, place);
            if (original == null || original.Complete)
                return Language.Explain(question, words.Where(w => w.Complete), intent.Concerns);
            if (original.Parts.Count < 2 || original.Target != question.Target ||
                original.Action != question.Action) return null;

            bool needed = intent.Step == null && intent.Reason == "missing_method_or_window" &&
                intent.Concerns.Count == 1 && intent.Concerns.SelectMany(a => Prerequisites(a).Append(a))
                    .Any(a => a.Object == question.Target && a.Effect == question.Action);
            if (needed && Language.CanApproach(question.Speaker, original.Target, original.Action) &&
                TryOffer(original.Action, out var terms))
                return new ReplyPlan(question, Saying.Ask, "renewed_request", terms);
            return new ReplyPlan(question, Saying.Refuse, "no_longer_requesting");
        }
    }
}
