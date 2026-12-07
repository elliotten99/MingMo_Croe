"""Civil commissions from delivered local reports, rival offers and actual receipts.

Local offices own recognition. The network and treasury keep every balance and
shipment. Numerical terms below are synthetic monthly civil-service examples.
"""
from copy import deepcopy


def _policy(spec):
    policy = dict(reserve=1, aid_ceiling=10, partners=2, home_grant=2, challenger_grant=5,
                  priority="seek_commissions", persistence=1)
    values = spec.get("civil_policy", {})
    if type(values) is not dict or values.keys() - policy.keys():
        raise ValueError("unknown civil budget parameter")
    policy.update(values)
    if policy["priority"] not in ("hold_districts", "seek_commissions", "keep_partners"):
        raise ValueError("unknown civil budget priority")
    for field in ("reserve","aid_ceiling","partners","home_grant","challenger_grant","persistence"):
        if type(policy[field]) is not int or policy[field] < 0:
            raise ValueError("civil budget and planning capacities must be nonnegative integers")
    return policy


def initial_state(content):
    jurisdictions = {}
    cabinets = {}
    for pid, spec in content["polities"].items():
        cabinets[pid] = dict(active=spec["active"], seat=spec["seat"], predecessor=spec.get("predecessor"),
                             returns={}, treasury=None, notices={}, settlements={}, policy=_policy(spec),
                             seat_news=None, local_condition=None, campaigns={}, last_choice=None)
    for rid, region in content["regions"].items():
        holder, legal = region["controller"], region["legal_polity"]
        candidates = sorted(set(region["claimants"]) | {holder, legal})
        if any(pid not in cabinets for pid in candidates):
            raise ValueError("civil commission references an unknown polity")
        jurisdictions[rid] = dict(legal_polity=legal, controller=holder, collector=holder,
                                  candidates=candidates, recognized=None, pending=None, term="opening",
                                  offers={}, receipts={}, decisions={}, last_collection=None,
                                  successor_claims={})
        cabinets[holder]["notices"][rid] = dict(collector=holder, term="opening", month=0, source="opening")
    return dict(jurisdictions=jurisdictions, cabinets=cabinets, mandates={}, last_month=0, last_day=0)


def _positive(value):
    return type(value) is int and value > 0


def _report(out, key, sender, recipient, topic, payload):
    out["reports"].append(dict(key=key, sender=sender, recipient=recipient, topic=topic,
                               payload=deepcopy(payload), delay=2))


def _fact(out, topic, **fields):
    out["facts"].append(dict(topic=topic, **fields))


def _mandate(state, out, kind, month, pid, rid, limit, basis, term):
    key = f"civil/{kind}/{month}/{pid}/{rid}"
    item = dict(key=key, kind=kind, region=rid, polity=pid,
                purpose="civil_levy" if kind == "tax_mandate" else "food_relief",
                limit=limit, start_month=month+1, end_month=month+1, basis=basis)
    state["mandates"][key] = dict(item, term=term)
    out["orders"].append(item)
    return key


def _delivery_record(state, message, kind):
    p = message["payload"]
    mandate = state["mandates"].get(p.get("mandate_key"))
    if (not mandate or mandate["kind"] != kind or p.get("asset") != "silver"
            or not _positive(p.get("amount")) or p["amount"] > mandate["limit"]
            or p.get("polity") != mandate["polity"] or p.get("region") != mandate["region"]
            or not p.get("order_key") or not p.get("transfer_id")):
        return None
    return mandate


def _settle_mail(state, out, rid, local, message, month):
    topic, p, sender, mid = (message[k] for k in ("topic", "payload", "sender", "id"))
    pid = p.get("polity")
    if topic == "civil_offer":
        mandate = state["mandates"].get(p.get("mandate_key"))
        if (sender == pid and pid in local["candidates"] and mandate and mandate["region"] == rid
                and mandate["polity"] == pid and mandate["kind"] == "relief_mandate"):
            local["offers"].setdefault(mandate["key"], dict(source=mid, polity=pid, heard=month,
                expires=mandate["end_month"]+5, status="awaiting_funds"))
    elif topic == "relief_arrived" and sender == rid:
        mandate = _delivery_record(state, message, "relief_mandate")
        if mandate and mandate["region"] == rid:
            local["receipts"].setdefault(p["transfer_id"], dict(p, source=mid, heard=month))
    elif topic == "succession_claim" and sender == pid and pid in local["candidates"]:
        local["successor_claims"][pid] = dict(source=mid, received=month, predecessor=p.get("predecessor"))
    elif topic == "collection_ack" and sender == pid and p.get("region") == rid:
        tax = state["mandates"].get(p.get("mandate_key"))
        if (tax and tax["kind"] == "tax_mandate" and tax["region"] == rid and tax["polity"] == pid
                and pid == local["collector"] and tax["term"] == local["term"]
                and local["last_collection"] != p.get("transfer_id")):
            local["last_collection"] = p["transfer_id"]
            old = local["controller"]
            if old != pid:
                local["controller"] = pid
                _fact(out, "civil_administration_changed", region=rid, former=old, polity=pid,
                      term=local["term"], tax_transfer=p["transfer_id"], receipt=mid)
                for heir, cabinet in state["cabinets"].items():
                    if cabinet["predecessor"] == old and rid == state["cabinets"][old]["seat"]:
                        _report(out, f"seat/{rid}/{mid}/{heir}", rid, heir, "seat_change_notice",
                                dict(region=rid, former=old, polity=pid, basis=mid))


def _cabinet_mail(state, out, pid, cabinet, message, month):
    topic, p, sender, mid = (message[k] for k in ("topic", "payload", "sender", "id"))
    rid = p.get("region")
    local = state["jurisdictions"].get(rid)
    if topic == "treasury_statement" and sender == "treasury:"+pid and p.get("polity") == pid:
        amount = p.get("available_silver", p.get("silver"))
        if type(amount) is int and amount >= 0 and type(p.get("as_of")) is int:
            if cabinet["treasury"] is None or p["as_of"] > cabinet["treasury"]["as_of"]:
                cabinet["treasury"] = dict(as_of=p["as_of"], available=amount, source=mid)
    elif topic == "regional_return" and local and sender == rid and pid in local["candidates"]:
        if (all(type(p.get(k)) is int and p[k] >= 0 for k in ("as_of","food_need","available_silver"))
                and p["as_of"] > cabinet["returns"].get(rid, {}).get("as_of", -1)):
            cabinet["returns"][rid] = dict(as_of=p["as_of"], food_need=p["food_need"],
                                           available_silver=p["available_silver"], source=mid)
    elif topic == "civil_decision" and local and sender == rid and p.get("candidate") == pid:
        old = cabinet["notices"].get(rid, {})
        if p["month"] >= old.get("month", 0):
            cabinet["notices"][rid] = dict(collector=p["collector"], term=p["term"], month=p["month"],
                                           outcome=p["outcome"], source=mid)
            _fact(out, "civil_decision_received", region=rid, polity=pid, outcome=p["outcome"], receipt=mid)
    elif topic == "tax_arrived" and sender == "treasury:"+pid:
        tax = _delivery_record(state, message, "tax_mandate")
        if tax and tax["polity"] == pid and p["transfer_id"] not in cabinet["settlements"]:
            cabinet["settlements"][p["transfer_id"]] = mid
            campaign = cabinet["campaigns"].get(rid)
            if campaign is not None:
                campaign.update(fulfilled=month, actual_tax=p["transfer_id"])
            _report(out, f"tax-return/{p['transfer_id']}", pid, rid, "collection_ack", dict(p, receipt=mid))
    elif topic == "historical_condition_report" and sender == rid and local:
        # The envoy provides evidence for comparing existing aid alternatives; it confers no spending authority.
        if pid in local["candidates"] and p.get("proposal") == "civil_supply_review":
            cabinet["local_condition"] = dict(region=rid, heard=month, source=mid)
    elif topic == "seat_change_notice" and cabinet["predecessor"] in state["cabinets"]:
        former = cabinet["predecessor"]
        if sender == state["cabinets"][former]["seat"] and p.get("former") == former and p.get("polity") != former:
            cabinet["seat_news"] = dict(source=mid, former=former, received=month)


def _notice(state, out, rid, local, candidate, choice, outcome, month, basis):
    _report(out, f"decision/{month}/{rid}/{candidate}", rid, candidate, "civil_decision",
            dict(region=rid, candidate=candidate, collector=choice, term=basis, outcome=outcome, month=month))
    local["decisions"][candidate] = dict(outcome=outcome, month=month, collector=choice, basis=basis)


def _local_choice(state, out, rid, local, month):
    # Each voucher counts once; a civil letter and the money must refer to the same mandate.
    bids = {}
    for transfer_id, row in local["receipts"].items():
        key, pid = row["mandate_key"], row["polity"]
        if (key not in local["offers"] or row.get("reviewed")
                or local["offers"][key]["status"] != "awaiting_funds"
                or month > local["offers"][key]["expires"]):
            continue
        bids.setdefault(pid, []).append((transfer_id, row))
    for key,offer in sorted(local["offers"].items()):
        if offer["status"] == "awaiting_funds" and month > offer["expires"]:
            offer["status"] = "expired_unfulfilled"
            _fact(out, "civil_offer_expired", region=rid, polity=offer["polity"], mandate_key=key)
    if not bids:
        return
    current = local["collector"]
    amounts = {pid:sum(row["amount"] for _,row in items) for pid,items in bids.items()}
    winner = min(bids, key=lambda p:(-amounts[p], p != current, p))
    # An office keeps its incumbent on a tie and requires a second unit to change custodian.
    if amounts[winner] < 2 or amounts[winner] <= amounts.get(current,0):
        winner = current
    term = local["term"]
    if winner != current:
        term = sorted(bids[winner])[0][1]["source"]
        local["recognized"] = dict(polity=winner, month=month, basis=term,
                                   funds=[key for key,_ in bids[winner]], alternatives=amounts)
        local["pending"] = dict(polity=winner, effective=month+1, term=term)
        _fact(out, "civil_commission_recognized", region=rid, former=current, polity=winner,
              effective=month+1, basis=term, bids=amounts)
    for pid in sorted(set(bids) | {current}):
        result = "accepted" if pid == winner else "declined"
        _notice(state, out, rid, local, pid, winner, result, month, term)
    for items in bids.values():
        for _,row in items:
            row["reviewed"] = month
            local["offers"][row["mandate_key"]]["status"] = "accepted" if row["polity"] == winner else "declined"


def _propose(state, out, pid, cabinet, month, year):
    funds = cabinet["treasury"]
    if not funds or month-funds["as_of"] > 3:
        return
    if not cabinet["active"]:
        if (not cabinet["seat_news"] or not cabinet["returns"].get(cabinet["seat"])
                or funds["available"] < 2):
            return
        cabinet["active"] = True
        cause = cabinet["seat_news"]["source"]
        _fact(out,"civil_successor_declared",polity=pid,predecessor=cabinet["predecessor"],basis=cause)
        for rid, area in sorted(state["jurisdictions"].items()):
            if pid in area["candidates"]:
                _report(out,f"succession/{pid}/{rid}",pid,rid,"succession_claim",
                        dict(polity=pid,predecessor=cabinet["predecessor"],basis=cause))
    policy = cabinet["policy"]
    alternatives = []
    for rid, row in sorted(cabinet["returns"].items()):
        if month - row["as_of"] > 3:
            continue
        notice = cabinet["notices"].get(rid, {})
        incumbent = notice.get("collector") == pid
        if incumbent and row["available_silver"] > 0:
            _mandate(state, out, "tax_mandate", month, pid, rid, min(3, row["available_silver"]),
                     row["source"], notice["term"])
        if row["food_need"] <= 0:
            continue
        reply = notice.get("outcome")
        rejected = reply == "declined" and month - notice["month"] <= 2
        campaign = cabinet["campaigns"].get(rid, {})
        review_anchor = max(campaign.get("opened", -100), campaign.get("fulfilled", -100),
                            notice.get("month", -100) if reply == "accepted" else -100)
        continuing = bool(campaign) and not rejected and month - review_anchor <= policy["persistence"]
        confirmed = reply == "accepted" or "actual_tax" in campaign
        strategy = policy["priority"]
        preferred = (incumbent if strategy == "hold_districts" else not incumbent
                     if strategy == "seek_commissions" else confirmed)
        condition = cabinet["local_condition"]
        need = row["food_need"]
        if condition and condition["region"] == rid and month - condition["heard"] <= 2:
            need += 1
        alternatives.append(dict(region=rid, need=row["food_need"], report=row["source"], incumbent=incumbent,
            rejected=rejected, continuing=continuing, preferred=preferred, confirmed=confirmed,
            partner_reply=notice.get("source"), paid_tax=campaign.get("actual_tax"), priority_need=need))
    alternatives.sort(key=lambda bid:(bid["rejected"], not bid["continuing"], not bid["preferred"],
                                      -bid["priority_need"], bid["region"]))
    outstanding = sum(m["limit"] for m in state["mandates"].values()
                      if m["kind"] == "relief_mandate" and m["polity"] == pid
                      and funds["as_of"] < m["start_month"] and m["end_month"] >= month)
    available = min(policy["aid_ceiling"], max(0, funds["available"] - policy["reserve"] - outstanding))
    starting_budget = available
    choices = []
    for bid in alternatives:
        if len(choices) >= policy["partners"] or available < 1:
            break
        if bid["rejected"]:
            continue
        rid = bid["region"]
        grant = policy["home_grant"] if bid["incumbent"] else policy["challenger_grant"]
        amount = min(grant, available, bid["need"])
        if amount < 1:
            continue
        notice = cabinet["notices"].get(rid, {})
        key = _mandate(state, out, "relief_mandate", month, pid, rid, amount, bid["report"], notice.get("term"))
        _report(out, f"offer/{key}", pid, rid, "civil_offer", dict(polity=pid, region=rid, mandate_key=key))
        available -= amount
        campaign = cabinet["campaigns"].setdefault(rid, {})
        if campaign.get("last_issue", -2) < month-1:
            campaign["opened"] = month
        campaign.update(last_issue=month, mandate_key=key)
        reason = "continue_service_plan" if bid["continuing"] else "policy_priority" if bid["preferred"] else "local_need"
        choices.append(dict(region=rid, amount=amount, mandate_key=key, report=bid["report"],
                            partner_reply=bid["partner_reply"], reason=reason))
    previous = cabinet["last_choice"]
    prior = {bid["region"] for bid in previous["selected"]} if previous else set()
    selected = {bid["region"] for bid in choices}
    evidence = {bid["region"]:bid for bid in alternatives}
    displaced = []
    for rid in sorted(prior-selected):
        bid = evidence.get(rid)
        reason = ("no_current_request" if bid is None else "local_declined" if bid["rejected"]
                  else "other_budget_priority" if starting_budget else "no_spendable_budget")
        displaced.append(dict(region=rid, reason=reason, receipt=bid["partner_reply"] if bid else None))
    cabinet["last_choice"] = dict(month=month, strategy=policy["priority"], budget=starting_budget,
                                  reserve=policy["reserve"], outstanding=outstanding,
                                  budget_source=funds["source"], selected=choices,
                                  alternatives=alternatives, displaced=displaced)
    if choices or displaced:
        _fact(out, "civil_budget_choice", polity=pid, **cabinet["last_choice"])


def plan_month(*, month, day, year, month_of_year, seed, content, state, inboxes, options):
    """Return civil orders, mail and facts for the single World transaction."""
    state = deepcopy(state)
    out = dict(state=state, orders=[], reports=[], facts=[])
    if month <= state["last_month"]:
        return out
    for rid,area in sorted(state["jurisdictions"].items()):
        pending = area["pending"]
        if pending and pending["effective"] <= month:
            area.update(collector=pending["polity"],term=pending["term"],pending=None)
            _fact(out,"civil_collector_effective",region=rid,polity=area["collector"],basis=area["term"])
    for address, rows in sorted(inboxes.items()):
        office, _, actor = address.partition(":")
        for m in sorted(rows, key=lambda row:(row["received"], row["id"])):
            if (not state["last_day"] < m["received"] <= day or m["recipient"] != actor
                    or m.get("recipient_address", address) != address):
                continue
            if office == "region" and actor in state["jurisdictions"]:
                _settle_mail(state,out,actor,state["jurisdictions"][actor],m,month)
            elif office == "polity" and actor in state["cabinets"]:
                _cabinet_mail(state,out,actor,state["cabinets"][actor],m,month)
    for rid,area in sorted(state["jurisdictions"].items()):
        _local_choice(state,out,rid,area,month)
    for pid,cabinet in sorted(state["cabinets"].items()):
        _propose(state,out,pid,cabinet,month,year)
    state.update(last_month=month,last_day=day)
    return out
