"""Check same-ticket clerical work, payment and authority in the seed-27 extract."""
import json
import sys
from pathlib import Path


def frame(arm, month):
    [result] = [row for row in arm["frames"] if row["month"] == month]
    return result


def main(path):
    data = json.loads(Path(path).read_bytes())
    assert data["endMonth"] == 12
    low, high = data["low"], data["high"]
    for arm, number in ((low, 0), (high, 24)):
        options = arm["options"]
        assert options["Seed"] == 27 and options["StartYear"] == 1627
        values = options["Parameters"]["population_composition"]["Numbers"]
        assert values.pop("initial_clerical/jianghuai") == number
        assert values["initial_clerical/nanjing"] == 1 and values["systematic_migration_sampling"] == 1
    assert low["options"] == high["options"]

    [pair] = data["sameLandedTickets"]
    for arm, side, carried, name in ((low, "low", "other_qualified", "qualified"),
                                     (high, "high", "clerical", "clerical")):
        ticket = pair[side]
        assert ticket["Id"] == pair["low"]["Id"] and ticket["Route"] == pair["low"]["Route"]
        assert (ticket["StartMonth"], ticket["SettledMonth"], ticket["People"], ticket["Status"]) == (7, 8, 1, "settled")
        assert ticket["PeopleGroups"] == {carried: 1}
        before = frame(arm, 6)["sourceClosing"]
        origin = frame(arm, 7)["sourceClosing"]
        assert origin["MigrationOut"] - before["MigrationOut"] == 1
        assert origin[name + "Out"] - before[name + "Out"] == 1
        assert ticket["Id"] in {f["Id"] for f in frame(arm, 7)["outgoingSourcePeople"]}
        before = frame(arm, 7)["hostClosing"]
        host = frame(arm, 8)["hostClosing"]
        assert host["MigrationIn"] - before["MigrationIn"] == 1 and host[name + "In"] - before[name + "In"] == 1
        assert ticket["Id"] in {f["Id"] for f in frame(arm, 8)["arrivingHostPeople"]}
        [notice] = [n for n in arm["receipts"] if n["Topic"] == "migration_arrived" and ticket["Id"] in n["Values"]["Refs"]]
        assert notice["ReceivedMonth"] == 9 and notice["Status"] == "received"

        [grant] = arm["funds"]
        assert (grant["Origin"], grant["Purpose"], grant["Silver"], grant["StartMonth"], grant["SettledMonth"],
                grant["Status"]) == ("treasury:ming", "register_review", 2, 7, 8, "settled")
        [petition] = [n for n in arm["petitions"] if n["Id"] == grant["Basis"]]
        assert petition["Status"] == "received" and petition["ReceivedMonth"] == 6
        [payment_notice] = [n for n in arm["receipts"] if n["Topic"] == "investment_settled" and grant["Id"] in n["Values"]["Refs"]]
        assert payment_notice["ReceivedMonth"] == 9 and payment_notice["Status"] == "received"
        office = frame(arm, 10)
        assert all(f["Topic"] not in ("register_officer_appointed", "register_officer_reported_for_duty",
                   "regional_register_certified") for row in arm["frames"] for f in row["facts"])
        assert all(f["Topic"] != "private_wage_settled" for row in arm["frames"] for f in row["settlementFacts"])
        surveys = [f for f in office["facts"] if f["Topic"] == "regional_register_surveyed"]
        if side == "high":
            [survey] = surveys
            assert payment_notice["Id"] in survey["Refs"] and survey["Numbers"]["held_service_hours"] == 1
            assert survey["Numbers"]["clerical_hours"] == 1 and survey["Text"]["signer_role"] == "commissioned_survey_clerks"
            assert not survey["Text"].get("appointment_id")
        else:
            assert not surveys

    # The one changed opening input changes batch identity in both runs.
    # All actual contract, timing and payment fields must still agree.
    [low_grant], [high_grant] = low["funds"], high["funds"]
    assert {k: v for k, v in low_grant.items() if k != "BatchId"} == {
        k: v for k, v in high_grant.items() if k != "BatchId"}
    assert [frame(arm, 9)["hostClosing"]["People"] for arm in (low, high)] == [299, 299]
    assert [frame(arm, 9)["hostClosing"]["QualifiedServiceWorkers"] for arm in (low, high)] == [7, 7]
    assert [frame(arm, 9)["hostClosing"]["ClericalServiceWorkers"] for arm in (low, high)] == [0, 1]
    assert [frame(arm, 10)["officeHours"] for arm in (low, high)] == [1, 2]
    assert [frame(arm, 10)["clericalHours"] for arm in (low, high)] == [0, 1]
    print("PASS seed27 readback: same paid case and landed person count, one additional clerical survey, no appointment")


if __name__ == "__main__":
    main(sys.argv[1])
