"""One workshop's playable decisions over the existing Issue #2 World."""

import json

from mingmo_core.contracts import Permit, WorkerConsent
from mingmo_core.scenarios import BUYER_PRESETS, INITIAL_INPUTS, ORDER_ID, build_scenario
from mingmo_core.world import World


# Public dates at which the player may look at the workshop. Only World advances time.
OBSERVATION_DAYS = (1, 3, 4, 6, 7, 8, 9)
RESTOCK_DAYS = (10, 12)
TRAVEL_DAYS = 3
DECISIONS = {"accepted": "全数收下", "partial": "先收一件", "refused": "本次未收"}

CHOICES = {
    "work": ("请西县帮工", "凭西县放行凭据与帮工本人签下的本单工约，请一人前来，路程三日。"),
    "material": ("从西县取料", "凭西县取料凭据，调一份原料前来，路程三日。"),
    "none": ("照原安排开工", "保留眼下的人手与原料，这一批不另行调拨。"),
    "restock": ("再取一份备料", "动用单列的备料凭据。西县出一份料，三日后存入作坊，供往后安排。"),
    "hold": ("把备料留在西县", "留着这份取料额度，作坊维持眼下的库存。"),
}

STAGES = {
    "choose": ("接下两件活", "对照在场人手、到场原料、买家用途与交期，选定这批货的一手安排。样件里做一件要一人出工和一份原料。"),
    "waiting": ("照看这一批货", "按日查看作坊所见。发货记在本地账上，买家怎样处置要等回信。"),
    "reply": ("回信到了", "对照已确认的收数与手头余料，再决定西县的一份备料要放在哪里。备料只改变以后可用的实物。"),
    "restocking": ("等西县备料进镇", "备料已经启运。等它进作坊，再核对原料与本单回信。"),
    "done": ("本次安排已记账", "核对作坊现有的料、买家已确认的收数与仍欠的件数。"),
}


class GameSession:
    """World owns all facts. The session records only this workshop's inputs and observations."""

    def __init__(self, variant, buyer_use, world):
        self.variant = variant
        self.buyer_use = buyer_use
        self.world = world
        self._moves = []
        self._journal = []

    @classmethod
    def new(cls, variant="A", buyer_use="independent"):
        if type(variant) is not str or variant not in INITIAL_INPUTS:
            raise ValueError("unknown workshop fixture")
        if type(buyer_use) is not str or buyer_use not in BUYER_PRESETS:
            raise ValueError("unknown buyer fixture")
        world = build_scenario(variant, "none", buyer_use)
        # Pre-existing fixture records, each signed by its actual party before play.
        for key, resource, start in (
            ("source-work", "worker", 0),
            ("source-material", "material", 0),
            ("source-restock", "material", OBSERVATION_DAYS[-1]),
        ):
            world.grant(Permit(key, "source", "maker", "west", "town",
                               resource, 1, start, 20), "source")
        world.consent_worker(WorkerConsent("helper-agreement", "helper", "maker",
                                           ORDER_ID, 0, 20), "helper")
        return cls(variant, buyer_use, world)

    def _stage(self, order):
        if not self._moves:
            return "choose"
        if "hold" in self._moves:
            return "done"
        if "restock" in self._moves:
            return "done" if self.world.day == RESTOCK_DAYS[-1] else "restocking"
        return "reply" if order["known_decision"] is not None else "waiting"

    def _next_day(self, stage):
        dates = RESTOCK_DAYS if stage == "restocking" else OBSERVATION_DAYS
        return next(day for day in dates if day > self.world.day)

    def _actions(self, stage):
        if stage in ("waiting", "restocking"):
            day = self._next_day(stage)
            return [dict(id="wait", label=f"等到第 {day} 日", detail="翻到这一天，查看作坊所见。")]
        choices = {"choose": ("work", "material", "none"), "reply": ("restock", "hold")}
        return [dict(id=key, label=CHOICES[key][0], detail=CHOICES[key][1])
                for key in choices.get(stage, ())]

    def view(self):
        seen = self.world.view("maker")
        order = seen["orders"][ORDER_ID]
        stage = self._stage(order)
        title, prompt = STAGES[stage]
        names = {"source-work": "帮工放行", "source-material": "本批取料", "source-restock": "回信后备料"}
        permissions = [
            f"西县已签「{names[p['id']]}」，第 {p['valid_from']} 日起可用，"
            f"第 {p['expires']} 日到期。额度 {p['limit']}，已用 {p['used']}。"
            for p in seen["permits"]
        ]
        for consent in seen["consents"]:
            permissions.append(f"西县帮工本人已签这张订单的工约，第 {consent['expires']} 日到期。")
        return dict(variant=self.variant, buyer_use=self.buyer_use, actor="maker",
                    day=seen["day"], stage=stage, title=title, prompt=prompt, order=order,
                    permissions=permissions, journal=[dict(entry) for entry in self._journal],
                    actions=self._actions(stage))

    def _observe(self, before, after):
        order = after["orders"][ORDER_ID]
        if order["known_decision"] != before["known_decision"]:
            decision = DECISIONS[order["known_decision"]]
            return (f"东县回信说「{decision}」。确认收下 {order['confirmed_received']} 件，"
                    f"本单仍欠 {order['unconfirmed_obligation']} 件。")
        if order["produced"] != before["produced"]:
            return f"本批收工，做成 {order['produced']} 件，依原约向东县发出 {order['shipped']} 件。"
        if order["onsite_workers"] != before["onsite_workers"]:
            return f"西县帮工进镇，到作坊点名。现在有 {len(order['onsite_workers'])} 人在场。"
        added = order["material_here"] - before["material_here"]
        if added > 0:
            return f"西县来料 {added} 份已入作坊，现有原料 {order['material_here']} 份。"
        return None

    def act(self, action):
        before = self.world.view("maker")["orders"][ORDER_ID]
        stage = self._stage(before)
        if action not in [item["id"] for item in self._actions(stage)]:
            raise ValueError("该动作不在作坊眼下可办的事项中")
        if action == "wait":
            self.world.advance_to(self._next_day(stage))
            note = self._observe(before, self.world.view("maker"))
        elif action == "work":
            self.world.send_worker("request-helper", ORDER_ID, "helper", TRAVEL_DAYS,
                                   "source-work", "maker", "helper-agreement")
            note = "作坊按已签工约请西县帮工启程，点名册待本人到场再添。"
        elif action in ("material", "restock"):
            reserve = action == "restock"
            permit = "source-restock" if reserve else "source-material"
            command = "request-restock" if reserve else "request-material"
            self.world.send_material(command, ORDER_ID, "west", 1, TRAVEL_DAYS, permit, "maker")
            note = ("作坊凭备料单从西县调一份料，留待往后安排。" if reserve
                    else "作坊凭取料单从西县调一份原料，来料正在路上。")
        elif action == "hold":
            note = "作坊决定把这份备料留在西县。"
        else:
            note = "作坊决定照原安排开工。"
        self._moves.append(action)
        if note is not None:
            self._journal.append(dict(day=self.world.day, text=note))
        return self.view()

    def dump(self):
        return dict(schema=1, variant=self.variant, buyer_use=self.buyer_use,
                    moves=list(self._moves), world=json.loads(json.dumps(self.world.snapshot())))

    @classmethod
    def load(cls, saved):
        """Validate the World checkpoint and reconstruct only authentic player observations."""
        keys = {"schema", "variant", "buyer_use", "moves", "world"}
        if (type(saved) is not dict or set(saved) != keys or type(saved["schema"]) is not int
                or saved["schema"] != 1):
            raise ValueError("unsupported prototype save")
        moves = saved["moves"]
        max_moves = 2 + len(OBSERVATION_DAYS) + len(RESTOCK_DAYS)
        if type(moves) is not list or len(moves) > max_moves:
            raise ValueError("invalid prototype action sequence")
        restored = World.from_snapshot(saved["world"])
        session = cls.new(saved["variant"], saved["buyer_use"])
        for action in moves:
            if type(action) is not str:
                raise ValueError("invalid prototype action")
            session.act(action)
        if restored.snapshot() != session.world.snapshot():
            raise ValueError("world checkpoint disagrees with the played decisions")
        session.world = restored
        return session
