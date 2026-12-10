"""Reconcile surveys, appointments, attendance and signatures to their own paid authority."""
import argparse
import hashlib
import json
from pathlib import Path

from check import HERE, cash, district, events, pair, read


def paid_references(world, fact, purpose):
    rid = fact["Subject"]
    references = [notice["Id"] for notice in world["receipts"]
                  if notice["Topic"] == "investment_settled" and notice["Id"] in fact["Refs"]
                  and notice["Values"]["Text"]["purpose"] == purpose]
    assert references, (fact["Topic"], rid, purpose)
    return [cash(world, ref, rid, purpose) for ref in references]


def verify_branch(world):
    appointments = {}
    attended = {}
    result = {"appointments": [], "arrivals": [], "decisions": [], "districts": {}}
    surveys = {(e["fact"]["Subject"], e["fact"]["Basis"]): e for e in events(world, "regional_register_surveyed")}
    for e in surveys.values():
        f = e["fact"]
        assert e["availableClerks"] >= e["specialtyHours"] >= f["Numbers"]["clerical_hours"] == 1
        assert e["sharedHours"] >= e["specialtyHours"]
        assert all(p["received"] < e["Month"] for p in paid_references(world, f, "register_review"))
    for e in events(world, "register_officer_appointed"):
        f = e["fact"]
        rid, job = f["Subject"], f["Basis"]
        witnessed = [surveys[(rid, ref)] for ref in f["Refs"] if (rid, ref) in surveys]
        assert len(witnessed) == 1 and witnessed[0]["Month"] < e["Month"]
        assert witnessed[0]["fact"]["Text"]["signer_role"] == "commissioned_survey_clerks"
        assert f["Text"]["selection_basis"] == "verified_local_survey" and f["Text"]["role"] == "registrar"
        assert e["availableClerks"] >= e["specialtyHours"] >= f["Numbers"]["clerical_hours"] == 1
        fees = paid_references(world, f, "commission_review")
        assert all(payment["received"] < e["Month"] for payment in fees)
        appointments[job] = e
        result["appointments"].append(dict(rid=rid, job=job, month=e["Month"], survey_month=witnessed[0]["Month"],
                                           survey=witnessed[0]["fact"]["Basis"], funding=fees, people=e["people"]))
    for e in events(world, "register_officer_reported_for_duty"):
        f = e["fact"]
        job = f["Basis"]
        assert job in f["Refs"] and appointments[job]["Month"] < e["Month"]
        assert f["Subject"] == appointments[job]["fact"]["Subject"]
        assert e["availableClerks"] >= e["specialtyHours"] >= f["Numbers"]["clerical_hours"] == 1
        attended[job] = e["Month"]
        result["arrivals"].append(dict(month=e["Month"], rid=f["Subject"], job=job))
    for e in events(world, "regional_register_certified"):
        f = e["fact"]
        job = f["Text"]["appointment_id"]
        assert appointments[job]["fact"]["Subject"] == f["Subject"] and attended[job] < e["Month"]
        assert f["Text"]["signer_role"] == "registrar" and f["Numbers"]["signer_on_duty_month"] == e["Month"]
        assert e["availableClerks"] >= e["specialtyHours"] >= f["Numbers"]["clerical_hours"] == 1
        fees = paid_references(world, f, "register_review")
        notices = [n for n in world["receipts"] if n["Topic"] == "regional_office_return" and n["SourceMonth"] == e["Month"]
                   and n["Source"] == "region:" + f["Subject"] and n["Values"]["Text"]["appointment_id"] == job]
        assert len(notices) == 2
        assert {n["Recipient"] for n in notices} == {"region:" + f["Subject"], "polity:" + f["Text"]["controller"]}
        assert all(n["Status"] == "received" and n["ReceivedMonth"] > e["Month"] for n in notices)
        for n in notices:
            assert set(f["Refs"]) == set(n["Values"]["Refs"])
        downstream = [v for v in events(world, "regional_dues_roll_reviewed", f["Subject"])
                      if any(n["Id"] == v["fact"]["Basis"] and n["Recipient"].startswith("region:") and
                             v["Month"] > n["ReceivedMonth"] for n in notices)]
        result["decisions"].append(dict(month=e["Month"], job=job, controller=f["Text"]["controller"],
                                        units=f["Numbers"]["capacity"], funding=fees,
                                        received=[(n["Recipient"], n["ReceivedMonth"], n["Id"]) for n in notices],
                                        later_dues=[(v["Month"], v["fact"]["Numbers"]) for v in downstream]))
    for rid in ("nanjing", "songjiang"):
        relevant = [e for e in surveys.values() if e["fact"]["Subject"] == rid]
        result["districts"][rid] = dict(
            survey_months=[v["Month"] for v in relevant],
            survey_bases=[v["fact"]["Basis"] for v in relevant],
            board_proposal_months=[e["Month"] for e in events(world, "public_appropriation_proposed", rid)
                                   if e["fact"]["Text"].get("purpose") == "commission_review"],
            closing=district(world, 216, rid))
    return result


def check(root):
    a, b = [read(root / arm / "witness.json") for arm in ("1627-ordinary", "1627-no-attendance")]
    pair(a, b, "registrar_attendance_enabled")
    assert a["year"] == 1627 and a["seed"] == 27 and a["months"] == 216
    assert a["fixture"] == "20c554966978da9f1573370820f5dc54cf835d2498bcdf1153be512ab26f29a9"
    x, y = verify_branch(a), verify_branch(b)
    assert a["totalSilver"] == b["totalSilver"] == 1825
    expected_job = "register-appointment/181/nanjing"
    for book in (x, y):
        assert len(book["appointments"]) == 1
        original = book["appointments"][0]
        assert (original["job"], original["people"], original["survey_month"]) == (expected_job, 344, 10)
        assert len(original["funding"]) == 1
        paid = original["funding"][0]
        assert (paid["posted"], paid["settled"], paid["received"], paid["silver"]) == (178, 179, 180, 2)
    # A batch hash also commits different world options. Match funding terms, location
    # and the delivered business notice across arms, preserving each actual pool ID.
    assert x["appointments"][0]["funding"][0]["notice"] == y["appointments"][0]["funding"][0]["notice"]
    assert x["arrivals"] == [dict(month=182, rid="nanjing", job=expected_job)]
    assert not y["arrivals"] and not y["decisions"] and not events(b, "regional_dues_roll_reviewed")
    assert not any(n["Topic"] == "regional_office_return" for n in b["receipts"])
    assert [v["month"] for v in x["decisions"]] == [183, 197, 209]
    assert [(m, t["previous_people"], t["registered_people"], t["return_month"])
            for v in x["decisions"] for m, t in v["later_dues"]] == [
                (185, 298, 299, 8), (199, 299, 347, 194), (211, 347, 351, 206)]
    assert all([n[1] for n in v["received"]] == [v["month"] + 1] * 2 for v in x["decisions"])
    for w, book in ((a, x), (b, y)):
        nj = book["districts"]["nanjing"]["closing"]
        assert (nj["appointment"], nj["People"], nj["QualifiedWorkers"], nj["ClericalServiceWorkers"],
                nj["appointmentReceived"], nj["appointmentSpent"]) == (expected_job, 353, 220, 1, 2, 1)
        sj = book["districts"]["songjiang"]["closing"]
        assert (sj["People"], sj["QualifiedWorkers"], sj["ClericalServiceWorkers"], sj["appointmentSpent"],
                sj["pending"], sj["vacant"]) == (48, 20, 0, 0, "local_clerical_shift", 1)
        subject = book["districts"]["nanjing"]
        subject["subsequent_funding"] = [cash(w, n["Id"], "nanjing", "register_review") for n in w["receipts"]
            if n["Recipient"] == "region:nanjing" and n["Values"]["Text"].get("purpose") == "register_review"
            and n["SourceMonth"] > 183]
        at_205 = [f for f in w["flows"] if f["StartMonth"] == 205]
        assert len(at_205) == 1 and at_205[0]["Status"] == "settled"
        pool = at_205[0]
        book["investment_m205"] = {k:pool[k] for k in ("Origin", "Destination", "Purpose", "Silver", "SettledMonth", "Id", "Basis")}
    assert sorted((p["posted"], p["settled"], p["received"], p["silver"])
                  for p in x["districts"]["nanjing"]["subsequent_funding"]) == [(193,194,195,2),(205,206,207,2)]
    assert not y["districts"]["nanjing"]["subsequent_funding"]
    for book, rid, purpose, balance in ((x, "nanjing", "register_review", 14),
                                        (y, "songjiang", "commission_review", 16)):
        assert book["districts"]["songjiang"]["closing"]["appointmentReceived"] == balance
        f = book["investment_m205"]
        assert (f["Origin"], f["Destination"], f["Purpose"], f["Silver"], f["SettledMonth"]) == (
            "treasury:ming", rid, purpose, 2, 206)
    assert (x["districts"]["nanjing"]["closing"]["registerSpent"],
            y["districts"]["nanjing"]["closing"]["registerSpent"]) == (6,1)
    for arm, book in (("1627-ordinary", x), ("1627-no-attendance", y)):
        book["witness_sha256"] = hashlib.sha256((root / arm / "witness.json").read_bytes()).hexdigest()
    return dict(rules=a["rules"], opening=a["openingResources"], years=[1627, 1644],
                source_fixture=a["fixture"], states=[a["state"], b["state"]], ordinary=x, no_attendance=y)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("evidence_dir", nargs="?", type=Path, default=HERE)
    print(json.dumps(check(parser.parse_args().evidence_dir), indent=2))
