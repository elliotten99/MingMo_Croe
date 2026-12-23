"""校验 V6 任务表，生成排期与可领取任务。"""

import argparse
from collections import Counter
import csv
from datetime import date
from graphlib import CycleError, TopologicalSorter
from itertools import groupby
from operator import itemgetter
from pathlib import Path
import re
import sys


DOCS = Path(__file__).resolve().parents[1] / "docs/v6"
FIELDS = "id phase start end owner reviewer depends status title acceptance evidence".split()
STATUS = {"todo": "待办", "doing": "进行中", "review": "待复核", "blocked": "受阻", "done": "已完成"}


def validate(task):
    for key in FIELDS:
        if not task[key] and key not in ("depends", "evidence"):
            raise ValueError(f"{key} 不能为空")
    if not re.fullmatch(r"V6-[0-9]{3}", task["id"]):
        raise ValueError("任务编号格式应为 V6-001")
    if not re.fullmatch("[0-6]", task["phase"]):
        raise ValueError("阶段应为 0 至 6")
    if task["owner"].casefold() == task["reviewer"].casefold():
        raise ValueError("负责人不能自审")
    for key in ("start", "end"):
        value = task[key]
        if date.fromisoformat(value).isoformat() != value:
            raise ValueError(f"{key} 应为 YYYY-MM-DD")
    if task["start"] > task["end"]:
        raise ValueError("开始日期晚于结束日期")
    status = task["status"]
    if status not in STATUS:
        raise ValueError(f"未知状态 {status}")
    if status in ("review", "done") and not task["evidence"]:
        raise ValueError("复核和完成任务须填写证据")
    if status == "blocked" and not task["evidence"]:
        raise ValueError("受阻任务须在 evidence 中写明原因")


def load_tasks(source):
    tasks = {}
    with source.open(encoding="utf-8-sig", newline="") as stream:
        reader = csv.DictReader(stream, strict=True)
        if reader.fieldnames != FIELDS:
            raise ValueError("表头应为 " + ",".join(FIELDS))
        for row in reader:
            if None in row or None in row.values():
                raise ValueError(f"第 {reader.line_num} 行列数不符")
            task = {key: " ".join(value.strip().splitlines()) for key, value in row.items()}
            key = task["id"]
            try:
                validate(task)
            except ValueError as error:
                raise ValueError(f"第 {reader.line_num} 行 {key} {error}") from error
            if key in tasks:
                raise ValueError(f"任务编号重复 {key}")
            tasks[key] = task
    if not tasks:
        raise ValueError("任务表为空")

    graph = {key: task["depends"].split() for key, task in tasks.items()}
    for key, deps in graph.items():
        for dep in deps:
            if dep not in tasks:
                raise ValueError(f"{key} 依赖未知任务 {dep}")
        if len(deps) != len(set(deps)):
            raise ValueError(f"{key} 重复填写依赖")
    try:
        TopologicalSorter(graph).prepare()
    except CycleError as error:
        raise ValueError("循环依赖 " + " → ".join(error.args[1])) from error

    ready = set()
    for key, deps in graph.items():
        pending = [dep for dep in deps if tasks[dep]["status"] != "done"]
        status = tasks[key]["status"]
        if pending and status in ("doing", "review", "done"):
            raise ValueError(f"{key} 尚有未完成依赖 " + " ".join(pending))
        if not pending and status == "todo":
            ready.add(key)
    return sorted(tasks.values(), key=itemgetter("phase", "start", "id")), ready


def render(tasks, ready):
    counts = Counter(task["status"] for task in tasks)
    lines = [
        "# V6 世界重构排期",
        "",
        "[协作说明](README.md) · [设计](DESIGN.md) · [任务表](tasks.csv)",
        "",
        "更新任务表后，在仓库根目录运行 `python -B tools/v6_board.py --write`。勾选状态由任务表生成。",
        "",
        f"共 {len(tasks)} 项 · " + " · ".join(f"{label} {counts[key]}" for key, label in STATUS.items()),
        "",
        "## 阶段排期",
        "",
        "| 阶段 | 开始 | 结束 | 已完成 / 总数 | 受阻 |",
        "|---|---|---|---|---|",
    ]
    phases = [(phase, list(rows)) for phase, rows in groupby(tasks, key=itemgetter("phase"))]
    for phase, rows in phases:
        end = max(t["end"] for t in rows)
        totals = Counter(t["status"] for t in rows)
        lines.append(f"| {phase} | {rows[0]['start']} | {end} | {totals['done']} / {len(rows)} | {totals['blocked']} |")

    lines.extend(["", "## 可领取任务", ""])
    for task in tasks:
        if task["id"] in ready:
            lines.append(f"- {task['id']} {task['title']} · {task['owner']} · 计划 {task['start']} 开始")
    if not ready:
        lines.append("暂无可领取任务。")

    lines.extend(["", "## 任务清单"])
    for phase, rows in phases:
        lines.extend(["", f"### 阶段 {phase}", ""])
        for task in rows:
            status = task["status"]
            mark = "x" if status == "done" else " "
            lines.extend([
                f"- [{mark}] {task['id']} **{task['title']}** · {STATUS[status]}",
                f"  - {task['start']} 至 {task['end']} · 负责 {task['owner']} · 复核 {task['reviewer']}"
                f" · 依赖 {task['depends'] or '无'}",
                f"  - 验收　{task['acceptance']}",
            ])
            if task["evidence"]:
                label = "受阻原因" if status == "blocked" else "证据"
                lines.append(f"  - {label}　{task['evidence']}")
    return "\n".join(lines) + "\n"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--check", action="store_true", help="检查任务与看板是否同步（默认）")
    mode.add_argument("--write", action="store_true", help="从任务表更新看板")
    args = parser.parse_args()
    board = DOCS / "BOARD.md"
    try:
        expected = render(*load_tasks(DOCS / "tasks.csv"))
        if args.write:
            board.write_text(expected, encoding="utf-8", newline="\n")
        elif not board.is_file() or board.read_text(encoding="utf-8") != expected:
            raise ValueError("看板未同步，请运行 python -B tools/v6_board.py --write")
    except (OSError, csv.Error, ValueError) as error:
        print(f"V6 看板校验失败　{error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
