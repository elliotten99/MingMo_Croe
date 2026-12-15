"""离线重核私有回执。用法 python -B tools/v5_receipts.py OUT/summary.json [--json]

也接受 subset-*.json 和 history 下的归档。退出 0 仅表示声明范围通过。
计划以当次摘要为准。以摘要为信任起点，不验证来源签名或当前源码身份。
"""
import argparse
import json
import math
from pathlib import Path
import re
import shlex

if __package__:
    from . import v5_workflow as workflow
else:
    import v5_workflow as workflow


ERRORS = (OSError, ValueError, KeyError, TypeError, IndexError, AttributeError, OverflowError, RecursionError)


def require(condition, message):
    if not condition:
        raise ValueError(message)


def expected(report, complete):
    tier, names = report["tier"], report["planned"]
    require(tier in ("quick", "v5", "extended", "legacy", "full"), "未知档位")
    require(isinstance(names, list) and names and all(isinstance(n, str) for n in names), "计划无效")
    args = argparse.Namespace(tier=tier, only=None if complete else names, core="core" in names,
                              days=731, seeds=[0], whole=False, timeline_days=None)
    require(not args.core or tier in ("legacy", "full"), "档位不支持 core")
    # Older summaries store panel options only in the recorded command.
    for row in report["steps"]:
        if row["name"] == "TimelineChecks" and tier in ("extended", "full"):
            cmd = row["commands"][0]
            if "--" in cmd:
                args.timeline_days = int(cmd[-1])
                require(args.timeline_days >= 2, "时间线参数无效")
        if row["name"] == "panel":
            cmd = row["commands"][0]
            args.days = int(cmd[cmd.index("--days") + 1])
            args.whole = cmd[-1] == "--whole"
            args.seeds = list(map(int, cmd[cmd.index("--seeds") + 1:len(cmd) - int(args.whole)]))
            require(args.days > 0 and min(args.seeds) >= 0, "面板参数无效")
    if args.timeline_days is not None and any(r["name"] == "panel" for r in report["steps"]):
        require(args.timeline_days == max(2, args.days), "面板与时间线区间不符")
    require(names[0] == "identity" and len(names) == len(set(names)), "计划重复或缺少身份检查")
    # Test projects and test files can appear or disappear after the run.
    catalog = {s.name: s for s in workflow.plan(args)}
    dynamic = r"(?:python-[A-Za-z0-9_-]+|[A-Za-z0-9_.-]+Checks)"
    if tier in ("v5", "extended", "full"):
        for name in names:
            if re.fullmatch(dynamic, name):
                catalog.setdefault(name, workflow.Step(name, []))
    if complete:
        fixed = [n for n in catalog if not re.fullmatch(dynamic, n)]
        require([n for n in names if n in fixed] == fixed, "整档计划缺项或顺序不符")
    return [catalog[n] for n in names]


def check_row(root, row, step, issue):
    issue.update(category="path", location=row["result"])
    rel = row["result"]
    require(re.fullmatch(r"runs/[0-9a-f]{32}/result\.json", rel), "结果路径无效")
    result = root / rel
    folder = result.parent
    require(all(not p.is_symlink() for p in (folder.parent, folder, result)), "结果路径含符号链接")
    require(row["log"] == rel[:-len("result.json")] + "run.log", "日志路径不符")

    issue["category"] = "result"
    require(result.is_file() and workflow.digest(result) == row["result_sha256"], "结果缺失或散列不符")
    data = json.loads(result.read_bytes())
    require(workflow.key(data) == workflow.key({k: row[k] for k in
            ("name", "commands", "fingerprint", "exit_code", "seconds", "files")}), "结果与摘要不符")
    commands = data["commands"]
    require(isinstance(commands, list) and commands
            and all(isinstance(c, list) and c and all(isinstance(a, str) for a in c) for c in commands)
            and (not step.commands or commands == step.commands)
            and re.fullmatch("[0-9a-f]{64}", data["fingerprint"]),
            "命令或指纹无效")
    require(type(row["reused"]) is bool and type(data["exit_code"]) is int, "状态无效")
    require(type(data["seconds"]) in (int, float) and math.isfinite(data["seconds"]) and data["seconds"] >= 0,
            "耗时无效")

    issue.update(category="artifact", location=str(folder))
    files = workflow.artifacts(folder)
    for name in sorted(set(files) | set(data["files"]) | {"run.log"}):
        issue.update(category="log" if name == "run.log" else "artifact", location=str(folder / name))
        require(name in files and data["files"].get(name) == files[name], "文件缺失、多出或散列不符")
    issue.update(category="log", location=str(folder / "run.log"))
    header = ("$ " + shlex.join(commands[0]) + "\n").encode()
    with (folder / "run.log").open("rb") as log:
        require(log.read(len(header)) == header, "日志首条命令不符")
    if data["exit_code"]:
        issue["category"] = "command"
        raise ValueError(f"退出码 {data['exit_code']}")
    issue.update(category="output", location=str(folder))
    workflow.validate_outputs(step, folder)


def verify(path):
    path = Path(path).absolute()
    history = path.parent.name == "history"
    root = path.parent.parent if history else path.parent
    issue = dict(category="summary", location=str(path))
    metrics = dict(planned=0, executed=0, reused=0, failed=0, skipped=0, prior_seconds=0)
    answer = dict(status="failed", metrics=metrics, complete_tier=False, tier=None,
                  rerun="核对回执路径与工作树，再用原参数重跑")
    try:
        require(not path.is_symlink() and not path.parent.is_symlink() and path.is_file(), "摘要路径无效")
        report = json.loads(path.read_bytes())
        complete = report.get("complete_tier", path.name == "summary.json")
        require(type(complete) is bool, "范围无效")
        if not history:
            filename = "summary.json" if complete else "subset-" + workflow.key(report["planned"])[:16] + ".json"
            require(path.name == filename, "文件名与范围不符")
        rows = report["steps"]
        require(isinstance(rows, list), "步骤无效")
        issue["category"] = "plan"
        steps = expected(report, complete)
        require([r["name"] for r in rows] == report["planned"][:len(rows)], "步骤顺序或数量不符")
        answer.update(tier=report["tier"], complete_tier=complete)
        metrics.update(planned=len(steps), skipped=len(steps) - len(rows))
        for step, row in zip(steps, rows):
            issue = dict(step=step.name, category="result", location=str(path))
            try:
                check_row(root, row, step, issue)
            except ERRORS as exc:
                metrics["failed"] += 1
                answer.setdefault("first_error", dict(**issue, message=str(exc)))
            else:
                if row["reused"]:
                    metrics["reused"] += 1
                    metrics["prior_seconds"] += row["seconds"]
            if row.get("reused") is False:
                metrics["executed"] += 1
        metrics["prior_seconds"] = round(metrics["prior_seconds"], 3)
        if metrics["failed"]:
            answer["rerun"] = "沿用原档位和参数，加 --only " + answer["first_error"]["step"] + " --no-cache 后复跑原计划"
            return answer
        issue = dict(category="workflow", location=str(path))
        answer["rerun"] = "核对环境与源码后复跑原计划"
        if not rows:
            answer["status"] = "not_run"
        require(report["passed"] is True and "error" not in report, report.get("error", "工作流未通过"))
        require(not metrics["skipped"], "存在未跑步骤")
        require(re.fullmatch("[0-9a-f]{64}", report["source_sha256"]), "源码散列无效")
        if answer["tier"] in ("legacy", "full"):
            require(re.fullmatch("[0-9a-f]{64}", report["base_sha256"]), "基线散列无效")
        for name in ("core", "audit", "pr7-inspection"):
            state = next(("reused" if r["reused"] else "passed" for r in rows if r["name"] == name), "not_run")
            require(report[name] == state, f"{name} 状态不符")
        answer.update(status="passed" if complete else "partial", rerun=None if complete else "去掉 --only 复跑完整档位")
    except ERRORS as exc:
        answer["first_error"] = dict(**issue, message=str(exc))
    return answer


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("path", type=Path)
    parser.add_argument("--json", action="store_true")
    args = parser.parse_args(argv)
    result = verify(args.path)
    if args.json:
        print(json.dumps(result, ensure_ascii=False))
    else:
        title = {"passed": "整档通过", "partial": "仅子集通过", "failed": "失败", "not_run": "未跑"}
        print(result["tier"] or "-", title[result["status"]],
              "计划 {planned} 实跑 {executed} 复用 {reused} 失败 {failed} 未跑 {skipped} 复用原耗时 {prior_seconds} 秒".format(**result["metrics"]))
        if error := result.get("first_error"):
            print("首错", error.get("step", ""), error["category"], error["location"], error["message"])
        if result["rerun"]:
            print(result["rerun"])
    return int("first_error" in result)


if __name__ == "__main__":
    raise SystemExit(main())
