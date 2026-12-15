using System;

namespace MingMo.Core.Continuity
{
    public enum OfficeStage { Submitted, Registered, Released, Completed, Inspected }
    public enum OfficePower { None, Register, Release, Inspect }
    public enum OfficeReason
    {
        None, RequestInTransit, WrongPlace, Vacancy, NoCapacity, NoAuthority, NotEffective,
        Expired, ShortBudget, ShortStock, AwaitingWork, SelfInspection, Closed
    }

    // A view of one indivisible work order. World owns the case and the evidence
    // for each committed stage, including work actually done after material issue.
    public struct OfficeRequest
    {
        public string Id, Place, Applicant, Releaser;
        public int SentDay, ReceivedDay;
        public long Cost, Material;
        public OfficeStage Stage;
    }

    // Officer is the person present now. Only landed funds and material are
    // counted here. Any commitments and reservations are subsets of those totals.
    public struct OfficeDesk
    {
        public string Place, Officer;
        public int Day, Slots;
        public long Budget, CommittedBudget, Stock, ReservedStock;
    }

    // One power per mandate. A blank RequestId limits the mandate to the place
    // and power alone. LastDay is inclusive. ReceivedDay zero means undelivered.
    public struct OfficeGrant
    {
        public string Id, Place, Officer, RequestId;
        public OfficePower Power;
        public int SentDay, ReceivedDay, EffectiveDay, LastDay;
    }

    public readonly struct OfficeDecision
    {
        public readonly string RequestId, Officer, Place, Recipient, GrantId;
        public readonly int Day, SlotsUsed;
        public readonly long Spend, Take;
        public readonly OfficeStage Stage;
        public readonly OfficeReason Reason;
        public bool SendReturn => SlotsUsed > 0;

        internal OfficeDecision(OfficeRequest request, OfficeDesk desk, OfficeStage stage,
            OfficeReason reason, string grantId = null)
        {
            RequestId = request.Id;
            Recipient = request.Applicant;
            Officer = desk.Officer;
            Place = desk.Place;
            Day = desk.Day;
            GrantId = grantId;
            Stage = stage;
            Reason = reason;
            SlotsUsed = grantId == null ? 0 : 1;
            bool issue = stage == OfficeStage.Released && reason == OfficeReason.None;
            Spend = issue ? request.Cost : 0;
            Take = issue ? request.Material : 0;
        }

        // Dispatch and receipt must come from World's correspondence for this
        // particular decision. A proposed return alone conveys no knowledge.
        public bool ReturnVisibleTo(string recipient, int sentDay, int receivedDay, int asOfDay) =>
            SendReturn && recipient == Recipient && sentDay >= Day &&
            receivedDay >= sentDay && receivedDay <= asOfDay;
    }

    public static class OfficeRules
    {
        public static long AvailableKits(DomainState publicWorks, string place, string family = "", string operation = "")
        {
            if (!publicWorks.Rows.TryGetValue("recovery/" + place, out var store)) return 0;
            // Totals bound the store, while the original public lot ledger
            // decides which pairs may be issued for this use and controller.
            long kits = Math.Min(store.N("building_material"), store.N("tools"));
            return Math.Min(kits, BuildingWorks.FreeKits(publicWorks, place, store, family, operation));
        }

        public static OfficeDecision Plan(OfficeRequest request, OfficeDesk desk, params OfficeGrant[] grants)
        {
            Validate(request, desk);
            if (grants == null) throw new ArgumentNullException(nameof(grants));
            OfficeDecision Hold(OfficeReason reason) => new OfficeDecision(request, desk, request.Stage, reason);

            if (request.ReceivedDay == 0 || request.ReceivedDay > desk.Day) return Hold(OfficeReason.RequestInTransit);
            if (request.Place != desk.Place) return Hold(OfficeReason.WrongPlace);
            if (request.Stage == OfficeStage.Inspected) return Hold(OfficeReason.Closed);
            if (request.Stage == OfficeStage.Released) return Hold(OfficeReason.AwaitingWork);
            if (string.IsNullOrWhiteSpace(desk.Officer)) return Hold(OfficeReason.Vacancy);
            if (desk.Slots == 0) return Hold(OfficeReason.NoCapacity);

            OfficePower power = request.Stage switch
            {
                OfficeStage.Submitted => OfficePower.Register,
                OfficeStage.Registered => OfficePower.Release,
                OfficeStage.Completed => OfficePower.Inspect,
                _ => throw new ArgumentOutOfRangeException(nameof(request))
            };
            string grant = Authority(request.Id, desk, power, grants, out var reason);
            if (grant == null) return Hold(reason);

            if (power == OfficePower.Register)
                return new OfficeDecision(request, desk, OfficeStage.Registered, OfficeReason.None, grant);

            if (power == OfficePower.Inspect)
            {
                if (request.Releaser == desk.Officer) return Hold(OfficeReason.SelfInspection);
                return new OfficeDecision(request, desk, OfficeStage.Inspected, OfficeReason.None, grant);
            }

            // A review of an unfunded order uses one slot and returns a reason.
            // The case stays open, with no claim against the next available lot.
            if (request.Cost > desk.Budget - desk.CommittedBudget)
                return new OfficeDecision(request, desk, request.Stage, OfficeReason.ShortBudget, grant);
            if (request.Material > desk.Stock - desk.ReservedStock)
                return new OfficeDecision(request, desk, request.Stage, OfficeReason.ShortStock, grant);
            return new OfficeDecision(request, desk, OfficeStage.Released, OfficeReason.None, grant);
        }

        private static string Authority(string requestId, OfficeDesk desk, OfficePower power,
            OfficeGrant[] grants, out OfficeReason reason)
        {
            string selected = null;
            reason = OfficeReason.NoAuthority;
            foreach (var grant in grants)
            {
                // Undelivered or malformed papers cannot explain a local delay.
                if (grant.Power != power || grant.Officer != desk.Officer || grant.Place != desk.Place ||
                    (!string.IsNullOrEmpty(grant.RequestId) && grant.RequestId != requestId) ||
                    string.IsNullOrWhiteSpace(grant.Id) || grant.SentDay <= 0 ||
                    grant.ReceivedDay < grant.SentDay || grant.ReceivedDay > desk.Day ||
                    grant.EffectiveDay <= 0 || grant.LastDay < grant.EffectiveDay) continue;

                if (desk.Day < grant.EffectiveDay)
                    reason = OfficeReason.NotEffective;
                else if (desk.Day > grant.LastDay)
                {
                    if (reason == OfficeReason.NoAuthority) reason = OfficeReason.Expired;
                }
                else if (selected == null || string.CompareOrdinal(grant.Id, selected) < 0)
                    selected = grant.Id;
            }
            return selected;
        }

        private static void Validate(OfficeRequest request, OfficeDesk desk)
        {
            if (string.IsNullOrWhiteSpace(request.Id) || string.IsNullOrWhiteSpace(request.Place) ||
                string.IsNullOrWhiteSpace(request.Applicant) || request.SentDay <= 0 ||
                request.ReceivedDay < 0 || (request.ReceivedDay != 0 && request.ReceivedDay < request.SentDay) ||
                request.Cost < 0 || request.Material <= 0 ||
                (request.Stage >= OfficeStage.Released && string.IsNullOrWhiteSpace(request.Releaser)))
                throw new ArgumentException("Invalid work order or missing release evidence", nameof(request));
            if (string.IsNullOrWhiteSpace(desk.Place) || desk.Day <= 0 || desk.Slots < 0 ||
                desk.CommittedBudget < 0 || desk.Budget < desk.CommittedBudget ||
                desk.ReservedStock < 0 || desk.Stock < desk.ReservedStock)
                throw new ArgumentException("Invalid office capacity or holdings", nameof(desk));
        }
    }
}
