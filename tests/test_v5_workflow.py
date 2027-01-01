"""Exercise the offline runner on disposable Python probes only."""
import argparse
import contextlib
import io
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

from tools import v5_workflow as workflow


class WorkflowTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name) / "export"
        self.out = self.root.parent / "private"
        self.put("src/MingMo.Core/Example.cs", "v1")
        self.put("tools/v5_workflow.py", "workflow")
        self.put("tools/core_identity.py", "print('identity')")
        self.clock = self.put("tools/v5_clock_probe.py", "print('clock')")
        self.put("tests/MingMo.WorldChecks/MingMo.WorldChecks.csproj", "project")
        self.start = ["quick", "--out", str(self.out)]
        self.enterContext(patch.object(workflow, "ROOT", self.root))
        self.runtime = self.enterContext(patch.object(workflow, "runtime", return_value={"sdk": "8"}))
        self.enterContext(contextlib.redirect_stdout(io.StringIO()))
        self.enterContext(contextlib.redirect_stderr(io.StringIO()))

    def put(self, name, text):
        path = self.root / name
        path.parent.mkdir(exist_ok=True, parents=True)
        path.write_text(text, encoding="utf8")
        return path

    def execute(self, *extra, success=True):
        code = workflow.main([*self.start, *extra])
        self.assertEqual(code == 0, success)
        summary = json.loads((self.out / "summary.json").read_bytes())
        self.assertEqual(summary["passed"], success)
        self.assertNotEqual(summary["audit"], "passed")
        return summary["steps"][-1]

    def test_geography_embedded_sources_invalidate_consumers_only(self):
        for name in ("Geography", "District"):
            self.put(f"tests/MingMo.{name}Checks/MingMo.{name}Checks.csproj", "project")
        args = argparse.Namespace(tier="v5", core=False)
        plan = {step.name: step.inputs for step in workflow.plan(args)}
        inspection = next(step for step in workflow.legacy() if step.name == "pr7-inspection")
        self.assertFalse(self.execute()["reused"])
        for path in ("src/MingMo.Geography/AdministrativeTransport.cs",
                     "tools/ming_admin/20261230/ming_admin_units.csv",
                     "tools/ming_admin/20261230/ming_admin_reference_points.csv", "tools/ming_admin/periods.csv"):
            for inputs in (plan["clock"], plan["DistrictChecks"], plan["GeographyChecks"], inspection.inputs):
                self.assertTrue(path.startswith(inputs), path)
            self.assertFalse(path.startswith(plan["WorldChecks"]))
            self.put(path, "changed")
            self.assertFalse(self.execute()["reused"])
            self.assertTrue(self.execute()["reused"])

    def test_linked_fixtures_are_inputs_to_their_consumers(self):
        for name in ("Justice", "Estate", "Household"):
            self.put(f"tests/MingMo.{name}Checks/MingMo.{name}Checks.csproj", "project")
        args = argparse.Namespace(tier="v5", core=False, only=None)
        inputs = {step.name: step.inputs for step in workflow.plan(args)}
        credit = "tests/Fixtures/CreditIntents.cs"
        post = "tests/Fixtures/DirectPost.cs"
        self.assertIn(credit, inputs["JusticeChecks"])
        self.assertIn(post, inputs["JusticeChecks"])
        self.assertIn(credit, inputs["EstateChecks"])
        self.assertNotIn(post, inputs["EstateChecks"])
        self.assertNotIn(credit, inputs["HouseholdChecks"])

    def test_history_metrics_and_python_selection(self):
        for tag in ("a", "b_example"):
            self.put(f"tests/test_v5_{tag}.py", "from unittest import TestCase\nclass T(TestCase):\n    def test_sample(self): self.assertEqual(2, 1+1)")
        shared = ["v5", "--out", str(self.out), "--only"]
        for name in ("python-a", "python-v5"):
            self.assertEqual(workflow.main([*shared, name]), 0)
        history = [json.loads(f.read_bytes()) for f in (self.out / "history").glob("*.json")]
        self.assertEqual(len(history), 2)
        report = max(history, key=lambda r: len(r["planned"]))
        self.assertEqual(report["planned"], ["identity", "python-a", "python-b-example"])
        self.assertFalse(report["complete_tier"])
        self.assertEqual(report["metrics"]["reused"], 2)
        self.assertEqual(report["metrics"]["executed"], 1)
        self.assertEqual(report["metrics"]["failed"], 0)
        self.assertEqual(report["metrics"]["skipped"], 0)
        self.assertGreater(report["metrics"]["prior_seconds"], 0)

    def test_plan_does_not_build_and_discovers_new_suites(self):
        for name in ("Vital", "Freight", "Worksite", "Calendar", "PrivatePay", "V5Audit"):
            self.put(f"tests/MingMo.{name}Checks/MingMo.{name}Checks.csproj", "project")
        with contextlib.redirect_stdout(io.StringIO()) as stream:
            self.assertEqual(workflow.main(["full", "--plan", "--out", str(self.out)]), 0)
        text = stream.getvalue()
        for name in ("Vital", "Freight", "Worksite", "Calendar"):
            self.assertIn("MingMo." + name + "Checks", text)
        for name in ("PrivatePayChecks", "MingMo.V5AuditChecks", "core_check.py core"):
            self.assertNotIn(name, text)
        for name in ("test_v5_", "v5_clock_probe", "v5_panel", "v5_audit", "--employment-world",
                     "--arrival-work --current", "verify_operating_cutoffs.py", "check_opening_migration"):
            self.assertIn(name, text)
        with contextlib.redirect_stdout(io.StringIO()) as stream:
            workflow.main(["legacy", "--core", "--plan"])
        self.assertIn("core_check.py core", stream.getvalue())
        self.runtime.assert_not_called()
        self.assertFalse(self.out.exists())

    def test_groups_share_exact_plan_and_list_without_build(self):
        for group in workflow.CHECK_GROUPS:
            for name in workflow.group_steps(group):
                self.put(f"tests/MingMo.{name}/{name}.csproj", "project")

        def preview(*args):
            with contextlib.redirect_stdout(io.StringIO()) as stream:
                self.assertEqual(workflow.main(["extended", "--days", "210", *args]), 0)
            return stream.getvalue()

        listing = {group: names for group, *names in
                   (line.split() for line in preview("--list-groups").splitlines())}
        for group, required in {"autonomy": "LocalChoice", "grain": "GrainMandate",
                                "relay": "PassageEcho", "settlement": "Settlement",
                                "replay": "YearAudit"}.items():
            self.assertIn(required + "Checks", listing[group])
        grouped = preview("--plan", "--only", "settlement", "relay", "RelayTownChecks",
                          "settlement", "replay", "WorldChecks", "python-v5")
        exact = preview("--plan", "--only", "WorldChecks", "python-v5",
                        *listing["relay"], *listing["replay"], *listing["settlement"])
        self.assertEqual(grouped, exact)
        self.assertTrue(grouped.startswith("identity "))
        self.assertEqual(grouped.count("\nRelayTownChecks "), 1)
        self.assertIn("TimelineChecks -- 210", grouped)
        self.assertNotIn("GrainMandateChecks", grouped)
        self.runtime.assert_not_called()
        self.assertFalse(self.out.exists())

    def test_groups_reject_typo_wrong_tier_and_partial_export(self):
        self.put("tests/MingMo.GranaryChecks/Granary.csproj", "project")
        for args, missing in [(["v5", "--only", "graim", "WorldChecks"], "graim"),
                              (["quick", "--only", "grain"], "GranaryChecks"),
                              (["v5", "--only", "grain"], "GrainMandateChecks"),
                              (["v5", "--list-groups"], "GrainMandateChecks")]:
            with self.subTest(args=args), contextlib.redirect_stderr(io.StringIO()) as errors:
                with self.assertRaises(SystemExit):
                    workflow.main([*args, "--out", str(self.out)])
                self.assertIn(missing, errors.getvalue())
        self.runtime.assert_not_called()
        self.assertFalse(self.out.exists())

    def test_extended_timeline_and_private_raw_cache(self):
        self.put("tests/MingMo.TimelineChecks/Timeline.csproj", "project")
        with contextlib.redirect_stdout(io.StringIO()) as stream:
            workflow.main(["extended", "--days", "210", "--only", "TimelineChecks", "--plan"])
        self.assertIn("TimelineChecks -- 210", stream.getvalue())
        self.put("tools/v5_panel.py",
                 "from pathlib import Path\nimport os, sys, json\n"
                 "folder = Path(sys.argv[sys.argv.index('--out')+1]);folder.mkdir()\n"
                 "cache = os.getenv('MINGMO_V5_PANEL_CACHE')\n"
                 "print(json.dumps(cache))\n"
                 "(folder/'panel-210.json').write_text(json.dumps({'runs':[{'collection_reused':False}]}))\n")
        # Temporary directories can have a different canonical spelling
        # (e.g. short names on Windows). Exercise an alias on every host.
        self.out = self.root / ".." / "private"
        args = ["extended", "--days", "210", "--out", str(self.out), "--only", "panel"]
        with patch.dict("os.environ", MINGMO_V5_PANEL_CACHE="inherited"):
            for flags in ([], ["--no-cache"]):
                self.assertEqual(workflow.main(args+flags), 0)
                report = json.loads(next(self.out.glob("subset*")).read_bytes())
                trace = (self.out / report["steps"][-1]["log"]).read_bytes()
                cache = json.loads(trace.splitlines()[-1])
                if flags:
                    self.assertIsNone(cache)
                else:
                    self.assertEqual(Path(cache).parent, self.out.resolve() / "collections")
                self.assertEqual(1, report["collections"]["sampled"])
                self.assertEqual(0, report["collections"]["rechecked"])
                self.assertEqual(0, report["collections"]["cached_reports"])

    def test_python_input_scopes_respect_critical_dependencies(self):
        for module in ["panel", "skills", "workflow", "select", "intake"]:
            self.put("tests/test_v5_"+module+".py", "")
        rows = {s.name: s.inputs for s in workflow.python_steps()}
        self.assertIn("tests/MingMo.Panel/", rows["python-panel"])
        self.assertNotIn("tests/", rows["python-panel"])
        self.assertIn("tools/v5_select.py", rows["python-intake"])
        self.assertIn(".agents/skills/", rows["python-skills"])

    def test_calendar_length_linked_panel_and_partial_checks(self):
        with contextlib.redirect_stdout(io.StringIO()) as stream:
            workflow.main(["extended", "--whole", "--seeds", "0", "1", "--only", "panel", "--plan"])
        self.assertIn("--days 731 --seeds 0 1 --whole", stream.getvalue())
        self.assertNotIn("WorldChecks", stream.getvalue())
        with self.assertRaises(SystemExit):
            workflow.main(["quick", "--whole", "--plan"])
        with self.assertRaises(SystemExit):
            workflow.main(["quick", "--only", "WorldChecks", "--plan"])
        self.assertEqual(workflow.main([*self.start, "--only", "clock"]), 0)
        self.assertFalse((self.out / "summary.json").exists())
        summary = json.loads(next(self.out.glob("subset-*.json")).read_bytes())
        self.assertEqual(summary["planned"], ["identity", "clock"])
        self.assertFalse(summary["complete_tier"])
        self.assertTrue(self.execute()["reused"])

    def test_keep_going_is_not_full_success(self):
        self.put("tools/core_identity.py", "raise SystemExit(2)")
        for attempt in range(2):
            # Identity is a prerequisite for any later activity.
            self.assertEqual(self.execute("--keep-going", success=False)["name"], "identity")
        self.put("tools/core_identity.py", "print('fixed')")
        self.clock.write_text("raise SystemExit(3)")
        self.put("tools/test.py", "print('extra')")
        steps = list(workflow.plan(type("Args", (), dict(tier="quick", core=False))))
        steps.append(workflow.Step("extra", [["python", "-B", "tools/test.py"]], ("tools/test.py",)))
        with patch.object(workflow, "plan", return_value=steps):
            self.assertEqual(self.execute("--keep-going", success=False)["name"], "extra")
            self.clock.write_text("print('fixed')")
            self.assertTrue(self.execute()["reused"])

    def test_no_base_no_audit_credit_no_source_output(self):
        with self.assertRaises(SystemExit):
            workflow.main(["legacy", "--out", str(self.out)])
        with self.assertRaises(SystemExit):
            workflow.main(["quick", "--out", str(self.root / "private")])
        self.assertFalse((self.root / "private").exists())

    def test_content_runtime_artifact_and_log_control_reuse(self):
        self.clock.write_text("from pathlib import Path\nPath('bin').mkdir()\nprint('hello')")
        fresh = self.execute()
        self.assertFalse(fresh["reused"])
        self.assertFalse((self.root / "bin").exists())
        self.put("src/MingMo.Core/obj/Ignored.cs", "unrelated")
        self.put("tools/other.py", "irrelevant")
        self.assertTrue(self.execute()["reused"])
        for field in ("log", "result"):
            (self.out / fresh[field]).write_text("forged")
            fresh = self.execute()
            self.assertFalse(fresh["reused"])
        self.assertFalse(self.execute("--no-cache")["reused"])
        self.put("src/MingMo.Core/Example.cs", "v2")
        self.assertFalse(self.execute()["reused"])
        self.runtime.return_value = {"sdk": "changed"}
        self.assertFalse(self.execute()["reused"])
        self.clock.write_text("print('new test')")
        self.assertFalse(self.execute()["reused"])

    def test_static_inventory_cannot_substitute_for_frozen_samples(self):
        base = self.root.parent / "frozen"
        (base / "src/MingMo.Core").mkdir(parents=True)
        (base / "src/MingMo.Core/Example.cs").write_text("v0")
        self.start = ["legacy", "--out", str(self.out), "--base", str(base)]
        self.put("tools/v5_audit.py", """import json, sys
from pathlib import Path
Path(sys.argv[-1]).write_text(json.dumps({"passed": True, "rows": ["located"]}))""")
        with patch.object(workflow, "plan", return_value=[next(workflow.legacy())]):
            self.assertFalse(self.execute(success=False)["reused"])

    def test_successful_prefix_survives_a_failed_check(self):
        self.clock.write_text("raise SystemExit(3)")
        self.execute(success=False)
        self.clock.write_text("print('fixed')")
        self.assertFalse(self.execute()["reused"])
        summary = json.loads((self.out / "summary.json").read_bytes())
        self.assertTrue(summary["steps"][0]["reused"])

    def test_forced_failure_does_not_leave_stale_success(self):
        switch = self.out / "fail"
        self.clock.write_text(f"from pathlib import Path\nraise SystemExit(int(Path({str(switch)!r}).exists()))")
        self.execute()
        switch.touch()
        self.execute("--no-cache", success=False)
        self.assertFalse(self.execute(success=False)["reused"])

    def test_data_files_and_command_scope_are_checked(self):
        self.clock.write_text("from pathlib import Path\nimport sys\nPath(sys.argv[1]).write_text('data')")
        step = workflow.Step("fixture", [["python", "-B", "tools/v5_clock_probe.py", "{out}/raw", "1"]],
                             ("tools/v5_clock_probe.py",), ("raw",))
        with patch.object(workflow, "plan", return_value=[step]):
            result = self.execute()
            self.assertTrue(self.execute()["reused"])
            (self.out / result["log"]).with_name("raw").write_text("different")
            self.assertFalse(self.execute()["reused"])
            step.commands[0][-1] = "2"
            self.assertFalse(self.execute()["reused"])

    def test_failure_and_source_drift_never_published(self):
        self.clock.write_text("raise SystemExit(3)")
        for _ in range(2):
            step = self.execute(success=False)
            self.assertFalse(step["reused"])
            self.assertEqual(step["exit_code"], 3)
        original = self.root / "src/MingMo.Core/Example.cs"
        self.clock.write_text(f"from pathlib import Path\nPath({str(original)!r}).write_text('changed')")
        self.execute(success=False)
        original.write_text("v1")
        self.assertFalse(self.execute(success=False)["reused"])
