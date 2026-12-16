"""Find a short project Skill by task, path or exact name. No model or network."""
from __future__ import annotations

import argparse
from pathlib import Path
import re

ROOT = Path(__file__).resolve().parents[1]
LIBRARY = ROOT / ".agents" / "skills"
# Aliases cover common wording absent from the short discovery descriptions.
ALIASES = {
    "mingmo-route-work": "档位 分工 并行开发 多agent 重复 频繁 成本 消耗 节省 省钱 沉淀 模型 skill scale 路由 "
                         "文档 查找 摘录 阅读 原文 条文冲突 读资料",
    "mingmo-integrate": "接线 合入 预检 合并 共享 补丁 冲突 并行提交 cherry-pick .patch v5_intake",
    "mingmo-check-change": "选测 受影响 改动 测试 旧回执 回执 复用 缓存 原样本 原始样本 复审 重跑 失败项 "
                           "v5_workflow v5_receipts v5_select v5_panel --since subset",
    "mingmo-world-evidence": "因果 时序 时间 连续 读档 存档 跨日 到达 送达 履约 改善 对照 全域 核账 "
                             "一致性 证据 world.clock timelinechecks 史料",
}


def read(file):
    if file.is_symlink() or file.parent.is_symlink():
        raise ValueError(f"unexpected skill link: {file}")
    text = file.read_text(encoding="utf-8")
    match = re.fullmatch(
        r"---\nname: (mingmo-[a-z0-9]+(?:-[a-z0-9]+)*)\ndescription: (Use when [^\n]+)\n---\n(.+)",
        text, re.S)
    if not match or match[1] != file.parent.name or len(match[1]) > 64 or len(match[2]) > 1024:
        raise ValueError(f"invalid project skill: {file}")
    return match[1], match[2], match[3].strip()


def catalog():
    result = {}
    for file in sorted(LIBRARY.glob("mingmo-*/SKILL.md")):
        name, description, _ = read(file)
        result[name] = dict(description=description, path=file.relative_to(ROOT).as_posix())
    return result


def choose(task):
    query = task.lower().strip()
    if not query:
        return []
    scores = {}
    for name, item in catalog().items():
        if query == name:
            return [name]
        keys = set(ALIASES.get(name, "").split())
        score = sum(len(k) for k in keys if k in query)
        if query in item["description"].lower():
            score += len(query)
        if score:
            scores[name] = score
    return sorted(scores, key=lambda key: (-scores[key], key))


def show(name):
    if name not in catalog():
        raise ValueError(f"unknown skill: {name}")
    return read(LIBRARY / name / "SKILL.md")[2]


def main(argv=None):
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("task", nargs="*")
    p.add_argument("--list", action="store_true")
    args = p.parse_args(argv)
    if args.list or not args.task:
        for name, item in catalog().items():
            print(name, item["description"])
        return 0
    names = choose(" ".join(args.task))
    if not names:
        print("未匹配到项目技能，可用 --list 查看。")
        return 1
    print(catalog()[names[0]]["path"])
    print(show(names[0]))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
