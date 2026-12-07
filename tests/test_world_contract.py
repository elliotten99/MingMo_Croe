"""Black-box acceptance for the single-world Issue #2 contract.

All quantities and buyer conditions are explicit synthetic fixture data.
"""
import copy
import json
import unittest

from mingmo_core.contracts import OrderSpec, Permit, WorkerConsent
from mingmo_core.world import World


def make_world(work=1, material=2, *, allow_partial=False, auto_accept=False,
               auto_ship=True, buyer_use="set"):
    world = World({"west": 4, "town": material, "east": 0},
                  controllers={"west": "source", "town": "maker", "east": "buyer"})
    workers = tuple(f"local-{i}" for i in range(work))
    for worker_id in workers:
        world.add_worker(worker_id, "town")
    world.add_worker("reserve", "west")
    world.add_order(OrderSpec(
        id="order", workshop="town", workshop_actor="maker", buyer="east",
        buyer_actor="buyer", quantity=2, material=material, workers=workers,
        cutoff=4, transit=2, inspection=1, reply=2,
        allow_partial=allow_partial, auto_accept=auto_accept,
        auto_ship=auto_ship, buyer_use=buyer_use))
    return world


def permit(world, resource, *, permit_id="permit", limit=2, valid_from=0,
           expires=20, origin="west", destination="town", grantee="maker"):
    grantor = world.controllers[origin]
    value = Permit(permit_id, grantor, grantee, origin, destination, resource,
                   limit, valid_from, expires)
    world.grant(value, actor=grantor)
    return value


def consent(world, *, consent_id="consent", worker_id="reserve", requester="maker",
            order_id="order", valid_from=0, expires=20):
    value = WorkerConsent(consent_id, worker_id, requester, order_id, valid_from, expires)
    world.consent_worker(value, actor=worker_id)
    return value


def supply(world, resource, *, duration=3, command_id="supply", expires=20,
           consent_expires=20):
    permit(world, resource, expires=expires)
    if resource == "worker":
        consent(world, expires=consent_expires)
        return world.send_worker(command_id, "order", "reserve", duration,
                                 "permit", "maker", "consent")
    return world.send_material(command_id, "order", "west", 1, duration, "permit", "maker")


def roundtrip(world):
    return World.from_snapshot(json.loads(json.dumps(world.snapshot())))


class WorldContractTests(unittest.TestCase):
    def assert_rejected_without_change(self, world, action):
        before = copy.deepcopy(world.snapshot())
        with self.assertRaises(ValueError):
            action()
        self.assertEqual(world.snapshot(), before)

    def test_mirrored_bottlenecks_change_data_only(self):
        for work, material, correct, wrong in ((1, 2, "worker", "material"),
                                               (2, 1, "material", "worker")):
            for resource, expected in ((None, 1), (correct, 2), (wrong, 1)):
                with self.subTest(work=work, material=material, resource=resource):
                    world = make_world(work, material)
                    if resource:
                        supply(world, resource)
                    world.advance_to(4)
                    self.assertEqual(world.facts("order")["produced"], expected)
                    self.assertEqual(world.facts("order")["owed"], 2)

    def test_exact_cutoff_arrivals_are_deferred_for_both_resources(self):
        for work, material, resource in ((1, 2, "worker"), (2, 1, "material")):
            for duration, expected in ((3, 2), (4, 1), (5, 1)):
                with self.subTest(resource=resource, duration=duration):
                    world = make_world(work, material)
                    supply(world, resource, duration=duration)
                    world.advance_to(5)
                    facts = world.facts("order")
                    self.assertEqual(facts["produced"], expected)
                    self.assertEqual(len(facts["ready"]), int(duration < 4))
                    self.assertEqual(len(facts["deferred"]), int(duration >= 4))
                    self.assertEqual(world.conservation()["material_and_goods"], 4 + material)
                    if resource == "worker":
                        self.assertEqual(world.workers["reserve"].location, "town")
                        self.assertIsNone(world.workers["reserve"].assigned_to)

    def test_permit_must_still_be_valid_at_cutoff(self):
        for work, material, resource in ((1, 2, "worker"), (2, 1, "material")):
            for expires in (2, 3, 4):
                with self.subTest(resource=resource, expires=expires):
                    world = make_world(work, material)
                    supply(world, resource, expires=expires)
                    world.advance_to(4)
                    facts = world.facts("order")
                    self.assertEqual(facts["produced"], 1)
                    self.assertEqual(facts["ready"], [])
                    self.assertEqual(len(facts["deferred"]), 1)
                    self.assertEqual(world.conservation()["material_and_goods"], 4 + material)

    def test_worker_dispatch_requires_separate_personal_consent(self):
        world = make_world()
        permit(world, "worker")
        self.assert_rejected_without_change(world, lambda: world.send_worker(
            "send", "order", "reserve", 3, "permit", "maker"))
        value = WorkerConsent("consent", "reserve", "maker", "order", 0, 20)
        self.assert_rejected_without_change(world, lambda: world.consent_worker(value, actor="source"))
        world.consent_worker(value, actor="reserve")
        self.assertTrue(world.send_worker("send", "order", "reserve", 3,
                                          "permit", "maker", "consent"))

    def test_worker_consent_scope_and_dispatch_validity(self):
        for change in (dict(requester="source"), dict(worker_id="other"),
                       dict(order_id="other-order"), dict(valid_from=1)):
            with self.subTest(change=change):
                world = make_world()
                world.add_worker("other", "west")
                world.add_order(OrderSpec("other-order", "town", "maker", "east", "buyer",
                                         2, 0, (), 5, 2, 1, 2))
                permit(world, "worker")
                consent(world, **change)
                self.assert_rejected_without_change(world, lambda: world.send_worker(
                    "send", "order", "reserve", 2, "permit", "maker", "consent"))
        world = make_world()
        permit(world, "worker")
        consent(world, expires=1)
        world.advance_to(1)
        self.assert_rejected_without_change(world, lambda: world.send_worker(
            "send", "order", "reserve", 2, "permit", "maker", "consent"))

    def test_worker_consent_expiry_during_travel_or_at_cutoff_preserves_person(self):
        for expires in (2, 3, 4):
            with self.subTest(expires=expires):
                world = make_world()
                supply(world, "worker", consent_expires=expires)
                world.advance_to(1)
                world = roundtrip(world)
                self.assertIsNone(world.workers["reserve"].location)
                world.advance_to(4)
                self.assertEqual(world.facts("order")["produced"], 1)
                self.assertEqual(world.workers["reserve"].location, "town")
                self.assertIsNone(world.workers["reserve"].assigned_to)
                self.assertEqual(world.conservation()["resident"], 2)

    def test_source_authority_cannot_be_impersonated(self):
        world = make_world()
        value = Permit("permit", "source", "maker", "west", "town", "material", 1, 0, 20)
        self.assert_rejected_without_change(world, lambda: world.grant(value, actor="maker"))
        false_source = Permit("false", "buyer", "maker", "west", "town", "material", 1, 0, 20)
        self.assert_rejected_without_change(world, lambda: world.grant(false_source, actor="buyer"))

    def test_material_scope_quantity_and_validity_are_enforced_before_deduction(self):
        cases = (dict(resource="worker"), dict(resource="material", grantee="source"),
                 dict(resource="material", origin="east"),
                 dict(resource="material", destination="east"),
                 dict(resource="material", valid_from=1))
        for scope in cases:
            with self.subTest(scope=scope):
                world = make_world()
                permit(world, **scope)
                self.assert_rejected_without_change(world, lambda: world.send_material(
                    "send", "order", "west", 1, 3, "permit", "maker"))
        world = make_world()
        permit(world, "material", limit=1)
        self.assert_rejected_without_change(world, lambda: world.send_material(
            "send", "order", "west", 2, 3, "permit", "maker"))
        world.send_material("first", "order", "west", 1, 3, "permit", "maker")
        self.assert_rejected_without_change(world, lambda: world.send_material(
            "second", "order", "west", 1, 3, "permit", "maker"))
        world = make_world()
        permit(world, "material", expires=1)
        world.advance_to(1)
        self.assert_rejected_without_change(world, lambda: world.send_material(
            "send", "order", "west", 1, 2, "permit", "maker"))

    def test_one_worker_cannot_be_dispatched_twice(self):
        world = make_world()
        supply(world, "worker")
        self.assert_rejected_without_change(world, lambda: world.send_worker(
            "second", "order", "reserve", 3, "permit", "maker", "consent"))
        self.assertEqual(world.conservation(), dict(material_and_goods=6, people=2,
                                                    resident=1, travelling=1))

    def test_input_commands_remain_idempotent_after_reload_and_expiry(self):
        for work, material, resource in ((1, 2, "worker"), (2, 1, "material")):
            with self.subTest(resource=resource):
                world = make_world(work, material)
                supply(world, resource, expires=5, consent_expires=5)
                if resource == "worker":
                    repeat = lambda w, duration=3: w.send_worker(
                        "supply", "order", "reserve", duration, "permit", "maker", "consent")
                else:
                    repeat = lambda w, duration=3: w.send_material(
                        "supply", "order", "west", 1, duration, "permit", "maker")
                for day in (0, 2, 10):
                    world.advance_to(day)
                    world = roundtrip(world)
                    before = world.snapshot()
                    self.assertFalse(repeat(world))
                    self.assertEqual(world.snapshot(), before)
                    self.assert_rejected_without_change(world, lambda: repeat(world, 2))
                self.assertEqual(world.permit_used["permit"], 1)

    def test_production_shipping_arrival_acceptance_and_notice_are_distinct(self):
        world = make_world(allow_partial=True, auto_accept=True)
        world.advance_to(4)
        self.assertEqual(world.facts("order")["produced"], 1)
        self.assertEqual(world.facts("order")["in_transit"], 1)
        self.assertEqual(world.facts("order")["owed"], 2)
        world.advance_to(6)
        self.assertEqual(world.facts("order")["at_buyer_unaccepted"], 1)
        self.assertEqual(world.facts("order")["accepted"], 0)
        self.assertEqual(world.facts("order")["owed"], 2)
        world.advance_to(7)
        self.assertEqual(world.facts("order")["accepted"], 1)
        self.assertEqual(world.facts("order")["owed"], 1)
        self.assertEqual(world.view("maker")["orders"]["order"]["confirmed_received"], 0)
        world.advance_to(9)
        self.assertEqual(world.view("maker")["orders"]["order"]["confirmed_received"], 1)

    def test_buyer_use_and_prior_partial_agreement_are_separate_data(self):
        for use, allow_partial, decision, accepted in (("independent", True, "partial", 1),
                                                       ("set", False, "refused", 0),
                                                       ("independent", False, "refused", 0)):
            with self.subTest(use=use, allow_partial=allow_partial):
                world = make_world(buyer_use=use, allow_partial=allow_partial, auto_accept=True)
                world.advance_to(7)
                facts = world.facts("order")
                self.assertEqual(facts["produced"], 1)
                self.assertEqual(facts["in_transit"], 0)
                self.assertEqual(facts["decision"], decision)
                self.assertEqual(facts["accepted"], accepted)
                self.assertEqual(facts["owed"], 2 - accepted)
                self.assertIsNone(world.view("maker")["orders"]["order"]["known_decision"])
                world.advance_to(9)
                self.assertEqual(world.view("maker")["orders"]["order"]["known_decision"], decision)

    def test_full_order_can_be_accepted_without_partial_agreement(self):
        world = make_world(2, 2, auto_accept=True)
        world.advance_to(7)
        self.assertEqual(world.facts("order")["accepted"], 2)
        self.assertEqual(world.facts("order")["owed"], 0)
        self.assertEqual(world.view("maker")["orders"]["order"]["unconfirmed_obligation"], 2)
        world.advance_to(9)
        self.assertEqual(world.view("maker")["orders"]["order"]["unconfirmed_obligation"], 0)

    def test_manual_receipts_reject_early_unauthorized_excess_and_unagreed_partial(self):
        world = make_world(allow_partial=True)
        world.advance_to(5)
        self.assert_rejected_without_change(world, lambda: world.accept_delivery("early", "order", 1, "buyer"))
        world.advance_to(6)
        self.assert_rejected_without_change(world, lambda: world.accept_delivery("false", "order", 1, "maker"))
        self.assert_rejected_without_change(world, lambda: world.accept_delivery("excess", "order", 2, "buyer"))
        self.assert_rejected_without_change(world, lambda: world.accept_delivery("zero", "order", 0, "buyer"))
        world = make_world()
        world.advance_to(6)
        self.assert_rejected_without_change(world, lambda: world.accept_delivery("partial", "order", 1, "buyer"))

    def test_manual_acceptance_receipt_is_idempotent_across_notice_and_reload(self):
        world = make_world(allow_partial=True)
        world.advance_to(6)
        self.assertTrue(world.accept_delivery("receipt", "order", 1, "buyer"))
        for day in (6, 7, 8, 10):
            world.advance_to(day)
            world = roundtrip(world)
            before = world.snapshot()
            self.assertFalse(world.accept_delivery("receipt", "order", 1, "buyer"))
            self.assertEqual(world.snapshot(), before)
            self.assert_rejected_without_change(world, lambda: world.accept_delivery("receipt", "order", 2, "buyer"))
        self.assertEqual(world.facts("order")["accepted"], 1)
        self.assertEqual(world.facts("order")["confirmed"], 1)

    def test_manual_refusal_has_delayed_idempotent_reply_and_preserves_debt(self):
        world = make_world(allow_partial=True)
        world.advance_to(6)
        self.assertTrue(world.refuse_delivery("refusal", "order", "buyer"))
        self.assertEqual(world.facts("order")["decision"], "refused")
        self.assertEqual(world.facts("order")["owed"], 2)
        self.assertIsNone(world.view("maker")["orders"]["order"]["known_decision"])
        world = roundtrip(world)
        before = world.snapshot()
        self.assertFalse(world.refuse_delivery("refusal", "order", "buyer"))
        self.assertEqual(world.snapshot(), before)
        world.advance_to(8)
        self.assertEqual(world.view("maker")["orders"]["order"]["known_decision"], "refused")
        self.assertEqual(world.facts("order")["at_buyer_unaccepted"], 1)
        self.assertEqual(world.facts("order")["confirmed"], 0)

    def test_default_manual_buyer_never_accepts_from_arrival_alone(self):
        world = make_world(allow_partial=True)
        world.advance_to(100)
        self.assertEqual(world.facts("order")["at_buyer_unaccepted"], 1)
        self.assertEqual(world.facts("order")["owed"], 2)
        self.assertIsNone(world.facts("order")["decision"])

    def test_auto_accept_does_not_override_an_existing_manual_decision(self):
        for amount, decision in ((0, "refused"), (1, "partial")):
            with self.subTest(amount=amount):
                world = make_world(2, 2, allow_partial=True, auto_accept=True)
                world.advance_to(6)
                if amount:
                    world.accept_delivery("manual", "order", amount, "buyer")
                else:
                    world.refuse_delivery("manual", "order", "buyer")
                world = roundtrip(world)
                world.advance_to(9)
                self.assertEqual(world.facts("order")["accepted"], amount)
                self.assertEqual(world.facts("order")["decision"], decision)
                self.assertEqual(world.facts("order")["confirmed"], amount)
                self.assertEqual(world.view("maker")["orders"]["order"]["known_decision"], decision)

    def test_fully_accepted_delivery_cannot_later_be_refused(self):
        world = make_world(2, 2)
        world.advance_to(6)
        world.accept_delivery("full", "order", 2, "buyer")
        self.assert_rejected_without_change(world, lambda: world.refuse_delivery("late-refusal", "order", "buyer"))

    def test_controlled_world_legacy_dispatch_cannot_bypass_input_authority(self):
        world = make_world()
        self.assert_rejected_without_change(world, lambda: world.dispatch("bypass", "west", "town", 1, 3))

    def test_same_day_replies_accumulate_quantities_but_keep_latest_decision(self):
        for actions, latest in ((("refuse", "accept"), "partial"),
                                (("accept", "refuse"), "refused")):
            with self.subTest(actions=actions):
                world = make_world(2, 2, allow_partial=True)
                world.advance_to(6)
                # Later command deliberately sorts before the older command's event ID.
                for receipt_id, action in zip(("z-older", "a-newer"), actions):
                    if action == "accept":
                        world.accept_delivery(receipt_id, "order", 1, "buyer")
                    else:
                        world.refuse_delivery(receipt_id, "order", "buyer")
                self.assertEqual(world.facts("order")["decision"], latest)
                self.assertIsNone(world.view("maker")["orders"]["order"]["known_decision"])
                world = roundtrip(world)
                world.advance_to(8)
                self.assertEqual(world.facts("order")["confirmed"], 1)
                self.assertEqual(world.view("maker")["orders"]["order"]["known_decision"], latest)

    def test_no_auto_shipping_keeps_goods_at_workshop(self):
        world = make_world(auto_ship=False, auto_accept=True, allow_partial=True)
        world.advance_to(100)
        facts = world.facts("order")
        self.assertEqual(facts["at_workshop"], 1)
        self.assertEqual(facts["in_transit"], 0)
        self.assertEqual(facts["accepted"], 0)
        self.assertEqual(facts["owed"], 2)
        self.assertEqual(world.pending, {})

    def test_actor_views_are_local_read_only_and_do_not_reveal_early_acceptance(self):
        world = make_world(allow_partial=True, auto_accept=True, buyer_use="independent")
        for day in (0, 3, 4, 6, 7, 8, 9):
            world.advance_to(day)
            before = world.snapshot()
            maker = world.view("maker")["orders"]["order"]
            buyer = world.view("buyer")["orders"]["order"]
            self.assertEqual(world.view("stranger")["orders"], {})
            self.assertEqual(world.snapshot(), before)
            self.assertNotIn("accepted", maker)
            self.assertNotIn("arrived", maker)
            self.assertNotIn("decision", maker)
            self.assertNotIn("onsite_workers", buyer)
            self.assertEqual(maker["onsite_workers"], ["local-0"])
            self.assertEqual(maker["buyer_use"], "independent")
            self.assertTrue(maker["partial_agreed"])
            self.assertEqual(maker["confirmed_received"], int(day >= 9))
            self.assertEqual(maker["known_decision"], "partial" if day >= 9 else None)

    def test_whole_segmented_and_midjourney_midcargo_midnotice_reloads_match(self):
        def prepared():
            world = make_world(1, 1, allow_partial=True, auto_accept=True)
            permit(world, "worker", permit_id="people")
            permit(world, "material", permit_id="materials")
            consent(world)
            world.send_worker("person", "order", "reserve", 3, "people", "maker", "consent")
            world.send_material("material", "order", "west", 1, 2, "materials", "maker")
            return world
        whole = prepared()
        whole.advance_to(10)
        stepped = prepared()
        for day in range(11):
            stepped.advance_to(day)
        self.assertEqual(whole.snapshot(), stepped.snapshot())
        for checkpoint in (1, 2, 3, 4, 5, 6, 7, 8, 9):
            with self.subTest(checkpoint=checkpoint):
                partial = prepared()
                partial.advance_to(checkpoint)
                resumed = roundtrip(partial)
                self.assertEqual(resumed.snapshot(), partial.snapshot())
                resumed.advance_to(10)
                self.assertEqual(resumed.snapshot(), whole.snapshot())

    def test_same_time_arrival_insertion_order_does_not_change_stable_events(self):
        worlds = []
        for commands in (("a", "b"), ("b", "a")):
            world = make_world(2, 0, allow_partial=True, auto_accept=True)
            permit(world, "material", limit=2)
            for command_id in commands:
                world.send_material(command_id, "order", "west", 1, 3, "permit", "maker")
            worlds.append(world)
        for day in (0, 3, 4, 6, 7, 9):
            for world in worlds:
                world.advance_to(day)
            self.assertEqual(worlds[0].snapshot(), worlds[1].snapshot())

    def test_material_goods_and_named_people_conserved_at_each_stage(self):
        world = make_world(1, 1, allow_partial=True, auto_accept=True)
        permit(world, "worker", permit_id="people")
        permit(world, "material", permit_id="materials")
        consent(world)
        world.send_worker("person", "order", "reserve", 3, "people", "maker", "consent")
        world.send_material("material", "order", "west", 1, 2, "materials", "maker")
        for day in range(11):
            world.advance_to(day)
            world = roundtrip(world)
            totals = world.conservation()
            self.assertEqual(totals["material_and_goods"], 5)
            self.assertEqual(totals["people"], 2)
            self.assertEqual(totals["resident"] + totals["travelling"], 2)
            travellers = [journey.worker_id for journey in world.journeys.values()]
            self.assertEqual(len(travellers), len(set(travellers)))
            for worker in world.workers.values():
                self.assertEqual(worker.location is None, worker.id in travellers)
            facts = world.facts("order")
            self.assertEqual(sum(facts[k] for k in ("at_workshop", "in_transit",
                                                    "at_buyer_unaccepted", "accepted")), facts["produced"])

    def test_schema_one_shipping_migrates_to_single_world_queue(self):
        old = dict(schema=1, day=1, stocks={"west": 7, "east": 0},
                   pending=[dict(id="grain", origin="west", destination="east", amount=5, due=2)],
                   delivered=[])
        world = World.from_snapshot(old)
        self.assertEqual(world.snapshot()["schema"], 2)
        self.assertEqual(len(world.events), 1)
        self.assertEqual(world.conservation()["material_and_goods"], 12)
        world = roundtrip(world)
        world.advance_to(2)
        self.assertEqual(world.stocks, {"west": 7, "east": 5})
        self.assertEqual(world.pending, {})
        self.assertEqual(len(world.processed), 1)

    def test_schema_two_rejects_missing_duplicate_or_already_processed_pending_work(self):
        world = make_world()
        supply(world, "worker")
        original = world.snapshot()
        for event in original["events"]:
            damaged = copy.deepcopy(original)
            damaged["events"] = [e for e in damaged["events"] if e["id"] != event["id"]]
            with self.subTest(missing=event["kind"]), self.assertRaises(ValueError):
                World.from_snapshot(damaged)
        damaged = copy.deepcopy(original)
        damaged["events"].append(copy.deepcopy(damaged["events"][0]))
        with self.assertRaises(ValueError):
            World.from_snapshot(damaged)
        damaged = copy.deepcopy(original)
        damaged["processed"].append(damaged["events"][0]["id"])
        with self.assertRaises(ValueError):
            World.from_snapshot(damaged)
        self.assertEqual(world.snapshot(), original)

    def test_schema_two_preserves_acceptance_and_notice_pending_work(self):
        world = make_world(allow_partial=True, auto_accept=True)
        for day, expected_kind in ((6, "accept"), (7, "notice")):
            world.advance_to(day)
            snapshot = world.snapshot()
            self.assertEqual([e["kind"] for e in snapshot["events"]], [expected_kind])
            damaged = copy.deepcopy(snapshot)
            damaged["events"] = []
            with self.assertRaises(ValueError):
                World.from_snapshot(damaged)
            resumed = roundtrip(world)
            self.assertEqual(resumed.snapshot(), snapshot)
            resumed.advance_to(9)
            self.assertEqual(resumed.facts("order")["confirmed"], 1)

    def test_snapshot_rejects_pending_cargo_with_unknown_order(self):
        for kind in ("material", "goods"):
            with self.subTest(kind=kind):
                world = make_world()
                if kind == "material":
                    supply(world, "material")
                else:
                    world.advance_to(4)
                original = world.snapshot()
                damaged = copy.deepcopy(original)
                self.assertEqual(len(damaged["pending"]), 1)
                damaged["pending"][0]["order_id"] = "missing-order"
                with self.assertRaises(ValueError):
                    World.from_snapshot(damaged)
                self.assertEqual(world.snapshot(), original)

    def test_snapshot_rejects_arrived_input_with_unknown_permit(self):
        world = make_world(2, 1)
        supply(world, "material", duration=2)
        world.advance_to(2)
        original = world.snapshot()
        damaged = copy.deepcopy(original)
        inputs = damaged["orders"][0]["inputs"]
        self.assertEqual(len(inputs), 1)
        next(iter(inputs.values()))["permit_id"] = "missing-permit"
        with self.assertRaises(ValueError):
            World.from_snapshot(damaged)
        self.assertEqual(world.snapshot(), original)

    def test_snapshot_rejects_material_input_with_existing_wrong_resource_permit(self):
        for day in (0, 2):
            with self.subTest(day=day):
                world = make_world(2, 1)
                supply(world, "material", duration=2)
                permit(world, "worker", permit_id="wrong-resource")
                world.advance_to(day)
                original = world.snapshot()
                damaged = copy.deepcopy(original)
                if day == 0:
                    damaged["pending"][0]["permit_id"] = "wrong-resource"
                else:
                    next(iter(damaged["orders"][0]["inputs"].values()))["permit_id"] = "wrong-resource"
                with self.assertRaises(ValueError):
                    World.from_snapshot(damaged)
                self.assertEqual(world.snapshot(), original)

    def test_snapshot_rejects_journey_with_unknown_order(self):
        world = make_world()
        supply(world, "worker")
        original = world.snapshot()
        damaged = copy.deepcopy(original)
        damaged["journeys"][0]["order_id"] = "missing-order"
        with self.assertRaises(ValueError):
            World.from_snapshot(damaged)
        self.assertEqual(world.snapshot(), original)

    def test_snapshot_rejects_journey_with_unknown_worker_consent(self):
        world = make_world()
        supply(world, "worker")
        original = world.snapshot()
        damaged = copy.deepcopy(original)
        damaged["journeys"][0]["consent_id"] = "missing-consent"
        with self.assertRaises(ValueError):
            World.from_snapshot(damaged)
        self.assertEqual(world.snapshot(), original)

    def test_snapshot_rejects_journey_using_another_workers_existing_consent(self):
        world = make_world()
        supply(world, "worker")
        world.add_worker("other", "west")
        consent(world, consent_id="other-consent", worker_id="other")
        original = world.snapshot()
        damaged = copy.deepcopy(original)
        damaged["journeys"][0]["consent_id"] = "other-consent"
        with self.assertRaises(ValueError):
            World.from_snapshot(damaged)
        self.assertEqual(world.snapshot(), original)

    def test_snapshot_rejects_forged_completion_reset_usage_and_boolean_counts(self):
        cases = []
        world = make_world(allow_partial=True, auto_accept=True)
        world.advance_to(7)
        damaged = world.snapshot()
        notice = next(e for e in damaged["events"] if e["kind"] == "notice")
        damaged["events"].remove(notice)
        damaged["processed"].append(notice["id"])
        cases.append(("future-notice-processed", world, damaged))

        world = make_world()
        cutoff_id = next(e["id"] for e in world.snapshot()["events"] if e["kind"] == "cutoff")
        world.advance_to(4)
        damaged = world.snapshot()
        damaged["processed"].remove(cutoff_id)
        cases.append(("settled-cutoff-deleted", world, damaged))

        world = make_world(2, 1)
        supply(world, "material")
        damaged = world.snapshot()
        damaged["permit_used"]["permit"] = 0
        cases.append(("spent-permit-reset", world, damaged))

        world = make_world(allow_partial=True, auto_accept=True)
        world.advance_to(9)
        for field in ("produced", "work_used", "shipped", "arrived", "accepted", "confirmed"):
            damaged = world.snapshot()
            self.assertEqual(damaged["orders"][0][field], 1)
            damaged["orders"][0][field] = True
            cases.append(("boolean-" + field, world, damaged))
        for label, world, damaged in cases:
            with self.subTest(label=label):
                original = world.snapshot()
                with self.assertRaises(ValueError):
                    World.from_snapshot(damaged)
                self.assertEqual(world.snapshot(), original)

    def test_legacy_delivered_and_pending_cargo_survive_migration_without_redelivery(self):
        old = dict(schema=1, day=3, stocks={"west": 5, "east": 5},
                   pending=[dict(id="[legacy]", origin="west", destination="east", amount=2, due=4)],
                   delivered=["grain-001"])
        world = roundtrip(World.from_snapshot(old))
        self.assertEqual(world.delivered, {"grain-001"})
        self.assertEqual(len(world.pending), 1)
        self.assertEqual(world.conservation()["material_and_goods"], 12)
        self.assert_rejected_without_change(world, lambda: world.dispatch(
            "grain-001", "west", "east", 1, 1))
        for day in (3, 4, 10):
            world.advance_to(day)
            world = roundtrip(world)
            self.assertEqual(world.conservation()["material_and_goods"], 12)
            self.assertEqual(world.stocks, {"west": 5, "east": 5 if day < 4 else 7})
        self.assertEqual(world.pending, {})
        self.assertEqual(world.delivered, {"grain-001", "[legacy]"})
        self.assertEqual(len(world.processed), 2)

    def test_invalid_clock_does_not_mutate_facts_or_pending_work(self):
        world = make_world()
        world.advance_to(2)
        for day in (1, True, 2.5, "3"):
            with self.subTest(day=day):
                self.assert_rejected_without_change(world, lambda: world.advance_to(day))


if __name__ == "__main__":
    unittest.main()
