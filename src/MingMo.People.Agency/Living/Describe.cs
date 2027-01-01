namespace MingMo.People.Agency.Living
{
    public sealed partial class Resident
    {
        // A willingness to discuss the property and a first-hand observation
        // are independent. Neither requires the ability to change the object.
        public Utterance DescribeFor(long id, HearingRecord question, long now)
        {
            if (question == null || question.ListenerId != Person || question.To != Person ||
                question.Kind != Saying.Inquire || !question.Complete || !question.Target.HasValue ||
                now < question.At || now - question.At < question.Parts.Count ||
                !Language.HeardPersonally(question) ||
                !Language.WantsClarification(question.Speaker, question.Action)) return null;
            return Report(id, question.Speaker, now, question.Target.Value, question.Action, question.Id);
        }
    }
}
