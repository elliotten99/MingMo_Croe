"""Focused CLI query tests. SQLite content fixtures only; no World or .NET run."""
from contextlib import closing
import hashlib
import importlib.util
import json
import os
from pathlib import Path
import sqlite3
import subprocess
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[2]
TOOL = ROOT / "tools/world_reference.py"
spec = importlib.util.spec_from_file_location("world_reference_query", TOOL)
reference = importlib.util.module_from_spec(spec)
spec.loader.exec_module(reference)


class QueryChecks(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.database = Path(self.temp.name) / "source index.sqlite"
        with closing(sqlite3.connect(self.database)) as db:
            db.executescript(reference.SCHEMA)
            db.execute("INSERT INTO release VALUES(1640,'fixture-opening','fixture-rules')")
            entries = [
                ("source/letter", "source", "江南，确县未知", "陈继儒尺牍", "primary", None, None),
                ("source/transport", "source", "仪真", "仪兑奏疏", "primary", 1629, 1629),
                ("source/later", "source", "本地", "后来材料", "secondary", 1644, 1645),
                ("binding/local/history", "regional_binding", "local", "地区绑定", "inferred", None, None),
                ("parameter/test", "model_parameter", "local", "合成数值", "model_parameter", None, None),
                ("source/gap", "source", "unknown", "缺证条目", "unverified", None, None),
            ]
            for identifier, kind, region, title, grade, first, last in entries:
                payload = {"Text": {"source_time_status": "unknown" if first is None else "dated"},
                           "Numbers": {} if first is None else {"source_year_first": first, "source_year_last": last}, "Refs": []}
                db.execute("INSERT INTO entry VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)", (
                    1640, identifier, kind, region, title, grade, "卷条定位", "qualitative", "原材料时窗",
                    first, last, "fixture", "", "fixture", json.dumps(payload, ensure_ascii=False)))
                db.execute("INSERT INTO keyword VALUES(?,?,?)", (1640, identifier, title))
            db.execute("INSERT INTO reference VALUES(1640,'binding/local/history','source/letter')")
            db.commit()
        self.before = hashlib.sha256(self.database.read_bytes()).hexdigest()

    def tearDown(self):
        self.assertEqual(self.before, hashlib.sha256(self.database.read_bytes()).hexdigest(), "Query changed SQLite bytes")
        self.temp.cleanup()

    def query(self, *flags, year=1640, env=None):
        result = subprocess.run([sys.executable, str(TOOL), "query", str(self.database),
                                 "--year", str(year), *flags], capture_output=True,
                                env=env)
        self.assertEqual(result.stderr, b"")
        return result.returncode, json.loads(result.stdout.decode("utf-8"))

    def test_invalid_grade_is_a_visible_structured_input_error(self):
        for invalid in ("not_a_grade", "", "Primary", "一级"):
            with self.subTest(grade=invalid):
                code, value = self.query("--grade", invalid, "--term", "陈继儒",
                    env={**os.environ, "PYTHONIOENCODING": "cp1252"})
                self.assertEqual(code, 2)
                self.assertEqual(value["error"], "invalid_evidence_grade")
                self.assertEqual(value["query_status"], "invalid_filter")
                self.assertEqual(value["allowed_grades"], list(reference.EVIDENCE_GRADES))
                self.assertIn(invalid, value["message"])

    def test_all_seven_grades_are_legal_even_without_instances(self):
        for grade in reference.EVIDENCE_GRADES:
            with self.subTest(grade=grade):
                code, value = self.query("--grade", grade, "--collection", "all")
                self.assertEqual(code, 0)
                self.assertEqual(value["query_status"], "matched" if value["entries"] else "no_match")
        code, empty = self.query("--grade", "runtime_derived", "--collection", "all")
        self.assertEqual(empty["entries"], [])

    def test_unloaded_opening_is_compatible_empty_with_explicit_status(self):
        code, value = self.query("--id", "source/letter", year=1700)
        self.assertEqual(code, 0)
        self.assertEqual(value["entries"], [])
        self.assertEqual(value["opening_year"], 1700)
        self.assertEqual(value["query_status"], "opening_version_not_loaded")
        self.assertEqual(value["loaded_opening_years"], [1640])

    def test_loaded_year_zero_matches_stays_valid_and_distinct(self):
        code, value = self.query("--id", "source/absent")
        self.assertEqual(code, 0)
        self.assertEqual(value["query_status"], "no_match")
        self.assertEqual(value["entries"], [])
        self.assertNotIn("error", value)

    def test_undated_source_stays_unknown_not_zero(self):
        code, value = self.query("--id", "source/letter")
        entry, = value["entries"]
        self.assertIsNone(entry["source_from"])
        self.assertIsNone(entry["source_to"])
        self.assertEqual(entry["payload"]["Numbers"], {})
        code, dated = self.query("--id", "source/letter", "--source-year", "1640")
        self.assertEqual((code, dated["query_status"], dated["entries"]), (0, "no_match", []))
        code, zero = self.query("--id", "source/letter", "--source-year", "0")
        self.assertEqual(zero["entries"], [])

    def test_source_window_is_not_clipped_to_opening_year(self):
        for identifier, year, bounds in (("source/transport", 1629, (1629, 1629)),
                                         ("source/later", 1645, (1644, 1645))):
            with self.subTest(identifier=identifier):
                code, value = self.query("--id", identifier, "--source-year", str(year))
                entry, = value["entries"]
                self.assertEqual(code, 0)
                self.assertEqual((entry["source_from"], entry["source_to"]), bounds)
        code, miss = self.query("--id", "source/later", "--source-year", "1640")
        self.assertEqual(miss["entries"], [])

    def test_nonhistorical_collections_keep_existing_meaning(self):
        for identifier in ("parameter/test", "source/gap"):
            code, materials = self.query("--id", identifier)
            self.assertEqual((code, materials["entries"]), (0, []))
        code, cfg = self.query("--id", "parameter/test", "--collection", "configuration")
        self.assertEqual([x["id"] for x in cfg["entries"]], ["parameter/test"])
        code, all_rows = self.query("--id", "source/gap", "--collection", "all")
        self.assertEqual([x["id"] for x in all_rows["entries"]], ["source/gap"])

    def test_legacy_fields_keywords_and_regional_links_remain(self):
        code, value = self.query("--term", "陈继儒", "--region", "local")
        self.assertEqual(code, 0)
        self.assertEqual({k:value[k] for k in ("view", "collection", "opening_year")},
                         {"view":"content_research", "collection":"materials", "opening_year":1640})
        entry, = value["entries"]
        self.assertEqual(entry["id"], "source/letter")
        self.assertEqual(entry["region"], "江南，确县未知")
        code, elsewhere = self.query("--id", "source/letter", "--region", "elsewhere")
        self.assertEqual(elsewhere["entries"], [])


if __name__ == "__main__":
    unittest.main()
