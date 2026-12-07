import unittest

from mingmo_core.domain_kernel import Context, _Refused
from mingmo_core.fiscal_policy import fiscal_rule, install
from mingmo_core.sector_rules import rules as sector_rules


def deliver(rule, state, sender, action, payload, day, *, key=None):
    envelope = {"sender": sender, "id": key or f"{sender}/{action}/{day}"}
    ctx = Context(rule.id, state, rule.params, envelope, day)
    rule.handle(ctx, action, payload)
    return ctx


def report(number, *, region="xian", shortfall=12, available=20):
    return dict(report=f"test-report/{number}/{region}", region=region, created=number,
                received=number + 2, shortfall=shortfall, available=available)


def care_decision(report_id, amount, *, transfer="escorted-transfer", paid=None):
    paid = amount if paid is None else paid
    return dict(report=report_id, region="xian", purpose="care_service", institution="care_office",
                requested=amount, paid=paid, transfer=transfer if paid else None, reason="paid" if paid else "limited")


def sent(ctx, action):
    return [message[3] for message in ctx._outbox.values() if message[2] == action]


class TestFiscalPolicy(unittest.TestCase):
    def setUp(self):
        self.rule = fiscal_rule()
        self.state = self.rule.initial(self.rule.params)

    def fiscal(self, action, payload, day, **kwargs):
        sender = {"public_petition": "player_gateway", "local_service_response": "governance"}.get(
            action, "regional_economy")
        ctx = deliver(self.rule, self.state, sender, action, payload, day, **kwargs)
        self.state = ctx.state
        return ctx

    def test_spends_only_on_received_domestic_report_and_within_observed_balance(self):
        self.assertEqual(self.fiscal("start", {}, 1)._outbox, {})
        source = report(3, available=5)
        for invalid in (dict(source, region="later_jin"), dict(source, available=True), dict(source, received=7)):
            with self.subTest(invalid=invalid), self.assertRaises(_Refused):
                self.fiscal("received_petition", invalid, 6)
        result = self.fiscal("received_petition", source, 6)
        requests = sent(result, "request_funds")
        self.assertEqual({(r["institution"], r["purpose"], r["amount"]) for r in requests},
                         {("granary", "food_relief", 4), ("care_office", "care_service", 1)})
        self.assertEqual(self.state["petitions"][source["report"]]["decisions"], {})
        self.assertFalse(self.fiscal("received_petition", source, 8)._outbox)
        with self.assertRaises(_Refused):
            self.fiscal("received_petition", dict(source, shortfall=20), 8)

    def test_player_request_waits_for_next_real_local_report_and_confers_no_spending_power(self):
        member = "person:xian:wu"
        preference = {"actor": member, "region": "xian", "purpose": "care_service"}
        queued = self.fiscal("public_petition", preference, 2, key="local-wish")
        self.assertFalse(sent(queued, "request_funds"))
        foreign_county = self.fiscal("received_petition", report(4, region="suzhou"), 7)
        self.assertEqual([r["purpose"] for r in sent(foreign_county, "request_funds")], ["food_relief"])
        self.assertIsNone(self.state["public_petitions"]["local-wish"]["used_for"])
        local = report(7)
        decided = self.fiscal("received_petition", local, 10)
        self.assertEqual({r["purpose"]: r["amount"] for r in sent(decided, "request_funds")},
                         {"care_service": 4, "food_relief": 4})
        self.assertEqual(self.state["public_petitions"]["local-wish"]["used_for"], local["report"])
        next_report = report(17)
        self.fiscal("received_petition", next_report, 20)
        self.assertIsNone(self.state["petitions"][next_report["report"]]["public_petition"])
        self.assertEqual(self.state["petitions"][local["report"]]["requests"]["care_service"], 4)

    def test_only_matching_arrival_creates_local_offer_and_duplicate_cannot_repeat_it(self):
        source = report(3)
        self.fiscal("received_petition", source, 6)
        decision = care_decision(source["report"], 2)
        with self.assertRaises(_Refused):
            self.fiscal("funds_arrived", dict(decision, arrived=9), 10)
        self.assertFalse(sent(self.fiscal("funding_decision", decision, 8), "consider_funded_care"))
        self.assertFalse(self.fiscal("funding_decision", decision, 9)._outbox)
        with self.assertRaises(_Refused):
            self.fiscal("funding_decision", dict(decision, transfer="another-transfer"), 9)
        for mismatched in (dict(decision, paid=1), dict(decision, transfer="unrelated")):
            with self.subTest(mismatched=mismatched), self.assertRaises(_Refused):
                self.fiscal("funds_arrived", dict(mismatched, arrived=10), 11)
        receipt = dict(decision, arrived=10)
        actual = self.fiscal("funds_arrived", receipt, 11)
        self.assertEqual(sent(actual, "consider_funded_care"), [
            {"report": source["report"], "region": "xian", "transfer": "escorted-transfer", "paid": 2}])
        self.assertFalse(sent(actual, "execute_service"))
        self.assertIsNone(self.state["petitions"][source["report"]]["service"])
        self.assertFalse(self.fiscal("funds_arrived", receipt, 12)._outbox)

    def test_later_report_changes_after_physical_outcome_reaches_policy(self):
        first = report(2, shortfall=13)
        self.fiscal("received_petition", first, 5)
        decision = care_decision(first["report"], 2)
        self.fiscal("funding_decision", decision, 7)
        self.fiscal("funds_arrived", dict(decision, arrived=9), 10)
        # A local commitment has arrived, but the office has not returned the actual outcome.
        commitment = dict(report=first["report"], region="xian", transfer=decision["transfer"],
                          day=11, accepted=True, reason="local_shift_requested")
        self.fiscal("local_service_response", commitment, 12)
        in_flight = report(12)
        self.fiscal("received_petition", in_flight, 15)
        self.assertEqual(self.state["petitions"][in_flight["report"]]["requests"]["care_service"], 0)
        service = dict(transfer=decision["transfer"], region="xian", paid=2, delivered=True, day=14)
        self.fiscal("service_receipt", service, 16)
        self.assertFalse(self.fiscal("service_receipt", service, 17)._outbox)
        fresh = report(17)
        self.fiscal("received_petition", fresh, 20)
        self.assertEqual(self.state["petitions"][fresh["report"]]["requests"], {"food_relief": 4, "care_service": 4})
        self.assertEqual(self.state["petitions"][in_flight["report"]]["requests"]["care_service"], 0)

    def test_separate_local_authority_can_refuse_despite_funded_offer(self):
        office = next(rule for rule in install(sector_rules()) if rule.id == "governance")
        state = office.initial(office.params)
        offer = {"region": "xian", "report": "r", "transfer": "paid-shift", "paid": 2}
        no_work = deliver(office, state, "fiscal_policy", "consider_funded_care", offer, 15)
        self.assertFalse(sent(no_work, "execute_service"))
        self.assertEqual(sent(no_work, "local_service_response")[0]["reason"], "no_local_unserved_request")
        # Both genuine household cases reach the original one-seat office.
        for day, case, household in ((3, "reedbank_care", "xian_reedbank_households"),
                                     (4, "northfield_care", "xian_northfield_households")):
            source = {"case_id": case, "household": household, "region": "xian"}
            state = deliver(office, state, "household", "request_care", source, day).state
        accepted = deliver(office, state, "fiscal_policy", "consider_funded_care", offer, 15)
        self.assertEqual(sent(accepted, "execute_service"), [{"transfer": "paid-shift"}])
        self.assertIsNone(accepted.state["funded_care"]["paid-shift"]["outcome"])
        repeated = deliver(office, accepted.state, "fiscal_policy", "consider_funded_care", offer, 16)
        self.assertFalse(repeated._outbox)
        new_offer = dict(offer, report="r2", transfer="different-shift")
        pending = deliver(office, accepted.state, "fiscal_policy", "consider_funded_care", new_offer, 17)
        self.assertFalse(sent(pending, "execute_service"))
        self.assertEqual(sent(pending, "local_service_response")[0]["reason"], "prior_shift_unsettled")

    def test_registered_players_and_offices_have_no_direct_treasury_authority(self):
        self.assertEqual(self.rule.accepts["public_petition"], ("player_gateway",))
        for action in ("received_petition", "funding_decision", "funds_arrived", "service_receipt"):
            self.assertEqual(self.rule.accepts[action], ("regional_economy",))
        with self.assertRaises(_Refused):
            deliver(self.rule, self.state, "society", "public_petition",
                    {"actor": "person:xian:lin", "region": "xian", "purpose": "care_service"}, 1)
        params = dict(self.rule.params, jurisdictions=["later_jin"])
        with self.assertRaises(ValueError):
            self.rule.initial(params)


if __name__ == "__main__":
    unittest.main()
