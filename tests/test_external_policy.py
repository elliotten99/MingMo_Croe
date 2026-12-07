"""Own-account external reserve policy and real v2 trade counterfactuals."""
from copy import deepcopy
import json
import unittest

from mingmo_core.external_policy import rule
from mingmo_core.world import World


def statement(as_of=10, grain=64, silver=20, **updates):
    result = dict(region="later_jin", as_of=as_of, grain=grain, silver=silver,
                  people=130, need=20, consumed=as_of * 2, sales=2, imported=0)
    result.update(updates)
    return result


class RecordedContext:
    """Record one callback's outbound protocol; no balances or clock are simulated."""
    def __init__(self, policy, state, day=11, sender="regional_economy"):
        self.params = deepcopy(policy.params)
        self.state = deepcopy(state)
        self.day, self.sender, self.domain = day, sender, policy.id
        self.intent_id = f"delivered-report/{day}"
        self.sent, self.facts, self.notices = [], [], []

    def send(self, target, action, payload, *, delay, key):
        request_id = f"outgoing/{self.intent_id}/{key}"
        self.sent.append(dict(id=request_id, target=target, action=action, payload=deepcopy(payload), delay=delay))
        return request_id

    def fact(self, topic, payload):
        self.facts.append((topic, deepcopy(payload)))

    def notify(self, actor, topic, payload, *, delay, key):
        self.notices.append(dict(actor=actor, topic=topic, payload=deepcopy(payload), delay=delay))

    def reject(self, reason):
        raise ValueError(reason)


class ExternalPolicyUnitTests(unittest.TestCase):
    def context(self, state=None, day=11, sender="regional_economy"):
        policy = rule()
        return policy, RecordedContext(policy, policy.initial(policy.params) if state is None else state, day, sender)

    def submit(self, payload=None, state=None, day=11):
        policy, ctx = self.context(state, day)
        policy.handle(ctx, "local_market_statement", statement() if payload is None else payload)
        return ctx

    def receipt(self, ctx, request_id=None, **changes):
        request_id = request_id or next(iter(ctx.state["requests"]))
        request = ctx.state["requests"][request_id]["payload"]
        payload = dict(request=request_id, as_of=request["as_of"], status="applied", reason="own_account_policy",
                       region="later_jin", reserve_periods=request["reserve_periods"])
        payload.update(changes)
        return payload

    def test_policy_owns_observations_and_requests_not_asset_accounts(self):
        policy, ctx = self.context()
        self.assertNotIn("accounts", ctx.state)
        self.assertNotIn("treasury", ctx.state)
        self.assertEqual(policy.params["calibration"]["classification"], "synthetic")
        self.assertEqual(policy.params["calibration"]["geography"], ["later_jin"])
        self.assertIsNone(policy.params["calibration"]["historical_year_range"])

    def test_received_real_cash_and_food_select_bounded_own_reserve(self):
        for grain, silver, imported, reserve, reason in (
            (39, 100, 0, 5, "local_food_scarcity"),
            (50, 100, 0, 4, "local_food_buffer_thin"),
            (64, 20, 0, 2, "real_cash_below_floor"),
            (64, 30, 0, 3, "retain_normal_buffer"),
            (64, 30, 2, 2, "actual_import_received"),
        ):
            with self.subTest(grain=grain, silver=silver, imported=imported):
                ctx = self.submit(statement(grain=grain, silver=silver, imported=imported))
                self.assertEqual(ctx.sent[0]["action"], "set_export_reserve")
                self.assertEqual(ctx.sent[0]["payload"], dict(region="later_jin", as_of=10, reserve_periods=reserve, expires=30))
                self.assertEqual(ctx.state["decisions"]["10"]["reason"], reason)
                self.assertEqual(next(iter(ctx.state["requests"])), ctx.sent[0]["id"])

    def test_sales_without_received_silver_do_not_restore_cash_buffer(self):
        first = self.submit()
        sold = self.submit(statement(20, silver=20, sales=10), first.state, 21)
        self.assertEqual(sold.state["decisions"]["20"]["reserve_periods"], 2)
        paid = self.submit(statement(20, silver=25, sales=10), first.state, 21)
        self.assertEqual(paid.state["decisions"]["20"]["reserve_periods"], 3)
        self.assertEqual(paid.state["decisions"]["20"]["reason"], "real_cash_restored_buffer")

    def test_arriving_food_does_not_relax_a_still_insufficient_local_buffer(self):
        ctx = self.submit(statement(grain=50, silver=30, imported=2))
        self.assertEqual(ctx.state["decisions"]["10"]["reserve_periods"], 4)

    def test_late_future_wrong_region_and_wrong_sender_statements_reject(self):
        for payload, day, sender in ((statement(), 15, "regional_economy"),
                                     (statement(as_of=20), 11, "regional_economy"),
                                     (statement(region="liaodong"), 11, "regional_economy"),
                                     (statement(), 11, "governance")):
            policy, ctx = self.context(day=day, sender=sender)
            before = deepcopy(ctx.state)
            with self.subTest(day=day, sender=sender), self.assertRaises(ValueError):
                policy.handle(ctx, "local_market_statement", payload)
            self.assertEqual(ctx.state, before)
            self.assertFalse(ctx.sent)

    def test_duplicate_report_is_idempotent_and_conflicting_or_older_report_rejects(self):
        first = self.submit()
        duplicate = self.submit(state=first.state, day=12)
        self.assertEqual(first.state, duplicate.state)
        self.assertFalse(duplicate.sent)
        for payload in (statement(grain=65), statement(as_of=9)):
            with self.subTest(payload=payload), self.assertRaises(ValueError):
                self.submit(payload, first.state, 12)

    def test_cumulative_import_sales_and_consumption_cannot_move_backwards(self):
        first = self.submit(statement(imported=2, sales=5))
        for key in ("imported", "sales", "consumed"):
            values = dict(imported=2, sales=5, consumed=40)
            values[key] = 1
            with self.subTest(key=key), self.assertRaises(ValueError):
                self.submit(statement(20, **values), first.state, 21)

    def test_receipt_requires_exact_actual_outgoing_identity_and_parameters(self):
        submitted = self.submit()
        for changes in ({"request": "not-submitted"}, {"as_of": 20}, {"reserve_periods": 5}, {"region": "xian"}):
            policy, ctx = self.context(submitted.state, day=13)
            payload = self.receipt(submitted)
            payload.update(changes)
            before = deepcopy(ctx.state)
            with self.subTest(changes=changes), self.assertRaises(ValueError):
                policy.handle(ctx, "policy_receipt", payload)
            self.assertEqual(ctx.state, before)

    def test_receipt_is_delivered_once_and_refusal_cannot_be_reported_as_applied(self):
        submitted = self.submit()
        policy, ctx = self.context(submitted.state, day=13)
        payload = self.receipt(submitted)
        policy.handle(ctx, "policy_receipt", payload)
        self.assertEqual(ctx.state["last_confirmed"]["reserve_periods"], 2)
        self.assertEqual(ctx.notices[0]["delay"], 1)
        self.assertEqual(ctx.notices[0]["payload"]["expires"], 30)
        self.assertTrue(ctx.notices[0]["payload"]["unexpired_when_received"])
        _, again = self.context(ctx.state, day=14)
        policy.handle(again, "policy_receipt", payload)
        self.assertEqual(ctx.state, again.state)
        self.assertFalse(again.notices)
        refused = dict(payload, status="refused", reason="stale_local_statement")
        with self.assertRaises(ValueError):
            policy.handle(again, "policy_receipt", refused)
        _, genuine = self.context(submitted.state, day=13)
        policy.handle(genuine, "policy_receipt", refused)
        self.assertIsNone(genuine.state["last_confirmed"])

    def test_expired_and_old_receipts_cannot_replace_latest_confirmed_policy(self):
        first = self.submit()
        policy, expired = self.context(first.state, day=31)
        policy.handle(expired, "policy_receipt", self.receipt(first))
        self.assertIsNone(expired.state["last_confirmed"])
        self.assertFalse(expired.notices[0]["payload"]["unexpired_when_received"])
        second = self.submit(statement(20, grain=50), first.state, 21)
        _, latest = self.context(second.state, day=23)
        current_id = second.state["statement_requests"]["20"]
        policy.handle(latest, "policy_receipt", self.receipt(second, current_id))
        policy.handle(latest, "policy_receipt", self.receipt(first))
        self.assertEqual(latest.state["last_confirmed"]["as_of"], 20)
        self.assertEqual(latest.state["last_confirmed"]["reserve_periods"], 4)

    def test_missing_unknown_boolean_or_fractional_inputs_reject(self):
        for key in ("grain", "silver", "people", "need", "consumed", "sales", "imported", "as_of"):
            for value in (None, True, 1.5):
                with self.subTest(key=key, value=value), self.assertRaises(ValueError):
                    payload = statement()
                    payload[key] = value
                    self.submit(payload)
        bad = statement()
        del bad["imported"]
        with self.assertRaises(ValueError):
            self.submit(bad)


def foreign_trades(world):
    return {key: row for key, row in world.regional_state["transfers"].items()
            if row["kind"] == "trade" and row["origin"] == "later_jin" and row["destination"] == "liaodong"}


class ExternalPolicyWorldTests(unittest.TestCase):
    def open(self, **options):
        return World.open_world(edition=2, seed=0, **options)

    def test_statement_request_economic_receipt_and_actor_knowledge_have_real_delays(self):
        world = self.open()
        world.advance_to(10)
        self.assertIsNone(world.domain_state["external_policy"]["latest_as_of"])
        world.advance_to(11)
        state = world.domain_state["external_policy"]
        request_id = state["statement_requests"]["10"]
        request = world.kernel_state["intents"][request_id]
        self.assertEqual(request["created"], 11)
        self.assertEqual(request["due"], 12)
        self.assertEqual(request["payload"]["reserve_periods"], 2)
        self.assertFalse(state["receipts"])
        world.advance_to(12)
        self.assertFalse(world.domain_state["external_policy"]["receipts"])
        world.advance_to(13)
        self.assertEqual(world.domain_state["external_policy"]["receipts"][request_id]["receipt"]["status"], "applied")
        self.assertFalse([row for row in world.view("later_jin")["inbox"] if row["topic"] == "external_policy_result"])
        world.advance_to(14)
        self.assertEqual(len([row for row in world.view("later_jin")["inbox"] if row["topic"] == "external_policy_result"]), 1)

    def test_own_reserve_policy_changes_real_finite_trade_and_payment_feedback(self):
        active = self.open()
        held = self.open(domain_options={"external_policy": {"enabled": False}})
        active.advance_to(360)
        held.advance_to(360)
        exports = foreign_trades(active)
        self.assertTrue(exports)
        self.assertNotEqual({k: t["grain"] for k, t in exports.items()}, {k: t["grain"] for k, t in foreign_trades(held).items()})
        self.assertTrue(any(t["arrived"] is not None for t in exports.values()))
        paid = [t for t in active.regional_state["transfers"].values() if t["kind"] == "payment"
                and t["destination"] == "later_jin" and t["arrived"] is not None]
        self.assertTrue(paid)
        state = active.domain_state["external_policy"]
        healthy = [(row["statement"], state["decisions"][key]) for key, row in state["local_statements"].items()
                   if row["statement"]["grain"] >= 3 * row["statement"]["need"] and row["statement"]["silver"] >= 24]
        self.assertTrue(healthy)
        known, decision = healthy[0]
        self.assertEqual(decision["reserve_periods"], 3)
        received = sum(t["silver"] for t in paid if t["arrived"] <= known["as_of"])
        spent = sum(t["silver"] for t in active.regional_state["transfers"].values()
                    if t["kind"] == "trade" and t["destination"] == "later_jin" and t["departed"] <= known["as_of"])
        self.assertEqual(known["silver"], 20 + received - spent)
        earliest_payment = min(t["arrived"] for t in paid)
        before_cash = [row["statement"] for row in state["local_statements"].values()
                       if row["statement"]["as_of"] < earliest_payment]
        self.assertTrue(all(row["silver"] == 20 for row in before_cash))
        self.assertTrue(all(row["statement"]["as_of"] < row["received"] for row in state["local_statements"].values()))

    def test_closed_physical_corridor_cannot_be_replaced_by_a_reserve_request(self):
        closed = self.open(blocked_routes=[("later_jin", "liaodong"), ("liaodong", "later_jin")])
        closed.advance_to(180)
        self.assertFalse(foreign_trades(closed))
        self.assertTrue(closed.domain_state["external_policy"]["requests"])
        self.assertEqual(closed.regional_state["accounts"]["later_jin"]["silver"], 20)

    def test_late_policy_courier_gets_business_refusal_and_no_retroactive_sale(self):
        late = self.open(domain_options={"external_policy": {"policy_delay_days": 15}})
        held = self.open(domain_options={"external_policy": {"enabled": False}})
        late.advance_to(90)
        held.advance_to(90)
        receipts = late.domain_state["external_policy"]["receipts"].values()
        self.assertTrue(receipts)
        self.assertTrue(all(row["receipt"]["status"] == "refused" for row in receipts))
        self.assertEqual(foreign_trades(late), foreign_trades(held))

    def test_whole_split_and_mid_payment_json_resume_preserve_owned_policy_and_books(self):
        whole = self.open()
        initial = whole.conservation()
        whole.advance_to(360)
        split = self.open()
        for day in (11, 13, 39, 51):
            split.advance_to(day)
        self.assertTrue(any(t["kind"] == "payment" and t["arrived"] is None
                            for t in split.regional_state["transfers"].values()))
        resumed = World.from_snapshot(json.loads(json.dumps(split.snapshot())))
        for day in (57, 180, 360):
            resumed.advance_to(day)
        self.assertEqual(resumed.snapshot(), whole.snapshot())
        totals = whole.conservation()
        self.assertEqual(totals["silver"], initial["silver"])
        self.assertEqual(totals["people"], initial["people"])
        self.assertEqual(totals["grain"], initial["grain"] + totals["produced"] - totals["consumed"])


if __name__ == "__main__":
    unittest.main()
