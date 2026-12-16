from pathlib import Path
import json
import tempfile
import unittest

from tools import v5_skills as skills


class DiscoveryTests(unittest.TestCase):
    def test_checkout_has_small_loadable_skills(self):
        catalog = skills.catalog()
        inventory = json.loads((skills.ROOT / "policy/agent_documents.json").read_text(encoding="utf-8"))
        self.assertTrue(catalog)
        for name, entry in catalog.items():
            self.assertEqual("workflow", inventory[entry["path"]][0])
            self.assertLessEqual(len((skills.ROOT / entry["path"]).read_text(encoding="utf-8")), 680)
        self.assertIn("tools/v5_skills.py", (skills.ROOT / "AGENTS.md").read_text(encoding="utf-8"))

    def test_choose_only_the_relevant_recipe(self):
        for task, match in [
            ("重复开发流程怎样节省消耗", "mingmo-route-work"),
            ("查找设计文档并摘录原文行号", "mingmo-route-work"),
            ("多份条文冲突，该交给谁读", "mingmo-route-work"),
            ("agent 交来的提交和共享补丁有冲突", "mingmo-integrate"),
            ("改完后跑受影响测试，旧回执能复用吗", "mingmo-check-change"),
            ("tools/v5_receipts.py", "mingmo-check-change"),
            ("只有一个县改善，想做全域对照", "mingmo-world-evidence"),
            ("src/MingMo.Core/World.Clock.cs", "mingmo-world-evidence"),
            ("从存档恢复后跨日账不一致", "mingmo-world-evidence"),
            ("多agent并行分工和档位", "mingmo-route-work"),
        ]:
            with self.subTest(task=task):
                self.assertEqual(match, skills.choose(task)[0])
        self.assertEqual([], skills.choose("打印欢迎语"))

    def test_malformed_recipe_and_path_escape_fail(self):
        with tempfile.TemporaryDirectory() as tmp:
            file = Path(tmp) / "mingmo-local" / "SKILL.md"
            file.parent.mkdir()
            file.write_text("---\nname: other\ndescription: Use when testing\n---\n", encoding="utf-8")
            with self.assertRaises(ValueError):
                skills.read(file)
            file.write_text("---\nname: mingmo-local\ndescription: Run tools\n---\ntext", encoding="utf-8")
            with self.assertRaises(ValueError):
                skills.read(file)
        with self.assertRaisesRegex(ValueError, "unknown"):
            skills.show("../AGENTS.md")

    def test_embedded_utility_references_exist(self):
        import re
        for name in skills.catalog():
            content = skills.show(name)
            self.assertIn("# ", content)
            for tool in re.findall(r"tools/[a-z0-9_]+\.py", content):
                self.assertTrue((skills.ROOT / tool).is_file(), tool)
