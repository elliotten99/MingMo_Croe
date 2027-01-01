using System;
using System.Linq;
using MingMo.Core;

namespace MingMo.Tests
{
    public static class OpeningEvidenceChecks
    {
        static void Check(bool value, string message)
        { if (!value) throw new InvalidOperationException("OpeningEvidence: " + message); }

        static void Refuses(Action action, string message)
        {
            bool refused = false;
            try { action(); } catch (ArgumentException) { refused = true; } catch (InvalidOperationException) { refused = true; }
            Check(refused, message);
        }

        static Opening Fresh(int year = 1640)
        {
            var opening = Geography.Create(new WorldOptions { StartYear = year });
            OpeningEvidence.Apply(opening); return opening;
        }

        static string AssetsAndAuthority(Opening opening)
        {
            return String.Join("|", opening.Regions.Select(p => String.Join(";", new[] { p.Key, p.Value.People.ToString(),
                p.Value.Grain.ToString(), p.Value.Silver.ToString(), p.Value.LegalPolity, p.Value.Controller, p.Value.Polity }))) + "||" +
                String.Join("|", opening.Polities.Select(p => String.Join(";", new[] { p.Key, p.Value.TreasurySilver.ToString(), p.Value.Seat, p.Value.Active.ToString() })));
        }

        static void CoverageAndUnknowns()
        {
            var opening = Fresh(); int queries = 0;
            foreach (string region in opening.Regions.Keys)
            for (int year = 1627; year <= 1644; year++)
            {
                var rows = OpeningEvidence.Query(opening, region, year);
                Check(rows.Count(r => r.S("kind") == "binding") == 6, "every region/year has all six explicit classifications");
                foreach (var r in rows)
                {
                    Check(r.S("numeric_historical_status") == "unknown", "no unverified historical numeric value");
                    Check(!r.Numbers.Keys.Any(k => k.StartsWith("historical_", StringComparison.Ordinal)), "unknown historical values are absent, not numeric zero");
                }
                var numeric = rows.Single(r => r.S("id") == "binding/" + region + "/opening");
                Check(numeric.S("classification") == "synthetic" && numeric.S("historical_population_status") == "unknown", "opening balances stay synthetic");
                Check(numeric.N("selected_opening_year") == 1640 && numeric.N("query_year") == year, "query year cannot masquerade as another year's opening state");
                Check(!numeric.Text.ContainsKey("opening_controller") && numeric.Text.ContainsKey("selected_opening_controller") &&
                    numeric.S("query_audience") == "developer_research_not_actor_knowledge", "opening authority cannot be mislabeled as queried historical control or actor knowledge");
                queries++;
            }
            Check(opening.Regions.Count > 0 && queries == opening.Regions.Count * 18,
                  "all region/year combinations of the selected opening queried");
            foreach (int year in Enumerable.Range(1627, 18))
            {
                var dated = Fresh(year);
                Check(dated.Regions.Count > 0, "missing opening regions");
                foreach (string region in dated.Regions.Keys)
                    Check(OpeningEvidence.Query(dated, region, year).Count(r => r.S("kind") == "binding") == 6,
                          "incomplete classifications at opening " + year + "/" + region);
            }
            Refuses(() => OpeningEvidence.Query(opening, "imaginary", 1640), "unknown region refused");
            Refuses(() => OpeningEvidence.Query(opening, "xian", 1626), "unsupported early year refused");
            Refuses(() => OpeningEvidence.Query(opening, "xian", 1645), "unsupported late year refused");
            Refuses(() => OpeningEvidence.Query(opening, "xian", 1640, "imaginary"), "unknown domain refused");
        }

        static void SpecificMaterials()
        {
            var opening = Fresh();
            var local = OpeningEvidence.Query(opening, "nanjing", 1642, "tenure");
            var contract = local.Single(r => r.S("id") == "xiuning_tenancy_transcription");
            Check(contract.S("material_kind") == "secondary_transcription" && contract.S("primary_document_status") == "not_independently_examined", "secondary transcription never becomes examined original");
            Check(contract.S("query_time_relation") == "within_documented_sample_years", "1641–1642 sample window kept");
            Check(local.Single(r => r.S("kind") == "binding").S("scope").Contains("休宁"), "subregion does not become the whole aggregate");
            var early = OpeningEvidence.Query(opening, "nanjing", 1627, "tenure");
            Check(early.Single(r => r.S("id") == "xiuning_tenancy_transcription").S("query_time_relation") == "temporal_extrapolation", "earlier application is explicitly extrapolated");
            Check(!OpeningEvidence.Query(opening, "xian", 1642, "tenure").Any(r => r.S("id") == "xiuning_tenancy_transcription"), "Xiuning is not evidence for Xi'an local custom");
            var cotton = OpeningEvidence.Query(opening, "songjiang", 1627, "cotton");
            Check(cotton.Single(r => r.S("id") == "naifu_cotton_process").S("query_time_relation") == "prepublication_mechanism_extrapolation", "publication chronology is not backdated observation");
            Check(opening.Regions["songjiang"].S("cotton_process_basis") == "naifu_cotton_process" && opening.Regions["xian"].S("cotton_process_basis") == "unknown", "local technical source separated from synthetic production elsewhere");
            var wrongPlace = Geography.Create(new WorldOptions());
            wrongPlace.Regions["xian"].Text["land_source_ref"] = "xiuning_tenancy_transcription";
            wrongPlace.Regions["xian"].Text["land_locality"] = "西安";
            Refuses(() => OpeningEvidence.Apply(wrongPlace), "Xiuning contract cannot label another place as local evidence");
        }

        static void ExecutableSeasonalChoice()
        {
            var opening = Fresh();
            Check(OpeningEvidence.SeasonalWorkingCreditAllowed(opening, "songjiang", 1640), "regional reference enables the seasonal-term choice");
            Check(!OpeningEvidence.SeasonalWorkingCreditAllowed(opening, "xian", 1640), "unbound region has no unlabelled regional institution");
            var unknown = OpeningEvidence.Query(opening, "xian", 1640, "credit").Single();
            Check(unknown.S("ordinary_credit") == "synthetic_still_available", "unknown seasonal source does not ban ordinary finance");
            Check(unknown.S("zero_means").StartsWith("scenario_option_not_enabled", StringComparison.Ordinal), "scenario switch zero is not historical nonexistence");
            var reference = OpeningEvidence.Query(opening, "songjiang", 1640, "credit").Single(r => r.S("id") == "chen_jiru_seasonal_credit");
            Check(reference.S("source_time_status") == "unknown" && !reference.Numbers.ContainsKey("source_year_first"), "undated letter not assigned a fabricated year");
            var outside = Geography.Create(new WorldOptions());
            outside.Regions["xian"].Numbers["seasonal_working_credit_allowed"] = 1;
            Refuses(() => OpeningEvidence.Apply(outside), "implicit nationwide seasonal application refused");
            outside.Regions["xian"].Numbers["seasonal_working_credit_extrapolation"] = 1;
            OpeningEvidence.Apply(outside);
            Check(OpeningEvidence.SeasonalWorkingCreditAllowed(outside, "xian", 1640), "explicit synthetic extrapolation remains executable");
            Check(OpeningEvidence.Query(outside, "xian", 1640, "credit").Single(r => r.S("kind") == "binding").S("classification") == "explicit_extrapolation", "extrapolation cannot pass as local historical evidence");
            outside.Regions["xian"].Numbers["seasonal_working_credit_allowed"] = 0;
            Refuses(() => OpeningEvidence.Query(outside, "xian", 1640, "credit"), "changing a choice after the evidence was frozen is not silently accepted");
        }

        static void LawPossessionAndArchive()
        {
            var raw = Geography.Create(new WorldOptions()); string before = AssetsAndAuthority(raw);
            OpeningEvidence.Apply(raw);
            Check(before == AssetsAndAuthority(raw), "source application changes no assets, legal titles or actual controllers");
            Check(OpeningEvidence.JusticeBasis(raw, "xian", "ming", "ming") == "ming_law_normative", "Ming norms are a reference, not an execution claim");
            Check(OpeningEvidence.JusticeBasis(raw, "xian", "northwest", "ming") == "synthetic_local_civil_procedure", "de jure Ming does not imply local Ming execution");
            Check(OpeningEvidence.JusticeBasis(raw, "later_jin", "later_jin", "later_jin") == "synthetic_local_civil_procedure", "foreign polity does not silently inherit the law");
            var late = Fresh(1644);
            Check(late.StartMonth == 12 && OpeningEvidence.JusticeBasis(late, "shuntian", "later_jin", "ming") == "synthetic_local_civil_procedure", "late opening's actual possession distinct from law");
            string digest = raw.Metadata.S("opening_evidence_digest"); OpeningEvidence.Apply(raw);
            Check(raw.Metadata.S("opening_evidence_digest") == digest, "catalogue application idempotent");
            var answer = OpeningEvidence.Query(raw, "songjiang", 1640);
            answer[0].Text["classification"] = "tampered";
            Check(raw.Metadata.S("opening_evidence_digest") == digest && OpeningEvidence.Query(raw, "songjiang", 1640)[0].S("classification") != "tampered", "queries return isolated records");
            raw.Evidence["source/ming_law_normative"].Text["supports"] = "tampered";
            Refuses(() => OpeningEvidence.Query(raw, "xian", 1640), "changed frozen catalogue refused");
            var old = Geography.Create(new WorldOptions());
            old.Evidence.Clear(); old.Metadata.Text.Remove("opening_evidence_version");
            Refuses(() => OpeningEvidence.Query(old, "xian", 1640), "old opening does not gain implicit new evidence or rights");
        }

        public static void Run()
        {
            CoverageAndUnknowns(); SpecificMaterials(); ExecutableSeasonalChoice(); LawPossessionAndArchive();
            Console.WriteLine("OpeningEvidenceChecks: four groups and all region/year queries passed");
        }

#if EVIDENCE_STANDALONE
        public static int Main() { Run(); return 0; }
#endif
    }
}
