"""Synthetic Issue #2 data and a reproducible command-line comparison.

This module only supplies initial data and calls World commands. It has no
world writer or clock of its own. Counts, durations and buyer choices are
fixture parameters, not historical estimates or confirmed global rules.
"""
import argparse
import json

from .contracts import OrderSpec, Permit, WorkerConsent, integer
from .world import World


ORDER_ID = "two-piece-order"
CHECKPOINTS = (4, 6, 7, 9)
INITIAL_INPUTS = {"A": (1, 2), "B": (2, 1)}
# These presets record two separate fixture buyers' prior choices. The use of
# an item does not itself grant partial-acceptance permission in World.
BUYER_PRESETS = {
    "independent": {"allow_partial": True, "description": "一件可单用；本份资料中的买家已同意先收一件"},
    "set": {"allow_partial": False, "description": "两件须齐套；本份资料中的买家未同意部分验收"},
}


def build_scenario(variant="A", intervention="none", buyer_use="independent",
                   allow_partial=None, duration=3):
    """Build either bottleneck using the same routes, commands and World rules.

    ``allow_partial`` overrides a preset's recorded buyer choice without
    changing ``buyer_use``. ``duration=4`` puts the requested input exactly
    at the sample cutoff. Worker dispatch always needs both source authority
    and the helper's independent agreement.
    """
    if variant not in INITIAL_INPUTS or intervention not in ("none", "work", "material"):
        raise ValueError("unknown fixture variant or intervention")
    if buyer_use not in BUYER_PRESETS:
        raise ValueError("unknown fixture buyer use")
    if allow_partial is None:
        allow_partial = BUYER_PRESETS[buyer_use]["allow_partial"]
    if type(allow_partial) is not bool:
        raise ValueError("partial acceptance must be an explicit boolean")
    integer(duration, 1)
    work, material = INITIAL_INPUTS[variant]
    world = World(
        stocks={"west": 4, "town": material, "east": 0},
        controllers={"west": "source", "town": "maker", "east": "buyer"},
    )
    world.add_worker("local-1", "town")
    world.add_worker("local-2", "town" if work == 2 else "west")
    world.add_worker("helper", "west")
    world.add_order(OrderSpec(
        id=ORDER_ID, workshop="town", workshop_actor="maker",
        buyer="east", buyer_actor="buyer", quantity=2, material=material,
        workers=tuple(f"local-{n}" for n in range(1, work + 1)),
        cutoff=4, transit=2, inspection=1, reply=2,
        allow_partial=allow_partial, auto_accept=True, auto_ship=True,
        buyer_use=buyer_use,
    ))
    if intervention == "material":
        world.grant(Permit("source-material", "source", "maker", "west", "town",
                           "material", 1, 0, 20), "source")
        world.send_material("request-material", ORDER_ID, "west", 1, duration,
                            "source-material", "maker")
    elif intervention == "work":
        world.grant(Permit("source-work", "source", "maker", "west", "town",
                           "worker", 1, 0, 20), "source")
        world.consent_worker(WorkerConsent("helper-agreement", "helper", "maker",
                                          ORDER_ID, 0, 20), "helper")
        world.send_worker("request-helper", ORDER_ID, "helper", duration,
                          "source-work", "maker", "helper-agreement")
    return world


def _roundtrip(world):
    return World.from_snapshot(json.loads(json.dumps(world.snapshot())))


def _custody_totals(world):
    """Count raw material and goods by their physical custody, for the report."""
    snapshot = world.snapshot()
    raw = sum(snapshot["stocks"].values())
    raw += sum(cargo["amount"] for cargo in snapshot["pending"] if cargo["kind"] == "material")
    raw += sum(order["material_held"] + sum(lot["quantity"] for lot in order["inputs"].values()
                                           if lot["worker_id"] is None)
               for order in snapshot["orders"])
    facts = world.facts(ORDER_ID)
    goods = sum(facts[key] for key in ("at_workshop", "in_transit", "at_buyer_unaccepted", "accepted"))
    resident = sum(worker["location"] is not None for worker in snapshot["workers"])
    travelling = len(snapshot["journeys"])
    return {"material_and_goods": raw + goods, "people": resident + travelling}


def replay_checks(**parameters):
    """Compare full snapshots, including saved due IDs, through World APIs."""
    whole = build_scenario(**parameters)
    baseline = _custody_totals(whole)
    whole.advance_to(9)
    expected = whole.snapshot()

    segmented = build_scenario(**parameters)
    for day in (1, 3, 4, 6, 7, 9):
        segmented.advance_to(day)
    if segmented.snapshot() != expected:
        raise AssertionError("segmented advancement changed the result")

    for save_day in (1, 5, 8):
        saved = build_scenario(**parameters)
        saved.advance_to(save_day)
        resumed = _roundtrip(saved)
        if resumed.snapshot() != saved.snapshot():
            raise AssertionError("JSON round-trip changed the saved state")
        resumed.advance_to(9)
        if resumed.snapshot() != expected:
            raise AssertionError("resuming changed the final state")

    daily = build_scenario(**parameters)
    for day in range(10):
        daily.advance_to(day)
        if _custody_totals(daily) != baseline:
            raise AssertionError("material or people were lost or created")
    return {"segmented_equals_whole": True, "json_save_days": [1, 5, 8],
            "all_resumed_snapshots_equal": True, "daily_conservation": baseline}


def describe_case(variant="A", intervention="none", buyer_use="independent",
                  allow_partial=None, duration=3):
    """Keep the pre-action clues separate from the post-submission view."""
    parameters = dict(variant=variant, intervention=intervention,
                      buyer_use=buyer_use, allow_partial=allow_partial, duration=duration)
    before_action = build_scenario(**{**parameters, "intervention": "none"}).view("maker")
    world = build_scenario(**parameters)
    after_submission = world.view("maker")
    timeline = []
    for day in CHECKPOINTS:
        world.advance_to(day)
        timeline.append({"day": day, "engine_facts": world.facts(ORDER_ID),
                         "maker_view": world.view("maker"), "buyer_view": world.view("buyer")})
    return {"variant": variant, "intervention": intervention, "buyer_use": buyer_use,
            "partial_agreed": world.orders[ORDER_ID].spec.allow_partial,
            "input_duration": duration, "initial_maker_view": before_action,
            "after_submission_view": after_submission,
            "timeline": timeline, "verification": replay_checks(**parameters)}


def comparison_report():
    cases = [describe_case(variant, intervention)
             for variant in INITIAL_INPUTS for intervention in ("none", "work", "material")]
    expected = {("A", "none"): 1, ("A", "work"): 2, ("A", "material"): 1,
                ("B", "none"): 1, ("B", "work"): 1, ("B", "material"): 2}
    for case in cases:
        final = case["timeline"][-1]["engine_facts"]
        if final["produced"] != expected[case["variant"], case["intervention"]]:
            raise AssertionError("the mirrored bottleneck comparison failed")
    return {
        "scope": "synthetic offline data fixture; no UI or Playtest claim",
        "route": {"west": "西县来源", "town": "集镇作坊", "east": "东县买家"},
        "sample_parameters": {"target": 2, "cutoff": 4, "cargo_transit": 2,
                              "inspection_delay": 1, "reply_delay": 2,
                              "exact_cutoff_input": "deferred, retained at destination"},
        "buyer_presets": BUYER_PRESETS,
        "bottleneck_comparison": cases,
        "buyer_comparison": [describe_case("A", "none", use) for use in BUYER_PRESETS],
        "same_use_different_agreement": describe_case("A", "none", "independent", False),
        "exact_cutoff_comparison": [describe_case("A", "work", duration=4),
                                    describe_case("B", "material", duration=4)],
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--variant", choices=tuple(INITIAL_INPUTS))
    parser.add_argument("--intervention", choices=("none", "work", "material"), default="none")
    parser.add_argument("--buyer-use", choices=tuple(BUYER_PRESETS), default="independent")
    parser.add_argument("--partial", choices=("agreed", "not-agreed"))
    parser.add_argument("--duration", type=int, default=3)
    args = parser.parse_args()
    if args.variant is None:
        report = comparison_report()
    else:
        partial = None if args.partial is None else args.partial == "agreed"
        report = describe_case(args.variant, args.intervention, args.buyer_use, partial, args.duration)
    print(json.dumps(report, ensure_ascii=False, indent=2, sort_keys=True))


if __name__ == "__main__":
    main()
