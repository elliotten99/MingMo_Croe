"""Audit one already exported ordinary world without restoring the simulation."""
import hashlib
import json
import sys
from pathlib import Path

WAGE = "private_wage_settled"
FIBER_PAYMENT = "stat/16/region%3Asongjiang/region%3Ajianghuai/fiber_paid/"


def cut(timeline, month):
    [window] = [window for window in timeline if window["month"] == month]
    return window


def place(window, region):
    [row] = [row for row in window["places"] if row["region"] == region]
    return row


def main(path):
    raw = Path(path).read_bytes()
    ordinary = json.loads(raw)
    windows = ordinary["windows"]
    assert ordinary["Day"] == 540 and [w["month"] for w in windows] == [7, 12, 16, 17, 18]
    assert all(len(w["places"]) == len({x["region"] for x in w["places"]}) == 19 for w in windows)
    assert not ordinary["actualWorkOffer"] and not ordinary["actualPayees"]
    m18 = cut(windows, 18)
    jianghuai = place(m18, "jianghuai")
    southeast = place(m18, "southeast")
    [paid] = [f for f in jianghuai["wages"] if f["Topic"] == WAGE]
    assert paid["Text"]["employer"] == "jianghuai" and paid["Text"]["recipient"] == "wage:jianghuai:textile_workers"
    assert paid["Numbers"]["paid_silver"] == paid["Numbers"]["worked_hours"] == paid["Numbers"]["fiber_used"] == 1
    assert paid["Numbers"]["funding/" + FIBER_PAYMENT] == 1 and FIBER_PAYMENT in paid["Refs"]
    [return_note] = [r for r in cut(windows, 17)["receivedAtCut"] if r["Id"] == FIBER_PAYMENT]
    assert return_note["Source"] == "region:songjiang" and return_note["Recipient"] == "region:jianghuai"
    assert return_note["Status"] == "received" and return_note["SourceMonth"] == 16 and return_note["ReceivedMonth"] == 17
    assert return_note["Values"]["Numbers"]["silver"] == 9
    assert any(x.startswith("flow/14/fiber_trade/jianghuai/songjiang/") for x in return_note["Values"]["Refs"])
    assert any(x.startswith("flow/15/payment/songjiang/jianghuai/") for x in return_note["Values"]["Refs"])
    assert jianghuai["startingRegionalFiber"] == jianghuai["industry"]["FiberUsed"] == 2

    [firm] = southeast["merchants"]
    [r] = [r for r in m18["receivedAtCut"] if r["Topic"] == "merchant_payment_received"
           and r["Values"]["Text"]["merchant"] == firm["holder"]]
    [earned] = [line for line in firm["operatingSources"] if line["Key"] == "commercial_proceeds/" + r["Id"]]
    assert r["Values"]["Numbers"]["silver"] == 3 and r["ReceivedMonth"] == 18 and earned["Value"] == 1
    [margins] = place(cut(windows, 17), "southeast")["merchants"]
    [margin] = [f for f in margins["margins"] if r["Id"] in f["Refs"]]
    assert margin["Numbers"]["cost_basis"] == 2 and margin["Numbers"]["net_earnings"] == 1
    assert southeast["startingRegionalFiber"] == firm["openingFiber"] == southeast["industry"]["FiberUsed"] == 0
    assert southeast["labor"][0]["Numbers"]["workers"] == 1 and not southeast["wages"]
    east12 = place(cut(windows, 12), "southeast")
    assert east12["startingRegionalFiber"] == 9 and east12["industry"]["FiberUsed"] == 2
    assert east12["merchants"][0]["openingFiber"] == 0 and not east12["merchants"][0]["operatingSources"]
    assert all(not w["food"] for w in windows)
    assert [(w["month"], x["region"]) for w in windows for x in w["places"] for _ in x["wages"]] == [
        (7, "jianghuai"), (12, "jianghuai"), (18, "jianghuai")]
    print(json.dumps({
        "source_sha256": hashlib.sha256(raw).hexdigest(),
        "rules": ordinary["rules"], "region_months": len(windows) * 19,
        "southeast": [{"month": w["month"], "regional_old_fiber": place(w, "southeast")["startingRegionalFiber"],
                       "fiber_used": place(w, "southeast")["industry"]["FiberUsed"],
                       "private_old_fiber": place(w, "southeast")["merchants"][0]["openingFiber"],
                       "private_net_claims": place(w, "southeast")["merchants"][0]["operatingSources"]}
                      for w in windows],
        "jianghuai_M18": {"paid": paid, "operating_notification": return_note},
        "scope": "ordinary 1644/0 selected closed batch checkpoints; regional wages are not migrant-private payroll; no post-M18 result",
    }, ensure_ascii=False, indent=2, sort_keys=True))


if __name__ == "__main__":
    main(sys.argv[1])
