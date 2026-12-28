from pathlib import Path
import subprocess
import sys
import unittest

SCRIPT = Path(__file__).resolve().parents[1] / "tools" / "core_check.py"

class CoreCheckTests(unittest.TestCase):
    def plan(self, tier):
        return subprocess.run([sys.executable, str(SCRIPT), tier, "--plan"], capture_output=True, text=True)
    def test_smoke_does_not_run_full_replay(self):
        r = self.plan("smoke")
        self.assertEqual(r.returncode, 0, r.stderr)
        self.assertIn("tools/core_identity.py", r.stdout)
        self.assertIn("dotnet build -c Release src/MingMo.Cli", r.stdout)
        self.assertNotIn("verify_cli.py", r.stdout)
    def test_core_has_every_current_workflow_command(self):
        r = self.plan("core")
        self.assertEqual(r.returncode, 0, r.stderr)
        for key in ("tests/MingMo.Tests", "tools/check_opening_migration.py",
                    "verify_cli.py", "verify_reference.py", "test_world_reference_query.py",
                    "tools/agent_policy.py lint", "unittest discover", "dotnet run --no-build"):
            self.assertIn(key, r.stdout, key)
    def test_core_runs_full_nutrition_and_carrier_choice_checks(self):
        commands = self.plan("core").stdout.splitlines()
        for project in ("NutritionChecks", "CarrierChoiceChecks"):
            command = f"dotnet run -c Release --project tests/MingMo.{project}"
            self.assertEqual(commands.count(command), 1, project)

    def test_authority_checks_share_the_offline_tier(self):
        commands = self.plan("core").stdout.splitlines()
        for suite in ("Commitment", "DispatchAuthority", "WageAuthority"):
            self.assertEqual(commands.count("dotnet run -c Release --project tests/MingMo." + suite + "Checks"), 1)
        self.assertEqual(sum("tools/v6_commitments.py --check" in c for c in commands), 1)

    def test_invalid_tier_does_not_fall_back_to_pass(self):
        self.assertNotEqual(self.plan("unknown").returncode, 0)
