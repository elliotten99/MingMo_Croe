"""Run the aggregate scenario through the same World used by other core callers."""
import argparse
import hashlib
import json
import os
import sys
from collections import Counter
from pathlib import Path
from tempfile import NamedTemporaryFile

from .regional_data import REGIONS
from .world import World


def digest(world):
    payload = json.dumps(world.snapshot(), sort_keys=True, separators=(",", ":"))
    return hashlib.sha256(payload.encode()).hexdigest()


def summarize(world):
    state = world.regional_state
    kinds = Counter(transfer["kind"] for transfer in state["transfers"].values())
    result = {
        "day": world.day,
        "synthetic_parameters": True,
        "xian_drought": state["shock"],
        "public_relief": state["relief"],
        "treasury_silver": state["treasury"]["silver"],
        "regions": {
            key: {
                "label": REGIONS[key]["label"],
                "people": account["people"],
                "grain_on_hand": account["grain"],
                "spendable_silver": account["silver"],
                "grain_produced": account["produced"],
                "grain_consumed": account["consumed"],
                "current_shortfall": account["shortfall"],
            }
            for key, account in sorted(state["accounts"].items())
        },
        "transfers_by_kind": dict(sorted(kinds.items())),
        "reports_sent": len(state["reports"]),
        "reports_received": sum(r["received"] is not None for r in state["reports"].values()),
        "in_transit": sum(t["arrived"] is None for t in state["transfers"].values()),
        "world_sha256": digest(world),
    }
    states = world.domain_state
    if states:
        audit = world.kernel_state
        result["domains"] = {key: row["label"] for key, row in audit["catalog"].items()
                             if row.get("formal_domain")}
        result["facts_by_owner"] = dict(sorted(Counter(f["owner"] for f in audit["facts"]).items()))
        result["civil_cases"] = states["justice"]["cases"]
        result["appointments"] = states["society"]["appointments"]
    return result


def save_world(path, world):
    with NamedTemporaryFile(mode="w", encoding="utf-8", dir=path.parent, delete=False) as stream:
        temporary = Path(stream.name)
        try:
            json.dump(world.snapshot(), stream, ensure_ascii=False, separators=(",", ":"))
            stream.write("\n")
            stream.flush()
            os.fsync(stream.fileno())
        except BaseException:
            stream.close()
            temporary.unlink(missing_ok=True)
            raise
    try:
        temporary.replace(path)
    finally:
        temporary.unlink(missing_ok=True)


def main():
    parser = argparse.ArgumentParser(description="无 AI 全域聚合世界。输出按实物保管地分列的同档结算。")
    parser.add_argument("--day", type=int, default=90, help="推进到指定日（缺省第 90 日）")
    start = parser.add_mutually_exclusive_group()
    start.add_argument("--no-shock", action="store_true", help="同一开局，关闭西安局部合成旱压")
    start.add_argument("--load", type=Path, help="从上次保存的区域世界继续")
    parser.add_argument("--no-relief", action="store_true", help="对照开局，保留呈报，关闭中央拨赈")
    parser.add_argument("--seed", type=int, help="正式内容包的确定性开局种子（缺省 0）")
    parser.add_argument("--close-corridor", nargs=2, metavar=("FROM", "TO"), action="append",
                        help="关闭这两个地区间的双向运输走廊，可重复")
    parser.add_argument("--save", type=Path, help="保存该日的完整世界")
    inspect = parser.add_mutually_exclusive_group()
    inspect.add_argument("--actor", help="只看指定角色截至当日已知的事实与来信")
    inspect.add_argument("--domain", help="开发者查询某域契约、真实状态写入者和最近事实")
    inspect.add_argument("--provenance", action="store_true", help="查询版本、来源、覆盖范围与未核实属性")
    inspect.add_argument("--sources-for", metavar="PATH", help="逐项查询某个参数、规则或开局事实的来源，例如 region/xian/")
    args = parser.parse_args()
    if args.load and (args.no_relief or args.seed is not None or args.close_corridor):
        parser.error("读档必须沿用本档的财政、种子及路网设置")
    if args.load:
        with args.load.open(encoding="utf-8") as file:
            world = World.from_snapshot(json.load(file))
        if world.regional_state is None:
            parser.error("这个存档没有区域世界")
    else:
        closed = [(a, b) for left, right in (args.close_corridor or ())
                  for a, b in ((left, right), (right, left))]
        world = World.open_world(shock=not args.no_shock, relief=not args.no_relief,
                                 seed=args.seed or 0, blocked_routes=closed)
    if args.day < world.day:
        parser.error("目标日期须大于或等于存档日期")
    world.advance_to(args.day)
    if args.save:
        save_world(args.save, world)
    if args.actor:
        data = world.view(args.actor)
    elif args.domain:
        audit = world.kernel_state
        if args.domain not in audit.get("catalog", {}):
            parser.error("这个世界没有注册该领域")
        contract = audit["catalog"][args.domain]
        writers = set(contract["runtime_handlers"])
        data = {"contract": contract, "day": world.day,
                "recent_facts": [f for f in audit["facts"] if f["owner"] in writers][-8:]}
    elif args.provenance or args.sources_for is not None:
        snapshot = world.snapshot()
        pack = snapshot.get("content_pack")
        if pack is None:
            parser.error("此旧存档没有正式内容包")
        if args.sources_for is None:
            from .historical_basis import SOURCES
            data = {key: pack[key] for key in ("package_version", "seed", "sha256", "scope",
                                               "sources", "historical_attributes")}
            data["historical_sources"] = SOURCES
        else:
            from .provenance import source_rows
            opening = World.open_world(seed=pack["seed"], shock=world.regional_state["shock"],
                                       relief=world.regional_state["relief"],
                                       blocked_routes=snapshot["blocked_routes"],
                                       domain_options=snapshot["domain_options"])
            data = source_rows(pack, snapshot["kernel"]["registry"], initial_states=opening.domain_state)
            data["records"] = [row for row in data["records"] if row["path"].startswith(args.sources_for)]
    else:
        data = summarize(world)
    result = json.dumps(data, ensure_ascii=False, sort_keys=True, indent=2)
    if sys.stdout.encoding and not sys.stdout.isatty():
        result = result.encode(sys.stdout.encoding, errors="backslashreplace").decode(sys.stdout.encoding)
    print(result)


if __name__ == "__main__":
    main()
