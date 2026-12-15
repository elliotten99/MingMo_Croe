using System;
using System.Linq;
using MingMo.Core.People.Decisions;
using MingMo.Core.People.LocalContact;
using MingMo.Core.People.Nature;

namespace MingMo.Core.People.Livelihood
{
    public sealed class AddressedPayrollReservation
    {
        internal AddressedPayrollReservation(AddressedWorkOffer offer, PersonActionIntent intent, Observation cash,
            FlowPool payment, long hours, int month, int workDay)
        {
            Employer = offer.Payer;
            Worker = offer.Holder;
            Region = offer.Region;
            Offer = offer.OfferId;
            Business = offer.BusinessKey;
            Intent = intent.Id;
            OfferReceipt = offer.Notice.Id;
            CashReceipt = cash.Id;
            Payment = payment.Id;
            Hours = hours;
            UnitWage = offer.UnitWage;
            Month = month;
            WorkDay = workDay;
        }

        public string Employer { get; }
        public string Worker { get; }
        public string Region { get; }
        public string Offer { get; }
        public string Business { get; }
        public string Intent { get; }
        public string OfferReceipt { get; }
        public string CashReceipt { get; }
        public string Payment { get; }
        public long Hours { get; }
        public long UnitWage { get; }
        public long ReservedSilver => checked(Hours * UnitWage);
        public int Month { get; }
        public int WorkDay { get; } // Zero for the original monthly contract.
    }

    public static class AddressedPayroll
    {
        public const string PaidWorkTopic = "group_paid_work_completed";
        public const string SettlementTopic = "group_paid_work_settled";

        // All availability bounds come from the single World draft, after
        // other uses and protected cash. Net proceeds is the existing unspent
        // share keyed by the received commercial note, not another purse.
        public static AddressedPayrollReservation Prepare(Opening opening, WorldState committed, int month,
            AddressedWorkOffer offer, PersonActionIntent intent, string cashReceiptId, long unspentNetProceeds,
            long freeEmployerSilver, long freeWork, long authorizedMaterial, long usableFrames, bool alreadyAllocated)
        {
            if (committed == null || intent?.ReadAt == null || alreadyAllocated ||
                !committed.Batches.TryGetValue(committed.Month, out var cutoff) ||
                intent.ReadAt.CommitId != cutoff.Id || intent.CreatedDay != cutoff.CutoffExclusive ||
                intent.ThroughDay < month * 30L || offer == null || offer.Notice.Values.N("work_day") != 0)
                return null;
            return Reserve(opening, committed, month, 0, offer, intent, cashReceiptId, unspentNetProceeds,
                freeEmployerSilver, freeWork, authorizedMaterial, usableFrames);
        }

        // A one-day application can expire before the monthly cutoff. Revalidate
        // the original choice against the same closed branch and ticket. The
        // writer still supplies exclusive access to the work and materials.
        public static AddressedPayrollReservation PrepareForDay(Opening opening, WorldState committed,
            DecisionReadPoint cut, int actionDay, ResidentProjection currentShift, PersonActionIntent intent,
            string qualification, string cashReceiptId, long unspentNetProceeds, long freeEmployerSilver,
            long freeWork, long authorizedMaterial, long usableFrames, bool alreadyAllocated)
        {
            if (alreadyAllocated || committed == null || currentShift == null || intent == null ||
                actionDay <= 1 || committed.Day != actionDay - 1 || committed.Month != committed.Day / 30 ||
                cut == null || cut.Day != committed.Day || !cut.Same(intent.ReadAt) ||
                intent.CreatedDay != actionDay || intent.ThroughDay != actionDay)
                return null;

            string ticket = currentShift.CensusOrFlow;
            var confirmed = ArrivalWorkDecision.Read(committed, ticket, intent.BusinessKey, qualification, currentShift, cut);
            if (confirmed.Intent?.Id != intent.Id) return null;
            var terms = ArrivalWorkContact.Read(committed, ticket, intent.BusinessKey, qualification);
            return Reserve(opening, committed, committed.Month + 1, actionDay, terms.Offer, intent, cashReceiptId,
                unspentNetProceeds, freeEmployerSilver, freeWork, authorizedMaterial, usableFrames);
        }

        private static AddressedPayrollReservation Reserve(Opening opening, WorldState committed, int month, int workDay,
            AddressedWorkOffer offer, PersonActionIntent intent, string cashReceiptId, long unspentNetProceeds,
            long freeEmployerSilver, long freeWork, long authorizedMaterial, long usableFrames)
        {
            if (opening == null || offer == null || offer.ValidThroughMonth < month ||
                committed.Month != month - 1 || month <= 1 || unspentNetProceeds <= 0 || freeEmployerSilver <= 0 ||
                freeWork <= 0 || authorizedMaterial <= 0 || usableFrames <= 0 || offer.UnitWage <= 0 ||
                offer.Notice.Values.S("task") != PrivateEmployment.Task ||
                intent.Action != WageWorkDecision.RequestAction || intent.ActorKind != DecisionActorKind.Group ||
                intent.ActorId != offer.Holder || intent.ActorAddress != "group:" + offer.Holder ||
                intent.TargetId != offer.Payer || intent.PlaceId != offer.Region ||
                intent.OpportunityId != offer.OfferId || intent.BusinessKey != offer.BusinessKey ||
                intent.WorkHours <= 0 || !intent.BasisIds.Contains(offer.Notice.Id))
                return null;
            if (!opening.PrivateHolders.TryGetValue(offer.Payer, out var holder) || holder.Id != offer.Payer ||
                holder.Region != offer.Region || !committed.Accounts.TryGetValue(offer.Payer, out var employer) ||
                employer.Id != offer.Payer || employer.Location != holder.Region ||
                employer.Silver < 0 || employer.WorkingCapital < 0 || employer.WorkingCapital > employer.Silver ||
                unspentNetProceeds > employer.N("commercial_proceeds/" + cashReceiptId) ||
                !committed.Accounts.TryGetValue(offer.Holder, out var worker) || worker.Id != offer.Holder ||
                worker.Location != holder.Region || worker.Silver < 0)
                return null;
            if (!ReadCommercialMargin(committed, committed.Month, offer.Region, offer.Payer, cashReceiptId, unspentNetProceeds,
                out var receipt, out var payment) || workDay > 0 && !KnownBefore(committed, receipt, workDay))
                return null;

            freeEmployerSilver = Math.Min(freeEmployerSilver, employer.Silver - employer.WorkingCapital);
            long hours = Math.Min(Math.Min(offer.AvailableHours, intent.WorkHours), freeWork);
            hours = Math.Min(hours, Math.Min(authorizedMaterial, usableFrames));
            hours = Math.Min(hours, Math.Min(unspentNetProceeds, freeEmployerSilver) / offer.UnitWage);
            if (workDay > 0)
            {
                // Partial attendance can reduce actual pay later. A reservation
                // must be large enough for each accepted applicant's full shift.
                long perApplicant = offer.Notice.Values.N("hours_per_applicant");
                if (perApplicant <= 0) return null;
                hours -= hours % perApplicant;
            }
            return hours > 0 ? new AddressedPayrollReservation(offer, intent, receipt, payment, hours, month, workDay) : null;
        }

        internal static bool ReadCommercialMargin(WorldState committed, int knownThrough, string region, string payer, string noticeId,
            long unspent, out Observation receipt, out FlowPool payment)
        {
            payment = null;
            if (knownThrough <= 0 || knownThrough > committed.Month || unspent <= 0 ||
                string.IsNullOrEmpty(noticeId) || !committed.SignalPools.TryGetValue(noticeId, out receipt) ||
                receipt.Id != noticeId || receipt.Topic != "merchant_payment_received" || receipt.Status != "received" ||
                receipt.Recipient != "region:" + region || receipt.Values.S("origin") != payer ||
                receipt.Values.S("merchant") != payer || receipt.SourceMonth <= 0 ||
                receipt.SourceMonth >= receipt.DueMonth || receipt.DueMonth > receipt.ReceivedMonth ||
                receipt.ReceivedMonth > knownThrough ||
                !committed.Batches.TryGetValue(receipt.ReceivedMonth, out var reached) ||
                reached.ReachedStatistics.Count(id => id == noticeId) != 1 ||
                !committed.Batches.TryGetValue(receipt.SourceMonth, out var closed) || receipt.BatchId != closed.Id ||
                !closed.Facts.TryGetValue("settlement", out var entries))
            {
                receipt = null;
                return false;
            }

            var receivedId = receipt.Id;
            var margins = entries.Where(f => f.Topic == "commodity_margin_settled" && f.Subject == payer &&
                f.N("net_earnings") >= unspent && f.Refs.Contains(receivedId)).ToArray();
            if (margins.Length != 1) return false;
            var margin = margins[0];
            if (!committed.FlowPools.TryGetValue(margin.Basis, out payment) || payment.Kind != "payment" ||
                payment.Id != margin.Basis || payment.Status != "settled" || payment.Destination != payer || payment.Origin == payer ||
                payment.SettledMonth != receipt.SourceMonth ||
                payment.Silver != margin.N("actual_silver") || payment.Silver <= 0 ||
                !receipt.Values.Refs.Contains(payment.Id) || closed.SettledFlows.Count(id => id == margin.Basis) != 1 ||
                !committed.FlowPools.TryGetValue(payment.Basis, out var sale) ||
                sale.Id != payment.Basis || sale.Status != "settled" || sale.Origin != payer || sale.Destination != payment.Origin ||
                sale.Kind != "trade" || sale.Grain <= 0 || sale.Fiber != 0 || sale.Silver != payment.Silver ||
                sale.Grain != payment.UnderlyingGrain || sale.Fiber != payment.UnderlyingFiber ||
                !margin.Refs.Contains(sale.Id) || !committed.Accounts.TryGetValue(payment.Origin, out var buyer) ||
                receipt.Source != "region:" + buyer.Location)
                return false;
            long cost = margin.N("cost_basis", -1), gross = margin.N("verified_sales"), recovered = margin.N("loss_recovered");
            return cost >= 0 && gross <= payment.Silver && gross >= cost && recovered >= 0 &&
                recovered <= gross - cost && margin.N("net_earnings") <= gross - cost - recovered;
        }

        // Separate knowledge of a prior operating return from an allocation
        // against it. Amounts held and still free come from the sole World ledger.
        public static long ReadOperatingFundsForDay(WorldState committed, int actionDay, string region, string payer,
            string cashReceiptId, long unspentNetProceeds, long freeEmployerSilver)
        {
            if (committed == null || actionDay <= 1 || committed.Day != actionDay - 1 ||
                unspentNetProceeds <= 0 || freeEmployerSilver <= 0 ||
                string.IsNullOrEmpty(payer) || string.IsNullOrEmpty(region) ||
                !committed.Accounts.TryGetValue(payer, out var actual) || actual.Id != payer || actual.Location != region ||
                actual.WorkingCapital < 0 || actual.Silver < actual.WorkingCapital ||
                unspentNetProceeds > actual.N("commercial_proceeds/" + cashReceiptId) ||
                !ReadCommercialMargin(committed, committed.Month, region, payer, cashReceiptId, unspentNetProceeds,
                    out var received, out _) || !KnownBefore(committed, received, actionDay))
                return 0;
            return Math.Min(unspentNetProceeds, Math.Min(freeEmployerSilver, actual.Silver - actual.WorkingCapital));
        }

        private static bool KnownBefore(WorldState committed, Observation received, int actionDay)
        {
            int sent = committed.Batches[received.SourceMonth].CutoffExclusive;
            int receipt = committed.Batches[received.ReceivedMonth].CutoffExclusive;
            return sent > 0 && sent < receipt && receipt < actionDay;
        }

        // Pass the verified actual output of the booked shift, still in the
        // same draft. This is a posting instruction, not an actual paid receipt.
        // The writer charges payer, the named net-proceeds share and recipient
        // once, then publishes the immutable journal row.
        public static Fact Close(AddressedPayrollReservation reserved, Fact actual,
            long remainingNetProceeds, long availableEmployerSilver, bool alreadySettled)
        {
            if (reserved == null || actual == null || alreadySettled || actual.Topic != PaidWorkTopic ||
                actual.Basis.Length == 0 || actual.Subject != reserved.Region || actual.S("payer") != reserved.Employer ||
                actual.S("recipient") != reserved.Worker || actual.S("business_key") != reserved.Business ||
                actual.S("intent") != reserved.Intent || !actual.Refs.Contains(reserved.Offer) ||
                actual.N("as_of") != reserved.Month || actual.N("work_day") != reserved.WorkDay)
                return null;

            long done = actual.N("worked_hours", -1);
            if (done < 0 || done > reserved.Hours || actual.N("fiber_used", -1) != done ||
                actual.N("output_units", -1) != done || remainingNetProceeds < 0 || availableEmployerSilver < 0)
                return null;
            long paid = checked(done * reserved.UnitWage);
            if (paid > remainingNetProceeds || paid > availableEmployerSilver)
                return null;
            var entry = new Fact { Topic = SettlementTopic, Subject = reserved.Region, Basis = reserved.Business };
            entry.Text["payer"] = reserved.Employer;
            entry.Text["recipient"] = reserved.Worker;
            entry.Text["business_key"] = reserved.Business;
            entry.Text["offer"] = reserved.Offer;
            entry.Text["intent"] = reserved.Intent;
            entry.Text["cash_receipt"] = reserved.CashReceipt;
            entry.Text["response"] = paid > 0 ? "paid" : "not_worked";
            entry.Numbers["as_of"] = reserved.Month;
            if (reserved.WorkDay > 0) entry.Numbers["work_day"] = reserved.WorkDay;
            entry.Numbers["worked_hours"] = done;
            entry.Numbers["fiber_used"] = done;
            entry.Numbers["output_units"] = done;
            entry.Numbers["paid_silver"] = paid;
            entry.Numbers["released_silver"] = reserved.ReservedSilver - paid;
            entry.Numbers["funding/" + reserved.CashReceipt] = paid;
            entry.Refs.AddRange(new[] { reserved.OfferReceipt, actual.Basis, reserved.CashReceipt, reserved.Payment });
            return entry;
        }
    }
}
