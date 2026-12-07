"""Compose the shipped content here; third-party rules register through World.open_world."""
from dataclasses import replace

from .civil_disputes import decorate as civil_registry
from .domain_kernel import economic_rule
from .institution_rules import install as staff_registry
from .local_customs import decorate as customs_registry
from .sector_rules import rules as sector_rules


def default_rules():
    rules = customs_registry(staff_registry(civil_registry([economic_rule(), *sector_rules()])))
    bindings = {"nature": {"drought": "shock"}, "society": {"world_seed": "seed"}}
    return [replace(rule, bindings={**(rule.bindings or {}), **bindings.get(rule.id, {})})
            for rule in rules]

def continuation_rules():
    """Install edition-two authorities without changing the edition-one registry."""
    from . import continuation_economy, external_policy, fiscal_policy, resident_mobility, study_waitlist
    rules = resident_mobility.decorate(fiscal_policy.install(default_rules()))
    result = []
    for rule in rules:
        if rule.id == "regional_economy":
            rule = replace(rule, version=2, accepts={**rule.accepts, **continuation_economy.COMMANDS},
                           params={**rule.params, **continuation_economy.ECONOMIC_PARAMS})
        result.append(rule)
    return study_waitlist.decorate([*result, external_policy.rule()])


def continuation_constants():
    """Lock the shipped rule modules' actual business constants, even before first use."""
    from . import (civil_disputes, continuation_economy, external_policy, fiscal_policy,
                   institution_rules, local_customs, resident_mobility, sector_rules, study_waitlist)

    def freeze(value):
        if type(value) in (str, int, bool, type(None)):
            return value
        if type(value) in (tuple, list):
            return [freeze(entry) for entry in value]
        if type(value) in (frozenset, set):
            return sorted(freeze(entry) for entry in value)
        if type(value) is dict:
            return {key: freeze(entry) for key, entry in value.items()}
        raise ValueError("unsupported shipped rule constant")

    return {module.__name__.split(".")[-1]: {
                key: freeze(value) for key, value in vars(module).items() if key.isupper()
            } for module in (civil_disputes, continuation_economy, external_policy, fiscal_policy,
                             institution_rules, local_customs, resident_mobility, sector_rules, study_waitlist)}
