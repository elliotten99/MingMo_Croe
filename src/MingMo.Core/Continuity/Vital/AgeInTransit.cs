using System;
using System.Collections.Generic;

namespace MingMo.Core.Continuity
{
    // Read-only annotation of an existing journey. Do not put a passenger
    // back into either region, grant work, or rewrite the departure manifest.
    internal static class AgeInTransit
    {
        internal static void Describe(Opening opening, Batch sent, FlowPool trip, int day, Record receipt)
        {
            IEnumerable<Fact> Manifest(string name)
            {
                if (!sent.Facts.TryGetValue(name, out var facts)) yield break;
                foreach (var f in facts)
                {
                    if (f.S("ticket") != trip.Id) continue;
                    if (f.Subject != trip.Origin || f.S("destination") != trip.Destination ||
                        !f.Refs.Contains(trip.Id) || f.Basis != f.S("transfer"))
                        throw new InvalidOperationException("Mismatched migration evidence");
                    yield return f;
                }
            }

            long adults = 0, dependents = 0, matured = 0, dated = 0, ambiguous = 0;
            foreach (var f in Manifest("migration_pending_adults"))
                adults = checked(adults + f.N("adults"));
            foreach (var f in Manifest("migration_progress"))
            {
                if (f.S("kind") != "dependent") continue;
                var c = EnvironmentRules.ReadScalars<DependentCohort>(f);
                CohortDate.Check(opening, c);
                if (c.Count < 1 || c.MatureDay <= sent.CutoffExclusive)
                    throw new InvalidOperationException("Invalid dependent at departure");
                if (c.BirthDay > 0) dated = checked(dated + c.Count);
                if (c.MatureDay <= day) matured = checked(matured + c.Count);
                else
                {
                    dependents = checked(dependents + c.Count);
                    if (c.FirstMaturityDay <= day) ambiguous = checked(ambiguous + c.Count);
                }
            }
            long missing = checked(trip.People - adults - dependents - matured);
            if (missing < 0 || adults < 0 || day < sent.CutoffExclusive || trip.BatchId != sent.Id)
                throw new InvalidOperationException("Age evidence exceeds this passenger group");

            var n = receipt.Numbers;
            n["age_as_of_day"] = day;
            n["age_departed_adults"] = adults;
            n["age_dependents"] = dependents;
            n["age_matured_aboard"] = matured;
            n["age_unreported"] = missing;
            // These are overlapping diagnostics. Dated births belong to
            // either the still-dependent or now-matured part of the trip.
            n["age_dated"] = dated;
            n["age_ambiguous"] = ambiguous;
        }
    }
}
