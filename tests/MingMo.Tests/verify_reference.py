"""Exercise the offline historical lookup and the real recipient/month visibility boundary."""
import argparse
from contextlib import closing
import hashlib
import json
import os
from pathlib import Path
import sqlite3
import subprocess
import sys
import tempfile

ROOT = Path(__file__).resolve().parents[2]
INDEX = ROOT / "tools/world_reference.py"

def check(condition, message):
    if not condition:
        raise AssertionError(message)

def run(command, env=None):
    output = subprocess.check_output([str(x) for x in command], env=env)
    return json.loads(output.decode("utf-8"))

def verify(args, work):
    cli = [args.dotnet, str(args.cli.resolve())]
    dbpath = work / "opening.sqlite"
    counts = run([sys.executable, INDEX, "build", "--cli", args.cli, "--dotnet", args.dotnet,
                  "--output", dbpath, "--first", 1640, "--last", 1640])
    before = hashlib.sha256(dbpath.read_bytes()).hexdigest()
    query = [sys.executable, INDEX, "query", dbpath, "--year", 1640]
    museum = run(query + ["--term", "故书00035600001", "--grade", "primary"],
                 env={**os.environ, "PYTHONIOENCODING": "cp1252"})
    source, = [r for r in museum["entries"] if r["id"] == "source/chen_jiru_seasonal_credit"]
    check("00035600001" in source["locator"] and source["source_url"], "Museum object must have a collection locator")
    check(source["source_from"] is None and source["source_to"] is None, "Undated letter acquired a date")
    dated = run(query + ["--id", source["id"], "--source-year", 1640])
    check(not dated["entries"], "Opening year cannot date an undated source")
    aliases = run(query + ["--term", "黄册"])
    register, = [r for r in aliases["entries"] if r["id"] == "source/ming_huidian_registers"]
    check("20" in register["locator"] or "二十" in register["locator"], "Register lookup lost its volume")
    key = "parameter/aggregate_opening"
    check(not run(query + ["--id", key])["entries"], "Configuration appeared as historical material")
    cfg, = run(query + ["--collection", "configuration", "--id", key])["entries"]
    check(cfg["grade"] in ("model_parameter", "synthetic"), "Opening constants must stay explicitly classified")
    with closing(sqlite3.connect(dbpath.resolve().as_uri() + "?mode=ro", uri=True)) as db:
        check(not list(db.execute("PRAGMA foreign_key_check")), "Broken source link")
        row = db.execute("SELECT value_json,evidence_id FROM opening_input WHERE year=1640 AND section='Regions' AND subject='shuntian' AND field='People'").fetchone()
        check(row and json.loads(row[0]) > 0 and row[1] == "binding/shuntian/opening", "Missing population field provenance")
        for section, field, basis in (("Opening", "StartYear", "parameter/aggregate_opening"),
                                      ("Metadata", "Numbers.history_crisis/lag_months", "parameter/history_crisis/lag_months")):
            binding = db.execute("SELECT evidence_id FROM opening_input WHERE section=? AND field=?", (section, field)).fetchone()
            check(binding == (basis,), "Missing specific model parameter binding: " + field)
        check(db.execute("SELECT COUNT(*) FROM opening_input WHERE section='NaturePolicy' AND field LIKE 'Numbers.%'").fetchone()[0] > 0,
              "Missing natural-policy quantities")
        check(db.execute("SELECT COUNT(*) FROM entry WHERE kind='responsibility'").fetchone()[0] == 20, "Responsibility coverage incomplete")
    check(before == hashlib.sha256(dbpath.read_bytes()).hexdigest(), "Research query modified the corpus")
    slot = work / "turn.mms"
    full = run(cli + ["--seed", 0, "--start-year", 1640, "--no-history", "--day", 360, "--save", slot, "--audit"])
    audit = full["audit"]
    receipts = [r for r in audit["SignalPools"].values() if r["Status"] == "received" and r["Topic"] == "trade_paid"
                and 0 < r["SourceMonth"] < r["ReceivedMonth"] <= 12]
    check(receipts, "No genuinely delivered payment message in this ordinary world")
    chosen = min(receipts, key=lambda r: (r["ReceivedMonth"], r["Id"]))
    recipient, month, topic, msgid = (chosen[k] for k in ("Recipient", "ReceivedMonth", "Topic", "Id"))
    def recall(actor, time):
        return run(cli + ["--load", slot, "--day", 360, "--actor", actor, "--recall-month", time, "--topic", topic])
    earlier, after = recall(recipient, month-1), recall(recipient, month)
    outsider = next("region:" + k for k in sorted(full["regions"]) if "region:" + k not in (recipient, chosen["Source"]))
    wrong = recall(outsider, month)
    check(msgid not in {v["Id"] for v in earlier["records"]+wrong["records"]}, "Unreceived message became available")
    check(msgid in {v["Id"] for v in after["records"]}, "Delivered message disappeared")
    check(all(r["Recipient"] == recipient and r["ReceivedMonth"] <= month for r in after["records"]), "Foreign or future observation")
    now = run(cli + ["--load", slot, "--day", 360, "--actor", recipient])
    latest = {v["Id"] for v in audit["Known"].values() if v["Recipient"] == recipient}
    check({r["Id"] for r in now} == latest, "Current view must match the latest locally known observations")
    check(not run(query + ["--term", msgid, "--collection", "all"])["entries"], "Runtime record leaked into content catalogue")
    for flags in (["--actor", recipient, "--audit"], ["--actor", recipient, "--recall-month", "13"],
                  ["--content-pack", "--trajectory"]):
        error = subprocess.run(cli + ["--load", str(slot), "--day", "360", *flags], capture_output=True)
        check(error.returncode != 0 and error.stderr, "Mixed views or future recall accepted")
    return dict(real_source=source["id"], locator=source["locator"], register=register["locator"],
                opening_input=row[1], counts=counts, receipt=msgid, recipient=recipient,
                sent=chosen["SourceMonth"], received=month, hidden_from=outsider,
                state_sha256=full["state_sha256"])

if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cli", type=Path, required=True)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--output", type=Path)
    args = parser.parse_args()
    with tempfile.TemporaryDirectory() as directory:
        receipt = verify(args, Path(directory))
    result = json.dumps(receipt, ensure_ascii=False, indent=2)
    if args.output:
        args.output.write_text(result+"\n", encoding="utf-8")
    print(result)
