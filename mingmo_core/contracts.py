"""Small, serializable contracts for the offline Issue #2 integration."""
from dataclasses import dataclass, field


def integer(value, minimum=0):
    if type(value) is not int or value < minimum:
        raise ValueError("expected an integer within the allowed range")


def identifier(value):
    if type(value) is not str or not value:
        raise ValueError("expected a nonempty identifier")


def external_id(value):
    identifier(value)
    if not value.strip():
        raise ValueError("expected a nonblank command or party identifier")
    if value.startswith("["):
        raise ValueError("this ID namespace is reserved for world events")


@dataclass(frozen=True)
class Permit:
    id: str
    grantor: str
    grantee: str
    origin: str
    destination: str
    resource: str
    limit: int
    valid_from: int
    expires: int

    def __post_init__(self):
        for value in (self.id, self.grantor, self.grantee, self.origin, self.destination):
            external_id(value)
        if self.resource not in ("material", "worker") or self.origin == self.destination:
            raise ValueError("invalid permit scope")
        integer(self.limit, 1)
        integer(self.valid_from)
        integer(self.expires, self.valid_from + 1)


@dataclass
class Worker:
    id: str
    location: str | None
    assigned_to: str | None = None


@dataclass(frozen=True)
class WorkerConsent:
    id: str
    worker_id: str
    requester: str
    order_id: str
    valid_from: int
    expires: int

    def __post_init__(self):
        for value in (self.id, self.worker_id, self.requester, self.order_id):
            external_id(value)
        integer(self.valid_from)
        integer(self.expires, self.valid_from + 1)

    def covers(self, worker_id, order_id, requester):
        return (self.worker_id == worker_id and self.order_id == order_id
                and self.requester == requester)


@dataclass(frozen=True)
class OrderSpec:
    id: str
    workshop: str
    workshop_actor: str
    buyer: str
    buyer_actor: str
    quantity: int
    material: int
    workers: tuple[str, ...]
    cutoff: int
    transit: int
    inspection: int
    reply: int
    allow_partial: bool = False
    auto_accept: bool = False
    auto_ship: bool = True
    buyer_use: str = "set"

    def __post_init__(self):
        for value in (self.id, self.workshop, self.workshop_actor, self.buyer, self.buyer_actor):
            external_id(value)
        if self.workshop == self.buyer or self.workshop_actor == self.buyer_actor:
            raise ValueError("the fixture needs distinct workshop and buyer perspectives")
        for value in (self.quantity, self.cutoff, self.transit, self.inspection, self.reply):
            integer(value, 1)
        integer(self.material)
        if type(self.workers) is not tuple or len(set(self.workers)) != len(self.workers):
            raise ValueError("workers must be distinct identifiers")
        for value in self.workers:
            identifier(value)
        if any(type(v) is not bool for v in (self.allow_partial, self.auto_accept, self.auto_ship)):
            raise ValueError("buyer conditions must be explicit booleans")
        if self.buyer_use not in ("independent", "set"):
            raise ValueError("unknown fixture buyer use")


@dataclass(frozen=True)
class InputLot:
    id: str
    arrived: int
    permit_id: str
    quantity: int = 1
    worker_id: str | None = None
    consent_id: str | None = None


@dataclass
class OrderState:
    spec: OrderSpec
    material_held: int
    inputs: dict[str, InputLot] = field(default_factory=dict)
    produced: int | None = None
    work_used: int = 0
    shipped: int = 0
    arrived: int = 0
    accepted: int = 0
    confirmed: int = 0
    decision: str | None = None
    known_decision: str | None = None
    decision_seq: int = 0
    known_decision_seq: int = 0
    ready: list[str] = field(default_factory=list)
    deferred: list[str] = field(default_factory=list)


@dataclass(frozen=True)
class Journey:
    id: str
    worker_id: str
    origin: str
    destination: str
    due: int
    order_id: str
    permit_id: str
    consent_id: str


@dataclass(frozen=True)
class DueEvent:
    id: str
    due: int
    kind: str
    ref: str


# Cutoff is deliberately before arrivals at that exact instant.
EVENT_PRIORITY = {"cutoff": 0, "cargo": 1, "person": 1, "accept": 2, "notice": 3,
                  "region_arrival": 0, "region_report": 1, "region_tick": 2, "domain_delivery": 1,
                  "macro_accept": 0, "macro_depart": 1, "macro_mail": 2,
                  "macro_review": 3, "macro_month": 4}
