using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public static partial class SocietyRules
    {
        // Edit the existing three cohort collections only for a region with
        // a due event. Do not clone prior social ledgers on every day.
        internal static SocietyState ReadVitalCensus(DomainState environment, string id)
        {
            var state = EnvironmentRules.ReadScalars<SocietyState>(environment.Rows["social/" + id]);
            void Read<T>(string prefix, List<T> list) where T : new()
            {
                while (environment.Rows.TryGetValue(CensusKey(prefix, id, list.Count), out var row))
                {
                    Require(row.S("region") == id, "Cohort belongs to another region");
                    list.Add(EnvironmentRules.ReadScalars<T>(row));
                }
            }
            Read("social_age", state.DependentCohorts);
            Read("social_training", state.Training);
            Read("social_pending", state.PendingQualifications);
            ValidateState(state);
            return state;
        }

        private static string CensusKey(string prefix, string id, int index) =>
            prefix + "/" + id + "/" + index.ToString("D10", CultureInfo.InvariantCulture);

        internal static void WriteVitalCensus(DomainState environment, string id, SocietyState state)
        {
            ValidateState(state);
            environment.Rows["social/" + id] = EnvironmentRules.Scalars(state);
            void Write<T>(string prefix, List<T> list)
            {
                int i = 0;
                foreach (var item in list)
                {
                    var row = EnvironmentRules.Scalars(item);
                    row.Text.Add("region", id);
                    environment.Rows[CensusKey(prefix, id, i++)] = row;
                }
                while (environment.Rows.Remove(CensusKey(prefix, id, i))) i++;
            }
            Write("social_age", state.DependentCohorts);
            Write("social_training", state.Training);
            Write("social_pending", state.PendingQualifications);
        }

        internal static void ProjectVitalAudit(SocietyAudit audit, Record month)
        {
            Require(audit.Births == 0 && audit.Deaths == 0 && audit.MigrationIn == 0 && audit.MigrationOut == 0 &&
                audit.Matured == 0, "The daily census left unposted events for a monthly settlement");
            audit.Births = month.N("month_births");
            audit.Deaths = month.N("month_deaths");
            audit.Matured = month.N("month_matured");
            audit.MigrationIn = month.N("month_incoming");
            audit.MigrationOut = month.N("month_outgoing");
            audit.PopulationExits = checked(audit.Deaths + audit.MigrationOut);
            audit.IdentityWithdrawals = checked(audit.Deaths - month.N("month_ordinary_deaths") + month.N("month_identity_out"));
            audit.LostQualifications = checked(month.N("month_qualified_deaths") + month.N("month_qualified_out"));
            audit.LostTraining = checked(month.N("month_training_deaths") + month.N("month_training_out"));
            audit.ClericalMigrationIn = month.N("month_clerical_in");
            audit.ClericalMigrationOut = month.N("month_clerical_out");
        }

        internal static void OpenCohortDates(Opening opening, DomainState environment)
        {
            foreach (var p in opening.Regions)
            {
                int months = checked((int)p.Value.N("maturity_months", 216));
                var s = ReadVitalCensus(environment, p.Key);
                foreach (var c in s.DependentCohorts)
                {
                    if (c.MatureDay > 0) CohortDate.Check(opening, c);
                    else
                    {
                        Require(c.AgeBasis == "synthetic_uniform_opening" && c.OriginMonth == 0,
                            "Opening dependent has no age evidence");
                        // Before initialisation DueMonth is the original CDF
                        // band, not a date. Preserve it when converting once.
                        CohortDate.OpeningBand(opening, c.DueMonth, months).Bind(c);
                    }
                }
                WriteVitalCensus(environment, p.Key, s);
            }
        }

        internal static void CheckCohortDates(Opening opening, SocietyState census, Record row, int day)
        {
            foreach (var c in census.DependentCohorts)
            {
                CohortDate.Check(opening, c);
                Require(c.MatureDay > day && c.BirthDay <= day &&
                    (c.AgeBasis != "unknown_arrival_conservative_wait" || c.AgeAnchor <= day),
                    "Dependent remained past its date or preceded its admission");
            }
            Require(row.N("next_maturity") == census.DependentCohorts.Select(c => c.MatureDay).DefaultIfEmpty().Min(),
                "Next age event disagrees with the living census");
        }

        private static void AdvanceAge(SocietyState s, int day, Record receipt)
        {
            int Due(DependentCohort c) => c.MatureDay > 0 ? c.MatureDay :
                throw new InvalidOperationException("Missing daily cohort date");
            long matured = s.DependentCohorts.Where(c => Due(c) <= day).Sum(c => c.Count);
            s.DependentCohorts.RemoveAll(c => c.Count == 0 || Due(c) <= day);
            s.Dependents = s.DependentCohorts.Sum(c => c.Count);
            s.PendingAdults = checked(s.PendingAdults + matured);
            receipt.Numbers["matured"] = checked(receipt.N("matured") + matured);
            receipt.Numbers["next_maturity"] = s.DependentCohorts.Select(Due).DefaultIfEmpty().Min();
        }

        internal static void AdvanceVitalDay(SocietyState s, Record receipt, string id, int day, long seed, int maturity, Opening opening = null)
        {
            long deaths = receipt.N("deaths"), births = receipt.N("births");
            long people = s.ObservedPeople, adults = people - s.Dependents;
            var n = receipt.Numbers;
            if (deaths > 0)
            {
                var removed = ApplyExits(s, people, deaths, id, day, seed);
                long dependent = n["dependent_deaths"] = removed.Where(x =>
                    x.Key.StartsWith("dependent/", StringComparison.Ordinal)).Sum(x => x.Loss);
                long ordinary = n["ordinary_deaths"] = removed.Single(x => x.Key == "unclassified_adult").Loss;
                n["clerical_deaths"] = removed.Where(x => x.Key == "clerical").Sum(x => x.Loss);
                long qualified = n["qualified_deaths"] = n["qualified"] - s.Qualified;
                n["training_deaths"] = deaths - dependent - ordinary - qualified;
                s.Training.RemoveAll(c => c.Count == 0);
                s.PendingQualifications.RemoveAll(c => c.Count == 0);
                long adultLoss = deaths - dependent;
                s.CareWaiting = Math.Min(adults - adultLoss, s.CareWaiting -
                    OverlappingWithdrawal(s.CareWaiting, adultLoss, adults));
                s.PendingAdults -= PendingWithdrawal(s.PendingAdults, adults, adultLoss);
                s.PendingAdults = Math.Min(adults - adultLoss, s.PendingAdults);
                s.HouseholdUnits = Math.Min(people - deaths, s.HouseholdUnits -
                    OverlappingWithdrawal(s.HouseholdUnits, deaths, people));
            }
            if (births > 0)
            {
                s.DependentCohorts.Add(CohortDate.Birth(opening, day, maturity).Bind(new DependentCohort {
                    Id = "day_birth/" + day.ToString(CultureInfo.InvariantCulture), Count = births,
                    OriginMonth = (day - 1) / 30
                }));
            }
            s.ObservedPeople = checked(people - deaths + births);
            s.SeenBirths = checked(s.SeenBirths + births);
            s.SeenDeaths = checked(s.SeenDeaths + deaths);
            AdvanceAge(s, day, receipt);
            ValidateState(s);
        }

        // Consume only settled movement since the last actual census. In
        // particular a monthly migration ticket is never withdrawn twice.
        internal static void TransferVitalCensus(SocietyState s, PopulationSnapshot account, Record row,
            int day, int maturity, int dependentShare, Opening opening = null)
        {
            long incoming = account.MigrationIn - s.SeenMigrationIn;
            long outgoing = account.MigrationOut - s.SeenMigrationOut;
            long before = s.ObservedPeople;
            Require(incoming >= 0 && outgoing >= 0 && outgoing <= before &&
                checked(before - outgoing + incoming) == account.People, "Invalid daily population movement");
            var n = row.Numbers;
            n["incoming"] = incoming;
            n["outgoing"] = outgoing;
            s.CareWaiting -= OverlappingWithdrawal(s.CareWaiting, outgoing, before);
            if (s.CompositionEnabled == 1)
            {
                Require(account.ArrivalProgress != null, "Missing daily migration progress");
                ApplySkillMigration(s, account, s.LastMonth, null, incoming, outgoing,
                    out long ic, out long oc, out long oq, out long identity, out long training);
                n["clerical_in"] = ic;
                n["clerical_out"] = oc;
                n["qualified_out"] = oq;
                n["identity_out"] = identity;
                n["training_out"] = training;
            }
            else
            {
                // Explicitly untagged census. No incoming qualification can
                // be certified. Preserve the existing conservative age rule.
                long skilled = s.Qualified;
                long students = s.Training.Sum(c => c.Count) + s.PendingQualifications.Sum(c => c.Count);
                var losses = ApplyExits(s, before, outgoing);
                n["qualified_out"] = skilled - s.Qualified;
                n["identity_out"] = outgoing - losses.Single(x => x.Key == "unclassified_adult").Loss;
                n["training_out"] = students - s.Training.Sum(c => c.Count) - s.PendingQualifications.Sum(c => c.Count);
                s.Training.RemoveAll(c => c.Count == 0);
                s.PendingQualifications.RemoveAll(c => c.Count == 0);
                s.PendingAdults -= OverlappingWithdrawal(s.PendingAdults, outgoing, before);
                s.HouseholdUnits -= OverlappingWithdrawal(s.HouseholdUnits, outgoing, before);
                long children = Ratio(incoming, dependentShare, Bp);
                if (children > 0)
                    s.DependentCohorts.Add(CohortDate.UnknownArrival(opening, day, maturity).Bind(new DependentCohort {
                        Id = "unknown_arrival/" + day.ToString(CultureInfo.InvariantCulture),
                        Count = children, OriginMonth = s.LastMonth
                    }));
                s.ObservedPeople = account.People;
            }
            // A child or a pending student may have crossed the due date
            // during travel. Do not send them through a new full waiting period.
            s.Qualified = checked(s.Qualified + s.PendingQualifications.Where(c => c.DueMonth <= s.LastMonth).Sum(c => c.Count));
            s.PendingQualifications.RemoveAll(c => c.DueMonth <= s.LastMonth);
            s.SeenMigrationIn = account.MigrationIn;
            s.SeenMigrationOut = account.MigrationOut;
            // Receipts already carry the source's age rule. Do not use
            // the host's maturity months or restart time at the register.
            long dueInTransit = 0;
            if (s.CompositionEnabled == 1)
                foreach (var evidence in account.ArrivalProgress.Where(r => r.S("kind") == "dependent"))
                {
                    var c = EnvironmentRules.ReadScalars<DependentCohort>(evidence);
                    CohortDate.Check(opening, c);
                    if (c.MatureDay <= day) dueInTransit = checked(dueInTransit + c.Count);
                }
            long beforeAge = row.N("matured");
            AdvanceAge(s, day, row);
            Require(row.N("matured") - beforeAge == dueInTransit,
                "Arrivals cannot reuse a maturity already booked locally");
            s.CareWaiting = Math.Min(s.CareWaiting, s.ObservedPeople - s.Dependents);
            s.PendingAdults = Math.Min(s.PendingAdults, s.ObservedPeople - s.Dependents);
            s.HouseholdUnits = Math.Min(s.HouseholdUnits, s.ObservedPeople);
            ValidateState(s);
        }
    }
}
