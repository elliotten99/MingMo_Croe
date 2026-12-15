"""Offline checks of disposable workflow evidence."""
import contextlib
import io
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

from tools import v5_receipts as receipts
from tools import v5_workflow as workflow


class ReceiptTests(unittest.TestCase):
    def setUp(self):
        root = Path(self.enterContext(tempfile.TemporaryDirectory()))
        self.out = root / "out"
        self.summary = self.out / "summary.json"
        source = root / "src"
        (source / "tools").mkdir(parents=True)
        self.identity = source / "tools/core_identity.py"
        self.identity.write_text("print('ok')")
        (source / "tools/v5_clock_probe.py").write_text("print('clock')")
        self.enterContext(patch.object(workflow, "ROOT", source))
        self.enterContext(patch.object(workflow, "runtime", return_value={"sdk": "8"}))
        self.enterContext(contextlib.redirect_stdout(io.StringIO()))
        self.enterContext(contextlib.redirect_stderr(io.StringIO()))

    def generate(self, *extra, code=0):
        self.assertEqual(workflow.main(["quick", "--out", str(self.out), *extra]), code)
        path = self.summary if not extra else next(self.out.glob("subset-*.json"))
        return json.loads(path.read_bytes())

    def test_prior_time_and_history_ignore_summary_counters(self):
        self.generate()
        data = self.generate()
        data["metrics"] = {"executed": 9999}
        archive = self.out / "history/old.json"
        archive.parent.mkdir(exist_ok=True)
        workflow.write(archive, data)
        with contextlib.redirect_stdout(io.StringIO()) as output:
            self.assertEqual(receipts.main([str(archive), "--json"]), 0)
        answer = json.loads(output.getvalue())
        self.assertEqual(answer["status"], "passed")
        self.assertEqual(answer["metrics"]["executed"], 0)
        self.assertEqual(answer["metrics"]["reused"], 2)
        self.assertEqual(answer["metrics"]["prior_seconds"], round(sum(r["seconds"] for r in data["steps"]), 3))

    def test_subset_and_missing_steps(self):
        data = self.generate("--only", "identity")
        path = next(self.out.glob("subset-*.json"))
        self.assertEqual(receipts.verify(path)["status"], "partial")
        data.update(complete_tier=True, planned=["identity", "clock"])
        workflow.write(self.summary, data)
        self.assertEqual(receipts.verify(self.summary)["metrics"]["skipped"], 1)
        self.assertEqual(receipts.main([str(self.summary)]), 1)
        data["steps"] = []
        workflow.write(self.summary, data)
        self.assertEqual(receipts.verify(self.summary)["status"], "not_run")

    def test_first_failure_remains_even_when_pass_claimed(self):
        self.identity.write_text("raise SystemExit(5)")
        data = self.generate(code=1)
        data["passed"] = True
        workflow.write(self.summary, data)
        result = receipts.verify(self.summary)
        self.assertEqual(result["first_error"]["category"], "command")
        self.assertIn("--only identity", result["rerun"])
        self.assertEqual(result["metrics"]["skipped"], 1)
        self.assertEqual(result["status"], "failed")

    def test_result_and_log_damage(self):
        data = self.generate()
        row = data["steps"][0]
        (self.out / row["log"]).write_text("changed")
        self.assertEqual(receipts.verify(self.summary)["first_error"]["category"], "log")
        (self.out / row["result"]).write_text("{}")
        self.assertEqual(receipts.verify(self.summary)["first_error"]["category"], "result")

    def test_path_escape_and_symlink(self):
        data = self.generate()
        row = data["steps"][0]
        log = self.out / row["log"]
        elsewhere = log.rename(self.out / "other")
        try:
            log.symlink_to(elsewhere)
        except OSError:
            self.skipTest("symlinks unavailable")
        self.assertEqual(receipts.verify(self.summary)["status"], "failed")
        row["result"] = "../other"
        workflow.write(self.summary, data)
        self.assertEqual(receipts.verify(self.summary)["first_error"]["category"], "path")

    def test_missing_required_output_even_if_hash_list_agrees(self):
        self.generate()
        original = workflow.plan

        def with_output(args):
            steps = list(original(args))
            steps[-1].required = ("raw.json",)
            return steps

        with patch.object(workflow, "plan", with_output):
            self.assertEqual(receipts.verify(self.summary)["first_error"]["category"], "output")

    def test_failed_final_validation_and_malformed_summary(self):
        data = self.generate()
        data.update(passed=False, error="source changed")
        workflow.write(self.summary, data)
        self.assertEqual(receipts.verify(self.summary)["first_error"]["category"], "workflow")
        self.summary.write_text("{")
        self.assertEqual(receipts.main([str(self.summary)]), 1)

    def test_archived_plan_does_not_require_todays_test_projects(self):
        data = self.generate()
        data.update(tier="v5", complete_tier=True)
        data["planned"].extend(["python-retired", "RetiredChecks"])
        for name in data["planned"][2:]:
            step = workflow.Step(name, [["python", "-B", "-c", "print('ok')"]])
            folder = self.out / "runs" / workflow.key(name)[:32]
            row = workflow.execute(step, self.out, None, folder, workflow.key(name))
            rel = folder.relative_to(self.out).as_posix()
            data["steps"].append(dict(**row, reused=False, result=rel + "/result.json",
                                      result_sha256=workflow.digest(folder / "result.json"), log=rel + "/run.log"))
        workflow.write(self.summary, data)
        self.assertEqual(receipts.verify(self.summary)["status"], "passed")
