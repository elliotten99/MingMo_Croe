import csv
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest


TASK = dict(id="V6-001", phase="0", start="2026-01-20", end="2026-02-05",
            owner="INT", reviewer="QA", depends="", status="todo",
            title="复跑, 核对", acceptance="摘要相同", evidence="")


class BoardTests(unittest.TestCase):
    def test_repository_board_is_current(self):
        script = Path(__file__).resolve().parents[1] / "tools/v6_board.py"
        subprocess.run([sys.executable, "-B", str(script), "--check"], check=True)

    def test_schedule_reaches_global_review(self):
        source = Path(__file__).resolve().parents[1] / "docs/v6/tasks.csv"
        with source.open(encoding="utf-8", newline="") as stream:
            tasks = {r["id"]: r for r in csv.DictReader(stream)}
        pending = ["V6-607"]
        seen = set()
        while pending:
            current = pending.pop()
            if current in seen:
                continue
            seen.add(current)
            for dep in tasks[current]["depends"].split():
                self.assertLessEqual(tasks[dep]["end"], tasks[current]["start"], (dep, current))
                pending.append(dep)
        self.assertEqual(seen, tasks.keys(), "Missing dependencies for global review")

    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        root = Path(temp.name)
        self.script = root / "tools/v6_board.py"
        self.script.parent.mkdir()
        shutil.copyfile(Path(__file__).resolve().parents[1] / "tools/v6_board.py", self.script)
        self.source = root / "docs/v6/tasks.csv"
        self.source.parent.mkdir(parents=True)
        self.board = self.source.with_name("BOARD.md")

    def save(self, *tasks):
        with self.source.open("w", encoding="utf-8", newline="") as stream:
            writer = csv.DictWriter(stream, fieldnames=TASK)
            writer.writeheader()
            writer.writerows(tasks)

    def run_board(self, *args, success=True):
        result = subprocess.run([sys.executable, "-B", self.script, *args],
                                capture_output=True, encoding="utf-8",
                                env={**os.environ, "PYTHONIOENCODING": "utf-8"})
        self.assertEqual(result.returncode, 0 if success else 1, result.stderr)
        self.assertNotIn("Traceback", result.stderr)
        return result.stderr

    def test_sync_and_ready_list(self):
        done = dict(TASK, status="done", evidence="验收记录 A")
        ready = dict(TASK, id="V6-002", depends="V6-001", phase="1")
        waiting = dict(ready, id="V6-003", depends="V6-001 V6-002", end="2026-04-01")
        blocked = dict(ready, id="V6-004", status="blocked", evidence="缺少输入")
        self.save(waiting, blocked, ready, done)
        self.run_board(success=False)
        self.assertFalse(self.board.exists())
        self.run_board("--write")
        self.run_board("--check")
        board = self.board.read_text(encoding="utf-8")
        for fragment in ("[x] V6-001", "[ ] V6-003", "复跑, 核对", "摘要相同",
                         "验收记录 A", "缺少输入", "待办 2", "已完成 1", "README.md", "DESIGN.md"):
            self.assertIn(fragment, board)
        self.assertIn("| 1 | 2026-01-20 | 2026-04-01 | 0 / 3 | 1 |", board)
        available = board.split("## 可领取任务")[1].split("## ")[0]
        self.assertIn("V6-002", available)
        for task in (waiting, blocked, done):
            self.assertNotIn(task["id"], available)
        self.save(done, ready, blocked, waiting)
        self.run_board()
        self.save(done)
        self.assertIn("--write", self.run_board("--check", success=False))
        self.assertEqual(self.board.read_text(encoding="utf-8"), board)
        self.run_board("--write")
        self.run_board()
        self.assertIn("暂无可领取任务", self.board.read_text(encoding="utf-8"))

    def test_invalid_tasks_preserve_existing_board(self):
        self.board.write_text("原有排期", encoding="utf-8")
        invalid = [dict(id="V6-01"), dict(phase="7"), dict(phase="-1"),
                   dict(reviewer=" int "), dict(owner=" "), dict(acceptance=""),
                   dict(end="2026-01-19"), dict(start="20260101"), dict(end="2026-02-29"),
                   dict(status="unknown"), dict(status="blocked"), dict(status="done"),
                   dict(status="review", evidence=" "), dict(depends="V6-999"),
                   dict(depends="V6-001")]
        for change in invalid:
            with self.subTest(change=change):
                self.save(dict(TASK, **change))
                self.run_board("--write", success=False)
                self.assertEqual(self.board.read_text(encoding="utf-8"), "原有排期")

    def test_dependencies(self):
        second = dict(TASK, id="V6-002", depends="V6-001")
        self.save(TASK, TASK)
        self.run_board("--write", success=False)
        self.save(dict(TASK, depends="V6-002"), second)
        self.assertIn("循环", self.run_board("--write", success=False))
        for status in ("doing", "review", "done"):
            with self.subTest(status=status):
                active = dict(second, status=status, evidence="记录")
                self.save(TASK, active)
                self.assertIn("V6-001", self.run_board("--write", success=False))
                self.save(dict(TASK, status="done", evidence="已签"), active)
                self.run_board("--write")

    def test_invalid_csv(self):
        self.save()
        header = self.source.read_text(encoding="utf-8")
        row = ",".join(TASK.values()).replace("复跑, 核对", "复跑")
        for content in ("", "id,title\n", header, header + row + ",extra", header + row[:-1]):
            with self.subTest(content=content):
                self.source.write_text(content, encoding="utf-8")
                self.run_board("--write", success=False)
