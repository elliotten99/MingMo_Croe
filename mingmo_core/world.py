"""One deterministic world clock for shipping and the small Issue #2 fixture."""
import json
from dataclasses import asdict, dataclass, field

from .contracts import (DueEvent, EVENT_PRIORITY, InputLot, Journey, OrderSpec,
                        OrderState, Permit, Worker, WorkerConsent, external_id, identifier, integer)
from .production import resolve_batch


def event_id(kind, ref):
    return json.dumps([kind, ref], separators=(",", ":"), ensure_ascii=True)


@dataclass(frozen=True)
class Shipment:
    id: str
    origin: str
    destination: str
    amount: int
    due: int
    kind: str = "material"
    order_id: str | None = None
    permit_id: str | None = None


@dataclass
class World:
    stocks: dict[str, int]
    day: int = 0
    pending: dict[str, Shipment] = field(default_factory=dict)
    delivered: set[str] = field(default_factory=set)
    controllers: dict[str, str] = field(default_factory=dict)
    workers: dict[str, Worker] = field(default_factory=dict)
    consents: dict[str, WorkerConsent] = field(default_factory=dict)
    journeys: dict[str, Journey] = field(default_factory=dict)
    permits: dict[str, Permit] = field(default_factory=dict)
    permit_used: dict[str, int] = field(default_factory=dict)
    orders: dict[str, OrderState] = field(default_factory=dict)
    events: dict[str, DueEvent] = field(default_factory=dict)
    processed: set[str] = field(default_factory=set)
    commands: dict[str, dict] = field(default_factory=dict)
    notices: dict[str, dict] = field(default_factory=dict)
    regional_state: dict | None = None
    _macro: dict | None = field(default=None, init=False, repr=False)
    _edition: int = field(default=1, init=False, repr=False)
    _player_actor: str | None = field(default=None, init=False, repr=False)
    _player_inputs: list = field(default_factory=list, init=False, repr=False)
    _continuation_basis: str | None = field(default=None, init=False, repr=False)
    _kernel: object = field(default=None, init=False, repr=False, compare=False)
    _content_pack: dict | None = field(default=None, init=False, repr=False)
    _domain_options: dict = field(default_factory=dict, init=False, repr=False)
    _blocked_routes: frozenset = field(default_factory=frozenset, init=False, repr=False)


    @classmethod
    def regional_world(cls, *, shock=True, relief=True):
        """Open a regional world with separate resident and fiscal accounts."""
        from . import regions
        world = cls({})
        regions.initialize(world, shock, relief)
        return world

    @classmethod
    def open_world(cls, *, shock=None, relief=True, seed=0, registry=None, blocked_routes=(),
                   domain_options=None, edition=1, player_actor=None, start_year=None):
        """Open the registered multidomain world on this same event queue."""
        from .content_pack import freeze_content_pack
        from .domain_kernel import DomainKernel, json_copy
        from . import regions
        world = cls({})
        if shock is None:
            shock = edition != 3
        if type(edition) is int and edition == 3:
            from . import macro_runtime
            if registry is not None or player_actor is not None:
                raise ValueError("macro opening uses its released aggregate authorities")
            macro_runtime.initialize(world, seed, 1640 if start_year is None else start_year, shock,
                                     relief, blocked_routes, domain_options)
            return world
        if start_year is not None:
            raise ValueError("historical opening years belong to edition three")
        if type(edition) is not int or edition not in (1, 2):
            raise ValueError("unknown composed world edition")
        if player_actor is not None and (edition != 2 or type(player_actor) is not str or not player_actor.strip()):
            raise ValueError("a controlled resident must belong to an edition-two session")
        world._edition = edition
        world._player_actor = player_actor
        world._domain_options = {} if domain_options is None else json_copy(domain_options)
        if type(world._domain_options) is not dict:
            raise ValueError("domain options must name their registered domain")
        world._content_pack = freeze_content_pack(seed)
        known = {(src, dst) for src, dst, _, _ in world._content_pack["routes"]}
        try:
            closed = frozenset(tuple(edge) for edge in blocked_routes)
        except TypeError as exc:
            raise ValueError("invalid blocked route") from exc
        if not closed <= known:
            raise ValueError("unknown blocked route")
        world._blocked_routes = closed
        regions.initialize(world, shock, relief)
        if edition == 2:
            from . import continuation_economy
            from .continuation_sources import continuation_basis_digest
            continuation_economy.initialize(world)
            world._continuation_basis = continuation_basis_digest()
        world._kernel = DomainKernel(world, registry)
        return world

    def withhold_report(self, message_id, *, key):
        """Development counterfactual: interrupt one existing letter still in transit."""
        if self._edition != 3:
            raise ValueError("only edition three accepts recorded macro interventions")
        from . import macro_runtime
        return macro_runtime.withhold_report(self, message_id, key)

    def submit_intent(self, actor, action, payload, *, key):
        """Queue one member's local, nonbinding petition; all expenditures need the fiscal authority."""
        from hashlib import sha256
        from .domain_kernel import encoded
        if self._edition != 2 or self._kernel is None or type(actor) is not str or actor != self._player_actor:
            raise ValueError("only the controlled resident may submit a local petition")
        if (action != "petition_budget" or type(payload) is not dict or set(payload) != {"region", "purpose"}
                or payload["region"] != "xian" or payload["purpose"] not in ("food_relief", "care_service")):
            raise ValueError("outside the member's local petition rights")
        external_id(key)
        ref = "player/" + sha256(encoded([actor, key]).encode()).hexdigest()
        for entry in self._player_inputs:
            if entry["id"] == ref:
                if (entry["action"], entry["payload"]) != (action, payload):
                    raise ValueError("conflicting external intent key")
                return ref
        resident = self.regional_state["named_residents"].get(actor)
        if (actor not in self._kernel.data["states"]["society"]["members"]
                or resident is None or resident["location"] != payload["region"]):
            raise ValueError("in-person petition requires local residence and association membership")
        # Stage scheduling before publishing its receipt or adding the external input to replay.
        from copy import copy
        draft = copy(self)
        draft.events = dict(self.events)
        envelope = self._kernel._queue(draft, ref, "intent", "player_gateway", "fiscal_policy", "public_petition",
                                       dict(payload, actor=actor), self.day + 1, ref + "/submitted")
        entry = dict(id=ref, day=self.day, after=len(self.processed), key=key,
                     actor=actor, action=action, payload=dict(payload))
        self.events = draft.events
        self._kernel.data["intents"][ref] = envelope
        self._player_inputs.append(entry)
        return ref

    @property
    def macro_state(self):
        from copy import deepcopy
        return deepcopy(self._macro) if self._macro is not None else {}

    @property
    def domain_state(self):
        from copy import deepcopy
        return deepcopy(self._kernel.data["states"]) if self._kernel else {}

    @property
    def kernel_state(self):
        from copy import deepcopy
        return deepcopy(self._kernel.data) if self._kernel else {}

    def _require_order_domain(self):
        if self.regional_state is not None:
            raise ValueError("order commands have no authority over regional accounts")

    def __post_init__(self):
        integer(self.day)
        for site, amount in self.stocks.items():
            identifier(site)
            integer(amount)

    def _schedule(self, kind, ref, due):
        key = event_id(kind, ref)
        if key in self.events or key in self.processed:
            raise ValueError("event ID already used")
        integer(due, self.day + 1)
        self.events[key] = DueEvent(key, due, kind, ref)

    def _route(self, origin, destination):
        if origin == destination or origin not in self.stocks or destination not in self.stocks:
            raise ValueError("invalid route")

    def dispatch(self, shipment_id, origin, destination, amount, duration):
        """Compatibility entry for trusted, unallocated material shipping fixtures."""
        self._require_order_domain()
        if self.controllers:
            raise ValueError("controlled sites require an authorized input command")
        identifier(shipment_id)
        if shipment_id in self.pending or shipment_id in self.delivered:
            raise ValueError("shipment ID is already used")
        self._route(origin, destination)
        integer(amount, 1)
        integer(duration, 1)
        if self.stocks[origin] < amount:
            raise ValueError("insufficient stock")
        self._schedule("cargo", shipment_id, self.day + duration)
        self.pending[shipment_id] = Shipment(shipment_id, origin, destination, amount, self.day + duration)
        self.stocks[origin] -= amount

    def grant(self, permit, actor):
        self._require_order_domain()
        if type(permit) is not Permit:
            raise ValueError("invalid permit")
        self._route(permit.origin, permit.destination)
        if actor != permit.grantor or self.controllers.get(permit.origin) != actor:
            raise ValueError("only the source controller may grant access")
        if permit.id in self.permits:
            raise ValueError("permit ID already used")
        self.permits[permit.id] = permit
        self.permit_used[permit.id] = 0

    def add_worker(self, worker_id, site):
        self._require_order_domain()
        external_id(worker_id)
        if worker_id in self.workers or site not in self.stocks:
            raise ValueError("invalid worker or location")
        self.workers[worker_id] = Worker(worker_id, site)

    def add_order(self, spec):
        self._require_order_domain()
        if type(spec) is not OrderSpec or spec.id in self.orders or spec.cutoff <= self.day:
            raise ValueError("invalid order or cutoff")
        self._route(spec.workshop, spec.buyer)
        if (self.controllers.get(spec.workshop) != spec.workshop_actor
                or self.controllers.get(spec.buyer) != spec.buyer_actor):
            raise ValueError("order parties must control their fixture sites")
        if self.stocks[spec.workshop] < spec.material:
            raise ValueError("insufficient workshop material")
        for worker_id in spec.workers:
            worker = self.workers.get(worker_id)
            if worker is None or worker.location != spec.workshop or worker.assigned_to is not None:
                raise ValueError("worker unavailable for this batch")
        self._schedule("cutoff", spec.id, spec.cutoff)
        self.stocks[spec.workshop] -= spec.material
        self.orders[spec.id] = OrderState(spec, spec.material)
        for worker_id in spec.workers:
            self.workers[worker_id].assigned_to = spec.id

    def _valid_at(self, permit_id, day):
        permit = self.permits[permit_id]
        return permit.valid_from <= day < permit.expires

    def consent_worker(self, consent, actor):
        """The worker's agreement is independent of source-side dispatch authority."""
        self._require_order_domain()
        if (type(consent) is not WorkerConsent or actor != consent.worker_id
                or consent.worker_id not in self.workers or consent.order_id not in self.orders
                or consent.id in self.consents):
            raise ValueError("invalid or impersonated worker consent")
        self.consents[consent.id] = consent

    def _consent_valid(self, consent_id, worker_id, order_id, actor, day):
        consent = self.consents.get(consent_id)
        return (consent is not None and consent.covers(worker_id, order_id, actor)
                and consent.valid_from <= day < consent.expires)

    def _authorize(self, permit_id, actor, origin, destination, resource, amount):
        permit = self.permits.get(permit_id)
        if (permit is None or permit.grantee != actor or permit.origin != origin
                or permit.destination != destination or permit.resource != resource
                or not self._valid_at(permit_id, self.day)
                or self.permit_used[permit_id] + amount > permit.limit):
            raise ValueError("input is outside the recorded authorization")

    def _repeat(self, command_id, payload):
        identifier(command_id)
        if command_id in self.commands:
            if self.commands[command_id] != payload:
                raise ValueError("conflicting payload for an existing command ID")
            return True
        return False

    def send_material(self, command_id, order_id, origin, amount, duration, permit_id, actor):
        self._require_order_domain()
        external_id(command_id)
        integer(amount, 1)
        integer(duration, 1)
        payload = dict(kind="material", order_id=order_id, origin=origin, amount=amount,
                       duration=duration, permit_id=permit_id, actor=actor)
        if self._repeat(command_id, payload):
            return False
        order = self.orders[order_id]
        self._route(origin, order.spec.workshop)
        self._authorize(permit_id, actor, origin, order.spec.workshop, "material", amount)
        cargo_id = event_id("input", command_id)
        if cargo_id in self.pending or cargo_id in self.delivered or self.stocks[origin] < amount:
            raise ValueError("shipment ID used or insufficient source material")
        self._schedule("cargo", cargo_id, self.day + duration)
        self.pending[cargo_id] = Shipment(cargo_id, origin, order.spec.workshop, amount,
                                          self.day + duration, "material", order_id, permit_id)
        self.stocks[origin] -= amount
        self.permit_used[permit_id] += amount
        self.commands[command_id] = payload
        return True

    def send_worker(self, command_id, order_id, worker_id, duration, permit_id, actor, consent_id=None):
        self._require_order_domain()
        external_id(command_id)
        integer(duration, 1)
        payload = dict(kind="worker", order_id=order_id, worker_id=worker_id,
                       duration=duration, permit_id=permit_id, actor=actor, consent_id=consent_id)
        if self._repeat(command_id, payload):
            return False
        order = self.orders[order_id]
        worker = self.workers[worker_id]
        if worker.location is None or worker.assigned_to is not None:
            raise ValueError("worker is already assigned or in transit")
        self._route(worker.location, order.spec.workshop)
        self._authorize(permit_id, actor, worker.location, order.spec.workshop, "worker", 1)
        if not self._consent_valid(consent_id, worker_id, order_id, actor, self.day):
            raise ValueError("dispatch authority does not replace the worker's consent")
        self._schedule("person", command_id, self.day + duration)
        self.journeys[command_id] = Journey(command_id, worker_id, worker.location,
                                            order.spec.workshop, self.day + duration, order_id, permit_id, consent_id)
        worker.location = None
        worker.assigned_to = order_id
        self.permit_used[permit_id] += 1
        self.commands[command_id] = payload
        return True

    def accept_delivery(self, receipt_id, order_id, amount, actor):
        """Record actual acceptance; arriving cargo alone never reduces the debt."""
        self._require_order_domain()
        external_id(receipt_id)
        integer(amount, 1)
        return self._accept_delivery(receipt_id, order_id, amount, actor)

    def _accept_delivery(self, receipt_id, order_id, amount, actor):
        payload = dict(kind="accept", order_id=order_id, amount=amount, actor=actor)
        if self._repeat(receipt_id, payload):
            return False
        integer(amount)
        order = self.orders[order_id]
        if (actor != order.spec.buyer_actor or order.arrived <= order.accepted
                or amount > order.arrived - order.accepted):
            raise ValueError("receipt is unauthorized or exceeds arrived unaccepted goods")
        if amount and not order.spec.allow_partial and order.accepted + amount != order.spec.quantity:
            raise ValueError("buyer has not agreed to partial acceptance")
        self._schedule("notice", receipt_id, self.day + order.spec.reply)
        order.accepted += amount
        order.decision_seq += 1
        order.decision = "refused" if amount == 0 else ("accepted" if order.accepted == order.spec.quantity else "partial")
        self.notices[receipt_id] = dict(order_id=order_id, amount=amount, decision=order.decision,
                                       sequence=order.decision_seq, created=self.day,
                                       due=self.day + order.spec.reply)
        self.commands[receipt_id] = payload
        return True

    def refuse_delivery(self, receipt_id, order_id, actor):
        self._require_order_domain()
        external_id(receipt_id)
        return self._accept_delivery(receipt_id, order_id, 0, actor)

    def _cutoff(self, order):
        spec = order.spec
        ready = sorted(key for key, lot in order.inputs.items()
                       if lot.arrived < spec.cutoff and self._valid_at(lot.permit_id, self.day)
                       and (lot.worker_id is None or self._consent_valid(
                           lot.consent_id, lot.worker_id, spec.id,
                           self.permits[lot.permit_id].grantee, self.day)))
        order.ready = ready
        order.deferred = sorted(set(order.deferred) | (set(order.inputs) - set(ready)))
        material = order.material_held + sum(lot.quantity for lot in order.inputs.values() if lot.worker_id is None)
        usable = order.material_held + sum(order.inputs[key].quantity for key in ready
                                            if order.inputs[key].worker_id is None)
        worker_ids = list(spec.workers) + [order.inputs[key].worker_id for key in ready
                                         if order.inputs[key].worker_id is not None]
        work = sum(self.workers[key].location == spec.workshop
                   and self.workers[key].assigned_to == spec.id for key in worker_ids)
        result = resolve_batch(spec.quantity, work, usable)
        order.produced = result.produced
        order.work_used = result.work_time_used
        order.material_held = 0
        order.inputs.clear()
        self.stocks[spec.workshop] += material - result.produced
        for worker in self.workers.values():
            if worker.assigned_to == spec.id and worker.location is not None:
                worker.assigned_to = None
        if result.produced and spec.auto_ship:
            cargo_id = event_id("output", spec.id)
            self._schedule("cargo", cargo_id, self.day + spec.transit)
            self.pending[cargo_id] = Shipment(cargo_id, spec.workshop, spec.buyer, result.produced,
                                              self.day + spec.transit, "goods", spec.id)
            order.shipped = result.produced

    def _arrive_cargo(self, cargo):
        if cargo.kind == "goods":
            order = self.orders[cargo.order_id]
            order.arrived += cargo.amount
            if order.spec.auto_accept:
                self._schedule("accept", cargo.order_id, self.day + order.spec.inspection)
        elif cargo.order_id is None:
            self.stocks[cargo.destination] += cargo.amount
        else:
            order = self.orders[cargo.order_id]
            if order.produced is None:
                order.inputs[cargo.id] = InputLot(cargo.id, self.day, cargo.permit_id, cargo.amount)
            else:
                self.stocks[cargo.destination] += cargo.amount
                order.deferred = sorted([*order.deferred, cargo.id])
        self.delivered.add(cargo.id)
        del self.pending[cargo.id]

    def _arrive_person(self, journey):
        worker = self.workers[journey.worker_id]
        worker.location = journey.destination
        order = self.orders[journey.order_id]
        if order.produced is None:
            order.inputs[journey.id] = InputLot(journey.id, self.day, journey.permit_id, 1,
                                                 worker.id, journey.consent_id)
        else:
            order.deferred = sorted([*order.deferred, journey.id])
        if (order.produced is not None or not self._valid_at(journey.permit_id, self.day)
                or not self._consent_valid(journey.consent_id, worker.id, journey.order_id,
                                           self.permits[journey.permit_id].grantee, self.day)):
            worker.assigned_to = None
        del self.journeys[journey.id]

    def _next_event(self):
        return min(self.events.values(), key=lambda e: (e.due, EVENT_PRIORITY[e.kind], e.id), default=None)

    def advance_to(self, day):
        integer(day, self.day)
        while (event := self._next_event()) is not None and event.due <= day:
            self._run_event(event)
        self.day = day

    def _run_event(self, event):
        previous_day = self.day
        self.day = event.due
        try:
            self._apply_event(event)
        except BaseException:
            self.day = previous_day
            raise
        self.processed.add(event.id)
        del self.events[event.id]

    def _apply_event(self, event):
        if self._edition == 3:
            from . import macro_runtime
            macro_runtime.handle_event(self, event)
        elif event.kind == "domain_delivery":
            self._kernel.handle(self, event)
        elif self._kernel is not None and event.kind.startswith("region_"):
            self._kernel.economic_event(self, event)
        elif event.kind.startswith("region_"):
            from . import regions
            regions.handle_event(self, event)
        elif event.kind == "cutoff":
            self._cutoff(self.orders[event.ref])
        elif event.kind == "cargo":
            self._arrive_cargo(self.pending[event.ref])
        elif event.kind == "person":
            self._arrive_person(self.journeys[event.ref])
        elif event.kind == "accept":
            order = self.orders[event.ref]
            amount = order.arrived - order.accepted
            if amount and order.decision is None:
                if not order.spec.allow_partial and order.accepted + amount != order.spec.quantity:
                    amount = 0
                self._accept_delivery(event_id("buyer-receipt", event.ref), event.ref,
                                     amount, order.spec.buyer_actor)
        elif event.kind == "notice":
            notice = self.notices[event.ref]
            order = self.orders[notice["order_id"]]
            order.confirmed += notice["amount"]
            if notice["sequence"] > order.known_decision_seq:
                order.known_decision = notice["decision"]
                order.known_decision_seq = notice["sequence"]

    def facts(self, order_id):
        """Engine/test inspection, not a player-facing view."""
        order = self.orders[order_id]
        produced = order.produced or 0
        return dict(day=self.day, produced=produced, work_used=order.work_used,
                    at_workshop=produced - order.shipped, in_transit=order.shipped - order.arrived,
                    at_buyer_unaccepted=order.arrived - order.accepted, accepted=order.accepted,
                    confirmed=order.confirmed, owed=order.spec.quantity - order.accepted,
                    decision=order.decision,
                    ready=list(order.ready), deferred=list(order.deferred))

    def view(self, actor):
        if self._edition == 3:
            from . import macro_runtime
            return macro_runtime.view(self, actor)
        if self.regional_state is not None:
            from . import regions
            if self._edition == 2:
                from .continuation_economy import resident_view
                result = resident_view(self, actor)
            else:
                result = regions.view(self, actor)
            if self._kernel is not None:
                from copy import deepcopy
                result["inbox"] = deepcopy(self._kernel.data["observations"].get(actor, []))
            return result
        result = {}
        for key, order in sorted(self.orders.items()):
            if actor == order.spec.workshop_actor:
                result[key] = dict(produced=order.produced, shipped=order.shipped,
                                   confirmed_received=order.confirmed,
                                   known_decision=order.known_decision,
                                   onsite_workers=sorted(w.id for w in self.workers.values()
                                                         if w.location == order.spec.workshop),
                                   material_here=self.stocks[order.spec.workshop] + order.material_held
                                       + sum(l.quantity for l in order.inputs.values() if l.worker_id is None),
                                   cutoff=order.spec.cutoff, quantity=order.spec.quantity,
                                   buyer_use=order.spec.buyer_use, partial_agreed=order.spec.allow_partial,
                                   unconfirmed_obligation=order.spec.quantity - order.confirmed)
            elif actor == order.spec.buyer_actor:
                result[key] = dict(arrived=order.arrived, accepted=order.accepted,
                                   decision=order.decision,
                                   owed=order.spec.quantity - order.accepted)
        return dict(day=self.day, orders=result,
                    permits=[asdict(p) | {"used": self.permit_used[p.id]}
                             for p in sorted(self.permits.values(), key=lambda p: p.id)
                             if actor in (p.grantee, p.grantor)],
                    consents=[asdict(c) for c in sorted(self.consents.values(), key=lambda c: c.id)
                              if actor in (c.worker_id, c.requester)])

    def conservation(self):
        """Count held and travelling assets under the active domain rules."""
        if self._edition == 3:
            from . import macro_runtime
            return macro_runtime.conservation(self)
        if self.regional_state is not None:
            from . import regions
            totals = regions.conservation(self)
            if self._edition == 2:
                totals["silver"] += sum(holder["silver"] for holder in self.regional_state["institutions"].values())
            return totals
        raw = sum(self.stocks.values()) + sum(c.amount for c in self.pending.values() if c.kind == "material")
        raw += sum(o.material_held + sum(l.quantity for l in o.inputs.values() if l.worker_id is None)
                   for o in self.orders.values())
        goods = sum(o.produced or 0 for o in self.orders.values())
        return dict(material_and_goods=raw + goods, people=len(self.workers),
                    resident=sum(w.location is not None for w in self.workers.values()),
                    travelling=len(self.journeys))

    def snapshot(self):
        if self._edition == 3:
            from . import macro_runtime
            return macro_runtime.snapshot(self)
        if self._kernel is not None:
            from . import domain_kernel
            return domain_kernel.snapshot(self)
        if self.regional_state is not None:
            from . import regions
            return regions.snapshot(self)
        return dict(schema=2, day=self.day, stocks=dict(sorted(self.stocks.items())),
                    pending=[asdict(self.pending[k]) for k in sorted(self.pending)],
                    delivered=sorted(self.delivered), controllers=dict(sorted(self.controllers.items())),
                    workers=[asdict(self.workers[k]) for k in sorted(self.workers)],
                    consents=[asdict(self.consents[k]) for k in sorted(self.consents)],
                    journeys=[asdict(self.journeys[k]) for k in sorted(self.journeys)],
                    permits=[asdict(self.permits[k]) for k in sorted(self.permits)],
                    permit_used=dict(sorted(self.permit_used.items())),
                    orders=[asdict(self.orders[k]) for k in sorted(self.orders)],
                    events=[asdict(self.events[k]) for k in sorted(self.events)],
                    processed=sorted(self.processed), commands={k: dict(self.commands[k]) for k in sorted(self.commands)},
                    notices={k: dict(self.notices[k]) for k in sorted(self.notices)})

    @classmethod
    def from_snapshot(cls, data, registry=None):
        """Load trusted JSON snapshots. Schema 1 migrates the original shipping fixture."""
        if type(data) is dict and type(data.get("schema")) is int and data["schema"] == 6:
            from . import macro_runtime
            return macro_runtime.restore(cls, data, registry)
        if type(data) is dict and type(data.get("schema")) is int and data["schema"] in (4, 5):
            from . import domain_kernel
            return domain_kernel.restore(cls, data, registry)
        if type(data) is dict and type(data.get("schema")) is int and data["schema"] == 3:
            from . import regions
            return regions.restore(cls, data)
        if type(data) is not dict or type(data.get("schema")) is not int or data["schema"] not in (1, 2):
            raise ValueError("unsupported snapshot schema")
        try:
            world = cls(dict(data["stocks"]), data["day"])
            def indexed(entries, make):
                result = {}
                for entry in entries:
                    item = make(entry)
                    identifier(item.id)
                    if item.id in result:
                        raise ValueError("duplicate snapshot ID")
                    result[item.id] = item
                return result

            def id_set(entries):
                if type(entries) is not list or len(set(entries)) != len(entries):
                    raise ValueError("expected a list of distinct IDs")
                for key in entries:
                    identifier(key)
                return set(entries)

            world.pending = indexed(data["pending"], lambda e: Shipment(**e))
            world.delivered = id_set(data["delivered"])
            if world.delivered & world.pending.keys():
                raise ValueError("delivered shipment cannot also be pending")
            if data["schema"] == 1:
                for cargo in world.pending.values():
                    world._schedule("cargo", cargo.id, cargo.due)
                world.processed = {event_id("cargo", key) for key in world.delivered}
                world._check_snapshot()
                return world
            if set(data) != set(world.snapshot()):
                raise ValueError("unexpected snapshot fields")
            world.controllers = dict(data["controllers"])
            world.workers = indexed(data["workers"], lambda e: Worker(**e))
            world.consents = indexed(data["consents"], lambda e: WorkerConsent(**e))
            world.journeys = indexed(data["journeys"], lambda e: Journey(**e))
            world.permits = indexed(data["permits"], lambda e: Permit(**e))
            world.permit_used = dict(data["permit_used"])
            def order(entry):
                entry = dict(entry)
                spec = dict(entry.pop("spec"))
                spec["workers"] = tuple(spec["workers"])
                entry["inputs"] = {k: InputLot(**v) for k, v in entry["inputs"].items()}
                return OrderState(OrderSpec(**spec), **entry)
            for entry in data["orders"]:
                state = order(entry)
                if state.spec.id in world.orders:
                    raise ValueError("duplicate order ID")
                world.orders[state.spec.id] = state
            world.events = indexed(data["events"], lambda e: DueEvent(**e))
            world.processed = id_set(data["processed"])
            world.commands = {k: dict(v) for k, v in data["commands"].items()}
            world.notices = {k: dict(v) for k, v in data["notices"].items()}
            world._check_snapshot()
            return world
        except (TypeError, KeyError, AttributeError) as exc:
            raise ValueError("invalid snapshot fields") from exc

    def _check_input_records(self):
        """Match each authorized command to its current physical or settled record."""
        material_in_transit = set()
        people_in_transit = set()
        finished_journeys = set()
        received = {key: set() for key in self.orders}
        spent = dict.fromkeys(self.permits, 0)

        for key, command in self.commands.items():
            kind = command["kind"]
            if kind == "accept":
                if key not in self.notices:
                    raise ValueError("buyer decision has no notice")
                continue
            external_id(key)
            order = self.orders[command["order_id"]]
            spec = order.spec
            permit = self.permits[command["permit_id"]]
            duration = command["duration"]
            integer(duration, 1)
            if (permit.resource != kind or permit.grantee != command["actor"]
                    or permit.destination != spec.workshop):
                raise ValueError("input command is outside its permit scope")
            worker_id = consent_id = None
            if kind == "material":
                amount = command["amount"]
                integer(amount, 1)
                if permit.origin != command["origin"]:
                    raise ValueError("material source disagrees with its permit")
                ref = event_id("input", key)
                transfer = self.pending.get(ref)
                if transfer is None:
                    if ref not in self.delivered:
                        raise ValueError("material command has no cargo")
                else:
                    material_in_transit.add(ref)
                    if transfer != Shipment(ref, permit.origin, spec.workshop, amount,
                                            transfer.due, "material", spec.id, permit.id):
                        raise ValueError("in-transit material disagrees with its command")
            elif kind == "worker":
                amount = 1
                worker_id, consent_id = command["worker_id"], command["consent_id"]
                worker = self.workers[worker_id]
                if not self.consents[consent_id].covers(worker_id, spec.id, permit.grantee):
                    raise ValueError("worker command is outside the worker's consent")
                ref = key
                transfer = self.journeys.get(ref)
                if transfer is None:
                    finished_journeys.add(event_id("person", ref))
                else:
                    people_in_transit.add(ref)
                    if (worker.assigned_to != spec.id or transfer != Journey(
                            ref, worker_id, permit.origin, spec.workshop, transfer.due,
                            spec.id, permit.id, consent_id)):
                        raise ValueError("journey disagrees with its worker, order or authority")
            else:
                raise ValueError("unknown input command")
            spent[permit.id] += amount

            if transfer is not None:
                integer(transfer.due, self.day + 1)
                departed = transfer.due - duration
            else:
                received[spec.id].add(ref)
                if order.produced is not None:
                    continue
                lot = order.inputs[ref]
                integer(lot.quantity, 1)
                integer(lot.arrived, 1)
                if (lot.arrived > self.day or lot != InputLot(
                        ref, lot.arrived, permit.id, amount, worker_id, consent_id)):
                    raise ValueError("arrived input disagrees with its command")
                departed = lot.arrived - duration
            if (departed > self.day or not self._valid_at(permit.id, departed)
                    or (worker_id is not None and not self._consent_valid(
                        consent_id, worker_id, spec.id, permit.grantee, departed))):
                raise ValueError("input was not authorized at departure")

        allocated_material = {c.id for c in self.pending.values()
                              if c.kind == "material" and c.order_id is not None}
        if (allocated_material != material_in_transit or self.journeys.keys() != people_in_transit
                or spent != self.permit_used):
            raise ValueError("physical transfers or permit usage disagree with input commands")
        for key, order in self.orders.items():
            if order.produced is None:
                if order.inputs.keys() != received[key] or order.ready or order.deferred:
                    raise ValueError("unsettled batch has inconsistent inputs")
            elif (set(order.ready) | set(order.deferred) != received[key]
                  or len(order.ready) + len(order.deferred) != len(received[key])):
                raise ValueError("settled input IDs do not match their arrival history")
        return finished_journeys

    def _check_receipts(self, expect):
        by_order = {key: [] for key in self.orders}
        for receipt_id, notice in self.notices.items():
            identifier(receipt_id)
            spec = self.orders[notice["order_id"]].spec
            amount = notice["amount"]
            integer(amount)
            integer(notice["sequence"], 1)
            integer(notice["created"], spec.cutoff + spec.transit)
            integer(notice["due"], 1)
            if (notice["decision"] not in ("accepted", "partial", "refused")
                    or (notice["decision"] == "refused") != (amount == 0)
                    or notice["created"] > self.day or notice["due"] != notice["created"] + spec.reply
                    or self.commands[receipt_id] != dict(kind="accept", order_id=spec.id,
                                                         amount=amount, actor=spec.buyer_actor)):
                raise ValueError("notice disagrees with its buyer decision")
            expect("notice", receipt_id, notice["due"])
            by_order[spec.id].append(notice)

        def receipt_totals(notices):
            if not notices:
                return 0, None, 0
            latest = notices[-1]
            return sum(n["amount"] for n in notices), latest["decision"], latest["sequence"]

        for key, notices in by_order.items():
            order = self.orders[key]
            notices.sort(key=lambda n: n["sequence"])
            if any(n["sequence"] != seq for seq, n in enumerate(notices, 1)):
                raise ValueError("invalid buyer decision sequence")
            known = [n for n in notices if n["due"] <= self.day]
            if ((order.accepted, order.decision, order.decision_seq) != receipt_totals(notices)
                    or (order.confirmed, order.known_decision, order.known_decision_seq) != receipt_totals(known)):
                raise ValueError("order or workshop knowledge disagrees with its receipts")

    def _check_snapshot(self):
        completed = self._check_input_records()
        completed.update(event_id("cargo", key) for key in self.delivered)
        expected = {}

        def expect(kind, ref, due):
            key = event_id(kind, ref)
            if due <= self.day:
                completed.add(key)
            else:
                expected[key] = DueEvent(key, due, kind, ref)

        for permit in self.permits.values():
            self._route(permit.origin, permit.destination)
            if self.controllers.get(permit.origin) != permit.grantor:
                raise ValueError("permit has no source authority")
            used = self.permit_used[permit.id]
            integer(used)
            if used > permit.limit:
                raise ValueError("permit limit exceeded")
        for consent in self.consents.values():
            if consent.worker_id not in self.workers or consent.order_id not in self.orders:
                raise ValueError("worker consent has no worker or order")
        for cargo in self.pending.values():
            integer(cargo.amount, 1)
            integer(cargo.due, self.day + 1)
            self._route(cargo.origin, cargo.destination)
            if cargo.kind == "goods":
                order = self.orders[cargo.order_id]
                spec = order.spec
                if cargo != Shipment(event_id("output", spec.id), spec.workshop, spec.buyer, order.shipped,
                                     spec.cutoff + spec.transit, "goods", spec.id):
                    raise ValueError("output cargo disagrees with its order")
            elif cargo.kind != "material":
                raise ValueError("invalid cargo kind")
            elif cargo.order_id is None and (cargo.permit_id is not None or self.controllers):
                raise ValueError("unallocated cargo must belong to the original shipping fixture")
            expect("cargo", cargo.id, cargo.due)
        for journey in self.journeys.values():
            expect("person", journey.id, journey.due)
        for key, state in self.orders.items():
            spec = state.spec
            self._route(spec.workshop, spec.buyer)
            if (self.controllers.get(spec.workshop) != spec.workshop_actor
                    or self.controllers.get(spec.buyer) != spec.buyer_actor):
                raise ValueError("order parties do not control their sites")
            for count in (state.material_held, state.work_used, state.shipped, state.arrived,
                          state.accepted, state.confirmed, state.decision_seq, state.known_decision_seq):
                integer(count)
            if (state.produced is None) != (self.day < spec.cutoff):
                raise ValueError("batch settlement disagrees with the world clock")
            for worker_id in spec.workers:
                worker = self.workers[worker_id]
                if state.produced is None and (worker.location != spec.workshop or worker.assigned_to != key):
                    raise ValueError("contracted worker is absent from the unsettled batch")
            if state.produced is None:
                if state.material_held != spec.material:
                    raise ValueError("unsettled batch has inconsistent local material")
            else:
                integer(state.produced)
                if state.inputs or state.material_held:
                    raise ValueError("completed batch still holds raw material")
            produced = state.produced or 0
            if not state.confirmed <= state.accepted <= state.arrived <= state.shipped <= produced <= spec.quantity:
                raise ValueError("invalid order custody")
            output = event_id("output", key)
            if ((output in self.pending) != (state.shipped > state.arrived)
                    or (output in self.delivered) != bool(state.arrived)
                    or state.arrived not in (0, state.shipped)
                    or (state.arrived and self.day < spec.cutoff + spec.transit)):
                raise ValueError("output custody disagrees with its shipment")
            expect("cutoff", key, spec.cutoff)
            if spec.auto_accept and state.arrived:
                expect("accept", key, spec.cutoff + spec.transit + spec.inspection)
        self._check_receipts(expect)
        for event in self.events.values():
            integer(event.due, self.day + 1)
        if self.events != expected or self.processed != completed:
            raise ValueError("pending or completed events disagree with world state")
        travellers = [j.worker_id for j in self.journeys.values()]
        if len(travellers) != len(set(travellers)):
            raise ValueError("one worker has multiple journeys")
        for worker in self.workers.values():
            if (worker.location is None) != (worker.id in travellers):
                raise ValueError("worker must be resident or travelling")
            if worker.location is not None and worker.location not in self.stocks:
                raise ValueError("unknown worker location")
            if worker.assigned_to is not None and worker.assigned_to not in self.orders:
                raise ValueError("worker has no assigned order")
