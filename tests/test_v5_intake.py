"""Local, disposable git repositories. No live remotes or checkout edits."""
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest

from tools import v5_intake as intake


@unittest.skipUnless(shutil.which("git"), "needs Git")
class IntakeTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name) / "repo"
        self.root.mkdir()
        self.git("init", "-q")
        self.git("config", "user.name", "Local fixture")
        self.git("config", "user.email", "fixture@invalid")
        self.file = self.root / "space name.md"
        self.file.write_text("old\n")
        self.git("add", ".")
        self.git("commit", "-qm", "base")
        self.base = self.git("rev-parse", "HEAD").decode().strip()
        self.file.write_text("new\n")
        self.git("commit", "-qam", "new")
        self.new = self.git("rev-parse", "HEAD").decode().strip()
        self.file.write_text("last\n")
        self.patch = self.root.parent / "hooks.patch"
        self.patch.write_bytes(self.git("diff"))
        self.git("checkout", "-qf", self.base)

    def git(self, *args):
        return subprocess.check_output(["git", *args], cwd=self.root)

    def check(self, commit=None, patches=()):
        before = (self.git("status", "--porcelain"), self.git("write-tree"), self.file.read_bytes())
        rows = intake.inspect(self.root, commit, patches)
        self.assertEqual(before, (self.git("status", "--porcelain"), self.git("write-tree"),
                                  self.file.read_bytes()))
        return [(r["file"], r["status"]) for r in rows]

    def test_simulates_commit_then_patches_without_touching_checkout(self):
        self.assertEqual(self.check(self.new, [self.patch, self.patch]),
                         [(self.file.name, s) for s in ("ready", "ready", "present")])
        self.assertEqual(self.check(patches=[self.patch]), [(self.file.name, "conflict")])

    def test_already_applied_and_dirty(self):
        self.git("checkout", "-q", self.new)
        self.assertEqual(self.check(self.new), [(self.file.name, "present")])
        self.file.write_text("local\n")
        self.assertEqual(self.check(patches=[self.patch]), [(self.file.name, "dirty")])
        self.git("add", ".")
        self.assertEqual(self.check(patches=[self.patch]), [(self.file.name, "dirty")])

    def test_untracked_destination_and_independent_patch(self):
        fresh = self.root / "new.md"
        fresh.write_text("local\n")
        add = self.root.parent / "new.patch"
        add.write_bytes(b"diff --git a/new.md b/new.md\nnew file mode 100644\n"
                        b"--- /dev/null\n+++ b/new.md\n@@ -0,0 +1 @@\n+incoming\n")
        self.assertEqual(self.check(self.new, [add]), [(self.file.name, "ready"), ("new.md", "dirty")])
        self.assertEqual(fresh.read_text(), "local\n")

    def test_directory_escape_cannot_be_reported_ready(self):
        self.patch.write_bytes(self.patch.read_bytes().replace(b"space name.md", b"../bad.md"))
        with self.assertRaises((ValueError, subprocess.CalledProcessError)):
            self.check(patches=[self.patch])
        self.assertFalse((self.root.parent / "bad.md").exists())

    def test_rejects_empty_input_and_multi_parent_ambiguity(self):
        with self.assertRaises(ValueError):
            self.check()
        with self.assertRaises(ValueError):
            self.check(self.base)
