"""Civilian reserve decisions from received Later Jin market statements.

This is synthetic policy for the seven-account opening, not a historical-year
calibration. Grain, silver, consumption and imports are observations supplied
by the economic holder. This domain owns no asset balance and cannot execute
trade. Only an acknowledged request can change the economic owner's temporary
seller constraint; its actual inventory, payment and route checks still apply.
"""
from copy import deepcopy

from .contracts import identifier, integer
from .domain_kernel import DomainRule


def _initial(params):
    if params["region"] != "later_jin" or type(params["enabled"]) is not bool:
        raise ValueError("external policy is limited to its own synthetic Later Jin account")
    for key in ("cash_floor", "statement_max_age", "policy_lifetime_days", "policy_delay_days", "notice_days"):
        integer(params[key], 1)
    if params["policy_lifetime_days"] <= params["statement_max_age"]:
        raise ValueError("a policy must outlive the permitted age of its source statement")
    reserves = [params[key] for key in ("trade_reserve", "normal_reserve", "alert_reserve", "scarcity_reserve")]
    if any(type(value) is not int or not 1 <= value <= 5 for value in reserves) or reserves != sorted(reserves):
        raise ValueError("invalid own-account reserve policy")
    return dict(local_statements={}, latest_as_of=None, requests={}, statement_requests={},
                decisions={}, receipts={}, last_confirmed=None)


def _check_statement(ctx, payload):
    required = {"region", "as_of", "grain", "silver", "people", "need", "consumed", "sales", "imported"}
    if type(payload) is not dict or set(payload) != required or payload["region"] != ctx.params["region"]:
        ctx.reject("statement is outside the external holder's account")
    for key in required - {"region"}:
        if type(payload[key]) is not int or payload[key] < (1 if key in ("people", "need") else 0):
            ctx.reject("local market quantities must be nonnegative whole observations")
    if payload["as_of"] > ctx.day or ctx.day - payload["as_of"] > ctx.params["statement_max_age"]:
        ctx.reject("local market statement is future-dated or stale")


def _choose_reserve(statement, previous, params):
    grain, need = statement["grain"], statement["need"]
    imported = statement["imported"] - (previous["imported"] if previous else 0)
    if grain < need * params["trade_reserve"]:
        return params["scarcity_reserve"], "local_food_scarcity"
    if grain < need * params["normal_reserve"]:
        return params["alert_reserve"], "local_food_buffer_thin"
    if imported > 0:
        return params["trade_reserve"], "actual_import_received"
    if statement["silver"] < params["cash_floor"]:
        return params["trade_reserve"], "real_cash_below_floor"
    if previous is not None and previous["silver"] < params["cash_floor"]:
        return params["normal_reserve"], "real_cash_restored_buffer"
    return params["normal_reserve"], "retain_normal_buffer"


def _statement(ctx, payload):
    _check_statement(ctx, payload)
    as_of, state = payload["as_of"], ctx.state
    existing = state["local_statements"].get(str(as_of))
    if existing is not None:
        if existing["statement"] != payload:
            ctx.reject("conflicting report for an already observed period")
        return
    latest = state["latest_as_of"]
    if latest is not None and as_of < latest:
        ctx.reject("an older market statement cannot replace newer local knowledge")
    previous = state["local_statements"][str(latest)]["statement"] if latest is not None else None
    if previous is not None and any(payload[key] < previous[key] for key in ("consumed", "sales", "imported")):
        ctx.reject("cumulative local receipts and consumption cannot run backwards")
    state["local_statements"][str(as_of)] = dict(statement=deepcopy(payload), received=ctx.day)
    state["latest_as_of"] = as_of
    ctx.fact("external_market_statement_received", {**payload, "received": ctx.day})
    if not ctx.params["enabled"]:
        ctx.fact("external_policy_held", {"as_of": as_of, "reason": "policy_disabled"})
        return
    reserve, reason = _choose_reserve(payload, previous, ctx.params)
    request = dict(region=ctx.params["region"], as_of=as_of, reserve_periods=reserve,
                   expires=as_of + ctx.params["policy_lifetime_days"])
    request_id = ctx.send("regional_economy", "set_export_reserve", request,
                          delay=ctx.params["policy_delay_days"], key=f"reserve/{as_of}")
    identifier(request_id)
    state["requests"][request_id] = dict(payload=request, created=ctx.day, status="pending", reason=reason)
    state["statement_requests"][str(as_of)] = request_id
    state["decisions"][str(as_of)] = dict(request=request_id, reserve_periods=reserve, reason=reason,
                                         source_as_of=as_of, source_received=ctx.day)
    ctx.fact("external_reserve_requested", {"request": request_id, **request, "reason": reason})


def _receipt(ctx, payload):
    required = {"request", "as_of", "status", "reason", "region", "reserve_periods"}
    if (type(payload) is not dict or set(payload) != required or payload["region"] != ctx.params["region"]
            or payload["status"] not in ("applied", "refused")):
        ctx.reject("unknown external policy receipt")
    if (type(payload["request"]) is not str or not payload["request"].strip()
            or type(payload["reason"]) is not str or not payload["reason"].strip()
            or type(payload["as_of"]) is not int or payload["as_of"] < 0
            or type(payload["reserve_periods"]) is not int or not 1 <= payload["reserve_periods"] <= 5):
        ctx.reject("invalid external receipt identity or quantities")
    request_id = payload["request"]
    request = ctx.state["requests"].get(request_id)
    if (request is None or payload["as_of"] != request["payload"]["as_of"]
            or payload["reserve_periods"] != request["payload"]["reserve_periods"]):
        ctx.reject("receipt does not match an actual submitted own-account request")
    old = ctx.state["receipts"].get(request_id)
    if old is not None:
        if old["receipt"] != payload:
            ctx.reject("conflicting receipt for one external policy request")
        return
    ctx.state["receipts"][request_id] = dict(receipt=deepcopy(payload), received=ctx.day)
    request["status"] = payload["status"]
    last = ctx.state["last_confirmed"]
    still_effective = request["payload"]["expires"] > ctx.day
    if payload["status"] == "applied" and still_effective and (last is None or payload["as_of"] >= last["as_of"]):
        ctx.state["last_confirmed"] = {**deepcopy(payload), "received": ctx.day,
                                        "expires": request["payload"]["expires"]}
    ctx.fact("external_policy_receipt_received", {**payload, "received": ctx.day,
                                                  "unexpired_when_received": still_effective})
    notice = {**payload, "expires": request["payload"]["expires"], "unexpired_when_received": still_effective}
    ctx.notify(ctx.params["region"], "external_policy_result", notice,
               delay=ctx.params["notice_days"], key=f"policy-result/{request_id}")


def _handle(ctx, action, payload):
    if action == "start":
        if payload:
            ctx.reject("external policy has no opening balance to overwrite")
        return
    if ctx.sender != "regional_economy":
        ctx.reject("only the actual economic holder may provide local statements or receipts")
    if action == "local_market_statement":
        _statement(ctx, payload)
    elif action == "policy_receipt":
        _receipt(ctx, payload)
    else:
        ctx.reject("unsupported external policy action")


def rule():
    return DomainRule(
        id="external_policy", version=1, initial=_initial, handle=_handle,
        accepts={"local_market_statement": ("regional_economy",), "policy_receipt": ("regional_economy",)},
        params={"region": "later_jin", "enabled": True, "cash_floor": 24,
                "trade_reserve": 2, "normal_reserve": 3, "alert_reserve": 4, "scarcity_reserve": 5,
                "statement_max_age": 4, "policy_lifetime_days": 20, "policy_delay_days": 1, "notice_days": 1,
                "calibration": {"classification": "synthetic", "geography": ["later_jin"],
                                "historical_year_range": None,
                                "model_scope": "received ten-day local market statements in the seven-region opening"}},
    )


def rules():
    return (rule(),)
