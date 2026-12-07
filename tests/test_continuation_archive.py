import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
from zipfile import ZipFile


class ContinuationArchiveTests(unittest.TestCase):
    def test_shipped_program_resumes_its_checkpoint_as_the_same_world(self):
        with tempfile.TemporaryDirectory() as folder:
            dest = Path(folder)
            archive = dest / "release.zip"
            subprocess.run([sys.executable, "-B", "-m", "tools.package_world", str(archive)], check=True)
            with ZipFile(archive) as package:
                self.assertIsNone(package.testzip())
                package.extract("MingMo-World.pyz", dest)
                package.extract("day33-seed1.json", dest)
            args = [sys.executable, "-B", str(dest / "MingMo-World.pyz")]
            states = []
            results = []
            for name, start in (("fresh", ["--seed", "1"]), ("resumed", ["--load", str(dest / "day33-seed1.json")])):
                save = dest / (name + ".json")
                results.append(subprocess.check_output([*args, *start, "--day", "90", "--save", str(save)], cwd=dest))
                states.append(json.loads(save.read_bytes()))
            self.assertEqual(results[0], results[1])
            self.assertEqual(states[0]["schema"], 5)
            self.assertEqual(states[0], states[1])
