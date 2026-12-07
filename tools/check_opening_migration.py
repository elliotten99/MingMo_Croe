"""Check the released opening fixtures against the actual C# executable."""
import argparse
import hashlib
import json
import subprocess
from pathlib import Path

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--dotnet", default="dotnet")
parser.add_argument("--cli", required=True)
args = parser.parse_args()
fixtures = Path(__file__).resolve().parents[1] / "tests" / "MingMo.Tests" / "fixtures"

def run(*options):
    return json.loads(subprocess.check_output([args.dotnet,args.cli,*options], encoding="utf-8"))

expected = json.loads((fixtures/"aggregate-opening.json").read_text(encoding="utf-8"))
world = run("--day","0")
assert set(expected["opening"]) == set(world["regions"])
for rid, account in expected["opening"].items():
    for field, value in account.items():
        actual = world["regions"][rid][field]
        # This edition partitions regional silver into private and residual accounts.
        if field == "silver":
            actual += sum(row["silver"] for row in world.get("private_holders", {}).values()
                          if row["region"] == rid)
        assert value == actual, (rid, field, value, actual)
treasuries=dict(world["treasuries"])
# The released aggregate is the sum of two independently budgeted participants.
if "khorchin" in treasuries:
    treasuries["steppe"] += treasuries.pop("khorchin")
assert expected["treasuries"] == treasuries
assert not world["details"]
legacy = fixtures/"pr7-day33.json"
raw = legacy.read_bytes()
sha = hashlib.sha256(raw).hexdigest()
assert sha == "1401f09900a5176d7243980580b2861193e1c9108501011fa5203846b0e1e025"
old = json.loads(raw)
report = run("--inspect-legacy",str(legacy))
assert report["day"] == old["day"] == 33 and report["schema"] == old["schema"] == 4
assert sha == report["source_sha256"] and report["transfer_to_csharp"] == "inspection_only"
accounts = old["regional_state"]["accounts"]
moving = {key:r for key,r in old["regional_state"]["transfers"].items() if r["arrived"] is None}
assert set(moving) == set(report["pending_ids"])
for asset in ("people","grain","silver"):
    expected_total = sum(r[asset] for r in accounts.values()) + sum(r[asset] for r in moving.values())
    if asset == "silver":
        expected_total += old["regional_state"]["treasury"]["silver"]
    assert expected_total == report["regional_and_in_transit_plus_named_treasury"][asset], asset
print(json.dumps({"regional_openings":len(accounts),"new_openings":len(world["regions"]),
                  "unchanged_opening_figures":len(expected["opening"])*5+len(expected["treasuries"]),
                  "pr7_day":33,"source_sha256":sha,"legacy_pending":len(moving),
                  "legacy_reconciled":report["regional_and_in_transit_plus_named_treasury"],
                  "migration":"legacy diagnostic only"},sort_keys=True))
