"""A small deterministic shipping fixture, not the full simulation."""
from dataclasses import asdict, dataclass, field


@dataclass(frozen=True)
class Shipment:
    id: str
    origin: str
    destination: str
    amount: int
    due: int


@dataclass
class World:
    stocks: dict[str, int]
    day: int = 0
    pending: dict[str, Shipment] = field(default_factory=dict)
    delivered: set[str] = field(default_factory=set)

    def dispatch(self, shipment_id: str, origin: str, destination: str, amount: int, duration: int) -> None:
        if not shipment_id or shipment_id in self.pending or shipment_id in self.delivered:
            raise ValueError("shipment ID is empty or already used")
        if origin == destination or origin not in self.stocks or destination not in self.stocks:
            raise ValueError("invalid route")
        if type(amount) is not int or type(duration) is not int or amount <= 0 or duration <= 0:
            raise ValueError("amount and duration must be positive integers")
        if self.stocks[origin] < amount:
            raise ValueError("insufficient stock")
        cargo = Shipment(shipment_id, origin, destination, amount, self.day + duration)
        self.stocks[origin] -= amount
        self.pending[shipment_id] = cargo

    def advance_to(self, day: int) -> None:
        if type(day) is not int or day < self.day:
            raise ValueError("cannot move the world clock backwards")
        arrivals = sorted(self.pending.values(), key=lambda cargo: (cargo.due, cargo.id))
        for cargo in arrivals:
            if cargo.due > day:
                break
            self.stocks[cargo.destination] += cargo.amount
            self.delivered.add(cargo.id)
            del self.pending[cargo.id]
        self.day = day

    def snapshot(self) -> dict:
        return {
            "schema": 1,
            "day": self.day,
            "stocks": dict(sorted(self.stocks.items())),
            "pending": [asdict(self.pending[key]) for key in sorted(self.pending)],
            "delivered": sorted(self.delivered),
        }

    @classmethod
    def from_snapshot(cls, data: dict) -> "World":
        # This fixture loads its own trusted snapshots, not arbitrary external saves.
        if data.get("schema") != 1:
            raise ValueError("unsupported snapshot schema")
        pending = [Shipment(**entry) for entry in data["pending"]]
        return cls(dict(data["stocks"]), data["day"], {x.id: x for x in pending}, set(data["delivered"]))
