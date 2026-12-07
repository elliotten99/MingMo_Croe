"""Registration, delayed delivery and atomic per-domain event commits."""
from copy import copy, deepcopy
from dataclasses import asdict, dataclass, field, replace
from hashlib import sha256
import json
from types import CodeType, FunctionType

from .contracts import identifier, integer
from .native_parameters import TEN_DAYS, native_parameters


def encoded(value):
    return json.dumps(value, ensure_ascii=True, allow_nan=False, sort_keys=True, separators=(",", ":"))


def json_copy(value):
    """Detach durable JSON and reject values whose representation would silently change."""
    result = json.loads(encoded(value))
    if result != value:
        raise ValueError("state must consist of JSON objects, arrays and scalar values")
    return result


@dataclass(frozen=True)
class DomainRule:
    id: str
    version: int
    initial: object
    handle: object
    accepts: dict
    params: dict
    bindings: dict = field(default_factory=dict)


def _fingerprint(fn):
    """Identify executable code independently of its checkout location or line numbers."""
    def constant(value):
        if isinstance(value, CodeType):
            return describe(value)
        if isinstance(value, frozenset):
            return sorted((constant(v) for v in value), key=encoded)
        if isinstance(value, tuple):
            return [constant(v) for v in value]
        return repr(value)

    def describe(code):
        constants = [constant(c) for c in code.co_consts]
        return [code.co_code.hex(), code.co_names, code.co_varnames, code.co_freevars, constants]
    def binding(value, stack, lock_literals=True):
        if isinstance(value, FunctionType):
            return implementation(value, stack)
        if isinstance(value, DomainRule):
            return [value.id, value.version, implementation(value.initial, stack),
                    implementation(value.handle, stack)]
        if isinstance(value, (tuple, frozenset)):
            items = [binding(item, stack, lock_literals) for item in value]
            if not lock_literals and not any(item is not None for item in items):
                return None
            return [type(value).__name__, sorted(items, key=encoded) if isinstance(value, frozenset) else items]
        if lock_literals and type(value) in (str, int, bool, bytes, float, type(None)):
            return [type(value).__name__, repr(value)]
        if isinstance(value, dict):
            # A dispatch table binds executable handlers. Mutable external flags
            # are not game parameters; durable configuration belongs in params.
            table = {key: binding(item, stack, False) for key, item in value.items()}
            return {key: item for key, item in table.items() if item is not None}
        return None

    def implementation(function, stack):
        if not isinstance(function, FunctionType):
            raise ValueError("domain callbacks must be versioned Python functions")
        if function in stack:
            return ["recursive", function.__qualname__]
        visited = stack | {function}
        helpers = {name: implementation(value, visited) for name in function.__code__.co_names
                   if isinstance((value := function.__globals__.get(name)), FunctionType)
                   and value.__module__ == function.__module__}
        return [describe(function.__code__), helpers,
                binding(function.__defaults__, visited),
                {key: binding(value, visited) for key, value in (function.__kwdefaults__ or {}).items()},
                [binding(cell.cell_contents, visited) for cell in function.__closure__ or ()]]

    return sha256(encoded(implementation(fn, set())).encode()).hexdigest()


def _economic_initial(params):
    return {"yield_factor": {}, "labor_factor": {}}


def _economic_receive(ctx, action, payload):
    if action == "start":
        return
    if (set(payload) != {"region", "percent", "expires"} or payload["region"] not in ctx.params["regions"]
            or type(payload["percent"]) is not int or not 0 <= payload["percent"] <= 100
            or type(payload["expires"]) is not int or payload["expires"] <= ctx.day):
        ctx.reject("invalid productive capacity or effective dates")
    ctx.state[action][payload["region"]] = dict(payload, received=ctx.day, cause=ctx.intent_id)
    ctx.fact(action, payload)


def economic_rule():
    from .regional_data import REGIONS
    return DomainRule("regional_economy", 1, _economic_initial, _economic_receive,
                      {"yield_factor": ("nature",), "labor_factor": ("health",)},
                      {"regions": sorted(REGIONS)}, bindings={"regions": "regions"})


class _Refused(Exception):
    pass


class Context:
    """The handler sees its own present state and exactly one delivered message."""

    def __init__(self, domain, state, params, envelope, day, *, edition=1, presence=None):
        self._edition = edition
        self._presence = presence or {}
        self.domain = domain
        self.sender = envelope["sender"]
        self.day = day
        self.intent_id = envelope["id"]
        self.state = deepcopy(state)
        self.params = deepcopy(params)
        self._outbox = {}
        self._facts = []

    def physical_presence(self, member, region):
        """Can this already registered office holder perform an in-person duty here?"""
        if self._edition != 2 or self.domain != "governance":
            self.reject("no physical office service is delegated to this domain")
        return self._presence.get((member, region), False)

    def _stage(self, kind, target, action, payload, delay, key):
        for value in (target, action, key):
            identifier(value)
        integer(delay, 1)
        if key in self._outbox or type(payload) is not dict:
            raise ValueError("duplicate event key or invalid payload")
        self._outbox[key] = (kind, target, action, json_copy(payload), delay)

    def send(self, target, action, payload, *, delay, key):
        self._stage("intent", target, action, payload, delay, key)
        if self._edition == 2:
            return sha256(encoded([self.intent_id, key]).encode()).hexdigest()

    def schedule(self, action, payload, *, delay, key):
        self.send(self.domain, action, payload, delay=delay, key=key)

    def notify(self, actor, topic, payload, *, delay, key):
        self._stage("observe", actor, topic, payload, delay, key)

    def fact(self, topic, payload):
        identifier(topic)
        if type(payload) is not dict:
            raise ValueError("fact payload must be an object")
        self._facts.append((topic, json_copy(payload)))

    def reject(self, reason):
        identifier(reason)
        raise _Refused(reason)


class DomainKernel:
    def __init__(self, world, extra):
        from .domain_catalog import build_domain_catalog
        from .domain_registry import default_rules, continuation_rules
        self._world = world
        self.rules = {}
        self.data = dict(catalog=json_copy(build_domain_catalog()), registry={}, states={},
                         intents={}, facts=[], transactions={}, observations={}, regional_causes={})
        settings = dict(seed=world._content_pack["seed"], shock=world.regional_state["shock"],
                        relief=world.regional_state["relief"], regions=sorted(world.regional_state["accounts"]))
        defaults = continuation_rules() if world._edition == 2 else default_rules()
        for supplied in [*defaults, *(extra or ())]:
            if not isinstance(supplied, DomainRule):
                raise ValueError("invalid domain registration")
            identifier(supplied.id)
            integer(supplied.version, 1)
            if world._edition == 2 and supplied.id == "player_gateway":
                raise ValueError("reserved source of externally submitted proposals")
            if supplied.id in self.rules:
                raise ValueError("duplicate domain authority")
            params = json_copy(supplied.params)
            options = world._domain_options.get(supplied.id, {})
            if (type(options) is not dict or options.keys() - params.keys()
                    or options.keys() & supplied.bindings.keys()):
                raise ValueError("unknown or bound domain option")
            params.update(deepcopy(options))
            for key, source in supplied.bindings.items():
                if source not in settings:
                    raise ValueError("unknown world input binding")
                params[key] = deepcopy(settings[source])
            rule = replace(supplied, params=params, accepts=deepcopy(supplied.accepts))
            state = json_copy(rule.initial(deepcopy(params)))
            if type(state) is not dict or type(params) is not dict:
                raise ValueError("domain state and parameters must be objects")
            accepts = {}
            for action, senders in rule.accepts.items():
                identifier(action)
                if type(senders) not in (tuple, list):
                    raise ValueError("explicit sender authorities required")
                for sender in senders:
                    identifier(sender)
                accepts[action] = sorted(set(senders))
            self.rules[rule.id] = rule
            self.data["states"][rule.id] = state
            self.data["registry"][rule.id] = dict(version=rule.version, params=params, accepts=accepts,
                                                  state_keys=sorted(state), bindings=json_copy(rule.bindings),
                                                  initial=_fingerprint(rule.initial),
                                                  handle=_fingerprint(rule.handle))
        if world._edition == 2:
            from .domain_catalog import build_continuation_catalog
            self.data["catalog"] = build_continuation_catalog(self.data["registry"], world.regional_state)
        required = {handler for item in self.data["catalog"].values() for handler in item["runtime_handlers"]}
        if required - self.rules.keys():
            raise ValueError("a handler declared by the domain catalog is missing")
        # The catalog can reference an existing holder's actual field. A reference
        # never creates a balance. Refuse a missing binding at assembly time.
        owned = {owner: set(state) for owner, state in self.data["states"].items()}
        if "regional_economy" not in owned or owned["regional_economy"] & world.regional_state.keys():
            raise ValueError("missing or ambiguous regional ledger")
        owned["regional_economy"].update(world.regional_state)
        for item in self.data["catalog"].values():
            for declaration in item["state_types"]:
                path = declaration["binding"]
                if path is not None:
                    owner, field = path.split("/", 1)
                    if owner != declaration["owner"] or field not in owned.get(owner, set()):
                        raise ValueError(f"catalog state binding does not resolve: {path}")
        from . import regions
        self.data["registry"]["regional_economy"]["native"] = {
            fn.__name__: _fingerprint(fn) for fn in (regions.handle_event, regions.settlement, regions.migration_size)
        }
        self.data["registry"]["regional_economy"]["native_parameters"] = native_parameters(
            world._content_pack["regions"])
        if world._edition == 2:
            from . import continuation_economy as edition
            from .domain_registry import continuation_constants
            self.data["registry"]["regional_economy"]["continuation_configuration"] = continuation_constants()
            self.data["registry"]["regional_economy"]["continuation_native"] = {
                fn.__name__: _fingerprint(fn) for fn in (edition.initialize, edition.execute, edition.native_event)
            }
        if world._domain_options.keys() - self.rules.keys():
            raise ValueError("unknown configurable domain")
        for owner in sorted(self.rules):
            self._deliver_later(world, f"start/{owner}", "intent", owner, owner, "start", {}, 1, "opening")
        for key, event in world.events.items():
            if event.kind.startswith("region_"):
                self.data["regional_causes"][key] = "opening"

    def _deliver_later(self, world, ref, kind, sender, target, action, payload, due, cause):
        self.data["intents"][ref] = self._queue(world, ref, kind, sender, target, action, payload, due, cause)

    @staticmethod
    def _queue(world, ref, kind, sender, target, action, payload, due, cause):
        world._schedule("domain_delivery", ref, due)
        return dict(id=ref, kind=kind, sender=sender, target=target,
                                         action=action, payload=payload, created=world.day,
                                         due=due, cause=cause, status="pending")

    def handle(self, world, event):
        message = self.data["intents"][event.ref]
        owner, action = message["target"], message["action"]
        transaction = dict(owner=owner, day=event.due, cause=message["cause"], status="accepted")
        if message["kind"] == "observe":
            record = dict(id=event.ref, source=message["sender"], topic=action, day=event.due,
                          cause=message["cause"], payload=deepcopy(message["payload"]))
            self.data["observations"].setdefault(owner, []).append(record)
            transaction["status"] = "delivered"
        else:
            rule = self.rules.get(owner)
            try:
                if rule is None or (message["sender"] != owner
                                    and message["sender"] not in rule.accepts.get(action, ())):
                    raise _Refused("recipient has not authorized this sender and action")
                state = self.data["states"][owner]
                presence = {}
                if world._edition == 2 and owner == "governance":
                    residents = world.regional_state["named_residents"]
                    presence = {(member, "xian"): residents[member]["location"] == "xian"
                                for member in state["registrars"] if member in residents}
                ctx = Context(owner, state, rule.params, message, event.due, edition=world._edition, presence=presence)
                from . import continuation_economy as edition
                if world._edition == 2 and owner == "regional_economy" and action in edition.COMMANDS:
                    draft = self._economic_draft(world)
                    edition.execute(draft, ctx, action, deepcopy(message["payload"]))
                    self._commit(draft, event.ref, owner, ctx)
                    self._publish_economy(world, draft, event.ref)
                else:
                    rule.handle(ctx, action, deepcopy(message["payload"]))
                    self._commit(world, event.ref, owner, ctx)
            except _Refused as denied:
                transaction.update(status="rejected", reason=str(denied))
        message["status"] = transaction["status"]
        self.data["transactions"][event.ref] = transaction

    def _commit(self, world, cause, owner, ctx):
        # Validate every proposed mutation before committing even the first one.
        state = json_copy(ctx.state)
        if type(state) is not dict or sorted(state) != self.data["registry"][owner]["state_keys"]:
            raise ValueError("handler wrote outside its declared state")
        staged = []
        for key, (kind, target, action, payload, delay) in ctx._outbox.items():
            ref = sha256(encoded([cause, key]).encode()).hexdigest()
            if ref in self.data["intents"]:
                raise ValueError("intent identity already committed")
            staged.append((ref, kind, owner, target, action, payload, world.day + delay, cause))
        draft = copy(world)
        draft.events = dict(world.events)
        messages = {entry[0]: self._queue(draft, *entry) for entry in staged}
        facts = [dict(id=f"{cause}/{index}", owner=owner, day=world.day,
                      topic=topic, payload=json_copy(payload), cause=cause)
                 for index, (topic, payload) in enumerate(ctx._facts)]
        world.events = draft.events
        self.data["intents"].update(messages)
        self.data["states"][owner] = state
        self.data["facts"].extend(facts)

    def factor(self, name, region, day):
        entry = self.data["states"]["regional_economy"][name].get(region)
        percent = entry["percent"] if entry and entry["received"] <= day < entry["expires"] else 100
        if self._world._edition == 2 and name == "labor_factor":
            service = self._world.regional_state["service_effects"].get(region)
            if service and service["start"] <= day < service["expires"]:
                percent = min(100, percent + service["points"])
        return percent

    @staticmethod
    def _economic_draft(world):
        draft = copy(world)
        draft.regional_state = deepcopy(world.regional_state)
        draft.events = dict(world.events)
        return draft

    def _publish_economy(self, world, draft, cause):
        for key in draft.events.keys() - world.events.keys():
            if draft.events[key].kind.startswith("region_"):
                self.data["regional_causes"][key] = cause
        world.regional_state = draft.regional_state
        world.events = draft.events

    def economic_event(self, world, event):
        from . import regions
        # The legacy economic authority is the sole writer of its actual accounts.
        # Stage its event on a detached ledger/queue before publishing its effects.
        draft = self._economic_draft(world)
        if world._edition == 2:
            from . import continuation_economy
            owner = "regional_economy"
            ctx = Context(owner, self.data["states"][owner], self.rules[owner].params,
                          {"sender": owner, "id": event.id}, event.due, edition=world._edition)
            continuation_economy.native_event(draft, event, ctx)
            self._commit(draft, event.id, owner, ctx)
        else:
            regions.handle_event(draft, event)
        self._publish_economy(world, draft, event.id)
        self.data["transactions"][event.id] = dict(owner="regional_economy", day=event.due,
                                                   status="accepted", cause=self.data["regional_causes"][event.id])
        record = dict(kind=event.kind, record=event.ref)
        if event.kind == "region_tick":
            record["production"] = {k: a["last_yield"] for k, a in world.regional_state["accounts"].items()}
            record["constraints"] = {
                key: {name: entry["cause"] for name, values in self.data["states"]["regional_economy"].items()
                      if (entry := values.get(key)) and entry["received"] <= world.day < entry["expires"]}
                for key in world.regional_state["accounts"]
            }
        if world._edition == 2 and event.kind == "region_tick":
            record["public_services"] = {
                key: effect["cause"] for key, effect in world.regional_state["service_effects"].items()
                if effect["start"] <= world.day < effect["expires"]
            }
        self.data["facts"].append(dict(id=event.id, owner="regional_economy", day=event.due,
                                       topic=event.kind, payload=record, cause=event.id))


def snapshot(world):
    saved = dict(schema=4, day=world.day, content_pack=deepcopy(world._content_pack),
                blocked_routes=[list(edge) for edge in sorted(world._blocked_routes)],
                domain_options=deepcopy(world._domain_options),
                kernel=deepcopy(world._kernel.data), regional_state=deepcopy(world.regional_state),
                events=[asdict(world.events[key]) for key in sorted(world.events)], processed=sorted(world.processed))
    if world._edition == 2:
        saved.update(schema=5, player_actor=world._player_actor, player_inputs=deepcopy(world._player_inputs),
                     continuation_basis_sha256=world._continuation_basis)
    return saved


def restore(world_type, data, registry):
    from .content_pack import validate_content_pack
    keys = {"schema", "day", "content_pack", "kernel", "regional_state", "events", "processed", "blocked_routes", "domain_options"}
    edition = 2 if data["schema"] == 5 else 1
    if edition == 2:
        keys.update(("player_actor", "player_inputs", "continuation_basis_sha256"))
    if set(data) != keys or type(data["regional_state"]) is not dict or type(data["kernel"]) is not dict:
        raise ValueError("invalid composed world checkpoint")
    integer(data["day"])
    if type(data["processed"]) is not list or data["day"] // TEN_DAYS > len(data["processed"]):
        raise ValueError("missing composed event history")
    try:
        pack = validate_content_pack(data["content_pack"])
        state = data["regional_state"]
        expected = world_type.open_world(shock=state["shock"], relief=state["relief"],
                                         seed=pack["seed"], registry=registry, blocked_routes=data["blocked_routes"],
                                         domain_options=data["domain_options"], edition=edition,
                                         player_actor=data.get("player_actor"))
        inputs = data.get("player_inputs", [])
        if type(inputs) is not list:
            raise ValueError("invalid external input history")
        if edition == 2 and data["continuation_basis_sha256"] != expected._continuation_basis:
            raise ValueError("continuation content basis differs")
        if (encoded(expected._content_pack) != encoded(pack)
                or encoded(expected._kernel.data["registry"]) != encoded(data["kernel"]["registry"])
                or encoded(expected._kernel.data["catalog"]) != encoded(data["kernel"]["catalog"])):
            raise ValueError("content package, domain catalog or registered rules differ")
        # Reproduce the precise committed prefix. At a failed same-day event,
        # successful earlier deliveries remain committed and the failed one remains due.
        done = set(data["processed"])
        index = 0
        for count in range(len(done) + 1):
            while index < len(inputs) and inputs[index]["after"] == count:
                entry = inputs[index]
                day = entry["day"]
                event = expected._next_event()
                if type(day) is not int or not expected.day <= day <= data["day"] or (event and event.due < day):
                    raise ValueError("external intent crossed an unprocessed event")
                expected.day = day
                expected.submit_intent(entry["actor"], entry["action"], entry["payload"], key=entry["key"])
                index += 1
            if count == len(done):
                break
            event = expected._next_event()
            if event is None or event.due > data["day"] or event.id not in done:
                raise ValueError("noncausal event history")
            expected._run_event(event)
        if index != len(inputs):
            raise ValueError("external intent has no committed world prefix")
        next_event = expected._next_event()
        if next_event is not None and next_event.due < data["day"]:
            raise ValueError("overdue event missing from checkpoint")
        expected.day = data["day"]
        if encoded(snapshot(expected)) != encoded(data):
            raise ValueError("world facts or pending deliveries disagree with history")
        return expected
    except (TypeError, KeyError, IndexError) as exc:
        raise ValueError("invalid composed world checkpoint fields") from exc
