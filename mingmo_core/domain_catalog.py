"""Serializable Issue #6 domain contracts, without a second state or clock.

The twelve formal domains follow R5 6.4.1 plus the natural foundation in 6.5.
``regional_economy`` is a shared adapter, not a thirteenth formal domain. State
bindings are logical ``handler/state`` addresses; projections name the original
owner rather than allocate another balance. Request declarations describe the
boundary: the receiver still checks authority before the World commits a fact.

Capability flags describe this batch's limited mechanisms, not completion of a
whole formal domain. Unimplemented contracts have no runtime handler. The
catalog is metadata only: importing or querying it never runs a world event.
"""
from copy import deepcopy
import json
import re


CATALOG_VERSION = 1
FORMAL_DOMAIN_IDS = (
    "household", "health", "society", "education", "production", "trade",
    "transport", "governance", "justice", "politics", "information", "nature",
)
BASE_DOMAIN_ID = "regional_economy"


def _state(name, owner, binding=None):
    return dict(name=name, owner=owner, binding=binding)


def _accept(authority, implemented=False):
    return dict(authority=authority, implemented=implemented)


def _emit(action, target, implemented=False):
    return dict(action=action, target=target, implemented=implemented)


def _domain(label, *, subjects, authority, states, accepts=None, emits=(),
            handlers=(), autonomous=False, connected=False, contract_only=False,
            scope, formal=True, reference="R5 6.4.1"):
    return dict(
        version=CATALOG_VERSION, label=label, formal_domain=formal, subjects=list(subjects),
        authority=list(authority), state_types=deepcopy(list(states)),
        accepts=dict(accepts or {}), emits=list(emits), dependencies=[],
        runtime_handlers=list(handlers),
        capabilities=dict(autonomous=autonomous,
                          economic_facts_connected=connected,
                          contract_only=contract_only),
        implementation_scope=scope, reference=reference,
    )


def _definitions():
    accounts = _state("resident_accounts", BASE_DOMAIN_ID, "regional_economy/accounts")
    treasury = _state("public_treasury", BASE_DOMAIN_ID, "regional_economy/treasury")
    transfers = _state("regional_transfers", BASE_DOMAIN_ID, "regional_economy/transfers")
    reports = _state("regional_reports", BASE_DOMAIN_ID, "regional_economy/reports")
    refusals = _state("external_trade_refusals", BASE_DOMAIN_ID, "regional_economy/refusals")
    office = _state("care_office", "governance", "governance/office")
    decisions = _state("care_decisions", "governance", "governance/decisions")
    catalog = {
        BASE_DOMAIN_ID: _domain(
            "共享区域经济账本适配器", formal=False, reference="Technical design 10.1",
            subjects=("resident_account_holders", "ming_treasury", "regional_carriers"),
            authority=("Own existing resident, treasury and consignment balances once.",
                       "A domain request cannot directly write these balances."),
            states=(accounts, treasury, transfers, reports, refusals),
            accepts={
                "yield_factor": _accept("Registered nature handler, within its output scope.", True),
                "labor_factor": _accept("Registered health handler, within its output scope.", True),
                "resource_request": _accept("The resource holder or its effective delegate."),
                "employment_request": _accept("The worker's consent and the employer's authority."),
                "trade_request": _accept("Both counterparties and the actual resource holders."),
                "tax_request": _accept("The competent authority over the specified account and period."),
            },
            handlers=(BASE_DOMAIN_ID,), autonomous=True, connected=True,
            scope="Existing regional production, consumption, migration, trade, remittance, relief and reports; synthetic quantities.",
        ),
        "household": _domain(
            "家庭、居住、人生与继承",
            subjects=("named_household_groups", "resident_account_holders"),
            authority=("Households decide their own requests; their people remain in the original regional population.",
                       "No duplicated population, private balance or inherited office is created."),
            states=(accounts, _state("household_groups", "household", "household/households"),
                    _state("household_requests", "household", "household/requests")),
            accepts={"household_arrangement": _accept("The affected household and any required individual consent.")},
            emits=(_emit("request_care", "governance", True),
                   _emit("employment_request", BASE_DOMAIN_ID),
                   _emit("file_petition", "justice", True)),
            handlers=("household",), autonomous=True, connected=True,
            scope="Two household groups already included in regional residents can seek care; inheritance and household law remain contracts.",
        ),
        "health": _domain(
            "健康、照护与公共卫生",
            subjects=("household_members", "care_providers"),
            authority=("Only completed, authorized care can change this handler's care and labour constraints.",
                       "It requests a regional labour factor rather than editing regional people or money."),
            states=(_state("health_cases", "health", "health/cases"),
                    _state("health_labor_factors", "health", "health/labor_factors")),
            accepts={"provide_care": _accept("The care institution with actual allocated service capacity.", True)},
            emits=(_emit("labor_factor", BASE_DOMAIN_ID, True),),
            handlers=("health",), autonomous=True, connected=True,
            scope="Actual care completion releases a limited labour constraint; disease spread and full public health are not implemented.",
        ),
        "society": _domain(
            "身份、关系、组织与地方社会",
            subjects=("local_associations", "members", "appointing_offices"),
            authority=("An association controls only its own places and appointments.",
                       "Qualification must arrive before appointment; arrival at another office remains that office's decision."),
            states=(office, _state("local_associations", "society", "society/association"),
                    _state("association_members", "society", "society/members"),
                    _state("association_vacancies", "society", "society/vacancies"),
                    _state("association_appointments", "society", "society/appointments"),
                    _state("local_customs", "society", "society/local_customs"),
                    _state("custom_npcs", "society", "society/custom_npcs"),
                    _state("custom_plans", "society", "society/custom_plans"),
                    _state("condition_reports", "society", "society/condition_reports"),
                    _state("conditional_events", "society", "society/conditional_events"),
                    _state("custom_outcomes", "society", "society/custom_outcomes")),
            accepts={"qualification": _accept("The education institution that completed the training.", True),
                     "membership_request": _accept("The organization and the affected person's consent."),
                     "receive_condition_report": _accept("The natural authority supplying an actually observed water condition.", True),
                     "custom_service_decision": _accept("The governance holder that actually accepted, completed or refused service.", True),
                     "receive_verified_condition": _accept("The natural record holder answering from its actual settled water ledger.", True)},
            emits=(_emit("enrol", "education", True),
                   _emit("publish_appointment", "information", True),
                   _emit("accept_registrar", "governance", True),
                   _emit("custom_assistance", "governance", True),
                   _emit("verify_condition_report", "nature", True)),
            handlers=("society",), autonomous=True, connected=True,
            scope="Limited association, training and appointment chain plus two synthetic local customs: received/verified reports can revise future NPC plans, and actual service receipts cause recurring reassessment; no additional population or money ledger.",
        ),
        "education": _domain(
            "教育、职业、考试与任官",
            subjects=("students", "teachers", "appointing_associations"),
            authority=("The education institution owns its teacher slots, enrolments and actual qualifications.",
                       "A qualification cannot itself appoint someone or grant another office's resources."),
            states=(_state("teacher_slots", "education", "education/teacher_slots"),
                    _state("students", "education", "education/students"),
                    _state("education_qualifications", "education", "education/qualifications")),
            accepts={"enrol": _accept("The requesting association and an actually available teacher slot.", True),
                     "complete_training": _accept("The education handler with a due enrolment and completed work.", True),
                     "training_request": _accept("The learner and an institution with a real place.")},
            emits=(_emit("qualification", "society", True),
                   _emit("employment_request", BASE_DOMAIN_ID)),
            handlers=("education",), autonomous=True, connected=True,
            scope="Finite teacher slots, completed training and delivered qualification used by the organization; examinations and full education policy remain contracts.",
        ),
        "production": _domain(
            "土地、农事、工艺与产业",
            subjects=("resident_producers", "land_users", "workshops"),
            authority=("Production uses actual local inputs and rights; projected output is not spendable stock.",),
            states=(accounts, _state("land_use_rights", "production")),
            accepts={"production_order": _accept("The producer with effective land, labour and input rights.")},
            emits=(_emit("resource_request", BASE_DOMAIN_ID),),
            handlers=(BASE_DOMAIN_ID,), connected=True,
            scope="Reads the existing regional production and consumption facts; no separate industry balance or complete land/workshop simulation.",
        ),
        "trade": _domain(
            "财产、价格、信贷与贸易",
            subjects=("buyers", "sellers", "creditors", "custodians"),
            authority=("Counterparties may propose transactions; only the existing holder can reserve or transfer a resource.",
                       "Ownership, custody, payment and obligations must remain distinct."),
            states=(accounts, transfers, _state("credit_obligations", "trade")),
            accepts={"trade_offer": _accept("The offering party and any effective mandate.")},
            emits=(_emit("trade_request", BASE_DOMAIN_ID),),
            handlers=(BASE_DOMAIN_ID,), connected=True,
            scope="Existing regional bilateral trade and settlement are projected here; general bargaining and credit remain contracts.",
        ),
        "transport": _domain(
            "交通、水利、驿传与跨区人口",
            subjects=("carriers", "migrating_groups", "route_operators"),
            authority=("A journey must use a real route and available capacity; arrival is never inferred from a promise.",),
            states=(transfers, _state("transport_rights", "transport")),
            accepts={"journey_request": _accept("The traveller or holder, valid route access and carrier capacity.")},
            emits=(_emit("resource_request", BASE_DOMAIN_ID),
                   _emit("observation_notice", "information")),
            handlers=(BASE_DOMAIN_ID,), connected=True,
            scope="Existing regional cargo, payment and migration transit are reused; detailed waterworks and postal operation remain contracts.",
        ),
        "governance": _domain(
            "地方治理、公役、赋税与救助",
            subjects=("competent_local_offices", "service_holders"),
            authority=("The care office controls only its own finite service slots and decisions.",
                       "A service decision cannot spend the Ming treasury or another household's money."),
            states=(office, decisions, treasury, reports,
                    _state("register_corrections", "governance", "governance/civil_register"),
                    _state("registry_clerk_capacity", "governance", "governance/clerk_slots"),
                    _state("mutual_aid_offices", "governance", "governance/mutual_aid_offices"),
                    _state("mutual_aid_decisions", "governance", "governance/mutual_aid_decisions")),
            accepts={
                "request_care": _accept("A household in the institution's declared jurisdiction.", True),
                "apply_register_correction": _accept("The competent dispute institution and an effective ruling.", True),
                "policy_order": _accept("The institution competent over this exact policy and jurisdiction."),
                "accept_registrar": _accept("The appointing association and an actually qualified, arrived clerk.", True),
                "custom_assistance": _accept("The society handler, a recognized local member and the office's finite slots.", True),
            },
            emits=(_emit("provide_care", "health", True),
                   _emit("execution_receipt", "justice", True),
                   _emit("tax_request", BASE_DOMAIN_ID),
                   _emit("custom_service_decision", "society", True),
                   _emit("publish_custom_outcome", "information", True)),
            handlers=("governance", BASE_DOMAIN_ID), autonomous=True, connected=True,
            scope="Finite care-service acceptance/refusal plus existing fiscal projections; office capacity is not a duplicate public treasury.",
        ),
        "justice": _domain(
            "争议、调解、审理与履行",
            subjects=("petitioning_households", "competent_dispute_office", "executing_offices"),
            authority=("A competent office may register a ruling and obligation; the actual record holder executes it.",
                       "A ruling is not an execution receipt, closure or a party's knowledge."),
            states=(_state("civil_cases", "justice", "justice/cases"),),
            accepts={
                "file_petition": _accept("Only the registered household handler acting for its affected household.", True),
                "execution_receipt": _accept("The governance office that actually owns the affected record.", True),
            },
            emits=(_emit("apply_register_correction", "governance", True),),
            handlers=("justice",), autonomous=True,
            scope="A limited petition, ruling, actual record correction and receipt chain; assets and silver remain with their existing holders.",
        ),
        "politics": _domain(
            "中央机构、政治、对外关系与战略压力",
            subjects=("ming_treasury", "regional_authorities", "independent_external_polities"),
            authority=("Each polity controls only its own resources and may refuse cooperation.",
                       "A central instruction is not local compliance; combat results need a separate validated interface."),
            states=(treasury, reports, refusals, _state("political_mandates", "politics")),
            accepts={"regional_report": _accept("An identifiable sender and an actually received report.")},
            emits=(_emit("policy_order", "governance"), _emit("tax_request", BASE_DOMAIN_ID)),
            handlers=(BASE_DOMAIN_ID,), connected=True,
            scope="Existing finite Ming relief/remittance and external trade refusals are visible projections; full politics, diplomacy and combat are contracts.",
        ),
        "information": _domain(
            "消息、文化公共生活、史实与世界延续",
            subjects=("witnesses", "senders", "recipients", "public_institutions"),
            authority=("Only actually delivered evidence changes a recipient's knowledge.",
                       "Messages and projections cannot write the facts they describe."),
            states=(reports, _state("public_records", "information", "information/public_records"),
                    _state("custom_bulletins", "information", "information/custom_bulletins")),
            accepts={"publish_appointment": _accept("The organization that actually made the appointment.", True),
                     "observation_notice": _accept("An identifiable source with a real observation and transmission route."),
                     "publish_custom_outcome": _accept("The governance holder that actually performed or refused service.", True)},
            handlers=("information", BASE_DOMAIN_ID), autonomous=True, connected=True,
            scope="Publishes actual appointments after reception and audience delivery, alongside existing delayed reports; complete public life and history mechanisms remain contracts.",
        ),
        "nature": _domain(
            "天气、季节、水土与自然环境", reference="R5 6.5",
            subjects=("water_sources", "irrigated_areas", "environmental_processes"),
            authority=("The nature handler owns its water stock and flow ledger, not crop, population or treasury balances.",
                       "A yield factor is a request to the registered economic owner, not a direct grain adjustment."),
            states=(_state("water_stocks", "nature", "nature/water_stocks"),
                    _state("water_ledger", "nature", "nature/water_ledger")),
            accepts={"verify_condition_report": _accept("The society handler asking for an existing, identifiable water record.", True)},
            emits=(_emit("yield_factor", BASE_DOMAIN_ID, True),
                   _emit("receive_condition_report", "society", True),
                   _emit("receive_verified_condition", "society", True)),
            handlers=("nature",), autonomous=True, connected=True,
            scope="Named headwater and irrigation stocks, replenishment, evaporation and actual allocation; no full historical weather or geography calibration.",
        ),
    }
    for key, domain in catalog.items():
        dependencies = {state["owner"] for state in domain["state_types"] if state["owner"] != key}
        dependencies.update(request["target"] for request in domain["emits"] if request["target"] != key)
        domain["dependencies"] = sorted(dependencies)
    return catalog


def validate_domain_catalog(catalog):
    """Reject orphan state owners, request routes and contradictory capabilities.

    Additional domain IDs are allowed. Dependencies can contain cycles because
    they describe requests and shared facts, not Python import order. Validation
    never imports a handler or authorizes a world action.
    """
    if type(catalog) is not dict or not catalog:
        raise ValueError("domain catalog must be a nonempty mapping")
    try:
        json.dumps(catalog, allow_nan=False)
    except (TypeError, ValueError) as exc:
        raise ValueError("domain catalog must be JSON serializable") from exc
    required = {"version", "label", "formal_domain", "subjects", "authority", "state_types", "accepts",
                "emits", "dependencies", "runtime_handlers", "capabilities", "implementation_scope", "reference"}
    state_owners = {}
    for key, domain in catalog.items():
        if type(key) is not str or re.fullmatch(r"[a-z][a-z0-9_.-]*", key) is None:
            raise ValueError("invalid domain ID")
        if type(domain) is not dict or not required <= domain.keys():
            raise ValueError("incomplete domain contract")
        if type(domain["version"]) is not int or domain["version"] != CATALOG_VERSION:
            raise ValueError("unsupported domain catalog version")
        for field in ("label", "implementation_scope", "reference"):
            if type(domain[field]) is not str or not domain[field].strip():
                raise ValueError("domain text must be explicit")
        if type(domain["formal_domain"]) is not bool:
            raise ValueError("formal-domain status must be a boolean")
        for field in ("subjects", "authority", "dependencies", "runtime_handlers"):
            values = domain[field]
            if (type(values) is not list or any(type(value) is not str or not value.strip() for value in values)
                    or len(set(values)) != len(values)):
                raise ValueError("domain lists must contain distinct names")
        if not domain["subjects"] or not domain["authority"]:
            raise ValueError("a domain must name responsible subjects and authority")
        flags = domain["capabilities"]
        if (type(flags) is not dict or set(flags) != {"autonomous", "economic_facts_connected", "contract_only"}
                or any(type(value) is not bool for value in flags.values())):
            raise ValueError("invalid domain capability flags")
        if flags["contract_only"] and (flags["autonomous"] or flags["economic_facts_connected"] or domain["runtime_handlers"]):
            raise ValueError("a contract-only domain cannot claim a running mechanism")
        if flags["autonomous"] and not domain["runtime_handlers"]:
            raise ValueError("actual autonomy needs a runtime binding")
        if type(domain["state_types"]) is not list or not domain["state_types"]:
            raise ValueError("a domain must name its state contracts")
        names = set()
        for state in domain["state_types"]:
            if (type(state) is not dict or set(state) != {"name", "owner", "binding"}
                    or any(type(state[field]) is not str or not state[field].strip() for field in ("name", "owner"))
                    or (state["binding"] is not None and (type(state["binding"]) is not str or not state["binding"].strip()))):
                raise ValueError("invalid state type declaration")
            if state["binding"] is not None and not state["binding"].startswith(state["owner"] + "/"):
                raise ValueError("state binding must address its declared owner")
            if state["name"] in names:
                raise ValueError("duplicate state type in a domain")
            names.add(state["name"])
            if state["owner"] == key:
                if state["name"] in state_owners:
                    raise ValueError("state type has more than one owner")
                state_owners[state["name"]] = (key, state["binding"])
        if type(domain["accepts"]) is not dict or type(domain["emits"]) is not list:
            raise ValueError("invalid request declarations")
        if (any(value.get("implemented") is True for value in domain["accepts"].values() if type(value) is dict)
                or any(value.get("implemented") is True for value in domain["emits"] if type(value) is dict)) and not domain["runtime_handlers"]:
            raise ValueError("implemented requests need a runtime binding")
        for action, acceptance in domain["accepts"].items():
            if (type(action) is not str or not action.strip() or type(acceptance) is not dict
                    or set(acceptance) != {"authority", "implemented"}
                    or type(acceptance["authority"]) is not str or not acceptance["authority"].strip()
                    or type(acceptance["implemented"]) is not bool):
                raise ValueError("request acceptance must declare its authority")
    for key, domain in catalog.items():
        dependencies = set(domain["dependencies"])
        if key in dependencies or not dependencies <= catalog.keys():
            raise ValueError("orphan or self domain dependency")
        needed = set()
        for state in domain["state_types"]:
            if state_owners.get(state["name"]) != (state["owner"], state["binding"]):
                raise ValueError("state projection disagrees with its unique owner")
            if state["owner"] != key:
                needed.add(state["owner"])
        routes = set()
        for request in domain["emits"]:
            if (type(request) is not dict or set(request) != {"action", "target", "implemented"}
                    or type(request["action"]) is not str or not request["action"].strip()
                    or type(request["target"]) is not str or type(request["implemented"]) is not bool):
                raise ValueError("invalid outbound request")
            action, target = request["action"], request["target"]
            if target not in catalog or action not in catalog[target]["accepts"]:
                raise ValueError("request has no registered receiver")
            if request["implemented"] and not catalog[target]["accepts"][action]["implemented"]:
                raise ValueError("implemented request has only a contract receiver")
            if (action, target) in routes:
                raise ValueError("duplicate outbound request")
            routes.add((action, target))
            if target != key:
                needed.add(target)
        if not needed <= dependencies:
            raise ValueError("request or state owner is absent from domain dependencies")


def build_domain_catalog():
    """Return an independent JSON catalog; this does not create runtime state."""
    catalog = _definitions()
    validate_domain_catalog(catalog)
    return deepcopy(catalog)


def build_continuation_catalog(registry, ledger):
    """Bind edition-two policies, records and requests to their actual single writers."""
    catalog = build_domain_catalog()
    descriptions = {
        "external_policy": ("后金地方储粮与民用贸易决策", "later_jin_market_authority",
                            "Only this polity's own received market statements support its sale reserve."),
        "fiscal_policy": ("赈粮与照护拨款用途议决", "ming_budget_office",
                          "Decide priorities from received reports. Settlement belongs to the treasury ledger."),
    }
    for owner, (label, subject, scope) in descriptions.items():
        catalog[owner] = _domain(label, subjects=(subject,), authority=(scope,), states=(),
                                 handlers=(owner,), autonomous=True, connected=True, formal=False, scope=scope)
    # Additional registered plugins retain their distinct runtime contract and namespace.
    for owner, binding in registry.items():
        if owner not in catalog:
            continue
        item = catalog[owner]
        existing = {s["binding"] for s in item["state_types"]}
        fields = list(binding["state_keys"])
        if owner == BASE_DOMAIN_ID:
            fields.extend(ledger)
        for field in sorted(fields):
            path = owner + "/" + field
            if path not in existing:
                item["state_types"].append(_state(path, owner, path))
        for action, senders in binding["accepts"].items():
            item["accepts"].setdefault(action, _accept("Authorized senders: " + ", ".join(senders), True))
            for sender in senders:
                if sender not in catalog or sender == owner:
                    continue
                routes = catalog[sender]["emits"]
                if not any(r["action"] == action and r["target"] == owner for r in routes):
                    routes.append(_emit(action, owner, True))
    projections = {
        "politics": ("external_policy", "fiscal_policy"),
        "trade": ("external_policy",), "governance": ("fiscal_policy",),
        "household": (BASE_DOMAIN_ID,), "transport": ("household",),
    }
    for key, owners in projections.items():
        item = catalog[key]
        for owner in owners:
            if owner not in item["runtime_handlers"]:
                item["runtime_handlers"].append(owner)
            seen = {s["name"] for s in item["state_types"]}
            for state in catalog[owner]["state_types"]:
                if state["owner"] != owner or state["name"] in seen:
                    continue
                if owner == BASE_DOMAIN_ID and state["binding"] != BASE_DOMAIN_ID + "/named_residents":
                    continue
                if owner == "household" and state["binding"] != "household/mobility_reports":
                    continue
                item["state_types"].append(deepcopy(state))
        item["capabilities"].update(autonomous=True, economic_facts_connected=True, contract_only=False)
    catalog["politics"]["implementation_scope"] = "Actual finite Ming budget priorities and independent Later Jin reserve decisions use separately delivered evidence."
    for key, item in catalog.items():
        dependencies = {s["owner"] for s in item["state_types"]} | {r["target"] for r in item["emits"]}
        item["dependencies"] = sorted(dependencies - {key})
    validate_domain_catalog(catalog)
    return catalog
