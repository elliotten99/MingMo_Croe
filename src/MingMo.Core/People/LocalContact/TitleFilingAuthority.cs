using System.Linq;

namespace MingMo.Core.People.LocalContact
{
    // The court receives mail separately from the current registry projection.
    // Ordinary worlds presently supply neither a natural-person title binding
    // nor a mandate. Do not reconstruct either from the petition or an alias.
    internal static class TitleFilingAuthority
    {
        internal const string Review = "file_title_review";

        internal static bool LegacyPetition(MonthInput input, string region, Observation notice)
        {
            if(Game.ReadBaseline(input.Options)==Game.WorldBaseline)return World.RegisteredEstatePetition(input,region,notice);
            var v = notice.Values;
            string parcel = v.S("parcel_id");
            return input.Options.Parameters.TryGetValue("land", out var policy) &&
                policy.N(LandTenure.SyntheticRegionalDeathInheritance) == 1 &&
                notice.Status == "received" && notice.Source == "region:" + region &&
                notice.Recipient == notice.Source && v.S("cause_basis") == "synthetic_regional_death_threshold" &&
                parcel == region + "/holding" && v.S("case_id") == "inheritance/" + parcel + "/generation1" &&
                input.Opening.Regions.TryGetValue(region, out var district) &&
                v.N("area") == district.N("tenure_holding_units") &&
                v.N("death_source_total") >= district.N("succession_death_threshold") &&
                v.Refs.Contains("land/" + parcel + "/death-threshold/" +
                    v.N("death_source_total").ToString(System.Globalization.CultureInfo.InvariantCulture)) &&
                input.Opening.PrivateHolders.TryGetValue(v.S("from"), out var prior) && prior.Region == region && prior.Role == "land_title" &&
                input.Opening.PrivateHolders.TryGetValue(v.S("to"), out var next) && next.Region == region && next.Role == "land_heir" &&
                v.Text.Keys.All(k => k == "case_id" || k == "parcel_id" || k == "region" || k == "from" ||
                    k == "to" || k == "right_kind" || k == "status" || k == "observation_key" || k == "cause_basis");
        }

        // Snapshot as of the last completed month. An ambiguous live binding
        // must not be resolved by taking the first row or trusting the caller's ID.
        internal static Fact Current(MonthInput input, string topic, string subject, string caseId = "")
        {
            if (!input.PreviousFacts.TryGetValue("title_filing_authority", out var records)) return null;
            var matches = records.Where(f => f.Topic == topic && f.Subject == subject &&
                f.N("as_of") == input.Month - 1 && (topic != "title_holder_person" ||
                    f.S("case_id").Length == 0 || f.S("case_id") == caseId)).Take(2).ToArray();
            return matches.Length == 1 ? matches[0] : null;
        }

        private static bool Covers(Fact evidence, Record filing, long readMonth)
        {
            return evidence != null && evidence.Basis.Length > 0 &&
                evidence.S("holder") == filing.S("holder") && evidence.S("principal") == filing.S("principal") &&
                evidence.S("region") == filing.S("region") && evidence.S("parcel_id") == filing.S("parcel_id") &&
                evidence.S("right_kind") == "title" && evidence.N("right_version") == filing.N("expected_version") &&
                evidence.N("share") >= filing.N("area") &&
                evidence.N("from_month") > 0 && evidence.N("from_month") <= filing.N("sent_month") &&
                evidence.N("through_month") >= readMonth && (evidence.N("revoked_month", -1) == 0 || evidence.N("revoked_month") > readMonth);
        }

        internal static bool Holds(MonthInput input, Record filing)
        {
            string region = filing.S("region"), holder = filing.S("holder");
            if (!input.Land.TryGetValue(region, out var parcel) ||
                !input.Opening.PrivateHolders.TryGetValue(holder, out var account) ||
                account.Id != holder || account.Region != region || parcel.S("region") != region ||
                parcel.S("title_owner") != holder || parcel.S("parcel_id") != filing.S("parcel_id") ||
                parcel.N("right_version") != filing.N("expected_version") || filing.N("expected_version") <= 0 ||
                filing.N("area") <= 0 || filing.N("area") > parcel.N("case_land_units")) return false;

            var owner = Current(input, "title_holder_person", holder, filing.S("case_id"));
            if (!Covers(owner, filing, input.Month) || owner.Basis != filing.S("holder_binding") ||
                owner.N("share") > parcel.N("case_land_units")) return false;
            if (filing.S("mode") == "self") return filing.S("actor") == filing.S("principal") && filing.S("mandate") == "";
            if (filing.S("mode") != "agent" || filing.S("actor") == filing.S("principal") ||
                filing.S("mandate").Length == 0) return false;
            var mandate = Current(input, "title_filing_mandate", filing.S("mandate"));
            return Covers(mandate, filing, input.Month) && mandate.Basis == filing.S("mandate") &&
                mandate.N("from_month") >= owner.N("from_month") && mandate.Refs.Contains(owner.Basis) &&
                mandate.S("issuer") == filing.S("principal") && mandate.S("agent") == filing.S("actor") &&
                mandate.S("case_id") == filing.S("case_id") && mandate.S("operation") == Review &&
                mandate.N("share") <= owner.N("share");
        }

        internal static Record Read(MonthInput input, string region, Observation note)
        {
            var v = note.Values;
            if (note.Status != "received" || note.Topic != "inheritance_petition" ||
                note.Recipient != "region:" + region || note.Id.Length == 0 || note.BatchId.Length == 0 ||
                note.SourceMonth <= 0 || note.ReceivedMonth <= note.SourceMonth || note.ReceivedMonth >= input.Month ||
                note.Source != "person:" + v.S("actor") || v.S("actor").Length == 0 || v.S("principal").Length == 0 ||
                v.S("operation") != Review || v.S("region") != region || v.S("right_kind") != "title" ||
                !v.S("case_id").StartsWith("title-review/", System.StringComparison.Ordinal) ||
                v.S("observation_key") != v.S("case_id") || v.N("as_of") != note.SourceMonth ||
                v.S("parcel_id").Length == 0 || v.S("holder_binding").Length == 0 ||
                !v.Refs.Contains(v.S("holder_binding")) || (v.S("mode") == "agent" && !v.Refs.Contains(v.S("mandate"))) ||
                v.Text.ContainsKey("from") || v.Text.ContainsKey("to")) return null;

            var request = new Record();
            foreach (string field in new[] { "case_id", "region", "actor", "mode", "principal", "holder", "parcel_id",
                "holder_binding", "mandate" }) request.Text[field] = v.S(field);
            request.Numbers["sent_month"] = note.SourceMonth;
            request.Numbers["area"] = v.N("area");
            request.Numbers["expected_version"] = v.N("expected_version");
            return Holds(input, request) ? request : null;
        }
    }
}
