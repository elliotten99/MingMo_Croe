from copy import deepcopy
import unittest

from mingmo_core.macro_network import plan_month


def fixture():
    regions = {}
    accounts = {}
    for rid, grain in (("a", 60), ("b", 0), ("c", 13)):
        regions[rid] = dict(people=12, need_per_month=10, sale_reserve_months=1,
                            authority_contacts=["north", "south"], claimants=["north", "south"],
                            market_contacts=[other for other in ("a", "b", "c") if other != rid])
        accounts[rid] = dict(location=rid, people=12, grain=grain, silver=30, need=10, migration_pressure=0)
    polities = {"north": {"seat": "a"}, "south": {"seat": "c"}}
    for polity, cfg in polities.items():
        accounts["treasury:" + polity] = dict(location=cfg["seat"], grain=0, people=0, silver=4)
    routes = {}
    for src, dst, capacity, days in (("a", "b", 5, 2), ("b", "c", 4, 1), ("a", "c", 5, 3)):
        for a, b in ((src, dst), (dst, src)):
            routes[a+b] = dict(id=a+b, origin=a, destination=b, capacity=capacity, travel_days=days)
    return dict(month=2, day=60, accounts=accounts, content=dict(regions=regions, routes=routes, polities=polities),
                route_room={k: r["capacity"] for k, r in routes.items()}, reservations=[], policy_orders=[],
                inboxes={}, jurisdictions={rid: {"collector": "north"} for rid in regions}, options={})


def letter(key, sender, recipient, topic, payload, received=35):
    return dict(id=key, sender=sender, recipient=recipient, topic=topic, payload=payload,
                sent=30, due=received, received=received)


def quote(seller, buyer, *, price=1, quantity=15, slots=0, suffix=""):
    return letter("quote-" + seller + buyer + suffix, seller, buyer, "market_offer",
                  dict(seller=seller, as_of=1, grain=quantity, unit_price=price,
                       host_places=slots, previous_payment=None, valid_until=150))


def mandate(key, region, polity, kind, amount):
    return dict(key=key, kind=kind + "_mandate", region=region, polity=polity,
                purpose="civil_levy" if kind == "tax" else "food_relief",
                limit=amount, start_month=2, end_month=2, basis="arrival-of-report")


class TestMacroNetwork(unittest.TestCase):
    def test_cutoff_leaves_accounts_untouched_and_only_received_quotes_can_be_spent(self):
        args = fixture()
        pending = quote("a", "b")
        pending["received"] = None
        args["inboxes"]["region:b"] = [pending]
        before = deepcopy(args)
        result = plan_month(**args)
        self.assertEqual(args, before)
        self.assertFalse(result["orders"])
        offer = next(m for m in result["reports"] if m["topic"] == "market_offer" and m["sender"] == "a"
                     and m["recipient"] == "b")
        self.assertEqual(offer["delay"], 2)
        pending["received"] = 59
        trade = next(o for o in plan_month(**args)["orders"] if o["kind"] == "trade")
        self.assertEqual((trade["grain"], trade["silver"], trade["basis"]), (5, 5, pending["id"]))

    def test_route_needs_return_carriage_and_can_use_an_open_alternative(self):
        args = fixture()
        args["inboxes"]["region:b"] = [quote("a", "b")]
        args["route_room"]["ba"] = 0
        result = plan_month(**args)
        self.assertEqual(result["orders"][0]["route"], ["ac", "cb"])
        args["route_room"]["bc"] = 0
        self.assertFalse(plan_month(**args)["orders"])

    def test_wait_for_real_trunk_release_without_reselling_already_contracted_goods(self):
        args = fixture()
        args["inboxes"]["region:b"] = [quote("a", "b")]
        # Only the direct corridor can carry the load. It is occupied until
        # day 67 by an earlier, real consignment bound for the other region.
        for edge in ("ac", "ca", "cb", "bc", "ab"):
            args["route_room"][edge] = 0
        args["reservations"] = [dict(kind="migration", origin="a", destination="b", people=5, grain=0,
            route=["ab"], load=5, status="in_transit", due=67)]
        proposed = plan_month(**args)
        self.assertFalse(proposed["orders"])
        wait = proposed["deferred_orders"][0]
        self.assertEqual((wait["route"], wait["grain"], wait["silver"], wait["basis"]), (["ab"], 5, 5, "quote-ab"))
        self.assertLessEqual(wait["valid_until"], 89)
        args["options"]["blocked_routes"] = [["a", "b"]]
        self.assertFalse(plan_month(**args)["deferred_orders"])
        args["options"].clear()
        args["accounts"]["a"]["grain"] = 10
        self.assertFalse(plan_month(**args)["deferred_orders"])

    def test_paid_silver_must_reach_merchant_before_repeat_terms_change(self):
        args = fixture()
        payload = dict(origin="c", destination="b", grain=1, silver=2, as_of=1,
                       order_key="old/trade", transfer_id="payment/old/trade")
        receipt = letter("actual-pay", "c", "c", "trade_paid", payload, received=59)
        def offer_for_b():
            return next(m for m in plan_month(**args)["reports"] if
                        (m["sender"], m["recipient"], m["topic"]) == ("c", "b", "market_offer"))["payload"]
        args["inboxes"]["region:c"] = [dict(receipt, received=None), dict(receipt, sender="b")]
        early = offer_for_b()
        self.assertEqual((early["unit_price"], early["previous_payment"]), (2, None))
        args["inboxes"]["region:c"].append(receipt)
        confirmed = offer_for_b()
        self.assertEqual((confirmed["unit_price"], confirmed["previous_payment"]), (1, "actual-pay"))
        args["options"]["trade_feedback_enabled"] = False
        self.assertEqual(offer_for_b(), early)

    def test_migration_requires_actual_hunger_and_food_at_destination_and_shares_trade_capacity(self):
        args = fixture()
        args["accounts"]["b"]["migration_pressure"] = 15
        args["inboxes"]["region:b"] = [quote("a", "b", slots=20)]
        moving = [o for o in plan_month(**args)["orders"] if o["kind"] == "migration"]
        self.assertEqual((len(moving), moving[0]["origin"], moving[0]["destination"]), (1, "b", "a"))
        self.assertLessEqual(moving[0]["people"], 5)
        args["accounts"]["a"]["grain"] = 10
        self.assertFalse(plan_month(**args)["orders"])
        args["accounts"]["a"]["grain"] = 60
        args["accounts"]["b"]["migration_pressure"] = 0
        self.assertFalse(any(o["kind"] == "migration" for o in plan_month(**args)["orders"]))

    def test_received_mandates_compete_in_one_treasury_and_tax_has_one_effective_collector(self):
        args = fixture()
        args["policy_orders"] = [mandate("grant-a", "b", "north", "relief", 3),
                                 mandate("grant-b", "c", "north", "relief", 3),
                                 mandate("wrong-tax", "b", "south", "tax", 4),
                                 mandate("actual-tax", "b", "north", "tax", 4)]
        rows = plan_month(**args)["orders"]
        self.assertEqual({r["basis"]:r["silver"] for r in rows if r["kind"] == "relief"},
                         {"grant-a":3, "grant-b":1})
        taxes = [r for r in rows if r["kind"] == "tax"]
        self.assertEqual([(r["basis"], r["destination"]) for r in taxes], [("actual-tax", "treasury:north")])
        args["options"]["relief"] = False
        self.assertFalse(any(o["kind"] == "relief" for o in plan_month(**args)["orders"]))
        args["accounts"]["b"]["people"] = 0
        self.assertFalse(any(o["kind"] == "tax" for o in plan_month(**args)["orders"]))

    def test_sale_assessment_uses_real_receipts_and_keeps_unpaid_sources_outstanding(self):
        args = fixture()
        args["policy_orders"] = [mandate("levy", "b", "north", "tax", 2)]
        def payment(key, transfer, amount, received):
            return letter(key, "b", "b", "trade_paid", dict(origin="b", destination="a",
                silver=amount, grain=2, order_key="trade/" + transfer, transfer_id=transfer, as_of=1), received)
        msg = [payment("paid-1", "sale-1", 5, 35), payment("duplicate-1", "sale-1", 5, 39),
               payment("paid-2", "sale-2", 7, 44), payment("small", "sale-3", 3, 42),
               payment("in-transit", "sale-4", 12, None)]
        aid = dict(payment("grant", "relief-transfer", 20, 44), topic="relief_arrived")
        args["inboxes"]["region:b"] = [*msg, aid]
        def returns_and_tax():
            result = plan_month(**args)
            report = next(r["payload"] for r in result["reports"] if
                          (r["topic"], r["sender"], r["recipient"]) == ("regional_return", "b", "north"))
            levy = next(r for r in result["orders"] if r["kind"] == "tax")
            return (report["sale_levy_due"], report["available_silver"]), levy
        statement, levy = returns_and_tax()
        self.assertEqual(statement, (2, 3))
        self.assertEqual((levy["silver"], levy["sale_levy"], levy["sale_receipts"]), (2, 2, ["paid-1", "paid-2"]))
        # The actual carrier took only one silver. The remaining sale stays
        # collectible after the local remittance receipt reaches the taxpayer.
        args["inboxes"]["region:b"].append(letter("debit-1", "b", "b", "tax_remitted",
            dict(region="b", asset="silver", sale_levy=1, sale_receipts=["paid-1"], amount=1), 57))
        statement, levy = returns_and_tax()
        self.assertEqual(statement, (1, 2))
        self.assertEqual((levy["silver"], levy["sale_receipts"]), (2, ["paid-2"]))
        args["options"]["sale_levy_enabled"] = False
        self.assertEqual(returns_and_tax()[0], (0, 1))


if __name__ == "__main__":
    unittest.main()
