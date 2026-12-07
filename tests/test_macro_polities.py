"""Public monthly political rules with explicit mail delivery and ledger receipts."""
import unittest
from copy import deepcopy

from mingmo_core.macro_polities import initial_state, plan_month


def opening():
    regions = {
        "capital": dict(legal_polity="ming", controller="ming", claimants=["ming","northwest"]),
        "coast": dict(legal_polity="ming", controller="ming", claimants=["ming","southern_court"]),
        "gate": dict(legal_polity="ming", controller="ming", claimants=["ming","later_jin"]),
    }
    polities = {}
    for pid,seat in (("ming","capital"),("northwest","capital"),("later_jin","gate"),("southern_court","coast")):
        polities[pid] = dict(seat=seat, active=pid!="southern_court",
                             predecessor="ming" if pid=="southern_court" else None)
    return dict(regions=regions,polities=polities)


def msg(key, sender, recipient, topic, payload, day):
    return dict(id=key,sender=sender,recipient=recipient,topic=topic,payload=payload,sent=day-2,due=day,received=day)


def regional(pid, rid, period, need=7):
    return msg(f"local/{period}/{rid}/{pid}",rid,pid,"regional_return",
               dict(region=rid,as_of=period,food_need=need,available_silver=4),period*30-5)


def treasury(pid, period, balance=10):
    return msg(f"cash/{period}/{pid}","treasury:"+pid,pid,"treasury_statement",
               dict(polity=pid,as_of=period,available_silver=balance),period*30-5)


def arrivals(output, month, topic=None):
    return [msg(row["key"],row["sender"],row["recipient"],row["topic"],row["payload"],month*30-8)
            for row in output["reports"] if topic is None or row["topic"] == topic]


def settled(mandate, qty, month, ident):
    rid, pid = mandate["region"],mandate["polity"]
    relief = mandate["kind"] == "relief_mandate"
    payload = dict(region=rid,polity=pid,amount=qty,asset="silver",as_of=month,
                   transfer_id="trip/"+ident,order_key="physical/"+ident,mandate_key=mandate["key"])
    return msg("settled/"+ident,rid if relief else "treasury:"+pid,rid if relief else pid,
               "relief_arrived" if relief else "tax_arrived",payload,month*30-7)


class CivilCommissions(unittest.TestCase):
    def setUp(self):
        self.content = opening()
        self.state = initial_state(self.content)

    def step(self, month, messages=(), year=1640):
        inboxes = {}
        for item in messages:
            office = ("region" if item["topic"] in
                      {"civil_offer","relief_arrived","collection_ack","succession_claim"} else "polity")
            address = office + ":" + item["recipient"]
            inboxes.setdefault(address,[]).append(dict(item,recipient_address=address))
        previous = deepcopy(self.state)
        out = plan_month(month=month,day=30*month,year=year,month_of_year=(month-1)%12+1,
                         seed=7,content=self.content,state=self.state,inboxes=inboxes,options={})
        self.assertEqual(self.state,previous)
        self.state=out["state"]
        return out

    def proposals(self):
        orders = self.step(1,[regional("ming","capital",1),regional("ming","coast",1,3),
                       regional("northwest","capital",1),treasury("ming",1),treasury("northwest",1)])
        c = {o["polity"]:o for o in orders["orders"] if o["kind"]=="relief_mandate" and o["region"]=="capital"}
        self.assertEqual((c["ming"]["limit"],c["northwest"]["limit"]),(2,5))
        return orders,c

    def test_funded_rival_commission_then_real_tax_and_civil_execution(self):
        offers,mandates=self.proposals()
        out=self.step(2,arrivals(offers,2,"civil_offer"))
        self.assertEqual(out["state"]["jurisdictions"]["capital"]["collector"],"ming")
        paid=[settled(mandates[pid],qty,3,pid) for pid,qty in (("ming",2),("northwest",5))]
        decision=self.step(3,paid+[paid[1]])
        local=self.state["jurisdictions"]["capital"]
        self.assertEqual((local["legal_polity"],local["collector"],local["controller"]),("ming","ming","ming"))
        self.assertEqual(local["recognized"]["funds"],["trip/northwest"])
        self.assertEqual(local["recognized"]["alternatives"],{"ming":2,"northwest":5})
        reply=arrivals(decision,4,"civil_decision")
        informed=self.step(4,reply+[regional("northwest","capital",4),treasury("northwest",4),
                                    regional("ming","coast",4),regional("ming","capital",4),treasury("ming",4)])
        local=self.state["jurisdictions"]["capital"]
        self.assertEqual((local["collector"],local["controller"]),("northwest","ming"))
        self.assertEqual([c["region"] for c in self.state["cabinets"]["ming"]["last_choice"]["selected"]],["coast"])
        levy=next(o for o in informed["orders"] if o["kind"]=="tax_mandate" and o["polity"]=="northwest")
        self.assertEqual(levy["start_month"],5)
        self.assertEqual(self.state["mandates"][levy["key"]]["term"],"settled/northwest")
        returned=self.step(5,[settled(levy,2,5,"levy")])
        self.assertEqual(self.state["jurisdictions"]["capital"]["controller"],"ming")
        acted=self.step(6,arrivals(returned,6,"collection_ack"))
        local=self.state["jurisdictions"]["capital"]
        self.assertEqual((local["legal_polity"],local["collector"],local["controller"]),("ming","northwest","northwest"))
        event=next(f for f in acted["facts"] if f["topic"]=="civil_administration_changed")
        self.assertEqual((event["tax_transfer"],event["term"]),("trip/levy","settled/northwest"))
        self.assertTrue(any(r["topic"]=="seat_change_notice" for r in acted["reports"]))

    def test_zero_cash_wrong_source_expired_or_duplicate_receipts_cannot_take_office(self):
        zero=self.step(1,[regional("later_jin","gate",1),treasury("later_jin",1,0)])
        self.assertEqual(zero["orders"],[])
        self.state=initial_state(self.content)
        offers,mandates=self.proposals()
        self.step(2,arrivals(offers,2))
        bad=settled(mandates["northwest"],4,3,"never-here")
        bad["sender"]="northwest"
        self.step(3,[bad,dict(bad,sender="capital",payload={**bad["payload"],"amount":9})])
        self.assertIsNone(self.state["jurisdictions"]["capital"]["recognized"])
        self.step(8,[settled(mandates["northwest"],5,8,"too-late")])
        local=self.state["jurisdictions"]["capital"]
        self.assertEqual(local["collector"],"ming")
        self.assertEqual(local["offers"][mandates["northwest"]["key"]]["status"],"expired_unfulfilled")

    def test_unreceived_or_unfunded_succession_keeps_law_and_control(self):
        early=self.step(1,[regional("southern_court","coast",1),treasury("southern_court",1,4)],year=1644)
        self.assertFalse(early["state"]["cabinets"]["southern_court"]["active"])
        notice=msg("seat-loss","capital","southern_court","seat_change_notice",
                   dict(region="capital",former="ming",polity="northwest",basis="local-tax"),57)
        self.step(2,[notice,treasury("southern_court",2,0)],year=1644)
        self.assertFalse(self.state["cabinets"]["southern_court"]["active"])
        declaration=self.step(3,[treasury("southern_court",3,5),regional("southern_court","coast",3)],year=1644)
        self.assertTrue(self.state["cabinets"]["southern_court"]["active"])
        self.assertFalse(self.state["jurisdictions"]["coast"]["successor_claims"])
        self.step(4,arrivals(declaration,4,"succession_claim"),year=1644)
        local=self.state["jurisdictions"]["coast"]
        self.assertEqual(local["successor_claims"]["southern_court"]["received"],4)
        self.assertEqual((local["legal_polity"],local["collector"],local["controller"]),("ming","ming","ming"))

    def test_cash_not_yet_reflected_in_a_statement_cannot_be_promised_twice(self):
        offered=self.step(1,[treasury("later_jin",1,5),regional("later_jin","gate",1,9)])
        self.assertEqual([o["limit"] for o in offered["orders"]],[4])
        stale=self.step(2,[regional("later_jin","gate",2,9)])
        self.assertEqual(stale["orders"],[])
        repeated=self.step(2)
        self.assertEqual((repeated["orders"],repeated["reports"],repeated["facts"]),([],[],[]))

    def test_independent_strategy_reserve_and_commitment_change_the_actual_orders(self):
        self.content["regions"]["border"] = dict(legal_polity="ming",controller="northwest",claimants=["ming"])
        def first(priority, reserve):
            self.content["polities"]["ming"]["civil_policy"] = dict(priority=priority, reserve=reserve,
                                                   partners=1, aid_ceiling=5, persistence=2)
            self.state = initial_state(self.content)
            incoming = [regional("ming","capital",1,8),regional("ming","border",1,8),treasury("ming",1,10)]
            return self.step(1,incoming)
        def relief(result):
            return [(o["region"],o["limit"]) for o in result["orders"] if o["kind"]=="relief_mandate"]
        self.assertEqual(relief(first("hold_districts",1)),[("capital",2)])
        self.assertEqual(relief(first("seek_commissions",7)),[("border",3)])
        renewed=self.step(2,[treasury("ming",2,12),regional("ming","capital",2,20),
                             regional("ming","border",2,5)])
        choice=renewed["state"]["cabinets"]["ming"]["last_choice"]
        self.assertEqual((choice["selected"][0]["region"],choice["selected"][0]["reason"]),
                         ("border","continue_service_plan"))
        self.assertEqual(relief(first("seek_commissions",10)),[])


class WorldCivilCommissionTests(unittest.TestCase):
    def test_two_funded_offers_change_another_cabinets_plan_and_actual_tax_destination(self):
        from mingmo_core.world import World
        opening = dict(edition=3, start_year=1640, seed=0, shock=False,
                       domain_options={"history":{"history_enabled":False}})
        normal = World.open_world(**opening)
        control = World.open_world(**opening, relief=False)
        normal.advance_to(360)
        control.advance_to(360)
        macro = normal.macro_state
        events = [f for mo in macro["monthly"].values() for f in mo["facts"]["polities"]]
        matches = []
        for changed in (f for f in events if f["topic"] == "civil_administration_changed"):
            origin = changed["region"]
            offer = next(f for f in events if f["topic"] == "civil_commission_recognized"
                         and f["basis"] == changed["term"])
            if len(offer["bids"]) < 2:
                continue
            displaced = [(f,old) for f in events if f["topic"] == "civil_budget_choice"
                         and f["polity"] == offer["former"] and f["month"] >= offer["effective"]
                         for old in f["displaced"] if old["region"] == origin and old["reason"] == "local_declined"]
            if not displaced:
                continue
            plan, old = displaced[0]
            reply = macro["messages"][old["receipt"]]
            if (reply["payload"]["term"] != changed["term"] or not plan["selected"]
                    or any(item["region"] == origin for item in plan["selected"])):
                continue
            tax = normal.regional_state["transfers"][changed["tax_transfer"]]
            money = macro["messages"][offer["basis"]]
            aid = normal.regional_state["transfers"][money["payload"]["transfer_id"]]
            tax_notice = macro["messages"][changed["receipt"]]
            self.assertEqual((aid["origin"],aid["destination"],aid["silver"]),
                             ("treasury:"+offer["polity"],origin,offer["bids"][offer["polity"]]))
            self.assertEqual((tax["origin"],tax["destination"]),(origin,"treasury:"+offer["polity"]))
            self.assertGreater(tax["silver"],0)
            self.assertLess(aid["accepted"],money["received"])
            self.assertLess(tax["accepted"],tax_notice["received"])
            self.assertEqual(reply["recipient_address"],"polity:"+offer["former"])
            self.assertLessEqual(reply["received"],30*plan["month"])
            matches.append(origin)
        self.assertTrue(matches,"ordinary autonomous cabinets did not change partner after an actual rival service")
        dry = control.macro_state
        self.assertFalse(any(f["topic"]=="civil_administration_changed"
                             for m in dry["monthly"].values() for f in m["facts"]["polities"]))
        self.assertFalse(any(t["kind"]=="relief" for t in control.regional_state["transfers"].values()))
