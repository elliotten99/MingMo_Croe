import unittest
from copy import deepcopy

from mingmo_core.macro_geography import opening_pack
from mingmo_core import macro_public


class TestPublicWorks(unittest.TestCase):
    def setUp(self):
        self.pack = opening_pack()
        self.areas = self.pack["regions"]
        self.state = macro_public.initial_state(self.pack)
        self.accounts = {r:dict(able_workers=d["people"],silver=d["silver"]) for r,d in self.areas.items()}
        self.accounts.update({"treasury:"+p:{"silver":d["treasury_silver"]} for p,d in self.pack["polities"].items()})
        self.offices = {r:dict(controller=d["controller"],collector=d["controller"]) for r,d in self.areas.items()}

    def cycle(self,month,known=None):
        old = deepcopy(self.accounts)
        output = macro_public.plan_aggregate(month=month,day=30*month,year=1640,month_of_year=month,
            seed=0,content=self.pack,state=self.state,accounts=self.accounts,known=known or {},
            jurisdictions=self.offices,options={})
        self.assertEqual(self.accounts,old)
        self.state=output["state"]
        return output

    def receipt(self,rid,pid,purpose,amount=2):
        report = {"source_month":1,"received_month":2,"batch_id":"batch/1",
                  "values":{"region":rid,"polity":pid,"purpose":purpose,"amount":amount}}
        return {"region:"+rid:{"investment_settled":{"treasury:"+pid:report}}}

    def test_authorization_without_wages_cannot_expand_the_network(self):
        a=self.cycle(1)
        self.assertTrue(any(f["origin"]=="treasury:ming" for f in a["flows"]))
        self.assertFalse(a["capacity_bonus"])
        b=self.cycle(2,self.receipt("shuntian","ming","route_upkeep"))
        self.assertEqual(sum(b["capacity_bonus"].values()),2)
        self.assertEqual(self.state["regions"]["shuntian"]["public_labor"],2)
        c=self.cycle(3,self.receipt("shuntian","ming","route_upkeep"))
        self.assertEqual(c["capacity_bonus"],b["capacity_bonus"])
        self.assertEqual(self.state["regions"]["shuntian"]["public_labor"],0)

    def test_jurisdiction_review_requires_a_dispute_authority_cash_and_labor(self):
        self.cycle(1)
        self.offices["shuntian"]["collector"]="later_jin"
        b=self.cycle(2,self.receipt("shuntian","ming","commission_review"))
        self.assertEqual(b["admin_bonus"]["shuntian"],1)
        local=self.state["regions"]["shuntian"]
        self.assertEqual((local["backlog"],local["appointments_reviewed"],local["public_labor"]),(0,1,1))
        # Unrelated cash cannot confer power to hear a case or produce a facility.
        c=self.cycle(3,self.receipt("shuntian","joseon","route_upkeep"))
        self.assertFalse(c["capacity_bonus"])

    def test_unspendable_budget_or_unavailable_workers_cannot_create_capacity(self):
        self.accounts["treasury:ming"]["silver"]=self.pack["polities"]["ming"]["civil_policy"]["reserve"]
        a=self.cycle(1)
        self.assertFalse(any(f["origin"]=="treasury:ming" for f in a["flows"]))
        self.accounts["shuntian"]["able_workers"]=0
        b=self.cycle(2,self.receipt("shuntian","ming","route_upkeep"))
        self.assertFalse(b["capacity_bonus"])
