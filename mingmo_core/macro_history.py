"""Conditional historical windows; proposals only, never a second world writer.

The evidence supports place/time and comparison dates.  Loss magnitudes, growing
months, model-month inspection windows and report processing delays are synthetic.
The caller commits the returned plan atomically and delivers reports when due.
It may add actual route travel time to that strictly positive processing delay.
No template changes ownership, control, population, food or actor knowledge.
"""
from copy import deepcopy
from hashlib import sha256
import json


VERSION = "macro-history-1"
_CLIMATE_URL = "https://cp.copernicus.org/articles/20/2287/2024/"
_BEIJING_URL = "https://www.dpm.org.cn/research_talk/252316.html"

# Importable content, frozen by the content-pack owner rather than patched into
# an existing save.  Calendar windows below are coarse model-month comparisons;
# the Ming lunisolar reference is deliberately not converted to a Gregorian day.
DEFAULT_TEMPLATES = [
    {
        "id": "jianghuai.drought.v1", "mode": "external_pressure", "target": "jianghuai",
        "window": {"start": [1640, 1], "end": [1641, 12]},
        "source_ids": ["chen2024.chongzhen_drought"],
        "sources": [{"id": "chen2024.chongzhen_drought", "url": _CLIMATE_URL,
                     "supports": "regional drought exposure during 1640–1641",
                     "does_not_support": "a fixed county/month crop-loss percentage"}],
        "effect": {"channel": "water_loss_bp", "value": 2500,
                   "classification": "synthetic", "parameter_id": "jianghuai.test_water_loss_bp",
                   "scope": "jianghuai growing months within 1640–1641"},
    },
    {
        "id": "jianghuai.distress.v1", "mode": "conditional_social", "target": "jianghuai",
        "window": {"start": [1640, 1], "end": [1641, 12]},
        "source_ids": ["chen2024.chongzhen_drought"],
        "sources": [{"id": "chen2024.chongzhen_drought", "url": _CLIMATE_URL,
                     "supports": "a reason to inspect drought-to-famine transmission",
                     "does_not_support": "automatic famine, migration or government collapse"}],
        "report": {"recipient": "ming", "minimum_delay": 2, "maximum_delay": 4,
                   "classification": "synthetic", "scope": "civilian local-condition reporting"},
    },
    {
        "id": "beijing.1644.v1", "mode": "comparison", "target": "shuntian",
        "window": {"start": [1644, 1], "end": [1644, 12]},
        "reference_date": {"calendar": "ming_lunisolar", "year": 1644, "month": 3, "day": 19},
        "window_classification": "synthetic_coarse_model_month_inspection",
        "source_ids": ["palace_museum.beijing1644"],
        "sources": [{"id": "palace_museum.beijing1644", "url": _BEIJING_URL,
                     "supports": "historical Beijing control-change comparison and chronology",
                     "does_not_support": "overwriting this save's control or all regions' recognition"}],
        "original_controller": "ming", "historical_successor": "northwest",
        "report": {"recipient": "ming", "minimum_delay": 2, "maximum_delay": 4,
                   "classification": "synthetic", "scope": "comparison notice, not legal succession"},
    },
]


def _int(value, name, minimum=0, maximum=None):
    if type(value) is not int or value < minimum or (maximum is not None and value > maximum):
        raise ValueError(f"invalid {name}")
    return value


def _calendar(value, name):
    if not isinstance(value, (list, tuple)) or len(value) != 2:
        raise ValueError(f"invalid {name}")
    return (_int(value[0], name + ".year", 1), _int(value[1], name + ".month", 1, 12))


def _serial(calendar):
    return calendar[0] * 12 + calendar[1] - 1


def _templates(content):
    templates = deepcopy(content.get("history_templates", DEFAULT_TEMPLATES))
    if not isinstance(templates, list):
        raise ValueError("history_templates must be a list")
    seen = set()
    for template in templates:
        if not isinstance(template, dict):
            raise ValueError("invalid history template")
        for key in ("id", "mode", "target", "window", "source_ids", "sources"):
            if key not in template:
                raise ValueError(f"history template missing {key}")
        if not isinstance(template["id"], str) or not template["id"] or template["id"] in seen:
            raise ValueError("duplicate/invalid history template id")
        seen.add(template["id"])
        if template["mode"] not in ("external_pressure", "conditional_social", "comparison"):
            raise ValueError("unsupported history template mode")
        if not isinstance(template["target"], str) or not template["target"]:
            raise ValueError("invalid history target")
        start = _calendar(template["window"]["start"], "window.start")
        end = _calendar(template["window"]["end"], "window.end")
        if start > end:
            raise ValueError("reversed history window")
        if not template["source_ids"] or not isinstance(template["sources"], list):
            raise ValueError("history source required")
        if template["mode"] == "external_pressure":
            effect = template.get("effect", {})
            if effect.get("channel") != "water_loss_bp":
                raise ValueError("history may only propose water_loss_bp")
            _int(effect.get("value"), "water_loss_bp", 0, 10000)
            if effect.get("classification") != "synthetic":
                raise ValueError("historical evidence does not calibrate this magnitude")
        else:
            report = template.get("report", {})
            if not isinstance(report.get("recipient"), str) or not report["recipient"]:
                raise ValueError("report recipient required")
            low = _int(report.get("minimum_delay"), "minimum_delay", 1)
            _int(report.get("maximum_delay"), "maximum_delay", low)
    return templates


def initial_state(content):
    """Fresh-save history bookkeeping; no historical backfill into live saves."""
    opening = [_int(content["start_year"], "start_year", 1),
               _int(content.get("start_month", 1), "start_month", 1, 12)]
    evaluations = {}
    for template in _templates(content):
        # Late-1644 opening facts belong to the content package.  They are not a
        # new transfer observed by this runtime and generate no dispatch here.
        if template["mode"] == "comparison" and tuple(opening) >= _calendar(template["window"]["end"], "end"):
            evaluations[template["id"]] = {
                "status": "observed", "reason": "opening_baseline_not_runtime_event",
                "disposition": "baseline", "opening_calendar": opening[:],
                "actual_controller": content.get("regions", {}).get(template["target"], {}).get("controller"),
                "comparison_result": "opening_baseline",
                "source_ids": deepcopy(template["source_ids"]),
            }
    return {"version": VERSION, "opening_calendar": opening, "last_month": 0,
            "evaluations": evaluations, "condition_signatures": {}}


def _number(record, key):
    value = record.get(key)
    return value if type(value) is int and value >= 0 else None


def _report(template, key, payload, seed):
    settings = template["report"]
    low, high = settings["minimum_delay"], settings["maximum_delay"]
    address = json.dumps([VERSION, seed, template["target"], key, "message_delay"],
                         ensure_ascii=False, separators=(",", ":")).encode("utf-8")
    delay = low + int.from_bytes(sha256(address).digest(), "big") % (high - low + 1)
    topic = "historical_condition_report" if template["mode"] == "conditional_social" else "historical_comparison_report"
    return {"key": key, "sender": template["target"], "recipient": settings["recipient"],
            "topic": topic, "payload": payload, "delay": delay}


def plan_month(*, month, day, year, month_of_year, seed, content, state,
               accounts, polities, options, environment=None):
    """Return finite proposals from committed prior-stage facts.

    ``environment.regions[rid]`` contains settled water_need/water_used,
    production and hunger_shortfall; missing values stay unknown.  Polity input
    is ``jurisdictions[rid]`` with controller/legal_polity/recognized.  This
    function never treats a comparison date as proof that control changed.
    """
    _int(month, "month", 1); _int(day, "day", 0)
    now = (_int(year, "year", 1), _int(month_of_year, "month_of_year", 1, 12))
    _int(seed, "seed", 0, 2**63 - 1)
    if state.get("version") != VERSION:
        raise ValueError("unsupported macro history state")
    result = {"state": deepcopy(state), "modifiers": [], "reports": [], "facts": []}
    output = result["state"]
    last = _int(output.get("last_month"), "last_month", 0)
    if month < last:
        raise ValueError("history month cannot go backwards")
    if month == last:
        return result
    opening = _calendar(output["opening_calendar"], "opening_calendar")
    if _serial(now) - _serial(opening) + 1 != month:
        raise ValueError("history calendar does not match this save's opening")
    enabled = options.get("history_enabled", True)
    if type(enabled) is not bool or type(options.get("shock", True)) is not bool:
        raise ValueError("history switches must be booleans")
    templates = _templates(content)
    regions = content.get("regions", {})
    environments = (environment or {}).get("regions", {})

    def record(key, template, status, reason, **extra):
        item = {"status": status, "reason": reason, "month": month,
                "calendar": list(now), "source_ids": deepcopy(template["source_ids"]), **extra}
        output["evaluations"][key] = item
        result["facts"].append({"key": key, "topic": "historical_evaluation",
                                "payload": {"template_id": template["id"], "region": template["target"], **deepcopy(item)}})
        return item

    for template in templates:
        tid, target, mode = template["id"], template["target"], template["mode"]
        start = _calendar(template["window"]["start"], "start")
        end = _calendar(template["window"]["end"], "end")
        if now < start:
            continue
        if target not in regions:
            if tid not in output["evaluations"]:
                record(tid, template, "diverged", "region_not_in_content")
            continue
        if mode == "external_pressure":
            if now > end:
                continue
            if not enabled or not options.get("shock", True):
                record(f"{tid}/{year}", template, "observed", "external_pressure_disabled")
                continue
            growing = regions[target].get("growing_months")
            if not isinstance(growing, list) or not growing:
                raise ValueError(f"{target}.growing_months required for historical exposure")
            if len(set(growing)) != len(growing):
                raise ValueError("duplicate growing month")
            growing = sorted(_int(value, "growing_month", 1, 12) for value in growing)
            # One source instance per contiguous crop window and year.  A save
            # opened/loaded midway never applies loss to already settled months.
            groups = []
            for value in growing:
                if groups and value == groups[-1][-1] + 1:
                    groups[-1].append(value)
                else:
                    groups.append([value])
            for group in groups:
                key = f"{tid}/{target}/{year}/{group[0]}-{group[-1]}"
                if key in output["evaluations"]:
                    continue
                remaining = [m for m in group if start <= (year, m) <= end and m > month_of_year]
                if not remaining:
                    continue
                first = _serial((year, remaining[0])) - _serial(opening) + 1
                final = _serial((year, remaining[-1])) - _serial(opening) + 1
                modifier = {"key": key, "target": target, "channel": "water_loss_bp",
                            "value": template["effect"]["value"], "start_month": first,
                            "end_month": final, "source": key}
                result["modifiers"].append(modifier)
                record(key, template, "applied", "finite_future_crop_exposure",
                       modifier=deepcopy(modifier), magnitude_classification="synthetic")
        elif mode == "conditional_social":
            if not enabled or now > end:
                continue
            observed = environments.get(target, {})
            if observed.get("last_month") is not None and observed["last_month"] > month:
                raise ValueError("history cannot read future environment observations")
            evidence = {key: _number(observed, key) for key in
                        ("water_need", "water_used", "production", "hunger_shortfall")}
            account = accounts.get(target, {})
            evidence.update({key: _number(account, key) for key in ("people", "grain", "need")})
            evidence["observed_month"] = _number(observed, "last_month")
            known = all(evidence[key] is not None for key in ("water_need", "water_used", "hunger_shortfall"))
            pressure = known and evidence["water_used"] < evidence["water_need"]
            distress = known and evidence["hunger_shortfall"] > 0
            status = "observed" if known else "deferred"
            reason = ("observations_unavailable" if not known else "actual_civil_supply_need" if distress
                      else "water_pressure_buffered" if pressure else "no_current_distress")
            signature = [known, pressure, distress, *[evidence[key] for key in
                         ("water_need", "water_used", "production", "hunger_shortfall", "people", "grain", "need")]]
            if output["condition_signatures"].get(tid) == signature:
                continue
            output["condition_signatures"][tid] = signature
            key = f"{tid}/{month}"
            record(key, template, status, reason, evidence=evidence)
            # Unknown or healthy conditions do not manufacture a need.  A
            # buffered water shortage may still be reported as local knowledge.
            if known and (pressure or distress):
                payload = {"template_id": tid, "region": target, "as_of": day,
                           "calendar": list(now), "status": status, "reason": reason,
                           "source_ids": deepcopy(template["source_ids"]), "evidence": evidence,
                           "proposal": "civil_supply_review" if distress else "monitor_water_supply",
                           "historical_causation_claimed": False}
                result["reports"].append(_report(template, key, payload, seed))
        else:
            old = output["evaluations"].get(tid)
            if old and (old.get("disposition") == "baseline" or old.get("status") in ("observed", "diverged")):
                continue
            jurisdiction = polities.get("jurisdictions", {}).get(target, {})
            controller = jurisdiction.get("controller")
            if controller is not None and not isinstance(controller, str):
                raise ValueError("invalid actual controller")
            changed = controller is not None and controller != template["original_controller"]
            status = "observed" if changed else "diverged" if now >= end else "deferred"
            reason = ("actual_control_changed_independently" if changed else
                      "comparison_window_closed_without_observed_transfer" if now >= end else
                      "actual_transfer_not_observed")
            if old and old["status"] == status and old.get("actual_controller") == controller:
                continue
            comparison = ("different_successor_observed" if changed and controller != template["historical_successor"]
                          else "same_successor_observed" if changed else
                          "unknown_actual_controller" if controller is None else
                          "diverged" if now >= end else "pending_independent_transfer")
            record(tid, template, status, reason, actual_controller=controller,
                          comparison_result=comparison,
                          actual_change_date={"status": "unverified", "value": None},
                          missing=[] if changed else ["independent_actual_control_transfer"],
                          historical_successor=template["historical_successor"], disposition="comparison_only")
            # A developer comparison is not an in-world prophecy.  Missing
            # historical prerequisites and future reference outcomes stay in
            # the audit state/facts.  A local sender may only report a transfer
            # that this save has independently made real.
            if changed:
                payload = {"template_id": tid, "region": target, "as_of": day,
                           "calendar": list(now), "status": "observed",
                           "reason": "local_actual_control_observed", "actual_controller": controller,
                           "source_ids": deepcopy(template["source_ids"]),
                           "legal_succession_proposed": False, "control_change_proposed": False}
                result["reports"].append(_report(template, f"{tid}/{month}", payload, seed))
    output["last_month"] = month
    return result
