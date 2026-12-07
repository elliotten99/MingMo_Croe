"""Replay edition two through its public entry and audit real custody and decisions."""
import argparse
import hashlib
import json
import sys

from .civil_disputes import CASE, CLAIMANT, RECORD
from .cli_output import write_json
from .joint_evidence import _held_totals, _water_totals, snapshot_hash
from .world import World


ACTOR = "person:xian:lin"
NORTHFIELD = "xian_northfield_households"


def require(condition, message):
    if not condition:
        raise AssertionError(message)


def digest(value):
    data = json.dumps(value, ensure_ascii=False, allow_nan=False, sort_keys=True, separators=(",", ":"))
    return hashlib.sha256(data.encode("utf-8")).hexdigest()


def books(world, opening, opening_water):
    totals = _held_totals(world)
    offices = world.regional_state["institutions"].values()
    require(all(holder["silver"] >= 0 for holder in offices), "negative institutional silver")
    totals["silver"] += sum(holder["silver"] for holder in offices)
    water = _water_totals(world)
    residuals = {
        "people": totals["people"] - opening["people"],
        "silver": totals["silver"] - opening["silver"],
        "grain": totals["grain"] - opening["grain"] - totals["produced"] + totals["consumed"],
        "water": water["held"] - opening_water - water["recharge"] + water["evaporation"] + water["irrigated"],
    }
    require(all(x == 0 for x in residuals.values()), f"custody differs on day {world.day}: {residuals}")
    require(totals == world.conservation(), f"published totals differ on day {world.day}")
    return {"totals": totals, "residuals": residuals}


def run_case(seed, days, *, controller=None, petition=False, options=None, closed=()):
    world = World.open_world(seed=seed, edition=2, player_actor=controller, domain_options=options, blocked_routes=closed)
    opening = _held_totals(world)
    water = _water_totals(world)["held"]
    checkpoints = {}
    saved = None
    submission = None
    for day in sorted({0, 20, 53, 62, 71, 90, 96, 110, 130, 180, days, *range(360, days + 1, 360)}):
        if day > days:
            continue
        world.advance_to(day)
        if petition and day == 20:
            payload = {"region": "xian", "purpose": "care_service"}
            submission = world.submit_intent(controller, "petition_budget", payload, key="local-care-1")
            require(submission == world.submit_intent(controller, "petition_budget", payload, key="local-care-1"),
                    "duplicate input created a different receipt")
        checkpoint = books(world, opening, water)
        if day in (110, 130):
            checkpoint["local_work"] = {
                region: {field: world.regional_state["accounts"][region][field] for field in ("able_workers", "last_yield")}
                for region in ("xian", "central_plains")
            }
        if day == 71:
            checkpoint["members"] = json.loads(json.dumps(world.regional_state["named_residents"]))
            saved = json.loads(json.dumps(world.snapshot()))
            checkpoint["in_transit"] = sorted(k for k,t in world.regional_state["transfers"].items() if t["arrived"] is None)
        checkpoints[str(day)] = checkpoint
    restored = World.from_snapshot(saved)
    restored.advance_to(days)
    end_hash = snapshot_hash(world)
    require(snapshot_hash(restored) == end_hash, "in-transit continuation differs from original")
    state = world.regional_state
    domains = world.domain_state
    decisions = domains["fiscal_policy"]["petitions"]
    moves = {key: row for key, row in state["transfers"].items() if row.get("member_ids")}
    care = domains["health"]["resident_obligation_moves"]
    trade = {key: row for key, row in state["transfers"].items() if row["kind"] == "trade" and row["origin"] == "later_jin"}
    snapshots = world.snapshot()
    return {
        "seed": seed, "days": days, "player": controller, "submitted": submission, "options": options or {},
        "closed_routes": list(closed), "checkpoints": checkpoints, "restore_day": 71,
        "final_sha256": end_hash, "restored_sha256": snapshot_hash(restored),
        "economy_sha256": digest(state), "kernel_sha256": digest(world.kernel_state), "schema": snapshots["schema"],
        "basis_sha256": snapshots["continuation_basis_sha256"], "inputs": len(snapshots["player_inputs"]),
        "first_fiscal_petitions": {key: decisions.get(key) for key in ("report/50/xian", "report/60/xian", "report/70/xian")},
        "services": dict(list(sorted(state["public_services"].items()))[:8]),
        "foreign_decisions": {key: domains["external_policy"]["decisions"].get(key) for key in ("10", "20", "30", "40")},
        "foreign_trade": {key: trade[key] for key in sorted(trade) if trade[key]["departed"] <= 100},
        "named_transfers": moves, "named_residents": state["named_residents"], "care_transfers": care,
        "original_care": domains["health"]["cases"]["northfield_care"],
        "appointment_transfers": domains["society"]["resident_obligation_moves"],
        "case_transfers": domains["justice"]["resident_obligation_moves"],
        "actual_registration": domains["governance"]["resident_registration"],
        "school": {"qualifications": domains["education"]["qualifications"], "reserve": domains["society"]["qualified_reserve"],
                   "appointments": domains["society"]["appointments"]},
    }


def original_case_receipts():
    """One case, claimant and registrar; change only the registrar's willingness to move."""
    outcomes = {}
    for choice in ("stay", "seek_relocation"):
        world = World.open_world(edition=2, seed=7, domain_options={
            "justice": {"mobility_review_delay": 80},
            "household": {"mobility_work_preference": choice},
        })
        days = {}
        for day in (69, 70, 85, 87, 89, 90, 91):
            world.advance_to(day)
            state = world.domain_state
            case = state["justice"]["cases"][CASE]
            resident = world.regional_state["named_residents"]["person:xian:wu"]
            notices = [item for item in world.view(CLAIMANT)["inbox"] if item["topic"] == "case_disposition"]
            days[str(day)] = {"claimant": case["who"], "case": CASE, "record": case["record"],
                              "registrar_location": resident["location"], "registrar_trip": resident["trip_id"],
                              "register_entry": state["governance"]["civil_register"][RECORD],
                              "ruling_day": case["ruling"], "court_outcome": case["outcome"],
                              "court_receipt": case["receipt"], "claimant_notices": notices}
            if day == 87:
                restored = World.from_snapshot(json.loads(json.dumps(world.snapshot())))
        restored.advance_to(91)
        require(restored.snapshot() == world.snapshot(), "in-flight court receipt changed across reload")
        expected = "fulfilled" if choice == "stay" else "execution_refused"
        require(all(row["claimant"] == CLAIMANT and row["record"] == RECORD for row in days.values()),
                "the comparison replaced the claimant or disputed record")
        require(days["85"]["ruling_day"] == 85 and days["87"]["court_receipt"] is None,
                "the judgment or receipt bypassed physical delivery")
        require(days["87"]["register_entry"] == ("confirmed" if choice == "stay" else "disputed"),
                "the local register ignored its present office holder")
        require(days["89"]["court_outcome"] == expected and days["89"]["court_receipt"] == 89,
                "the court outcome does not match execution")
        require(not days["90"]["claimant_notices"] and len(days["91"]["claimant_notices"]) == 1
                and days["91"]["claimant_notices"][0]["payload"]["outcome"] == expected,
                "the claimant saw the outcome early or received the wrong result")
        outcomes[choice] = {"days": days, "reloaded_day87_to_day91": True}
    require(outcomes["seek_relocation"]["days"]["87"]["registrar_trip"]
            and outcomes["seek_relocation"]["days"]["90"]["registrar_location"] == "central_plains",
            "no real journey at the moment of execution")
    return outcomes


def paired_evidence(days, seeds):
    if not seeds or seeds[0] != 0 or len(set(seeds)) != len(seeds) or days < 180:
        raise ValueError("use seed zero as the first unique seed and run at least 180 days")
    spec = {
        "autonomous": {}, "idle_player": {"controller": ACTOR},
        "petition": {"controller": ACTOR, "petition": True},
        "no_feedback": {"options": {"regional_economy": {"service_feedback_enabled": False}}},
        "no_budget": {"options": {"fiscal_policy": {"budget_cap": 0}}},
        "foreign_policy_off": {"options": {"external_policy": {"enabled": False}}},
        "closed_migration_route": {"closed": (("xian", "central_plains"), ("central_plains", "xian"))},
    }
    cases = {name: run_case(0, days, **kwargs) for name, kwargs in spec.items()}
    cases["registrar_accepts_migration"] = run_case(
        0, days, options={"household": {"mobility_work_preference": "seek_relocation"}})
    for places in (0, 1):
        cases[f"destination_care_{places}"] = run_case(
            7, days, options={"fiscal_policy": {"budget_cap": 0},
                              "governance": {"mobility_destination_care_slots": {"central_plains": places}}})
    for seed in seeds[1:]:
        cases[f"autonomous_{seed}"] = run_case(seed, days)
    base, idle, user = (cases[k] for k in ("autonomous", "idle_player", "petition"))
    require(base["economy_sha256"] == idle["economy_sha256"] and base["kernel_sha256"] == idle["kernel_sha256"],
            "the silent player changed economic or domain facts")
    require(base["inputs"] == idle["inputs"] == 0 and user["inputs"] == 1, "unexpected player input count")
    a, b = "report/50/xian", "report/60/xian"
    first = base["first_fiscal_petitions"][a]
    player_first = user["first_fiscal_petitions"][a]
    require(first["service"]["paid"] < player_first["service"]["paid"] and first["service"]["delivered"],
            "petition did not change actual local execution")
    cut = cases["no_feedback"]["first_fiscal_petitions"]
    require(cut[a]["service"] is None and cases["no_feedback"]["services"] and
            base["first_fiscal_petitions"][b]["requests"] != cut[b]["requests"],
            "cut receipt did not change the subsequent independent budget")
    require(not cases["no_budget"]["services"], "a public service spent from a zero allocation")
    require(base["foreign_trade"] != cases["foreign_policy_off"]["foreign_trade"], "foreign decisions had no physical effect")
    require(any(NORTHFIELD in t["member_ids"] for t in base["named_transfers"].values()),
            "household did not travel on a physical consignment")
    require(not any(NORTHFIELD in t["member_ids"] for t in cases["closed_migration_route"]["named_transfers"].values()),
            "named resident crossed a closed route")
    require(base["care_transfers"], "arrival did not reach the original care owner")
    moving = cases["registrar_accepts_migration"]
    require(moving["named_residents"]["person:xian:wu"]["location"] == "central_plains"
            and moving["appointment_transfers"], "named registrar or original appointment was lost")
    untreated, treated = (cases[f"destination_care_{places}"] for places in (0, 1))
    require(untreated["original_care"]["status"] == "waiting" and treated["original_care"]["status"] == "recovered",
            "destination capacity did not change the original unsettled case")
    left, right = (case["checkpoints"]["130"]["local_work"] for case in (untreated, treated))
    require(left["xian"] == right["xian"] and right["central_plains"]["able_workers"] == left["central_plains"]["able_workers"] + 1
            and right["central_plains"]["last_yield"] > left["central_plains"]["last_yield"],
            "one recovered migrant must affect the receiving region instead of the origin")
    return {"schema": "mingmo.continuation-evidence/1", "edition": 2, "status": "passed", "days": days,
            "seeds": list(seeds), "cases": cases, "original_case_receipts": original_case_receipts()}


def offline_audit():
    counts = {"network": 0, "external_process": 0, "model_runtime": 0}
    packages = {"openai", "anthropic", "transformers", "torch", "onnxruntime", "llama_cpp"}
    require(not packages.intersection(sys.modules), "model runtime was preloaded")

    def inspect(event, arguments):
        category = None
        if event.startswith("socket.") or event == "urllib.Request":
            category = "network"
        elif event.startswith("subprocess.") or event in {"os.system", "os.posix_spawn", "os.exec", "os.fork"}:
            category = "external_process"
        elif event == "import" and arguments[0].partition(".")[0] in packages:
            category = "model_runtime"
        if category:
            counts[category] += 1
            raise RuntimeError(f"offline run attempted {category}")

    sys.addaudithook(inspect)
    return counts


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--days", type=int, default=720)
    parser.add_argument("--seeds", type=int, nargs="+", default=[0, 7, 29])
    args = parser.parse_args()
    audit = offline_audit()
    result = paired_evidence(args.days, args.seeds)
    require(not any(audit.values()), "offline audit recorded a prohibited runtime action")
    result["offline_audit"] = audit
    write_json(result, indent=2)


if __name__ == "__main__":
    main()
