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
