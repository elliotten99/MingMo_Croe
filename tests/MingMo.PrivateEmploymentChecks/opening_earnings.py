"""Read actual cotton proceeds and principal use in the six frozen 716 release archives."""
import argparse
import gzip
import hashlib
import json
from collections import Counter
from pathlib import Path


def check(ok, detail):
    if not ok:
        raise ValueError(detail)


def audit(folder):
    meta=json.loads((folder/"world.json.metadata.json").read_text())
    archive=folder/"world.json.gz"
    check(hashlib.sha256(archive.read_bytes()).hexdigest()==meta["sha256"],"Wrong release archive")
    with gzip.open(archive,"rt",encoding="utf-8") as stream:
        world=json.load(stream)
    check(world["rules_sha"]=="71685235e2f44d5f633ac6eb8fbe542f820c84ad2b54b9c217c039bdf0f60f20" and
          world["state_sha256"]==meta["end"] and len(world["periods"])==108,"Wrong rules or horizon")
    received=Counter()
    bought=Counter()
    for period in world["periods"]:
        for flow in period["actual_settlements"]:
            if flow["Kind"]=="fiber_trade":
                bought[flow["Destination"]]+=flow["Silver"]
            if flow["Kind"]=="payment" and "/fiber_trade/" in flow["Basis"]:
                received[flow["Destination"]]+=flow["Silver"]
    regions=sorted(world["periods"][0]["regions"])
    rows={r:{"sale_price_received":received[r],"cotton_purchase_price":bought[r]} for r in regions}
    return {"archive_sha":meta["sha256"],"state_sha":meta["end"],"periods":108,"holders":rows}


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("worlds",type=Path)
    args=parser.parse_args()
    result={f"s{seed}-{arm}":audit(args.worlds/f"final-1644-s{seed}-{arm}")
            for seed in (0,7,29) for arm in ("on","off")}
    print(json.dumps(result,sort_keys=True,indent=2))
