"""Replay native baseline saves through two already built Release CLIs. Keep output private."""
import argparse
from collections import Counter
from csv import DictReader
from hashlib import sha256
import json
from pathlib import Path
import subprocess

DAY = 86400
THROUGH = 135
CASES = {"plain": [2 * DAY, 2 * DAY + 43217],
         "whole": [30 * DAY, 30 * DAY + 43217, 120 * DAY, 120 * DAY + 43217]}
START = ["--start-year", "1627", "--seed", "0"]


def require(condition, reason):
    if not condition:
        raise AssertionError(reason)


def digest(path):
    return sha256(path.read_bytes()).hexdigest()


def write(path, data):
    path.write_text(json.dumps(data, separators=(",", ":"), sort_keys=True))


def run(cli, *args):
    cmd = ["dotnet", str(cli), *map(str, args)]
    proc = subprocess.run(cmd, capture_output=True, check=False)
    require(proc.returncode == 0, f"{cmd} failed {proc.stderr.decode()}")
    return json.loads(proc.stdout)


def same(got, expected, tag):
    if got == expected:
        return
    if type(got) is type(expected) is dict:
        diff = set(got) ^ set(expected)
        require(not diff, f"{tag} keys changed {sorted(diff)[:4]}")
        for key in sorted(expected):
            same(got[key], expected[key], f"{tag}/{key}")
    if type(got) is type(expected) is list:
        require(len(got) == len(expected), f"{tag} length changed")
        for i, (a, b) in enumerate(zip(got, expected)):
            same(a, b, f"{tag}/{i}")
    raise AssertionError(f"{tag} differs from control")


def balance(nums):
    return (nums["people"] + nums["deaths"] - nums["births"],
            nums["grain"] + nums["consumed"] - nums["produced"], nums["silver"])


def by_prefix(rows, prefix):
    return {k: v for k, v in rows.items() if k.startswith(prefix + "/")}


def verify_audit(data, expected, tag):
    require(data["state_sha256"] == expected["state_sha256"], f"{tag} audit state changed")
    require(data["conservation"] == expected["totals"], f"{tag} mismatched custody")
    values = data["regions"]
    active = [p for p in data["audit"]["FlowPools"].values() if p["Status"] == "in_transit"]
    require(len(values) == 19 and len(active) == data["in_transit"], f"{tag} missing balances")
    require(sum(r["people"] for r in values.values()) + sum(p["People"] for p in active)
            == data["conservation"]["people"], f"{tag} double census")
    require(sum(r["migration_out"] - r["migration_in"] for r in values.values())
            == sum(p["People"] for p in active), f"{tag} migration loss")
    for key, row in values.items():
        view = expected["timeline"]["region/" + key]["Numbers"]
        for name in ("people", "silver", "grain"):
            require(row[name] == view[name], f"{tag} journal {key} {name}")
    return active


def strip_administration(rows):
    extra = by_prefix(rows, "admin")
    require(len(extra) == 2008 and "administration" in rows, "extension missing")
    for key, row in rows.items():
        if key.startswith(("region/", "site/")):
            for ref in row["Refs"]:
                if ref.startswith("admin/"):
                    require(ref in extra, f"broken new link {key}")
            row["Refs"] = [r for r in row["Refs"] if not r.startswith("admin/")]
    for key in [*extra, "administration"]:
        del rows[key]
    return len(extra)


def snapshot(cli, load, control, out, base):
    tag = load.stem
    def compare(suffix, obj):
        path = control / f"{tag}-{suffix}.json"
        if base:
            write(path, obj)
        else:
            same(obj, json.loads(path.read_text()), f"{tag}/{suffix}")
    saved = load.read_bytes()
    require(saved.startswith(b"MINGMODAY3."), f"{tag} unexpected format")
    instant = run(cli, "--load", load, "--clock")
    compare("clock", instant)
    t = instant["now"]
    require(t == int(tag.rsplit("-", 1)[-1]), f"{tag} changed cursor")
    count = {}
    for query, args in (("map", []), ("place-history", [t])):
        dest = out / (tag + "-" + query + ".sav")
        view = run(cli, "--load", load, "--" + query, *args, "--save", dest)
        require(dest.read_bytes() == saved, f"{tag} {query} changed save bytes")
        require(view["now"] == t and view["state_sha256"] == instant["state_sha256"],
                f"{tag} {query} changed state")
        rows = view["data"]
        require(len(by_prefix(rows, "region")) == 19, f"{tag} lost region")
        if query == "map":
            require(len(by_prefix(rows, "edge")) == 66 and len(by_prefix(rows, "corridor")) == 33,
                    f"{tag} changed road network")
            require(len(by_prefix(rows, "segment")) == 171, f"{tag} changed physical path")
            require(len(by_prefix(rows, "site")) == 132, f"{tag} changed reference sites")
            for key, row in by_prefix(rows, "region").items():
                for field in ("people", "silver", "grain"):
                    require(row["Numbers"][field] == instant["timeline"][key]["Numbers"][field],
                            f"{tag} {key} {field} disagrees")
        if not base:
            count[query] = strip_administration(rows)
        compare(query, view)
    active = []
    if t % DAY == 0:
        audit = run(cli, "--load", load, "--audit", "--day", t // DAY)
        active = verify_audit(audit, instant, tag)
        compare("initial-audit", audit)
    target = {2: 4, 30: 45, 120: THROUGH}[t // DAY]
    dest = out / f"{tag}-continued.sav"
    continued = run(cli, "--load", out / (tag + "-place-history.sav"),
                    "--journal", "--day", target, "--save", dest)
    compare("continued", continued)
    if not base:
        require(dest.read_bytes() == (control / dest.name).read_bytes(), f"{tag} differing save on resume")
    direct = json.loads((control / f"{tag.split('-')[0]}-D{THROUGH}.json").read_text())
    same(continued["journal"], direct["journal"][t // DAY:target], f"{tag} daily divergence")
    if target == THROUGH:
        require(continued["state_sha256"] == direct["state_sha256"], f"{tag} direct state mismatch")
    after = run(cli, "--load", dest, "--audit", "--day", target)
    verify_audit(after, continued, tag)
    compare("final-audit", after)
    if t == 30 * DAY:
        trade = next(p for p in active if p["Kind"] == "trade" and p["Grain"] > 0)
        end = after["audit"]["FlowPools"]
        payment = [p for p in end.values() if p["Kind"] == "payment" and p["Basis"] == trade["Id"]]
        require(end[trade["Id"]]["Status"] == "settled" and len(payment) == 1 and
                payment[0]["Silver"] == trade["Silver"] and payment[0]["UnderlyingGrain"] == trade["Grain"],
                "trade separated from remittance")
    if t // DAY == 120:
        travelling = after["audit"]["FlowPools"]
        mig = next(p for p in travelling.values() if p["Kind"] == "migration"
                   and p["People"] > 0 and p["Status"] == "in_transit")
        key = "freight/" + mig["Id"]
        ledger = after["audit"]["Domains"]["day_frame"]["Rows"][key]["Numbers"]
        arrival = (target + ledger["remaining_days"]) * DAY
        dest_id = mig["Destination"]
        last = out / f"{tag}-before.sav"
        transit = run(cli, "--load", dest, "--at-second", arrival - 1, "--save", last)
        require(transit["timeline"]["route/" + key]["Numbers"]["remaining"] == 1,
                "premature arrival")
        compare("prior-second", transit)
        landed = out / f"{tag}-landed.sav"
        paid = run(cli, "--load", last, "--journal", "--at-second", arrival, "--save", landed)
        compare("intake", paid)
        received = run(cli, "--load", landed, "--audit", "--day", arrival // DAY)
        verify_audit(received, paid, tag)
        compare("landed-audit", received)
        require(received["audit"]["FlowPools"][mig["Id"]]["Status"] == "settled" and
                received["regions"][dest_id]["migration_in"] - after["regions"][dest_id]["migration_in"]
                == mig["People"], "missing or duplicated migrant")
        if not base:
            for check in (last, landed):
                require(check.read_bytes() == (control / check.name).read_bytes(), f"{tag} differing transit save")
        print(json.dumps(dict(case=tag, arrival=arrival, migrant=mig["People"],
                              intake=paid["state_sha256"])), flush=True)
    print(json.dumps(dict(case=tag, save=digest(load), state=instant["state_sha256"], to=target,
                          final=continued["state_sha256"], active=Counter(p["Kind"] for p in active)
                          if t % DAY == 0 else None, admin=count)), flush=True)


def replay(cli, control, out, mode, base):
    setup = ["--whole"] if mode == "whole" else ["--world-baseline", "daily-world-v5"]
    launch = [*setup, *START]
    config = run(cli, *launch, "--content-pack")
    profile = control / f"{mode}-opening.json"
    if base:
        write(profile, config)
    else:
        same(config, json.loads(profile.read_text()), mode + " opening")
    zero = run(cli, *launch, "--clock")
    opening = balance(zero["totals"])
    direct_json = control / f"{mode}-D{THROUGH}.json"
    dest = out / f"{mode}-D{THROUGH}.sav"
    direct = run(cli, *launch, "--day", THROUGH, "--journal", "--save", dest)
    if base:
        write(direct_json, direct)
    else:
        same(direct, json.loads(direct_json.read_text()), mode + " direct")
        require(dest.read_bytes() == (control / dest.name).read_bytes(), f"{mode} final save changed")
    require(len(direct["journal"]) == THROUGH, f"{mode} daily receipts lost")
    for day, row in enumerate(direct["journal"], 1):
        require(row["Numbers"]["day"] == day and len(by_prefix(row["Text"], "region")) == 19 and
                balance(row["Numbers"]) == opening, f"{mode} D{day} balance")
    print(json.dumps(dict(mode=mode, source=direct["source"], days=THROUGH, state=direct["state_sha256"],
                          opening=opening, save=digest(dest))), flush=True)
    last = 0
    for t in CASES[mode]:
        load = control / f"{mode}-{t}.sav"
        if base:
            cut = run(cli, *launch, "--journal", "--at-second", t, "--save", load)
            same(cut["journal"], direct["journal"][last // DAY:t // DAY], f"{mode} D{t // DAY} cut")
            require(balance(cut["totals"]) == opening, f"{mode} {t} cut balance")
            launch = ["--load", load]
            last = t
        snapshot(cli, load, control, out, base)


def legacy(cli, control, out, base):
    for name, flags, prefix in (("default", [], b"MINGMO1."),
                                ("phase", ["--daily-phase-checkpoints"], b"MINGMODAY2.")):
        load = control / f"{name}.sav"
        if base:
            run(cli, *START, *flags, "--day", 2, "--save", load)
        require(load.read_bytes().startswith(prefix), f"{name} unexpected save")
        dest = out / f"{name}-resave.sav"
        current = run(cli, "--load", load, "--day", 2, "--save", dest, "--audit")
        require(dest.read_bytes() == load.read_bytes(), f"{name} re-save mismatch")
        later = run(cli, "--load", dest, "--day", 4, "--audit")
        same(later, run(cli, *START, *flags, "--day", 4, "--audit"), name + " direct")
        ref = control / f"{name}.json"
        if base:
            write(ref, [current, later])
        else:
            same([current, later], json.loads(ref.read_text()), name)
        print(json.dumps(dict(case=name, state=current["state_sha256"], final=later["state_sha256"])), flush=True)


def rollover(cli, control, out, base):
    # The 1644 epoch is December 1. 1632 starts on January 1 of a leap year.
    with Path(__file__).with_name("periods.csv").open(encoding="utf-8", newline="") as stream:
        periods = list(DictReader(stream))
    for year, days in [(1644, 31), (1632, 366)]:
        at = days * DAY
        old = control / f"{year}.sav"
        if base:
            run(cli, "--world-baseline", "daily-world-v5", "--start-year", year, "--seed", 0,
                "--at-second", at - 1, "--save", old)
        checkpoint = out / f"{year}-checkpoint.sav"
        after = run(cli, "--load", old, "--at-second", at, "--save", checkpoint)
        require(after["timeline"]["calendar"]["Numbers"]["gregorian_year"] == year + 1, "rollover")
        clock = control / f"{year}-clock.json"
        if base:
            write(clock, after)
        else:
            same(after, json.loads(clock.read_text()), "rollover")
            require(checkpoint.read_bytes() == (control / checkpoint.name).read_bytes(), "year bytes")
        for when in (at - 1, at):
            dest = out / f"{year}-read-{when}.sav"
            view = run(cli, "--load", checkpoint, "--place-history", when, "--save", dest)
            require(dest.read_bytes() == checkpoint.read_bytes(), "query mutated checkpoint")
            path = control / f"{year}-{when}.json"
            if base:
                write(path, view)
                continue
            rows = view["data"]
            date = f"{year}-12-31" if when < at else f"{year + 1}-01-01"
            require(rows["administration"]["Text"]["gregorian_date"] == date, date)
            expected = {"admin/" + r["unit_id"]: "admin/" + r["parent_unit_id"] for r in periods
                        if r["status"] == "inferred" and int(r["first_year"]) <= int(date[:4]) <= int(r["last_year"])}
            actual = {k: v["Text"]["effective_parent"] for k, v in by_prefix(rows, "admin").items()
                      if "effective_parent" in v["Text"]}
            require(expected == actual, f"{date} parent dates disagree")
            strip_administration(rows)
            same(view, json.loads(path.read_text()), f"{date} original rows")
        for flags in (["--place-history", at + 1], ["--map", "--seed", 1]):
            denied = subprocess.run(["dotnet", str(cli), "--load", str(checkpoint), *map(str, flags)],
                                    capture_output=True)
            require(denied.returncode == 2 and not denied.stdout, "invalid query accepted")
        print("PASS year", year, after["state_sha256"], flush=True)


if __name__ == "__main__":
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("cli", type=Path)
    ap.add_argument("control", type=Path)
    ap.add_argument("--check", type=Path, help="New directory for candidate outputs")
    ap.add_argument("--mode", choices=["plain", "whole", "legacy", "years"])
    args = ap.parse_args()
    result = args.check or args.control
    result.mkdir(exist_ok=True, parents=True)
    require(not args.check or args.control.resolve() != result.resolve(), "use distinct evidence directories")
    for mode in ([args.mode] if args.mode else ["plain", "whole", "legacy", "years"]):
        if mode == "years":
            rollover(args.cli, args.control, result, not args.check)
        elif mode == "legacy":
            legacy(args.cli, args.control, result, not args.check)
        else:
            replay(args.cli, args.control, result, mode, not args.check)
    print("PASS", "candidate" if args.check else "baseline", args.mode or "all")
