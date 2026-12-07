import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch

from mingmo_core.regional_demo import save_world
from mingmo_core.world import World


class TestRegionalEntry(unittest.TestCase):
    def test_interrupted_save_keeps_last_complete_world(self):
        world = World.regional_world()
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "world.json"
            world.advance_to(51)
            save_world(path, world)
            saved = path.read_bytes()
            world.advance_to(57)

            def fail_mid_write(value, output, **options):
                output.write("{")
                raise OSError("simulated full disk")

            with patch("mingmo_core.regional_demo.json.dump", side_effect=fail_mid_write):
                with self.assertRaises(OSError):
                    save_world(path, world)
            self.assertEqual(path.read_bytes(), saved)
            self.assertEqual(list(path.parent.iterdir()), [path])
            restored = World.from_snapshot(json.loads(saved))
            restored.advance_to(57)
            self.assertEqual(restored.snapshot(), world.snapshot())

    def test_default_entry_runs_the_world_and_can_resume(self):
        command = [sys.executable, "-B", "-m", "mingmo_core"]
        with tempfile.TemporaryDirectory() as folder:
            path = str(Path(folder) / "checkpoint.json")
            def run(*args):
                output = subprocess.check_output(command + list(args),
                                                 env={**os.environ, "PYTHONIOENCODING": "cp1252"})
                return json.loads(output.decode("utf-8"))

            macro = run("--edition", "3", "--day", "0")
            self.assertEqual(macro["edition"], 3)
            self.assertIn("suzhou", macro["regions"])
            self.assertFalse(macro["historical_pressure"])
            opening = run("--edition", "2", "--day", "0")
            self.assertEqual(len(opening["regions"]), 7)
            self.assertIn("justice", opening["domains"])
            xian_grain = run("--edition", "2", "--day", "0", "--sources-for", "region/xian/grain")["records"]
            self.assertEqual(len(xian_grain), 1)
            self.assertEqual((xian_grain[0]["classification"], xian_grain[0]["geography"]),
                             ("synthetic", ["xian"]))
            self.assertEqual(xian_grain[0]["value"], opening["regions"]["xian"]["grain_on_hand"])
            missing = run("--edition", "2", "--day", "0", "--sources-for", "historical/xian.historical_tax_rate")["records"][0]
            self.assertIsNone(missing["value"])
            self.assertEqual(missing["classification"], "unverified")
            run("--day", "55", "--save", path)
            self.assertEqual(run("--load", path, "--day", "90"), run("--day", "90"))
            self.assertEqual(run("--legacy-shipping")["stocks"], {"west": 7, "east": 5})
