"""Black-box checks for the agent contract, including intentionally invalid inputs."""
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[1]
TOOL = ROOT / "tools/agent_policy.py"
BASE = "367b96e32876507bbd04e015a6b8fa03a2dca85a"

def task(**overrides):
    card = dict(issue=9, task="AUDIT-01", base=BASE, owner="agent-a", role="QA",
                host="isolated checkout", paths=["docs/"], depends_on=[],
                acceptance=["python -B tools/agent_policy.py lint"],
                integrator="owner-b", tier=0, reason="deterministic check",
                planned=[], fallbacks=[], paid_api=False)
    return card | overrides


class AgentPolicyTests(unittest.TestCase):
    def cli(self, *args):
        return subprocess.run([sys.executable, "-B", str(TOOL), *args],
                              cwd=ROOT, capture_output=True, encoding="utf-8")

    def card(self, value, *args):
        with tempfile.TemporaryDirectory() as tmp:
            p = Path(tmp) / "card.json"
            p.write_text(json.dumps(value), encoding="utf-8")
            return self.cli("check-task", str(p), *args)

    def test_lint_and_catalog_cover_active_and_historical_surfaces(self):
        lint = self.cli("lint")
        self.assertEqual(lint.returncode, 0, lint.stderr)
        r = self.cli("catalog", "--json")
        self.assertEqual(r.returncode, 0, r.stderr)
        items = {row["path"]: row["kind"] for row in json.loads(r.stdout)}
        self.assertEqual(items["AGENTS.md"], "bootstrap")
        self.assertEqual(items["docs/GATE_ONE_EXECUTION.md"], "mixed")
        self.assertEqual(items["docs/WORLD_CONTRACT.md"], "historical")
        self.assertIn(".github/pull_request_template.md", items)

    def test_local_no_model_card_valid_and_cannot_hide_model_or_expense(self):
        self.assertEqual(self.card(task()).returncode, 0)
        for invalid in (task(planned=["provider/model@low"]),
                        task(paid_api=True), task(tier=True),
                        task(base="abcd"), task(depends_on=[9]), task(paths=[])):
            with self.subTest(invalid=invalid):
                r = self.card(invalid)
                self.assertEqual(r.returncode, 1, r)
                self.assertIn("ERROR:", r.stderr)

    def test_model_card_requires_explicit_distinct_backup_and_switch_condition(self):
        route = dict(model="provider/model", effort="low", provider="provider")
        no_fallback = task(tier=2, planned=[route])
        self.assertEqual(self.card(no_fallback).returncode, 1)
        self.assertEqual(self.card(no_fallback | {"fallbacks": [
            route | {"condition": "approved capacity unavailable"}]}).returncode, 1)
        valid = no_fallback | {"fallbacks": [
            {"model": "alternative/model", "effort": "low", "provider": "alternative",
             "condition": "approved capacity unavailable; check budget first"}]}
        self.assertEqual(self.card(valid).returncode, 0)

    def test_permissions_and_scope_are_fail_closed_for_diff(self):
        for p in ("../secrets", "C:/repo", "src/../docs", "**", ".", "docs//x"):
            self.assertEqual(self.card(task(paths=[p])).returncode, 1, p)
        blocked = self.card(task(paths=["src/MingMo.Core/World.cs"]))
        self.assertEqual(blocked.returncode, 1)
        self.assertIn("CORE", blocked.stderr)
        self.assertEqual(self.card(task(role="CORE", paths=["src/MingMo.Core/World.cs"])).returncode, 0)

    def test_diff_checks_untracked_and_committed_paths_against_exact_scope(self):
        with tempfile.TemporaryDirectory() as tmp:
            project = Path(tmp)
            def git(*args):
                return subprocess.check_output(["git", "-C", str(project), *args], encoding="utf-8")
            git("init", "-q")
            git("config", "user.name", "Policy fixture")
            git("config", "user.email", "policy@example.invalid")
            (project / "notes").mkdir()
            (project / "notes/a.md").write_text("before", encoding="utf-8")
            git("add", ".")
            git("commit", "-qm", "baseline")
            base = git("rev-parse", "HEAD").strip()
            (project / "notes/a.md").write_text("after", encoding="utf-8")
            card = project.parent / (project.name + ".json")
            try:
                card.write_text(json.dumps(task(base=base, paths=["notes/"])), encoding="utf-8")
                self.assertEqual(self.cli("--root", str(project), "check-task", str(card), "--check-diff").returncode, 0)
                (project / "not-notes").write_text("outside scope", encoding="utf-8")
                for committed in (False, True):
                    if committed:
                        git("add", ".")
                        git("commit", "-qm", "out of scope")
                    r = self.cli("--root", str(project), "check-task", str(card), "--check-diff")
                    self.assertIn("not-notes: changed outside", r.stderr)
                    self.assertEqual(r.returncode, 1)
            finally:
                card.unlink(missing_ok=True)

    def test_new_common_guidance_formats_are_not_silently_unclassified(self):
        with tempfile.TemporaryDirectory() as tmp:
            project = Path(tmp)
            subprocess.run(["git", "-C", str(project), "init", "-q"], check=True)
            (project / "policy").mkdir()
            (project / "policy/agent_documents.json").write_text("{}", encoding="utf-8")
            for rel in (".cursorrules", ".windsurfrules", ".clinerules", "AGENT.md",
                        ".github/instructions/sample.txt", "rules/sample.txt", "RULES.txt"):
                p = project / rel
                p.parent.mkdir(parents=True, exist_ok=True)
                p.write_text("unclassified", encoding="utf-8")
            subprocess.run(["git", "-C", str(project), "add", "."], check=True)
            result = self.cli("--root", str(project), "catalog", "--json")
            self.assertEqual(result.returncode, 1)
            for rel in (".cursorrules", ".windsurfrules", ".clinerules", "AGENT.md",
                        ".github/instructions/sample.txt", "rules/sample.txt", "RULES.txt"):
                self.assertIn(rel, result.stderr)

    def test_lint_rejects_broken_link_wrong_tfm_and_missing_migration_fixture(self):
        with tempfile.TemporaryDirectory() as tmp:
            project = Path(tmp)
            inventory = {"AGENTS.md": ["bootstrap","entry"]}
            files = {
                "policy/agent_documents.json": json.dumps(inventory),
                ".github/workflows/core.yml": "name: test",
                "AGENTS.md": "[source](mingmo_core/world.py)",
                "mingmo_core/world.py": "# fixture",
                "tools/check_opening_migration.py": "# fixture",
                "tests/MingMo.Tests/fixtures/pr7-day33.json": "{}",
                "src/MingMo.Core/link.xml": (ROOT / "src/MingMo.Core/link.xml").read_text(),
                **{file.relative_to(ROOT).as_posix(): file.read_text(encoding="utf-8")
                   for name in ("MingMo.Core", "MingMo.People.Agency")
                   for suffix in (".asmdef", ".csproj")
                   for file in [ROOT / "src" / name / (name + suffix)]},
                "src/MingMo.Cli/MingMo.Cli.csproj": (
                    "<Project><TargetFramework>net8.0</TargetFramework>"
                    '<ProjectReference Include="../MingMo.Core/MingMo.Core.csproj" /></Project>'),
            }
            for rel, body in files.items():
                dest = project / rel
                dest.parent.mkdir(parents=True, exist_ok=True)
                dest.write_text(body, encoding="utf-8")
            subprocess.run(["git", "-C", str(project), "init", "-q"], check=True)
            subprocess.run(["git", "-C", str(project), "add", "."], check=True)
            self.assertEqual(self.cli("--root", str(project), "lint").returncode, 0)
            core = "src/MingMo.Core/MingMo.Core.csproj"
            agency = "src/MingMo.People.Agency/MingMo.People.Agency.csproj"
            def extra(rel, item):
                return files[rel].replace("</Project>", "<ItemGroup>" + item + "</ItemGroup></Project>")
            for rel in (core, agency):
                for item in ('<PackageReference Include="external" />', '<Reference Include="dll" />',
                             '<FrameworkReference Include="other" />', '<ProjectReference Include="../MingMo.Core/MingMo.Core.csproj" />',
                             '<ProjectReference Include="../MingMo.People.Agency/MingMo.People.Agency.csproj" />'):
                    target = project / rel
                    target.write_text(extra(rel, item), encoding="utf-8")
                    self.assertNotEqual(self.cli("--root", str(project), "lint").returncode, 0, item)
                    target.write_text(files[rel], encoding="utf-8")
            for rel, changed, diagnostic in (
                ("src/MingMo.Core/link.xml", "<linker />", "Unity linker"),
                (core.replace("csproj","asmdef"), files[core.replace("csproj","asmdef")].replace(
                    "{", '{"includePlatforms":["Editor"],'), "Unity assembly"),
                (core, files[core].replace("../MingMo.People.Agency/", "../Other/"), "dependency"),
                (agency, files[agency].replace("8.0", "9.0"), "language version"),
                (agency, files[agency].replace("netstandard2.1", "net8.0"), "TFM"),
                (agency.replace("csproj", "asmdef"), files[agency.replace("csproj", "asmdef")].replace(
                    '[]', '["MingMo.Core"]'), "Unity assembly"),
                ("AGENTS.md", "[missing](missing.md)", "missing local link target"),
                ("src/MingMo.Core/MingMo.Core.csproj",
                 "<Project><TargetFramework>net8.0</TargetFramework></Project>", "Core TFM"),
                ("src/MingMo.Core/MingMo.Core.asmdef", '{"references":["UnityEngine"]}', "Unity assembly"),
                ("tests/MingMo.Tests/fixtures/pr7-day33.json", None, "migration artifact missing"),
            ):
                p = project / rel
                if changed is None:
                    p.unlink()
                else:
                    p.write_text(changed, encoding="utf-8")
                result = self.cli("--root", str(project), "lint")
                self.assertEqual(result.returncode, 1)
                self.assertIn(diagnostic, result.stderr)
                p.write_text(files[rel], encoding="utf-8")

    def test_receipt_cannot_replace_unknown_results_with_a_passing_claim(self):
        for invalid in (
            {"commit": BASE, "checks": [{"command":"smoke","status":"passed","exit_code":None,"evidence":"unknown"}],
             "actual_model":{"status":"unverified","model":"provider/model"}},
            {"commit": BASE, "checks": [{"command":"smoke","status":"not_run","exit_code":0,"evidence":"log"}],
             "actual_model":{"status":"no_model"}},
        ):
            with tempfile.TemporaryDirectory() as tmp:
                p = Path(tmp) / "receipt.json"
                p.write_text(json.dumps(invalid), encoding="utf-8")
                r = self.cli("check-receipt", str(p))
                self.assertEqual(r.returncode, 1, r)

    def test_receipt_can_report_failed_and_unrun_without_faking_model(self):
        receipt = {"commit":BASE,"checks":[
            {"command":"smoke","status":"failed","exit_code":1,"evidence":"CI run #1"},
            {"command":"unity","status":"not_run","exit_code":None,"evidence":None}],
            "actual_model":{"status":"unverified"}}
        with tempfile.TemporaryDirectory() as tmp:
            p = Path(tmp) / "receipt.json"
            p.write_text(json.dumps(receipt), encoding="utf-8")
            self.assertEqual(self.cli("check-receipt", str(p)).returncode, 0)


if __name__ == "__main__":
    unittest.main()
