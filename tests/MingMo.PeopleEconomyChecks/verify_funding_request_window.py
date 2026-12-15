"""Verify the fixed P08 receipt without advancing its simulation."""
import json
import sys
from pathlib import Path


def month(track, value):
    [row] = [row for row in track["months"] if row["month"] == value]
    return row


def check_work(track, region, field, receipt_id):
    tenth = month(track, 10)[field]
    [survey] = [fact for fact in tenth if fact["Topic"] == "regional_register_surveyed"]
    assert survey["Subject"] == region and receipt_id in survey["Refs"]
    assert survey["Numbers"]["held_service_hours"] == survey["Numbers"]["clerical_hours"] == 1
    assert month(track, 10)["officeHours"][region] >= month(track, 10)["clericalHours"][region] >= 1
    eleventh = month(track, 11)[field]
    [wait] = [fact for fact in eleventh if fact["Topic"] == "local_register_role_choice"
              and fact["Text"]["duty"] == "certify_register"]
    assert wait["Subject"] == region and wait["Text"]["action"] == "wait"
    assert wait["Text"]["prior_survey_intent"] == survey["Text"]["role_intent"]
    assert receipt_id in wait["Refs"]
    assert not any(fact["Topic"] == "regional_register_certified" for fact in eleventh)


def main(path):
    data = json.loads(Path(path).read_bytes())
    assert (data["commonDay"], data["endDay"]) == (60, 330)
    assert [o["SourceMonth"] for o in data["removed"]] == list(range(3, 11))
    assert all(o["Topic"] == "regional_register_petition" and o["Source"] == "region:nanjing"
               and o["Recipient"] == "polity:ming" and o["Status"] == "pending"
               and o["DueMonth"] == o["SourceMonth"] + 1 for o in data["removed"])
    for arm, region, field in (("control", "nanjing", "nanjingWork"),
                               ("withheld", "songjiang", "songjiangWork")):
        track = data[arm]
        [payment] = [flow for flow in track["treasuryPayments"] if flow["StartMonth"] == 7]
        assert (payment["Origin"], payment["Destination"], payment["SettledMonth"],
                payment["Silver"], payment["Status"]) == ("treasury:ming", region, 8, 2, "settled")
        assert f"region%3A{region}/polity%3Aming" in payment["Basis"]
        [notice] = [notice for notice in track["localFundingNotices"]
                    if payment["Id"] in notice["Values"]["Refs"]]
        assert notice["Status"] == "received" and notice["ReceivedMonth"] == 9
        assert notice["Recipient"] == "region:" + region and notice["Values"]["Numbers"]["amount"] == 2
        check_work(track, region, field, notice["Id"])
    assert not any(row["nanjingWork"] for row in data["withheld"]["months"])
    assert not any(fact["Subject"] == "songjiang" and fact["Topic"] == "regional_register_surveyed"
                   for row in data["control"]["months"] for fact in row["songjiangWork"])
    assert [row["openingTreasurySilver"] for row in data["control"]["months"]] == [
        row["openingTreasurySilver"] for row in data["withheld"]["months"]]
    print("PASS readback: actual payment, survey and certification case move to the natural alternative")


if __name__ == "__main__":
    main(sys.argv[1])
