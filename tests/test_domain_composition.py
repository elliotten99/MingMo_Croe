"""Black-box composition gates; finite paths do not certify full R5 coverage.

The twelve formal IDs below come from R5 file v8, sections 6.4.1 and 6.5,
read independently of the implementation's directory or registry.
"""
import copy
import json
import os
import subprocess
import sys
import unittest

import mingmo_core
from mingmo_core.world import World


FORMAL_IDS = {"household", "health", "society", "education", "production", "trade",
              "transport", "governance", "justice", "politics", "information", "nature"}


def plugin(name, initial, handle, accepts=None, params=None, version=1):
    from mingmo_core.domain_kernel import DomainRule
    return DomainRule(name, version, initial, handle, accepts or {}, params or {})


def roundtrip(world, registry=None):
    return World.from_snapshot(json.loads(json.dumps(world.snapshot())), registry=registry)


def demo_rule(version=1, params=None):
    def initial(data):
        return {"cycles": 0, "balance": data["opening"], "history": []}

    def handle(ctx, action, payload):
        if action not in ("start", "cycle"):
            return ctx.reject("unknown demonstration action")
        ctx.state["cycles"] += 1
        ctx.state["history"].append(ctx.day)
        ctx.fact("demo_balance", {"balance": ctx.state["balance"]})
        ctx.schedule("cycle", {}, delay=5, key=f"next/{ctx.state['cycles']}")
    return plugin("demo13", initial, handle, params=params or {"opening": 7}, version=version)


class DomainCompositionTests(unittest.TestCase):
    def test_catalog_preserves_eleven_r5_domains_plus_nature_without_counting_adapter(self):
        from mingmo_core.domain_catalog import build_domain_catalog, validate_domain_catalog
        catalog = build_domain_catalog()
        validate_domain_catalog(catalog)
        formal = {key for key, item in catalog.items() if item["formal_domain"]}
        self.assertEqual(formal, FORMAL_IDS)
        self.assertIn("regional_economy", catalog)
        self.assertFalse(catalog["regional_economy"]["formal_domain"])
        for key in FORMAL_IDS:
            self.assertEqual(catalog[key]["version"], 1)
            self.assertEqual(set(catalog[key]["capabilities"]),
                             {"autonomous", "economic_facts_connected", "contract_only"})

    def test_catalog_rejects_bad_version_orphans_and_duplicate_state_ownership(self):
        from mingmo_core.domain_catalog import build_domain_catalog, validate_domain_catalog
        original = build_domain_catalog()
        cases = []
        damaged = copy.deepcopy(original)
        damaged["health"]["version"] = True
        cases.append(("boolean-version", damaged))
        damaged = copy.deepcopy(original)
        damaged["health"]["dependencies"].append("missing_domain")
        cases.append(("orphan-dependency", damaged))
        damaged = copy.deepcopy(original)
        damaged["health"]["state_types"].append(dict(name="water_stocks", owner="health", binding="health/water"))
        cases.append(("two-owners", damaged))
        damaged = copy.deepcopy(original)
        damaged["household"]["state_types"][0] = {
            **damaged["household"]["state_types"][0], "binding": "household/copied_residents"}
        cases.append(("projection-copies-balance", damaged))
        damaged = copy.deepcopy(original)
        damaged["health"]["runtime_handlers"] = []
        cases.append(("autonomy-without-handler", damaged))
        damaged = copy.deepcopy(original)
        damaged["nature"]["emits"][0]["target"] = "missing_holder"
        cases.append(("no-request-recipient", damaged))
        for label, catalog in cases:
            with self.subTest(label=label), self.assertRaises(ValueError):
                validate_domain_catalog(catalog)
        self.assertEqual(build_domain_catalog(), original)

    def test_declared_runtime_bindings_resolve_to_actual_authoritative_state(self):
        world = World.open_world()
        for domain, entry in world.kernel_state["catalog"].items():
            for declaration in entry["state_types"]:
                binding = declaration["binding"]
                if binding is None:
                    continue  # An explicitly unimplemented state contract is not a live balance.
                with self.subTest(domain=domain, binding=binding):
                    owner, field = binding.split("/", 1)
                    self.assertEqual(declaration["owner"], owner)
                    self.assertIn(owner, world.domain_state)
                    actual = world.regional_state if owner == "regional_economy" else world.domain_state[owner]
                    self.assertIn(field, actual)

    def test_formal_bindings_run_together_and_report_their_actual_implementation_grade(self):
        world = World.open_world()
        catalog = world.kernel_state["catalog"]
        self.assertTrue(FORMAL_IDS <= set(catalog))
        world.advance_to(40)
        registered = set(world.domain_state)
        for domain in FORMAL_IDS:
            with self.subTest(domain=domain):
                entry = catalog[domain]
                self.assertFalse(entry["capabilities"]["contract_only"], "metadata alone is not a running mechanism")
                projected = domain in {"production", "trade", "transport", "politics"}
                self.assertEqual(entry["capabilities"]["autonomous"], not projected)
                if projected:
                    self.assertTrue(entry["capabilities"]["economic_facts_connected"])
                    self.assertEqual(entry["runtime_handlers"], ["regional_economy"])
                handlers = set(entry["runtime_handlers"])
                self.assertTrue(handlers)
                self.assertTrue(handlers <= registered)
                dates = {item["day"] for item in world.kernel_state["transactions"].values()
                         if item["owner"] in handlers and item["status"] not in ("rejected", "failed")}
                # The household initiates finite requests once; the independently
                # held office/health results are checked below, not relabelled as
                # repeated household decisions or complete household simulation.
                self.assertGreaterEqual(len(dates), 1 if domain == "household" else 2)

    def test_source_intent_is_settled_only_by_independent_holder_then_known_after_message(self):
        def source_initial(params):
            return {"requested": False}

        def source(ctx, action, payload):
            if action == "start":
                ctx.state["requested"] = True
                ctx.send("demo_holder", "withdraw", {"amount": 5}, delay=2, key="withdraw")

        def holder_initial(params):
            return {"balance": 10, "settled": 0}

        def holder(ctx, action, payload):
            if action == "start":
                return
            if action != "withdraw" or ctx.state["balance"] < payload["amount"]:
                return ctx.reject("insufficient owned balance")
            ctx.state["balance"] -= payload["amount"]
            ctx.state["settled"] += payload["amount"]
            ctx.fact("demo_custody_settled", {"amount": payload["amount"]})
            ctx.notify("demo_reader", "demo_transfer_confirmed", {"amount": payload["amount"]},
                       delay=2, key="receipt")
        registry = (plugin("demo_source", source_initial, source),
                    plugin("demo_holder", holder_initial, holder, {"withdraw": ("demo_source",)}))
        world = World.open_world(registry=registry)
        world.advance_to(2)
        self.assertTrue(world.domain_state["demo_source"]["requested"])
        self.assertEqual(world.domain_state["demo_holder"], {"balance": 10, "settled": 0})
        self.assertEqual(world.view("demo_reader")["inbox"], [])
        world.advance_to(3)
        self.assertEqual(world.domain_state["demo_holder"], {"balance": 5, "settled": 5})
        intents = [item for item in world.kernel_state["intents"].values()
                   if item["target"] == "demo_holder" and item["action"] == "withdraw"]
        self.assertEqual(len(intents), 1)
        self.assertEqual((intents[0]["sender"], intents[0]["created"], intents[0]["due"], intents[0]["status"]),
                         ("demo_source", 1, 3, "accepted"))
        self.assertTrue(intents[0]["cause"])
        world = roundtrip(world, registry)
        world.advance_to(4)
        self.assertEqual(world.view("demo_reader")["inbox"], [])
        world.advance_to(5)
        self.assertIn("demo_transfer_confirmed", json.dumps(world.view("demo_reader")["inbox"]))
        self.assertEqual(world.view("other_reader")["inbox"], [])
        before = world.snapshot()
        world.advance_to(5)
        self.assertEqual(world.snapshot(), before)

    def test_registered_intruder_cannot_impersonate_a_declared_sender(self):
        def initial(params):
            return {"balance": 9}

        def holder(ctx, action, payload):
            if action == "withdraw":
                ctx.state["balance"] -= payload["amount"]

        def authorized(ctx, action, payload):
            return

        def intruder(ctx, action, payload):
            if action == "start":
                ctx.send("strict_holder", "withdraw", {"amount": 9, "sender": "authorized_sender"},
                         delay=1, key="forged-authority")
        registry = (plugin("strict_holder", initial, holder, {"withdraw": ("authorized_sender",)}),
                    plugin("authorized_sender", initial, authorized), plugin("intruder", initial, intruder))
        world = World.open_world(registry=registry)
        world.advance_to(3)
        self.assertEqual(world.domain_state["strict_holder"]["balance"], 9)
        attempts = [item for item in world.kernel_state["intents"].values()
                    if item["sender"] == "intruder" and item["target"] == "strict_holder"]
        self.assertEqual(len(attempts), 1)
        self.assertEqual(attempts[0]["status"], "rejected")

    def test_two_requests_share_one_owned_balance_and_cannot_both_spend_it(self):
        def source_initial(params):
            return {}

        def source(ctx, action, payload):
            if action == "start":
                for key in ("first", "second"):
                    ctx.send("shared_holder", "withdraw", {"amount": 5}, delay=2, key=key)

        def holder_initial(params):
            return {"balance": 7, "paid": 0}

        def holder(ctx, action, payload):
            if action == "start":
                return
            if ctx.state["balance"] < payload["amount"]:
                return ctx.reject("balance already committed")
            ctx.state["balance"] -= payload["amount"]
            ctx.state["paid"] += payload["amount"]
            ctx.fact("shared_payment", {"amount": payload["amount"]})
        registry = (plugin("shared_source", source_initial, source),
                    plugin("shared_holder", holder_initial, holder, {"withdraw": ("shared_source",)}))
        world = World.open_world(registry=registry)
        world.advance_to(2)
        resumed = roundtrip(world, registry)
        world.advance_to(4)
        resumed.advance_to(4)
        self.assertEqual(resumed.snapshot(), world.snapshot())
        self.assertEqual(world.domain_state["shared_holder"], {"balance": 2, "paid": 5})
        statuses = [item["status"] for item in world.kernel_state["intents"].values()
                    if item["target"] == "shared_holder" and item["action"] == "withdraw"]
        self.assertCountEqual(statuses, ["accepted", "rejected"])

    def test_callback_failure_publishes_nothing_and_same_world_can_save_reload_and_retry(self):
        injected = {"fail": True}

        def initial(params):
            return {"commits": 0}

        def handle(ctx, action, payload):
            if action == "start":
                ctx.state["commits"] += 1
                ctx.fact("demo_atomic_commit", {"amount": 1})
                ctx.notify("fault_reader", "demo_atomic_notice", {}, delay=1, key="notice")
                ctx.schedule("settled", {}, delay=1, key="settled")
                if injected["fail"]:
                    raise RuntimeError("injected after staged state, fact and messages")
        registry = (plugin("aaa_fault", initial, handle),)
        world = World.open_world(registry=registry)
        before = world.snapshot()
        with self.assertRaises(RuntimeError):
            world.advance_to(1)
        self.assertEqual(world.snapshot(), before)
        resumed = roundtrip(world, registry)
        injected["fail"] = False
        world.advance_to(3)
        resumed.advance_to(3)
        self.assertEqual(world.snapshot(), resumed.snapshot())
        self.assertEqual(world.domain_state["aaa_fault"]["commits"], 1)
        self.assertEqual(sum(item["topic"] == "demo_atomic_commit" for item in world.kernel_state["facts"]), 1)
        self.assertEqual(len(world.view("fault_reader")["inbox"]), 1)

    def test_demo13_adds_only_runtime_registration_and_preserves_existing_world(self):
        extra = demo_rule()
        base = World.open_world()
        extended = World.open_world(registry=(extra,))
        self.assertEqual(set(extended.domain_state), set(base.domain_state) | {"demo13"})
        self.assertEqual(extended.kernel_state["catalog"], base.kernel_state["catalog"])
        base.advance_to(35)
        extended.advance_to(35)
        self.assertEqual({key: value for key, value in extended.domain_state.items() if key != "demo13"}, base.domain_state)
        self.assertEqual(extended.regional_state, base.regional_state)
        self.assertEqual(extended.domain_state["demo13"],
                         {"balance": 7, "cycles": 7, "history": [1, 6, 11, 16, 21, 26, 31]})
        self.assertEqual(len(extended.events), len({event.id for event in extended.events.values()}))
        pending = {key: item["due"] for key, item in extended.kernel_state["intents"].items()
                   if item["status"] == "pending"}
        queued = [event for event in extended.events.values() if event.kind == "domain_delivery"]
        self.assertEqual(len(queued), len(pending))
        self.assertEqual({event.ref: event.due for event in queued}, pending)
        partial = World.open_world(registry=(extra,))
        for day in (2, 6, 12, 20, 35):
            partial.advance_to(day)
            partial = roundtrip(partial, (extra,))
        self.assertEqual(partial.snapshot(), extended.snapshot())

    def test_registry_rejects_duplicate_names_and_snapshot_version_or_parameter_changes(self):
        extra = demo_rule()
        with self.assertRaises(ValueError):
            World.open_world(registry=(extra, extra))
        world = World.open_world(registry=(extra,))
        world.advance_to(8)
        snapshot = world.snapshot()
        for registry in (None, (demo_rule(version=2),), (demo_rule(params={"opening": 8}),)):
            with self.subTest(registry=registry), self.assertRaises(ValueError):
                World.from_snapshot(copy.deepcopy(snapshot), registry=registry)
        self.assertEqual(world.snapshot(), snapshot)

    def test_changed_immutable_closure_is_not_the_same_registered_executable(self):
        def closed_rule(value):
            def initial(params):
                return {"policy": None}

            def handle(ctx, action, payload):
                if action == "start":
                    ctx.state["policy"] = value
            return plugin("closed_policy", initial, handle)
        for original, changed in ((5, 6), (1, True)):
            with self.subTest(original=original, changed=changed):
                first = closed_rule(original)
                world = World.open_world(registry=(first,))
                # At day zero replayed balances cannot reveal a changed future
                # callback. The registry must lock its immutable configuration.
                snapshot = world.snapshot()
                with self.assertRaises(ValueError):
                    World.from_snapshot(snapshot, registry=(closed_rule(changed),))
                self.assertEqual(roundtrip(world, (first,)).snapshot(), snapshot)

    def test_water_has_named_stocks_and_closes_with_real_evaporation_and_irrigation(self):
        world = World.open_world(shock=True)
        world.advance_to(31)
        nature = world.domain_state["nature"]
        self.assertEqual(set(nature["water_stocks"]), {"wei_headwater", "wei_irrigation"})
        entries = nature["water_ledger"]
        self.assertEqual(len(entries), 4)
        for row in entries.values():
            self.assertEqual(row["source_before"] + row["recharge"] - row["source_evaporation"] - row["moved"], row["source_after"])
            self.assertEqual(row["canal_before"] + row["moved"] - row["canal_evaporation"] - row["irrigated"], row["canal_after"])
            self.assertEqual(row["source_before"] + row["canal_before"] + row["recharge"],
                             row["source_after"] + row["canal_after"] + row["source_evaporation"]
                             + row["canal_evaporation"] + row["irrigated"])
        dry = entries["4"]
        self.assertEqual((dry["source_before"], dry["recharge"], dry["source_evaporation"], dry["moved"],
                          dry["canal_evaporation"], dry["irrigated"], dry["field_need"], dry["yield_percent"]),
                         (2, 2, 1, 3, 1, 2, 10, 20))
        self.assertEqual(nature["water_stocks"], {"wei_headwater": 0, "wei_irrigation": 0})

    def test_two_households_need_independent_office_capacity_and_actual_health_service(self):
        world = World.open_world()
        world.advance_to(2)
        self.assertEqual(world.domain_state["governance"]["decisions"], {})
        self.assertEqual(world.domain_state["health"]["cases"]["reedbank_care"]["status"], "waiting")
        world.advance_to(3)
        first = world.domain_state["governance"]["decisions"]["reedbank_care"]
        self.assertTrue(first["accepted"])
        self.assertEqual((first["day"], first["reason"]), (3, "slot_reserved"))
        self.assertEqual(world.domain_state["governance"]["office"]["remaining_slots"], 0)
        self.assertEqual(world.view("xian_reedbank_households")["inbox"], [])
        world.advance_to(4)
        second = world.domain_state["governance"]["decisions"]["northfield_care"]
        self.assertFalse(second["accepted"])
        self.assertEqual((second["day"], second["reason"]), (4, "no_service_slot"))
        world.advance_to(6)
        self.assertEqual(world.domain_state["health"]["cases"]["reedbank_care"]["started"], 6)
        self.assertEqual(world.view("xian_reedbank_households")["inbox"], [])
        world.advance_to(7)
        self.assertIn("care_decision", json.dumps(world.view("xian_reedbank_households")["inbox"]))
        self.assertEqual(world.view("xian_northfield_households")["inbox"], [])
        world.advance_to(8)
        self.assertIn("care_decision", json.dumps(world.view("xian_northfield_households")["inbox"]))
        world.advance_to(13)
        recovered = world.domain_state["health"]["cases"]["reedbank_care"]
        self.assertEqual((recovered["status"], recovered["finished"]), ("recovered", 13))
        self.assertNotIn("care_completed", json.dumps(world.view("xian_reedbank_households")["inbox"]))
        world.advance_to(17)
        self.assertIn("care_completed", json.dumps(world.view("xian_reedbank_households")["inbox"]))

    def test_completed_care_changes_real_labor_and_yield_after_delivered_capacity(self):
        care = World.open_world(shock=False)
        no_slot = World.open_world(shock=False, domain_options={"governance": {"care_slots": 0}})
        for world in (care, no_slot):
            world.advance_to(10)
            self.assertEqual(world.domain_state["regional_economy"]["labor_factor"]["xian"]["percent"], 70)
        care.advance_to(13)
        self.assertEqual(care.domain_state["regional_economy"]["labor_factor"]["xian"]["percent"], 70)
        care.advance_to(14)
        self.assertEqual(care.domain_state["regional_economy"]["labor_factor"]["xian"]["percent"], 90)
        for world in (care, no_slot):
            world.advance_to(20)
        actual = care.regional_state["accounts"]["xian"]
        unmet = no_slot.regional_state["accounts"]["xian"]
        self.assertEqual(actual["people"], unmet["people"])
        self.assertEqual(actual["need"], unmet["need"])
        self.assertGreater(actual["able_workers"], unmet["able_workers"])
        self.assertGreater(actual["last_yield"], unmet["last_yield"])

    def test_education_appointment_ruling_execution_and_party_knowledge_are_distinct(self):
        world = World.open_world()
        world.advance_to(2)
        self.assertEqual(len(world.domain_state["education"]["students"]), 1)
        self.assertEqual(world.domain_state["education"]["qualifications"], {})
        self.assertEqual(world.domain_state["society"]["appointments"], {})
        self.assertEqual(world.domain_state["justice"]["cases"], {})
        world.advance_to(3)
        case_id, case = next(iter(world.domain_state["justice"]["cases"].items()))
        record, claimant = case["record"], case["who"]
        self.assertIsNone(case["ruling"])
        world.advance_to(4)
        self.assertEqual(len(world.domain_state["education"]["qualifications"]), 1)
        self.assertEqual(world.domain_state["society"]["appointments"], {})
        world.advance_to(5)
        self.assertEqual(len(world.domain_state["society"]["appointments"]), 1)
        self.assertEqual(world.domain_state["governance"]["registrars"], {})
        self.assertEqual(world.domain_state["justice"]["cases"][case_id]["outcome"], "awaiting_execution")
        self.assertEqual(world.domain_state["governance"]["civil_register"][record], "disputed")
        world.advance_to(6)
        self.assertEqual(len(world.domain_state["governance"]["registrars"]), 1)
        self.assertEqual(world.domain_state["governance"]["civil_register"][record], "disputed")
        world.advance_to(7)
        self.assertEqual(world.domain_state["governance"]["civil_register"][record], "confirmed")
        self.assertEqual(world.domain_state["justice"]["cases"][case_id]["outcome"], "awaiting_execution")
        world = roundtrip(world)
        world.advance_to(9)
        self.assertEqual(world.domain_state["justice"]["cases"][case_id]["outcome"], "fulfilled")
        self.assertNotIn("case_disposition", json.dumps(world.view(claimant)["inbox"]))
        world.advance_to(11)
        self.assertIn("case_disposition", json.dumps(world.view(claimant)["inbox"]))

    def test_composed_named_groups_do_not_duplicate_resident_people_or_held_assets(self):
        world = World.open_world()
        opening = world.conservation()
        expected = {"grain": opening["grain"] - opening["produced"] + opening["consumed"],
                    "silver": opening["silver"], "people": opening["people"]}
        for day in range(181):
            world.advance_to(day)
            values = world.conservation()
            self.assertEqual(values["grain"] - values["produced"] + values["consumed"], expected["grain"])
            self.assertEqual(values["silver"], expected["silver"])
            self.assertEqual(values["people"], expected["people"])
            in_transit = sum(item["people"] for item in world.regional_state["transfers"].values()
                             if item["arrived"] is None)
            self.assertEqual(sum(item["people"] for item in world.regional_state["accounts"].values())
                             + in_transit, expected["people"])
        owners = {account["holder"] for account in world.regional_state["accounts"].values()}
        for group in world.domain_state["household"]["households"].values():
            self.assertIn(group["resident_account"], owners)
        for npc in world.domain_state["society"]["custom_npcs"].values():
            self.assertIn(npc["population_account"], owners)
        corrupted = world.snapshot()
        migration = next(item for item in corrupted["regional_state"]["transfers"].values()
                         if item["kind"] == "migration")
        migration["people"] += 1
        with self.assertRaises(ValueError):
            World.from_snapshot(corrupted)

    def test_unmoved_water_is_real_stock_and_cannot_be_used_as_irrigation(self):
        normal = World.open_world(shock=False)
        blocked = World.open_world(shock=False, domain_options={"nature": {"flow_capacity": 0}})
        blocked.advance_to(1)
        water = blocked.domain_state["nature"]
        self.assertEqual(water["water_stocks"], {"wei_headwater": 13, "wei_irrigation": 0})
        self.assertEqual(water["water_ledger"]["1"]["irrigated"], 0)
        for world in (normal, blocked):
            world.advance_to(10)
        self.assertEqual(blocked.regional_state["accounts"]["xian"]["last_yield"], 0)
        self.assertGreater(normal.regional_state["accounts"]["xian"]["last_yield"], 0)

    def test_only_nature_can_deliver_a_yield_factor_to_the_economic_holder(self):
        def initial(params):
            return {}

        def handle(ctx, action, payload):
            if action == "start":
                ctx.send("regional_economy", "yield_factor", {"region": "xian", "percent": 0, "expires": 30},
                         delay=1, key="unauthorized-weather")
                ctx.send("nature", "irrigate", {}, delay=1, key="unauthorized-water")
        world = World.open_world(shock=False, registry=(plugin("fake_weather", initial, handle),))
        world.advance_to(3)
        attempts = [item for item in world.kernel_state["intents"].values() if item["sender"] == "fake_weather"
                    and item["target"] in ("nature", "regional_economy")]
        self.assertEqual(len(attempts), 2)
        self.assertTrue(all(item["status"] == "rejected" for item in attempts))
        self.assertEqual(world.domain_state["regional_economy"]["yield_factor"]["xian"]["percent"], 100)
        self.assertEqual(len(world.domain_state["nature"]["water_ledger"]), 1)

    def test_same_world_seed_replays_and_different_seed_changes_actual_economic_facts(self):
        first = World.open_world(shock=False, seed=7)
        resumed = World.open_world(shock=False, seed=7)
        other = World.open_world(shock=False, seed=19)
        first.advance_to(60)
        for day in (1, 12, 31, 60):
            resumed.advance_to(day)
            resumed = roundtrip(resumed)
        other.advance_to(60)
        self.assertEqual(resumed.snapshot(), first.snapshot())
        self.assertNotEqual(other.regional_state["accounts"], first.regional_state["accounts"])
        for seed in (True, -1, 1.5, "7", 2 ** 63):
            with self.subTest(seed=seed), self.assertRaises(ValueError):
                World.open_world(seed=seed)

    def test_composed_save_rejects_premature_knowledge_invented_facts_and_missing_work(self):
        world = World.open_world()
        world.advance_to(4)
        original = world.snapshot()
        self.assertEqual(original["schema"], 4)
        cases = []
        damaged = copy.deepcopy(original)
        damaged["kernel"]["observations"]["unnotified_household"] = [
            {"topic": "care_completed", "day": 4, "payload": {"finished": 13}}]
        cases.append(("early-knowledge", damaged))
        damaged = copy.deepcopy(original)
        damaged["kernel"]["states"]["nature"]["water_stocks"]["wei_headwater"] += 1
        cases.append(("invented-water", damaged))
        damaged = copy.deepcopy(original)
        damaged["regional_state"]["accounts"]["xian"]["grain"] += 1
        cases.append(("invented-grain", damaged))
        damaged = copy.deepcopy(original)
        damaged["events"].pop()
        cases.append(("lost-pending-event", damaged))
        damaged = copy.deepcopy(original)
        damaged["processed"].pop()
        cases.append(("lost-committed-event", damaged))
        damaged = copy.deepcopy(original)
        pending = next(item for item in damaged["kernel"]["intents"].values()
                       if item["kind"] == "observe" and item["status"] == "pending")
        pending["status"] = "delivered"
        cases.append(("future-notice-marked-delivered", damaged))
        for label, snapshot in cases:
            with self.subTest(label=label), self.assertRaises(ValueError):
                World.from_snapshot(snapshot)
        self.assertEqual(world.snapshot(), original)

    def test_normal_customs_have_local_practices_and_real_followup_without_special_events(self):
        world = World.open_world(shock=False)
        world.advance_to(1)
        society = world.domain_state["society"]
        self.assertNotEqual(society["local_customs"]["xian"]["practice"],
                            society["local_customs"]["songjiang"]["practice"])
        self.assertEqual(len(society["custom_plans"]), 2)
        self.assertTrue(all(plan["purpose"] == "ordinary_mutual_aid" and plan["source_id"] is None
                            and plan["future_day"] > plan["created"] for plan in society["custom_plans"].values()))
        self.assertEqual(world.domain_state["governance"]["mutual_aid_decisions"], {})
        world.advance_to(90)
        society = world.domain_state["society"]
        self.assertEqual(society["conditional_events"], {})
        self.assertEqual(society["condition_reports"], {})
        self.assertGreater(len(society["custom_plans"]), 2)
        completed_regions = {item["region"] for item in world.domain_state["governance"]["mutual_aid_decisions"].values()
                             if item["status"] == "completed"}
        self.assertEqual(completed_regions, {"xian", "songjiang"})

    def test_actual_shortage_message_drives_local_response_and_foreign_verification(self):
        world = World.open_world(shock=True, seed=0)
        silent = World.open_world(shock=True, seed=0, domain_options={"nature": {"signal_enabled": False}})
        source = "wei_irrigation/4"
        xian, songjiang = "customs:xian:organizer", "customs:songjiang:organizer"
        world.advance_to(32)
        self.assertNotIn(source, world.domain_state["society"]["condition_reports"])
        world.advance_to(33)
        society = world.domain_state["society"]
        entry = society["condition_reports"][source]
        water = world.domain_state["nature"]["water_ledger"]["4"]
        self.assertEqual((entry["received"], entry["report"]["observed"], entry["report"]["available"],
                          entry["report"]["required"], entry["report"]["severity"]),
                         (33, 31, water["irrigated"], water["field_need"], water["field_need"] - water["irrigated"]))
        self.assertTrue(society["custom_npcs"][xian]["known_conditions"][source]["verified"])
        self.assertNotIn(source, society["custom_npcs"][songjiang]["known_conditions"])
        self.assertTrue(society["conditional_events"])
        world.advance_to(42)
        society = world.domain_state["society"]
        foreign = society["custom_npcs"][songjiang]
        original_local_plan = foreign["current_plan"]
        self.assertFalse(foreign["known_conditions"][source]["verified"])
        self.assertIsNone(foreign["known_conditions"][source]["verified_at"])
        self.assertEqual(society["custom_plans"][original_local_plan]["purpose"], "ordinary_mutual_aid")
        world.advance_to(47)
        self.assertFalse(world.domain_state["society"]["custom_npcs"][songjiang]["known_conditions"][source]["verified"])
        world = roundtrip(world)
        world.advance_to(48)
        foreign = world.domain_state["society"]["custom_npcs"][songjiang]
        self.assertTrue(foreign["known_conditions"][source]["verified"])
        self.assertEqual(foreign["known_conditions"][source]["verified_at"], 48)
        self.assertEqual(foreign["current_plan"], original_local_plan, "verification does not cancel a local guild commitment")
        world.advance_to(90)
        silent.advance_to(90)
        silent_water, signalled_water = silent.domain_state["nature"], world.domain_state["nature"]
        self.assertEqual(silent_water["water_stocks"], signalled_water["water_stocks"])
        physical = ("source_before", "canal_before", "recharge", "source_evaporation", "moved",
                    "canal_evaporation", "irrigated", "field_need", "source_after", "canal_after", "yield_percent")
        self.assertEqual(set(silent_water["water_ledger"]), set(signalled_water["water_ledger"]))
        for period, entry in signalled_water["water_ledger"].items():
            self.assertEqual({key: entry[key] for key in physical},
                             {key: silent_water["water_ledger"][period][key] for key in physical})
        self.assertEqual(silent.domain_state["society"]["condition_reports"], {})
        self.assertEqual(silent.domain_state["society"]["conditional_events"], {})
        events = list(world.domain_state["society"]["conditional_events"].values())
        self.assertEqual(len(events), len({(item["actor"], item["source_id"]) for item in events}))
        self.assertTrue(all(item["verified"] and item["received"] > item["observed"] for item in events))

    def test_revised_plan_cannot_reuse_old_departure_and_service_completion_releases_original_slot(self):
        actor = "customs:xian:organizer"
        world = World.open_world(shock=True, seed=0)
        world.advance_to(1)
        society = world.domain_state["society"]
        old_id = society["custom_npcs"][actor]["current_plan"]
        old_due = society["custom_plans"][old_id]["future_day"]
        world.advance_to(33)
        society = world.domain_state["society"]
        self.assertEqual(society["custom_plans"][old_id]["status"], "superseded")
        plan_id = society["custom_npcs"][actor]["current_plan"]
        plan = society["custom_plans"][plan_id]
        self.assertNotEqual(plan_id, old_id)
        self.assertEqual(plan["purpose"], "water_shortage_assistance")
        self.assertEqual(plan["source_id"], "wei_irrigation/4")
        self.assertGreater(plan["future_day"], plan["created"])
        world.advance_to(plan["earliest_service"] - 1)
        self.assertNotIn(plan_id, world.domain_state["governance"]["mutual_aid_decisions"])
        world.advance_to(plan["earliest_service"])
        office = world.domain_state["governance"]["mutual_aid_offices"]["xian"]
        decision = world.domain_state["governance"]["mutual_aid_decisions"][plan_id]
        self.assertTrue(decision["accepted"])
        self.assertEqual(decision["status"], "in_service")
        self.assertEqual(office["remaining_slots"], office["slots"] - 1)
        finishes = decision["finishes"]
        self.assertGreater(finishes, decision["decided"])
        world.advance_to(finishes - 1)
        self.assertIsNone(world.domain_state["governance"]["mutual_aid_decisions"][plan_id]["completed"])
        world.advance_to(finishes)
        finished = world.domain_state["governance"]["mutual_aid_decisions"][plan_id]
        self.assertEqual((finished["status"], finished["completed"], finished["released_slots"]), ("completed", finishes, 1))
        self.assertEqual(finished["release_after"], finished["release_before"] + 1)
        self.assertEqual(world.domain_state["governance"]["mutual_aid_offices"]["xian"]["remaining_slots"], office["slots"])
        self.assertFalse(any(item["topic"] == "custom_outcome" and item["payload"]["plan_id"] == plan_id
                             for item in world.view(actor)["inbox"]))
        world = roundtrip(world)
        world.advance_to(finishes + 2)
        self.assertEqual(world.domain_state["society"]["custom_plans"][plan_id]["status"], "performed")
        self.assertFalse(any(item["topic"] == "custom_outcome" and item["payload"]["plan_id"] == plan_id
                             for item in world.view(actor)["inbox"]))
        world.advance_to(max(old_due, finishes + 3))
        self.assertTrue(any(item["topic"] == "custom_outcome" and item["payload"]["plan_id"] == plan_id
                            for item in world.view(actor)["inbox"]))
        self.assertNotIn(old_id, world.domain_state["governance"]["mutual_aid_decisions"])
        self.assertFalse(any(item["target"] == "governance" and item["action"] == "custom_assistance"
                             and item["payload"].get("plan_id") == old_id
                             for item in world.kernel_state["intents"].values()))
        self.assertTrue(any(item["topic"] == "custom_plan_skipped" and item["payload"].get("plan_id") == old_id
                            for item in world.kernel_state["facts"]))

    def test_customs_seed_changes_real_future_actions_and_finite_slots_recur_across_year(self):
        first = World.open_world(shock=True, seed=0)
        other = World.open_world(shock=True, seed=1)
        for world, seed in ((first, 0), (other, 1)):
            self.assertEqual(world.kernel_state["registry"]["society"]["params"]["world_seed"], seed)
            world.advance_to(90)
        def behavior(world):
            return sorted((plan["actor"], plan["purpose"], plan["future_day"])
                          for plan in world.domain_state["society"]["custom_plans"].values())
        self.assertNotEqual(behavior(first), behavior(other), "different IDs alone do not prove a different plan")
        first.advance_to(450)
        resumed = World.open_world(shock=True, seed=0)
        for day in (32, 34, 43, 61, 100, 366, 450):
            resumed.advance_to(day)
            resumed = roundtrip(resumed)
        self.assertEqual(resumed.snapshot(), first.snapshot())
        self.assertTrue(any(plan["created"] > 365 for plan in first.domain_state["society"]["custom_plans"].values()))
        running = World.open_world(shock=True, seed=0)
        initial = running.conservation()
        for day in range(451):
            running.advance_to(day)
            governance = running.domain_state["governance"]
            for region, office in governance["mutual_aid_offices"].items():
                reserved = sum(item["requested_slots"] for item in governance["mutual_aid_decisions"].values()
                               if item["region"] == region and item["status"] == "in_service")
                self.assertEqual(office["remaining_slots"] + reserved, office["slots"])
                self.assertGreaterEqual(office["remaining_slots"], 0)
            actual = running.conservation()
            self.assertEqual(actual["grain"] - actual["produced"] + actual["consumed"],
                             initial["grain"] - initial["produced"] + initial["consumed"])
            self.assertEqual(actual["silver"], initial["silver"])
            self.assertEqual(actual["people"], initial["people"])

    def test_registered_foreign_domain_cannot_fabricate_a_water_condition(self):
        def initial(params):
            return {}

        def handle(ctx, action, payload):
            if action == "start":
                ctx.send("society", "receive_condition_report",
                         {"source_id": "wei_irrigation/4", "region": "xian", "observed": 1,
                          "kind": "water_shortage", "severity": 10, "available": 0, "required": 10},
                         delay=1, key="invented-shortage")
        world = World.open_world(shock=False, registry=(plugin("fake_reporter", initial, handle),))
        world.advance_to(10)
        self.assertEqual(world.domain_state["society"]["condition_reports"], {})
        self.assertEqual(world.domain_state["society"]["conditional_events"], {})
        attempts = [item for item in world.kernel_state["intents"].values()
                    if item["sender"] == "fake_reporter" and item["action"] == "receive_condition_report"]
        self.assertEqual(len(attempts), 1)
        self.assertEqual(attempts[0]["status"], "rejected")

    def test_checkpoint_crosses_process_hash_seeds_without_changing_rule_identity(self):
        script = r'''
import json, sys, mingmo_core
request = json.load(sys.stdin)
mingmo_core.__path__[:] = request["package_paths"]
from mingmo_core.world import World
world = World.open_world(seed=7) if request["snapshot"] is None else World.from_snapshot(request["snapshot"])
world.advance_to(request["day"])
print(json.dumps(world.snapshot(), sort_keys=True))
'''
        def process(hash_seed, day, snapshot=None):
            env = dict(os.environ, PYTHONHASHSEED=str(hash_seed))
            request = dict(package_paths=list(mingmo_core.__path__), snapshot=snapshot, day=day)
            result = subprocess.run([sys.executable, "-B", "-c", script],
                                    input=json.dumps(request), text=True, capture_output=True,
                                    env=env, timeout=30, check=False)
            self.assertEqual(result.returncode, 0, result.stderr)
            return json.loads(result.stdout)
        saved = process(1, 18)
        resumed = process(4, 40, saved)
        whole = process(1, 40)
        self.assertEqual(resumed, whole)


if __name__ == "__main__":
    unittest.main()
