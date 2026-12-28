"""Only inspect plans and disposable Git fixtures. Never run the selected suites."""
import contextlib
import io
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest
from unittest.mock import patch

from tools import v5_select as selector


CORE = "src/MingMo.Core/"


class SelectionTests(unittest.TestCase):
    def names(self, *paths):
        return selector.select(paths)[0]

    def test_method_inventory_reaches_both_clock_readers(self):
        for path in ("tools/v5_coverage.py", "tools/v5_time_scope.py", "docs/V5TimeScope.csv"):
            self.assertTrue({"python-time-scope", "python-clock-audit"} <= set(self.names(path)))
        self.assertIn("python-clock-audit", self.names("docs/V5CurrentClock.csv"))

    def test_linked_fixtures_select_all_the_projects_that_compile_them(self):
        for filename in ("DirectPost.cs", "CreditIntents.cs"):
            path = "tests/Fixtures/" + filename
            projects = {p.parent.name.removeprefix("MingMo.")
                        for p in (selector.workflow.ROOT / "tests").glob("MingMo.*Checks/*.csproj")
                        if "../Fixtures/" + filename in p.read_text(encoding="utf8").replace("\\", "/")}
            self.assertTrue(projects)
            self.assertEqual(set(self.names(path)), projects | {"identity"})

    def test_shared_authority_reaches_financing_dispatch_and_beneficiary_decisions(self):
        common = {"CommitmentChecks", "DispatchAuthorityChecks", "WageAuthorityChecks"}
        for source in ("Continuity/Authority/Commitment", "World.Commitments", "World.CommitmentClearing",
                       "World.DispatchAuthority", "World.WageAuthority", "World.CreditApplications",
                       "World.PrivateEmployment", "World.LandingOrders", "World.EmploymentFood",
                       "World.WorkerFood", "World.ContinuityCanal", "Continuity/Relief/ReturnPost",
                       "PrivateCredit", "World.ContinuityRelief", "World.GrainBuyer"):
            with self.subTest(source=source):
                self.assertTrue(common <= set(self.names(CORE + source + ".cs")))

    def test_meal_decisions_reach_land_and_actual_harvest(self):
        for source in ("World.Kitchen", "World.DailyHouseholdFood", "World.ContinuityRations",
                       "LandTenure", "RegionalProduction"):
            with self.subTest(source=source):
                self.assertTrue({"FieldAreaChecks", "WorksiteChecks", "RationChecks"} <=
                                set(self.names(CORE + source + ".cs")))

    def test_local_capability_and_paid_order_readers(self):
        for source in ("World.Kitchen", "World.DailyHouseholdFood", "World.ContinuityRations",
                       "Continuity/Households/HouseholdClock"):
            self.assertTrue({"SocialDayChecks", "KinChecks", "TeachingChecks"} <=
                            set(self.names(CORE + source + ".cs")))
        for source in ("World.GrainBuyer", "World.GrainMandate", "Continuity/Grain/Handback"):
            self.assertTrue({"GrainBuyerChecks", "IntroductionChecks", "GrainMandateChecks"} <=
                            set(self.names(CORE + source + ".cs")))

    def test_carriers_and_competing_household_shifts(self):
        for source in ("World.CarrierChoice", "World.Carriers", "Continuity/Transport/CarrierClock",
                       "World.WorkTime", "Continuity/Labour/HouseholdShifts",
                       "Continuity/Labour/LabourPlanner", "Continuity/Households/HouseholdClock"):
            with self.subTest(source=source):
                names = self.names(CORE + source + ".cs")
                self.assertTrue({"CarrierChecks", "CarrierChoiceChecks", "HouseholdChecks",
                                 "PersonalWorkChecks", "CrewHandsChecks", "RescueChecks",
                                 "LabourChecks", "WorksiteChecks", "FieldAreaChecks"} <= set(names))
                if source == "Continuity/Transport/CarrierClock":
                    self.assertTrue({"clock", "ArchiveChecks", "TimelineChecks"} <= set(names))

    def test_eligibility_reaches_meals_work_and_signers(self):
        for source in ("World.ContinuityHouseholds", "Continuity/Households/HouseholdClock",
                       "Continuity/Nutrition/NutritionCohorts", "World.ContinuityVitals",
                       "Continuity/Health/HealthClock", "World.HouseholdCare"):
            with self.subTest(source=source):
                self.assertTrue({"AgeChecks", "NutritionChecks", "HouseholdChecks", "KitchenChecks",
                                 "GrainBuyerChecks", "LabourChecks", "CarrierChoiceChecks",
                                 "IntroductionChecks", "FacultyChecks", "CrewHandsChecks",
                                 "TreatmentChecks", "TeachingChecks"} <= set(self.names(CORE + source + ".cs")))

    def test_new_commitments_and_existing_purchase_routes(self):
        for source in ("World.Commitments", "World.Authority", "Continuity/Authority/Commitment",
                       "World.RegionalAuthority",
                       "World.ContinuityCustody", "World", "Economy", "RegionalMarkets", "PrivateCredit"):
            with self.subTest(source=source):
                self.assertTrue({"GrainBuyerChecks", "GrainMandateChecks", "MarketDayChecks",
                                 "TradeChecks", "CreditTimeChecks", "CreditResponseChecks",
                                 "ReliefChecks", "TenderChecks", "WorldChecks", "ArchiveChecks",
                                 "clock"} <= set(self.names(CORE + source + ".cs")))

    def test_relay_audit_and_panel_check_each_other(self):
        for source in ("tools/v5_relays.py", "tools/v5_panel.py", "tests/MingMo.Panel/Program.cs"):
            with self.subTest(source=source):
                self.assertTrue({"python-relays", "python-panel"} <= set(self.names(source)))

    def test_reach_and_compound_inputs(self):
        self.assertTrue({"WaterChecks","ReachChecks","WarningChecks"} <=
                        set(self.names(CORE+"Continuity/Water/WaterClock.cs")))
        for path in (CORE+"Continuity/CompoundExperiment.cs","tests/MingMo.Compound/Program.cs"):
            self.assertTrue({"CompoundChecks","python-compound"} <= set(self.names(path)))

    def test_seed_wardrobe_handover(self):
        for path, expected in (
            ("World.ContinuitySowing.cs", "Sowing Garden Worksite"),
            ("Continuity/Wear/WearClock.cs", "Wear Trade"),
            ("Continuity/Water/RiverReaches.cs", "Basin Reach"),
            ("Continuity/Handover/CaseCustody.cs", "Handover Officeholder Justice"),
        ):
            with self.subTest(path=path):
                self.assertTrue({n+"Checks" for n in expected.split()} <= set(self.names(CORE+path)))

    def test_network_and_local_supplies(self):
        for path in ("tools/atlas/sites.csv", "tools/v5_atlas.py", "tools/v5_terrain.py",
                     CORE+"World.MapCalendar.cs", CORE+"World.MapBookings.cs", CORE+"World.TravelCalendar.cs",
                     CORE+"World.PlaceHistory.cs", CORE+"Spatial/Atlas.cs", CORE+"Geography.cs"):
            with self.subTest(path=path):
                self.assertTrue({"python-atlas", "python-terrain", "AtlasChecks", "NetworkChecks",
                                 "TerrainChecks", "DriverChecks", "PlaceHistoryChecks", "SharedRoadChecks", "WholeChecks",
                                 "clock"} <= set(self.names(path)))
        for path, expected in (
            ("World.ContinuityBequest.cs", "Bequest Kin Estate"),
            ("World.ContinuityCreditTime.cs", "CreditTime Tender ContractDay"),
            ("Continuity/Gardens/GardenClock.cs", "Garden GardenRegion Water Diet Sowing"),
            ("Continuity/Foreign/Border.cs", "Foreign Trade Freight Network"),
        ):
            with self.subTest(path=path):
                self.assertTrue({n+"Checks" for n in expected.split()} <= set(self.names(CORE+path)))

    def test_neighbours(self):
        for path, expected in (
            ("Continuity/Diet/DietClock.cs", "Diet Nutrition Labour Worksite"),
            ("World.ContinuityAppointments.cs", "Office Duty Labour"),
            ("Continuity/Grain/GrainFreight.cs", "MarketDay Freight"),
            ("World.ContinuityFreight.cs", "Canal Freight MarketDay"),
            ("Continuity/Production/WorkshopClock.cs", "Worksite Labour Craft"),
        ):
            with self.subTest(path=path):
                names = self.names(CORE + path)
                self.assertTrue({n + "Checks" for n in expected.split()} <= set(names))
                self.assertLess(len(names), 10)

    def test_all_mappings_exist_in_real_plan(self):
        for domain in selector.NEIGHBOURS:
            with self.subTest(domain=domain):
                self.names(CORE + "World.Continuity" + domain + ".cs")

    def test_shared_guard_and_mixed_changes(self):
        for path in ("World.Clock.cs", "World.EmploymentRights.cs", "WorldSave.Segments.cs",
                     "World.ContinuityArchive.cs", "Continuity/Calendar/ReviewCalendar.cs",
                     "Continuity/Diet/DietSave.cs", "Surprise.cs"):
            with self.subTest(path=path):
                names = self.names(CORE + path, CORE + "World.ContinuityTrade.cs")
                self.assertTrue({"TradeChecks", "WorldChecks", "TimelineChecks", "WholeChecks",
                                 "clock", "ArchiveChecks", "SegmentChecks"} <= set(names))
                self.assertEqual(len(names), len(set(names)))

    def test_small_changes_and_normalization(self):
        self.assertEqual(["identity"], self.names("docs/Guide.md"))
        test = "python-select" if hasattr(selector.workflow, "python_steps") else "python-v5"
        self.assertEqual(["identity", test], self.names("tests/test_v5_select.py"))
        self.assertEqual(["identity", "DietChecks"], self.names(
            r"tests\MingMo.DietChecks\Program.cs", "./tests/MingMo.DietChecks/Program.cs"))
        self.assertEqual(["identity"], self.names("tests/MingMo.V5AuditChecks/Program.cs"))

    def test_fine_grained_python_steps(self):
        plan = ["python-coverage", "python-time-scope", "python-clock-audit", "python-select", "python-panel"]
        for file, expected in (("tools/v5_select.py", ["python-select"]),
                               ("tests/test_v5_panel.py", ["python-panel"]),
                               ("docs/V5Coverage.csv", plan[:3])):
            self.assertEqual(expected, selector.probes(Path(file), plan)[1])

    def test_invalid_paths(self):
        for name in ("", ".", "..", "../x", "/tmp/file", "C:drive", r"D:\x", r"src\..\x", "x\0"):
            with self.subTest(name=name), self.assertRaises(ValueError):
                self.names(name)

    def test_export_discovery_and_missing_guards(self):
        with tempfile.TemporaryDirectory() as folder, patch.object(selector.workflow, "ROOT", Path(folder)):
            project = Path(folder) / "tests/MingMo.FreshChecks"
            project.mkdir(parents=True)
            file = "tests/MingMo.FreshChecks/Program.cs"
            self.assertEqual(self.names(file), ["identity"])
            (project / "Probe.csproj").touch()
            self.assertEqual(self.names(file), ["identity", "FreshChecks"])
            with self.assertRaisesRegex(ValueError, "WholeChecks"):
                self.names(CORE + "World.Clock.cs")

    def test_advice_never_runs_and_execution_is_subset(self):
        with patch.object(selector.workflow, "main", return_value=1) as run, \
                patch.object(selector, "since", side_effect=AssertionError), \
                contextlib.redirect_stdout(io.StringIO()) as output:
            self.assertEqual(0, selector.main(["docs/Guide.md"]))
            self.assertIn("documentation", output.getvalue())
            run.assert_not_called()
            self.assertEqual(1, selector.main(["docs/Guide.md", "--run", "--out", "../private"]))
            run.assert_called_once_with(["v5", "--out", "../private", "--only", "identity"])

    def test_arguments_and_missing_git(self):
        with contextlib.redirect_stderr(io.StringIO()), \
                patch.object(subprocess, "check_output", side_effect=FileNotFoundError), \
                patch.object(selector.workflow, "main") as run:
            for args in ([], ["--run", "README.md"], ["--since", "HEAD"], ["--since", ""]):
                with self.subTest(args=args), self.assertRaises(SystemExit):
                    selector.main(args)
            run.assert_not_called()

    @unittest.skipUnless(shutil.which("git"), "Git optional for exports")
    def test_since_net_changes_and_untracked(self):
        with tempfile.TemporaryDirectory() as folder, patch.object(selector.workflow, "ROOT", Path(folder)):
            root = Path(folder)

            def git(*args):
                subprocess.run(["git", *args], check=True, cwd=root, capture_output=True)

            git("init", "-q")
            old = "old space.cs"
            (root / old).write_text("moving")
            (root / ".gitignore").write_text("ignored.cs\n")
            git("add", "--", old, ".gitignore")
            git("-c", "user.name=test", "-c", "user.email=test@example.invalid",
                "commit", "--no-gpg-sign", "-qm", "fixture")
            self.assertEqual([], selector.since("HEAD"))
            git("mv", old, "new.cs")
            (root / ".gitignore").write_text("ignored.cs\n*.tmp\n")
            (root / "ignored.cs").touch()
            (root / "untracked file.cs").touch()
            self.assertCountEqual([old, "new.cs", ".gitignore", "untracked file.cs"],
                                  selector.since("HEAD"))
