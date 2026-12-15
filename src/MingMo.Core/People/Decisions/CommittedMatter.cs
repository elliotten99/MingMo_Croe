using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core.People.Decisions
{
    // A domain's authorized version of one matter. None of these identities
    // are derived from a transmission, a receipt date or an earlier outcome.
    // SubjectId identifies terms within the issuer and matter scope.
    public class CommittedMatterRevision
    {
        public CommittedMatterRevision(string issuer, string businessKey, string subjectId, int version, string supersedesSubjectId = "")
        {
            if (string.IsNullOrWhiteSpace(issuer) || string.IsNullOrWhiteSpace(businessKey) ||
                string.IsNullOrWhiteSpace(subjectId) || version < 1 || supersedesSubjectId == null ||
                (version == 1 ? supersedesSubjectId.Length != 0 : string.IsNullOrWhiteSpace(supersedesSubjectId)) ||
                supersedesSubjectId == subjectId)
                throw new ArgumentException("A matter revision needs the issuer, stable matter and exact predecessor.");
            Issuer = issuer;
            BusinessKey = businessKey;
            SubjectId = subjectId;
            Version = version;
            SupersedesSubjectId = supersedesSubjectId;
        }

        public string Issuer { get; }
        public string BusinessKey { get; }
        public string SubjectId { get; }
        public int Version { get; }
        public string SupersedesSubjectId { get; }
    }

    public sealed class CommittedMatterHead
    {
        internal CommittedMatterHead(DecisionNotice notice)
        {
            SubjectId = notice?.SubjectId;
            ReceiptId = notice?.Id;
            Response = notice?.Response;
            ThroughDay = notice?.ThroughDay ?? 0;
        }

        public string SubjectId { get; }
        public string ReceiptId { get; }
        public string Response { get; }
        public int ThroughDay { get; }

        public bool Allows(string subjectId, string authorizedResponse, int day) =>
            SubjectId != null && SubjectId == subjectId && Response == authorizedResponse && day <= ThroughDay;
    }

    public static class CommittedMatter
    {
        // The domain validates the authority and the terms, and the World keeps
        // at most the relevant delivered revisions and irrevocable business facts.
        public static IReadOnlyDictionary<(string Issuer, string BusinessKey), CommittedMatterHead> Read(
            CommittedDecisionContext context, string topic, IEnumerable<CommittedDecisionNotice> received,
            IEnumerable<CommittedMatterRevision> revisions) =>
            ReadKnown(received.Where(context.Knows).Select(row => row.Notice), topic, revisions);

        internal static Dictionary<(string Issuer, string BusinessKey), CommittedMatterHead> ReadKnown(
            IEnumerable<DecisionNotice> known, string topic, IEnumerable<CommittedMatterRevision> revisions)
        {
            var heads = new Dictionary<(string Issuer, string BusinessKey), CommittedMatterHead>();
            if (revisions == null) return heads;

            // An expired or refused correction is still a received revision.
            var notes = known.Where(n => n.Topic == topic).ToLookup(n => n.SubjectId, StringComparer.Ordinal);
            var delivered = revisions.Where(r => notes[r.SubjectId]
                    .Any(n => n.Source == r.Issuer && n.ReferenceId == r.BusinessKey)).ToArray();
            var bySubject = delivered.ToLookup(r => (r.Issuer, r.BusinessKey, r.SubjectId));
            foreach (var scope in delivered.GroupBy(r => (r.Issuer, r.BusinessKey)))
            {
                var usable = scope.Where(r => r.Version == 1 ||
                    (!notes[r.SupersedesSubjectId].Any() || notes[r.SupersedesSubjectId].Any(n =>
                        n.Source == r.Issuer && n.ReferenceId == r.BusinessKey)) &&
                    bySubject[(r.Issuer, r.BusinessKey, r.SupersedesSubjectId)]
                        .All(old => old.Version == r.Version - 1)).ToArray();
                var latest = usable.Length == 0 ? 0 : usable.Max(r => r.Version);
                var terms = usable.Where(r => r.Version == latest)
                    .Select(r => (r.SubjectId, r.SupersedesSubjectId)).Distinct().Take(2).ToArray();
                var receivedHead = terms.Length != 1 ? Enumerable.Empty<DecisionNotice>() :
                    notes[terms[0].SubjectId].Where(n => n.Source == scope.Key.Issuer && n.ReferenceId == scope.Key.BusinessKey);
                var distinct = receivedHead.GroupBy(n => (n.Response, n.ThroughDay)).Take(2).ToArray();
                // A retransmission can add transport evidence. It cannot alter
                // the response or validity of the same authorized terms.
                var head = distinct.Length == 1 ? distinct[0]
                    .OrderBy(n => n.ReceivedDay).ThenBy(n => n.Id, StringComparer.Ordinal).First() : null;
                heads.Add(scope.Key, new CommittedMatterHead(head));
            }
            return heads;
        }
    }
}
