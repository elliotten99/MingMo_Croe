"""Run the aggregate scenario through the same World used by other core callers."""
import argparse
import hashlib
import json
import os
from collections import Counter
from pathlib import Path
from tempfile import NamedTemporaryFile

from .cli_output import write_json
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
    start.add_argument("--historical-pressure", action="store_true", help="在第三版开启有来源时窗的外部压力")
    parser.add_argument("--opening-profile", choices=("standard","jianghuai_limited_water"),
                        help="合成环境对照，江淮有限供水只改变当地最大月配水量")
    parser.add_argument("--start-year", type=int, help="第三版开局年份 1627–1644（缺省 1640）")
    start.add_argument("--load", type=Path, help="从上次保存的区域世界继续")
    parser.add_argument("--edition", type=int, choices=(1, 2, 3), help="Python 对照版开局，缺省旧第二版")
    parser.add_argument("--player", metavar="ACTOR", help="新开局中唯一可提交本人意图的角色")
    parser.add_argument("--petition-budget", choices=("food_relief", "care_service"),
                        help="以受控角色身份向地方提出预算诉求")
    parser.add_argument("--request-id", help="此次诉求的稳定编号，重试时沿用")
    parser.add_argument("--on-day", type=int, help="提交诉求的日期，缺省为当前存档日")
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
    if args.load and (args.no_relief or args.seed is not None or args.close_corridor or args.edition or args.player or args.start_year is not None or args.opening_profile is not None):
        parser.error("读档沿用原存档的版本、受控角色、财政、种子及路网")
    if bool(args.petition_budget) != bool(args.request_id) or (args.on_day is not None and not args.petition_budget):
        parser.error("提出预算诉求须提供 --petition-budget 与 --request-id，可另设 --on-day")
    edition = args.edition or 2
    if edition != 3 and (args.historical_pressure or args.start_year is not None or args.opening_profile is not None):
        parser.error("历年开局和史实压力开关适用于第三版")
    if edition == 3 and args.player:
        parser.error("当前宏观开局仅运行自治主体，受控角色须指定第二版")
    if args.edition == 1 and args.player:
        parser.error("第一版开局不支持以角色提交预算诉求")
    if args.load:
        with args.load.open(encoding="utf-8") as file:
            saved = json.load(file)
        world = World.from_snapshot(saved)
        player = saved.get("player_actor")
        if world.regional_state is None:
            parser.error("这个存档没有区域世界")
    else:
        closed = [(a, b) for left, right in (args.close_corridor or ())
                  for a, b in ((left, right), (right, left))]
        player = args.player
        options = {"start_year":args.start_year if args.start_year is not None else 1640} if edition == 3 else {}
        if args.opening_profile:
            options["domain_options"] = {"environment":{"opening_profile":args.opening_profile}}
        world = World.open_world(edition=edition, player_actor=player,
                                 shock=args.historical_pressure if edition == 3 else not args.no_shock,
                                 relief=not args.no_relief, **options,
                                 seed=args.seed or 0, blocked_routes=closed)
    if args.day < world.day:
        parser.error("目标日期须大于或等于存档日期")
    if args.petition_budget:
        when = world.day if args.on_day is None else args.on_day
        if player is None or not world.day <= when <= args.day:
            parser.error("提交者必须是本档受控角色，提交日期须在存档日与目标日之间")
        world.advance_to(when)
        try:
            world.submit_intent(player, "petition_budget", {"region": "xian", "purpose": args.petition_budget},
                                key=args.request_id)
        except ValueError as exc:
            parser.error(str(exc))
    world.advance_to(args.day)
    if args.save:
        save_world(args.save, world)
    if args.actor:
        data = world.view(args.actor)
    elif world.regional_state.get("version") == 3:
        from . import macro_report
        if args.domain:
            macro = world.macro_state
            if args.domain not in ("network", "polities", "history", "environment"):
                parser.error("有效宏观域为 environment / network / polities / history")
            latest = macro["monthly"].get(str(macro["month"]), {})
            data = {"day": world.day, "domain": args.domain, "facts":latest.get("facts", {}).get(args.domain, [])}
        elif args.provenance or args.sources_for is not None:
            pack = world.snapshot()["content_pack"]
            data = (macro_report.source_records(pack,args.sources_for) if args.sources_for is not None else
                    dict(sha256=pack["sha256"], seed=pack["seed"], metadata=pack["metadata"],
                         start_year=pack["start_year"], start_month=pack["start_month"]))
        else:
            data = macro_report.summarize(world)
    elif args.domain:
        audit = world.kernel_state
        if args.domain in audit.get("catalog", {}):
            contract = audit["catalog"][args.domain]
            writers = set(contract["runtime_handlers"])
        elif args.domain in audit.get("registry", {}):
            contract = audit["registry"][args.domain]
            writers = {args.domain}
        else:
            parser.error("这个世界没有注册该领域或处理器")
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
            data["historical_sources"] = list(SOURCES)
            if snapshot["schema"] == 5:
                from .continuation_sources import ADDITIONS
                data["historical_sources"].extend(ADDITIONS)
                data["continuation_basis_sha256"] = snapshot["continuation_basis_sha256"]
        else:
            from .provenance import source_rows
            opening = World.open_world(edition=2 if snapshot["schema"] == 5 else 1, player_actor=player,
                                       seed=pack["seed"], shock=world.regional_state["shock"],
                                       relief=world.regional_state["relief"],
                                       blocked_routes=snapshot["blocked_routes"],
                                       domain_options=snapshot["domain_options"])
            data = source_rows(pack, snapshot["kernel"]["registry"], initial_states=opening.domain_state,
                               continuation=snapshot["schema"] == 5)
            data["records"] = [row for row in data["records"] if row["path"].startswith(args.sources_for)]
    else:
        data = summarize(world)
    write_json(data, indent=2)


if __name__ == "__main__":
    main()
