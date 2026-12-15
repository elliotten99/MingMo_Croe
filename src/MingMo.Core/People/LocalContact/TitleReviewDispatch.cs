using System;
using System.Globalization;
using System.Linq;
using MingMo.Core.People.Decisions;

namespace MingMo.Core.People.LocalContact
{
    // Authority-side adapter. The caller owns the current committed cut and person binding.
    // The returned Signal is only a proposal for that sender; dispatch and delivery belong to World.
    public static class TitleReviewDispatch
    {
        public static DecisionOpportunity Opportunity(MonthInput authority, CommittedDecisionContext person,
            string caseId, string holder, long share)
        {
            var filing = Filing(authority, person, caseId, holder, share);
            return filing == null ? null : Opportunity(filing, person.DecisionDay);
        }

        public static Signal Propose(MonthInput authority, CommittedDecisionContext person, PersonActionIntent selected,
            string caseId, string holder, long share, PlayerDecisionCommand command = null)
        {
            if (selected == null) return null;
            var filing = Filing(authority, person, caseId, holder, share);
            if (filing == null) return null;
            var option = Opportunity(filing, person.DecisionDay);
            if (!person.ReadAt.Same(selected.ReadAt) || person.ActorKind != selected.ActorKind ||
                selected.ActorId != person.ActorId || selected.ActorAddress != person.Address ||
                selected.CreatedDay != person.DecisionDay || selected.ThroughDay < person.DecisionDay ||
                selected.OpportunityId != option.Id || selected.BusinessKey != option.BusinessKey ||
                selected.Action != option.Action || selected.TargetId != option.TargetId ||
                selected.PlaceId != option.PlaceId || selected.Approach != option.Approach ||
                !selected.BasisIds.Contains(filing.S("holder_binding"))) return null;

            // Validate against the original bound permissions (and the explicit player
            // command when applicable). An intent carrying an unrelated evidence ID cannot substitute.
            var verified = person.Select(person.ReadAt, new[] {option}, command).Intent;
            if (verified == null || verified.Id != selected.Id) return null;
            filing.Text["operation"] = TitleFilingAuthority.Review;
            filing.Text["observation_key"] = caseId;
            filing.Text["filing_intent"] = selected.Id;
            filing.Numbers["as_of"] = authority.Month;
            filing.Numbers.Remove("sent_month");
            filing.Refs.Add(filing.S("holder_binding"));
            filing.Refs.Add(selected.Id);
            return new Signal { Sender=person.Address, Recipient="region:"+filing.S("region"),
                Topic="inheritance_petition", Lag=1, Values=filing };
        }

        private static DecisionOpportunity Opportunity(Record filing, int day)
        {
            // Seal the selected quantity, version and account into the opportunity ID.
            // The same ID is rebuilt after choice so a larger share cannot ride on the old intent.
            var fields = new[] {filing.S("case_id"), filing.S("holder"), filing.S("parcel_id"), filing.S("holder_binding"),
                filing.N("expected_version").ToString(CultureInfo.InvariantCulture), filing.N("area").ToString(CultureInfo.InvariantCulture)};
            return new DecisionOpportunity {
                Id="own-title-review/"+string.Join("/", fields.Select(Uri.EscapeDataString)),
                BusinessKey=filing.S("case_id"), Action=TitleFilingAuthority.Review, Approach="own_registered_share",
                TargetId=filing.S("parcel_id"), PlaceId=filing.S("region"), PermissionScope=TitleFilingAuthority.Review,
                FromDay=day, ThroughDay=day
            };
        }

        private static Record Filing(MonthInput input, CommittedDecisionContext person, string caseId, string holder, long share)
        {
            if (input == null || person == null || person.ActorKind != DecisionActorKind.Person ||
                person.Address != "person:" + person.ActorId || string.IsNullOrWhiteSpace(holder) || share <= 0 ||
                caseId == null || !caseId.StartsWith("title-review/", StringComparison.Ordinal) ||
                string.IsNullOrWhiteSpace(caseId.Substring("title-review/".Length)) ||
                !input.PreviousFacts.TryGetValue("world_cut", out var stamps) || stamps.Count != 1) return null;

            var stamp = stamps[0];
            var cut = person.ReadAt;
            if (stamp.Topic != "world_cut" || stamp.Basis != cut.CommitId || stamp.S("world_key") != cut.WorldKey ||
                stamp.N("version") != cut.Version || stamp.N("day") != cut.Day ||
                cut.Phase != DecisionReadPhase.DayClosed || cut.Version != input.Month - 1) return null;
            var owner = TitleFilingAuthority.Current(input, "title_holder_person", holder, caseId);
            if (owner == null || owner.S("principal") != person.ActorId) return null;
            string region = owner.S("region");
            if (!input.Jurisdictions.TryGetValue(region, out var court) || court.Region != region ||
                !input.Opening.Polities.ContainsKey(court.Controller)) return null;
            var filing = new Record();
            filing.Text["case_id"] = caseId;
            filing.Text["holder"] = holder;
            filing.Text["principal"] = filing.Text["actor"] = person.ActorId;
            filing.Text["holder_binding"] = owner.Basis;
            filing.Text["mode"] = "self";
            filing.Text["right_kind"] = "title";
            filing.Text["region"] = owner.S("region");
            filing.Text["parcel_id"] = owner.S("parcel_id");
            filing.Numbers["expected_version"] = owner.N("right_version");
            filing.Numbers["area"] = share;
            filing.Numbers["sent_month"] = input.Month;
            return TitleFilingAuthority.Holds(input, filing) ? filing : null;
        }
    }
}
