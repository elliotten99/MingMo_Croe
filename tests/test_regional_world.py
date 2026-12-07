"""Independent black-box regressions for the finite seven-region fixture."""
import copy
import json
import unittest
from unittest.mock import patch

from mingmo_core.world import World
from mingmo_core.contracts import OrderSpec, Permit


REGIONS = {"suzhou", "songjiang", "xian", "central_plains", "shuntian", "liaodong", "later_jin"}


def roundtrip(world):
    return World.from_snapshot(json.loads(json.dumps(world.snapshot())))


def conserved_totals(world):
    state = world.regional_state
    accounts = state["accounts"].values()
    transit = [transfer for transfer in state["transfers"].values() if transfer["arrived"] is None]
    return {
        "grain": sum(account["grain"] - account["produced"] + account["consumed"] for account in accounts)
                 + sum(transfer["grain"] for transfer in transit),
        "silver": state["treasury"]["silver"] + sum(account["silver"] for account in state["accounts"].values())
                  + sum(transfer["silver"] for transfer in transit),
        "people": sum(account["people"] for account in state["accounts"].values())
                  + sum(transfer["people"] for transfer in transit),
    }


class RegionalWorldTests(unittest.TestCase):
    def test_fixture_has_seven_authoritative_accounts_and_separate_treasury(self):
        for shock in (False, True):
            with self.subTest(shock=shock):
                world = World.regional_world(shock=shock)
                self.assertIsInstance(world, World)
                self.assertEqual(set(world.regional_state["accounts"]), REGIONS)
                self.assertEqual(world.stocks, {})
                self.assertEqual(world.controllers, {})
                treasury = world.regional_state["treasury"]
                self.assertEqual((treasury["id"], treasury["seat"], treasury["polity"]),
                                 ("ming_treasury", "shuntian", "ming"))
                self.assertNotIn("ming_treasury", world.regional_state["accounts"])
                self.assertIsNot(treasury, world.regional_state["accounts"]["shuntian"])
                self.assertEqual(world.day, 0)
                self.assertTrue(all(type(account["grain"]) is int and account["grain"] >= 0
                                    for account in world.regional_state["accounts"].values()))
                before = world.snapshot()
                self.assertEqual(roundtrip(world).snapshot(), before)
                self.assertEqual(world.snapshot(), before)

    def test_no_player_commands_are_needed_for_multiregion_progress(self):
        world = World.regional_world(shock=False)
        initial = copy.deepcopy(world.regional_state)
        for day in (30, 60, 90, 120, 150, 180):
            world.advance_to(day)
            self.assertEqual(world.day, day)
            self.assertEqual(set(world.regional_state["accounts"]), REGIONS)
            self.assertEqual(world.stocks, {})
            for account in world.regional_state["accounts"].values():
                self.assertGreater(account["produced"], 0)
                self.assertGreater(account["consumed"], 0)
                for field in ("grain", "silver", "people", "able_workers"):
                    self.assertIs(type(account[field]), int)
                    self.assertGreaterEqual(account[field], 0)
        self.assertNotEqual(world.regional_state, initial)

    def test_daily_grain_silver_and_people_conserve_across_production_consumption_and_transit(self):
        for shock in (False, True):
            with self.subTest(shock=shock):
                world = World.regional_world(shock=shock)
                initial = conserved_totals(world)
                seen_transit = False
                for day in range(181):
                    world.advance_to(day)
                    self.assertEqual(conserved_totals(world), initial, f"day {day}")
                    seen_transit |= any(transfer["arrived"] is None
                                        for transfer in world.regional_state["transfers"].values())
                    if day % 10 == 0:
                        world = roundtrip(world)
                        self.assertEqual(conserved_totals(world), initial)
                self.assertTrue(seen_transit)

    def test_legacy_fixture_inputs_cannot_write_regional_accounts_or_authority(self):
        world = World.regional_world()
        actions = (
            lambda: world.dispatch("bypass", "xian", "shuntian", 1, 3),
            lambda: world.grant(Permit("false-authority", "xian", "maker", "xian", "shuntian",
                                      "material", 1, 0, 20), "xian"),
            lambda: world.add_worker("invented-person", "xian"),
            lambda: world.add_order(OrderSpec("fake-order", "xian", "xian", "shuntian", "shuntian",
                                              1, 1, (), 4, 2, 1, 2)),
        )
        for action in actions:
            before = world.snapshot()
            with self.assertRaises(ValueError):
                action()
            self.assertEqual(world.snapshot(), before)
            self.assertEqual(world.stocks, {})
            self.assertEqual(world.controllers, {})

    def test_local_views_and_treasury_view_are_distinct_and_read_only(self):
        world = World.regional_world()
        for day in (0, 40, 43, 47, 60, 90):
            world.advance_to(day)
            before = world.snapshot()
            for region in REGIONS:
                view = world.view(region)
                self.assertEqual(view["day"], day)
                self.assertEqual(view["region"]["account"]["grain"],
                                 world.regional_state["accounts"][region]["grain"])
                self.assertEqual(view["region"]["account"]["silver"],
                                 world.regional_state["accounts"][region]["silver"])
            fiscal = world.view("ming_treasury")["region"]
            self.assertEqual(fiscal["account"]["id"], "ming_treasury")
            self.assertEqual(fiscal["account"]["silver"], world.regional_state["treasury"]["silver"])
            self.assertNotIn("region", world.view("stranger"))
            self.assertEqual(world.snapshot(), before)

    def test_drought_starts_in_second_month_and_changes_other_regions_through_real_flows(self):
        drought = World.regional_world(shock=True)
        control = World.regional_world(shock=False)
        for day in (10, 20, 30, 39):
            drought.advance_to(day)
            control.advance_to(day)
            for field in ("accounts", "treasury", "reports", "transfers"):
                self.assertEqual(drought.regional_state[field], control.regional_state[field])
        drought.advance_to(40)
        control.advance_to(40)
        self.assertLess(drought.regional_state["accounts"]["xian"]["last_yield"],
                        control.regional_state["accounts"]["xian"]["last_yield"])
        self.assertNotEqual(drought.regional_state["accounts"]["xian"]["weather"],
                            control.regional_state["accounts"]["xian"]["weather"])
        drought.advance_to(180)
        control.advance_to(180)
        self.assertLess(drought.regional_state["accounts"]["xian"]["produced"],
                        control.regional_state["accounts"]["xian"]["produced"])
        self.assertTrue(any(drought.regional_state["accounts"][region] != control.regional_state["accounts"][region]
                            for region in REGIONS - {"xian"}))
        self.assertNotEqual(drought.regional_state["transfers"], control.regional_state["transfers"])

    def test_shortfall_report_and_relief_have_separate_observed_and_spendable_times(self):
        sample = World.regional_world(shock=True)
        sample.advance_to(90)
        candidates = [(key, report) for key, report in sample.regional_state["reports"].items()
                      if report["origin"] == "xian" and report["created"] >= 40
                      and report["received"] is not None and report["grant"] > 0]
        self.assertTrue(candidates, "drought must produce an actual funded Xian report in this fixture")
        report_id, recorded = min(candidates, key=lambda item: (item[1]["created"], item[0]))
        created, due = recorded["created"], recorded["due"]
        self.assertEqual(due, created + 3)
        world = World.regional_world(shock=True)
        world.advance_to(created - 1)
        self.assertNotIn(report_id, world.regional_state["reports"])
        world.advance_to(created)
        self.assertIsNone(world.regional_state["reports"][report_id]["received"])
        self.assertNotIn(report_id, world.view("ming_treasury")["region"]["reports"])
        world.advance_to(due - 1)
        world = roundtrip(world)
        self.assertNotIn(report_id, world.view("ming_treasury")["region"]["reports"])
        world.advance_to(due)
        report = world.regional_state["reports"][report_id]
        self.assertEqual(report["received"], due)
        self.assertIn(report_id, world.view("ming_treasury")["region"]["reports"])
        local_view = world.view("xian")["region"]
        self.assertFalse({"received", "grant"} & local_view["reports"][report_id].keys())
        self.assertFalse(any(item["kind"] == "relief" and item["report"] == report_id
                             for item in local_view["transfers"].values()))
        matching = [transfer for transfer in world.regional_state["transfers"].values()
                    if transfer["kind"] == "relief" and transfer["report"] == report_id]
        self.assertEqual(len(matching), 1)
        transfer = matching[0]
        self.assertEqual((transfer["origin"], transfer["destination"], transfer["departed"],
                          transfer["due"], transfer["silver"], transfer["arrived"]),
                         ("ming_treasury", "xian", due, due + 4, report["grant"], None))
        world.advance_to(due + 3)
        local_silver = world.regional_state["accounts"]["xian"]["silver"]
        world = roundtrip(world)
        world.advance_to(due + 4)
        self.assertGreaterEqual(world.regional_state["accounts"]["xian"]["silver"], local_silver + report["grant"])
        self.assertEqual([item["arrived"] for item in world.regional_state["transfers"].values()
                          if item["kind"] == "relief" and item["report"] == report_id], [due + 4])
        self.assertEqual([item["silver"] for item in world.view("xian")["region"]["transfers"].values()
                          if item["kind"] == "relief" and item["report"] == report_id], [report["grant"]])
        before = world.snapshot()
        world.advance_to(due + 4)
        self.assertEqual(world.snapshot(), before)

    def test_treasury_can_only_disburse_real_silver_against_received_ming_reports(self):
        world = World.regional_world(shock=True)
        initial = world.regional_state["treasury"]["silver"]
        for day in range(181):
            world.advance_to(day)
            state = world.regional_state
            relief = [item for item in state["transfers"].values() if item["kind"] == "relief"]
            remittances = [item for item in state["transfers"].values() if item["kind"] == "remittance"]
            received = sum(item["silver"] for item in remittances if item["arrived"] is not None)
            self.assertEqual(state["treasury"]["silver"], initial + received - sum(item["silver"] for item in relief))
            self.assertGreaterEqual(state["treasury"]["silver"], 0)
            for item in relief:
                self.assertEqual(item["origin"], "ming_treasury")
                self.assertIn(item["destination"], REGIONS - {"later_jin"})
                report = state["reports"][item["report"]]
                self.assertEqual(report["origin"], item["destination"])
                self.assertIsNotNone(report["received"])
                self.assertLessEqual(report["received"], item["departed"])
                self.assertEqual(item["silver"], report["grant"])
                self.assertEqual((item["grain"], item["people"]), (0, 0))
            for item in remittances:
                self.assertIn(item["origin"], REGIONS - {"later_jin"})
                self.assertEqual(item["destination"], "ming_treasury")
        self.assertTrue(relief)
        self.assertTrue(remittances)

    def test_later_jin_runs_independently_without_ming_fiscal_authority(self):
        world = World.regional_world()
        world.advance_to(180)
        state = world.regional_state
        account = state["accounts"]["later_jin"]
        self.assertGreater(account["produced"], 0)
        self.assertGreater(account["consumed"], 0)
        self.assertFalse(any(item["origin"] == "later_jin" for item in state["reports"].values()))
        self.assertFalse(any(item["kind"] == "relief" and item["destination"] == "later_jin"
                             or item["kind"] == "remittance" and item["origin"] == "later_jin"
                             for item in state["transfers"].values()))
        self.assertEqual(world.view("later_jin")["region"]["reports"], {})
        self.assertNotEqual(account["polity"], state["treasury"]["polity"])
        self.assertTrue(any(item["kind"] == "trade" and item["arrived"] is not None
                            and "later_jin" in (item["origin"], item["destination"])
                            for item in state["transfers"].values()))
        self.assertTrue(any(item["origin"] == "later_jin" and item["kind"] == "trade"
                            and item["reason"] == "local_food_reserve" for item in state["refusals"]))

    def test_live_route_custody_respects_capacity_and_actual_travel_days(self):
        from mingmo_core.regional_data import ROUTES
        routes = {(origin, destination): (capacity, days)
                  for origin, destination, capacity, days in ROUTES}
        world = World.regional_world()
        seen_trade = seen_migration = False
        for day in range(181):
            world.advance_to(day)
            occupied = dict.fromkeys(routes, 0)
            for item in world.regional_state["transfers"].values():
                if item["kind"] == "payment":
                    route = (item["origin"], item["destination"])
                    self.assertIn(route, routes)
                    self.assertEqual(item["due"], item["departed"] + routes[route][1])
                    continue
                if item["kind"] not in ("trade", "migration"):
                    self.assertEqual(item["due"], item["departed"] + 4)
                    continue
                route = (item["origin"], item["destination"])
                self.assertIn(route, routes)
                if item["kind"] == "migration":
                    self.assertEqual(world.regional_state["accounts"][route[0]]["polity"],
                                     world.regional_state["accounts"][route[1]]["polity"])
                self.assertEqual(item["due"], item["departed"] + routes[route][1])
                if item["arrived"] is None:
                    self.assertGreater(item["due"], day)
                    occupied[route] += item["grain"] + item["people"]
                else:
                    self.assertEqual(item["arrived"], item["due"])
                seen_trade |= item["kind"] == "trade"
                seen_migration |= item["kind"] == "migration"
            for route, load in occupied.items():
                self.assertLessEqual(load, routes[route][0], (day, route, load))
        self.assertTrue(seen_trade)
        self.assertTrue(seen_migration)

    def test_trade_silver_is_escrowed_then_physically_returns_before_seller_can_spend_it(self):
        from mingmo_core.regional_data import ROUTES
        routes = {(origin, destination): days for origin, destination, capacity, days in ROUTES}
        sample = World.regional_world()
        sample.advance_to(90)
        trades = [(key, item) for key, item in sample.regional_state["transfers"].items()
                  if item["kind"] == "trade" and item["silver"] > 0]
        self.assertTrue(trades)
        trade_id, trade = min(trades, key=lambda pair: (pair[1]["departed"], pair[0]))
        seller, buyer = trade["origin"], trade["destination"]
        world = World.regional_world()
        initial = conserved_totals(world)
        world.advance_to(trade["due"] - 1)
        self.assertIsNone(world.regional_state["transfers"][trade_id]["arrived"])
        self.assertFalse(any(item["kind"] == "payment" and item.get("settles") == trade_id
                             for item in world.regional_state["transfers"].values()))
        self.assertNotIn("arrived", world.view(seller)["region"]["transfers"][trade_id])
        world = roundtrip(world)
        world.advance_to(trade["due"])
        payments = [(key, item) for key, item in world.regional_state["transfers"].items()
                    if item["kind"] == "payment" and item.get("settles") == trade_id]
        self.assertEqual(len(payments), 1)
        payment_id, payment = payments[0]
        self.assertEqual((payment["origin"], payment["destination"], payment["silver"],
                          payment["departed"], payment["due"], payment["arrived"]),
                         (buyer, seller, trade["silver"], trade["due"],
                          trade["due"] + routes[buyer, seller], None))
        self.assertEqual(world.view(buyer)["region"]["transfers"][trade_id]["arrived"], trade["due"])
        self.assertNotIn("arrived", world.view(seller)["region"]["transfers"][trade_id])
        self.assertNotIn(payment_id, world.view(seller)["region"]["transfers"])
        self.assertEqual(conserved_totals(world), initial)
        world.advance_to(payment["due"] - 1)
        self.assertNotIn(payment_id, world.view(seller)["region"]["transfers"])
        before_silver = world.regional_state["accounts"][seller]["silver"]
        world = roundtrip(world)
        world.advance_to(payment["due"])
        arrived = world.view(seller)["region"]["transfers"][payment_id]
        self.assertEqual((arrived["arrived"], arrived["settles"], arrived["silver"]),
                         (payment["due"], trade_id, trade["silver"]))
        transfers = world.regional_state["transfers"].values()
        credits = sum(item["silver"] for item in transfers if item["kind"] in ("payment", "relief")
                      and item["destination"] == seller and item["arrived"] == world.day)
        debits = sum(item["silver"] for item in world.regional_state["transfers"].values()
                     if item["departed"] == world.day and
                     (item["kind"] == "trade" and item["destination"] == seller
                      or item["kind"] == "remittance" and item["origin"] == seller))
        self.assertEqual(world.regional_state["accounts"][seller]["silver"], before_silver + credits - debits)
        self.assertNotIn("arrived", world.view(seller)["region"]["transfers"][trade_id])
        self.assertEqual(conserved_totals(world), initial)

    def test_foreign_reserve_refusal_reason_is_known_only_to_its_local_holder(self):
        world = World.regional_world()
        world.advance_to(180)
        local = world.view("later_jin")["region"]["refusals"]
        self.assertTrue(local)
        self.assertTrue(all(item["origin"] == "later_jin" and item["reason"] == "local_food_reserve"
                            for item in local))
        for actor in ("liaodong", "ming_treasury"):
            foreign = world.view(actor)["region"]["refusals"]
            self.assertFalse(any(item["origin"] == "later_jin" for item in foreign))

    def test_inbound_admissions_and_exports_share_the_same_real_host_food(self):
        from mingmo_core import regions
        data = copy.deepcopy(regions.REGIONS)
        for origin in ("xian", "liaodong"):
            data[origin].update(people=20, grain=0, silver=0, need_per_ten_days=20, yield_per_ten_days=0)
        data["central_plains"].update(people=100, grain=201, silver=0,
                                      need_per_ten_days=100, yield_per_ten_days=100)
        data["shuntian"].update(people=20, grain=48, silver=50,
                                need_per_ten_days=20, yield_per_ten_days=15)
        routes = (("xian", "central_plains", 8, 20), ("liaodong", "central_plains", 12, 30),
                  ("central_plains", "shuntian", 14, 20), ("shuntian", "central_plains", 14, 20))
        # Override factory inputs only; all posting and advancement still goes through World.
        with patch.object(regions, "REGIONS", data), patch.object(regions, "ROUTES", routes):
            world = World.regional_world(shock=False, relief=False)
            world.advance_to(20)
            migrants = [item for item in world.regional_state["transfers"].values()
                        if item["kind"] == "migration" and item["destination"] == "central_plains"]
            self.assertEqual(sum(item["people"] for item in migrants), 1)
            self.assertEqual({item["origin"] for item in migrants}, {"xian"})
            self.assertEqual(world.regional_state["accounts"]["central_plains"]["grain"], 201)
            self.assertFalse(any(item["kind"] == "trade" and item["origin"] == "central_plains"
                                 and item["destination"] == "shuntian"
                                 for item in world.regional_state["transfers"].values()))
            resumed = roundtrip(world)
            world.advance_to(30)
            resumed.advance_to(30)
            self.assertEqual(world.snapshot(), resumed.snapshot())
            self.assertEqual(sum(item["people"] for item in world.regional_state["transfers"].values()
                                 if item["kind"] == "migration" and item["destination"] == "central_plains"
                                 and item["arrived"] is None), 1)

    def test_real_relief_changes_later_purchase_and_livelihood_against_no_relief_counterfactual(self):
        funded = World.regional_world(shock=True, relief=True)
        unfunded = World.regional_world(shock=True, relief=False)
        for world in (funded, unfunded):
            world.advance_to(53)
        report_id = "report/50/xian"
        self.assertEqual(funded.regional_state["reports"][report_id]["received"], 53)
        self.assertGreater(funded.regional_state["reports"][report_id]["grant"], 0)
        self.assertEqual(unfunded.regional_state["reports"][report_id]["grant"], 0)
        self.assertEqual(funded.regional_state["accounts"]["xian"], unfunded.regional_state["accounts"]["xian"])
        for world in (funded, unfunded):
            world.advance_to(56)
        self.assertEqual(funded.regional_state["accounts"]["xian"]["silver"],
                         unfunded.regional_state["accounts"]["xian"]["silver"])
        for world in (funded, unfunded):
            world.advance_to(57)
        self.assertGreater(funded.regional_state["accounts"]["xian"]["silver"],
                           unfunded.regional_state["accounts"]["xian"]["silver"])
        for world in (funded, unfunded):
            world.advance_to(180)
        self.assertFalse(any(item["kind"] == "relief" for item in unfunded.regional_state["transfers"].values()))
        def imports(world):
            return sum(item["grain"] for item in world.regional_state["transfers"].values()
                       if item["kind"] == "trade" and item["destination"] == "xian" and item["departed"] >= 60)
        self.assertGreater(imports(funded), imports(unfunded))
        self.assertGreater(funded.regional_state["accounts"]["xian"]["people"],
                           unfunded.regional_state["accounts"]["xian"]["people"])
        self.assertGreater(funded.regional_state["accounts"]["xian"]["consumed"],
                           unfunded.regional_state["accounts"]["xian"]["consumed"])
        self.assertEqual(roundtrip(unfunded).snapshot(), unfunded.snapshot())

    def test_schema_three_rejects_invented_balances_custody_reports_and_missing_work(self):
        world = World.regional_world()
        world.advance_to(51)
        original = world.snapshot()
        self.assertEqual(original["schema"], 3)
        mutations = []
        changed = copy.deepcopy(original)
        changed["regional_state"]["accounts"]["xian"]["grain"] += 1
        mutations.append(("invented-grain", changed))
        changed = copy.deepcopy(original)
        changed["regional_state"]["treasury"]["silver"] = -1
        mutations.append(("negative-treasury", changed))
        changed = copy.deepcopy(original)
        changed["regional_state"]["accounts"]["xian"]["people"] = True
        mutations.append(("boolean-headcount", changed))
        changed = copy.deepcopy(original)
        changed["regional_state"]["reports"]["report/50/xian"]["received"] = 51
        mutations.append(("premature-report", changed))
        changed = copy.deepcopy(original)
        key = next(key for key, item in changed["regional_state"]["transfers"].items() if item["arrived"] is None)
        changed["regional_state"]["transfers"][key]["due"] += 1
        mutations.append(("shifted-arrival", changed))
        changed = copy.deepcopy(original)
        changed["events"].pop()
        mutations.append(("missing-pending-event", changed))
        changed = copy.deepcopy(original)
        changed["processed"].pop()
        mutations.append(("missing-completed-event", changed))
        changed = copy.deepcopy(original)
        changed["regional_state"]["reports"]["report/50/xian"]["origin"] = "later_jin"
        mutations.append(("outside-treasury-jurisdiction", changed))
        changed = copy.deepcopy(original)
        payment = next(item for item in changed["regional_state"]["transfers"].values() if item["kind"] == "payment")
        payment["settles"] = "missing-trade"
        mutations.append(("orphan-payment", changed))
        for label, damaged in mutations:
            with self.subTest(label=label), self.assertRaises(ValueError):
                World.from_snapshot(damaged)
            self.assertEqual(world.snapshot(), original)

    def test_regional_snapshots_and_views_do_not_share_mutable_account_objects(self):
        world = World.regional_world()
        before = world.snapshot()
        exported = world.snapshot()
        exported["regional_state"]["accounts"]["xian"]["grain"] += 1
        exported["regional_state"]["treasury"]["silver"] += 1
        view = world.view("xian")
        view["region"]["account"]["grain"] += 1
        fiscal_view = world.view("ming_treasury")
        fiscal_view["region"]["account"]["silver"] += 1
        self.assertEqual(world.snapshot(), before)

    def test_whole_split_and_json_resumption_are_identical(self):
        for shock in (False, True):
            with self.subTest(shock=shock):
                whole = World.regional_world(shock=shock)
                whole.advance_to(180)
                expected = whole.snapshot()
                split = World.regional_world(shock=shock)
                for day in (1, 30, 45, 59, 60, 61, 90, 120, 180):
                    split.advance_to(day)
                    split = roundtrip(split)
                self.assertEqual(split.snapshot(), expected)
                for checkpoint in (1, 31, 59, 61, 91):
                    resumed = World.regional_world(shock=shock)
                    resumed.advance_to(checkpoint)
                    saved = resumed.snapshot()
                    resumed = roundtrip(resumed)
                    self.assertEqual(resumed.snapshot(), saved)
                    resumed.advance_to(180)
                    self.assertEqual(resumed.snapshot(), expected)

    def test_backwards_or_nonintegral_clock_rejects_without_mutation(self):
        world = World.regional_world()
        world.advance_to(30)
        for invalid in (29, True, 30.5, "31"):
            with self.subTest(invalid=invalid):
                before = world.snapshot()
                with self.assertRaises(ValueError):
                    world.advance_to(invalid)
                self.assertEqual(world.snapshot(), before)

    def test_schema_one_shipping_still_resumes_without_redelivery(self):
        old = dict(schema=1, day=3, stocks={"west": 5, "east": 5},
                   pending=[dict(id="[legacy]", origin="west", destination="east", amount=2, due=4)],
                   delivered=["grain-001"])
        world = roundtrip(World.from_snapshot(old))
        world.advance_to(4)
        world = roundtrip(world)
        world.advance_to(20)
        self.assertEqual(world.stocks, {"west": 5, "east": 7})
        self.assertEqual(world.delivered, {"grain-001", "[legacy]"})
        self.assertEqual(world.pending, {})
        self.assertEqual(world.conservation()["material_and_goods"], 12)

    def test_schema_two_shipping_still_resumes_without_regional_side_effects(self):
        old = dict(schema=2, day=0, stocks={"west": 7, "east": 0},
                   pending=[dict(id="grain", origin="west", destination="east", amount=5, due=2,
                                 kind="material", order_id=None, permit_id=None)],
                   delivered=[], controllers={}, workers=[], consents=[], journeys=[], permits=[],
                   permit_used={}, orders=[],
                   events=[dict(id='["cargo","grain"]', due=2, kind="cargo", ref="grain")],
                   processed=[], commands={}, notices={})
        world = roundtrip(World.from_snapshot(old))
        world.advance_to(2)
        self.assertEqual(world.stocks, {"west": 7, "east": 5})
        self.assertEqual(world.delivered, {"grain"})
        self.assertEqual(world.pending, {})
        self.assertEqual(world.conservation()["material_and_goods"], 12)


if __name__ == "__main__":
    unittest.main()
