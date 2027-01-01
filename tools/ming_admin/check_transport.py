"""Exercise private transport evidence through the Release CLI, without touching any user save."""
import argparse
from hashlib import sha256
import json
from pathlib import Path
import subprocess
import tempfile


def check(ok, detail):
    if not ok:
        raise AssertionError(detail)


def verify(cli, index, work):
    def run(*args, reject=False):
        proc = subprocess.run(["dotnet", cli, *args], capture_output=True)
        if reject:
            check(proc.returncode != 0 and not proc.stdout, "Invalid evidence request succeeded")
            return
        check(proc.returncode == 0, proc.stderr.decode("utf-8", errors="replace")[:180])
        return json.loads(proc.stdout)

    save, observed = work / "cut.mms", work / "observed.mms"
    before = run("--whole", "--start-year", "1627", "--at-second", "7201", "--clock", "--save", save)
    initial = save.read_bytes()
    digest = sha256(index.read_bytes()).hexdigest()

    def query(term, *options):
        result = run("--load", save, "--transport-evidence", index, term, *options)
        rows = result["data"]
        header = rows["transport_evidence"]
        check(result["state_sha256"] == before["state_sha256"] and header["Numbers"]["as_of"] == 7201,
              "Changed simulation state or wrong cut")
        check(header["Text"]["index_sha256"] == digest and header["Numbers"]["exact_station_points"] == 0,
              "Wrong source or station accuracy")
        check(not any(k.startswith(("segment/", "site/", "edge/", "region/")) or
                      "atlas_site" in r["Text"] or "capacity" in r["Numbers"] for k, r in rows.items()),
              "Runtime geography entered the historical result")
        return rows

    hits = query("label:新店", "--save", observed)
    check(observed.read_bytes() == initial and run("--load", observed, "--clock") == before, "Save drift")
    check(len(set(hits["transport_evidence"]["Refs"])) == 7, "Merged or missing occurrences")
    for route, number, reason, side in [("yitong.v05.r12", 8, "right_unmatched", 1),
                                        ("yitong.v02.r08", 35, "left_unmatched", 0)]:
        gap = f"{route}.gap.{number}"
        result = query(gap)
        row = result["gap/" + gap]
        ids = row["Refs"]
        check(row == hits["gap/" + gap] and row["Text"]["reason"] == reason, "Wrong gap")
        check([result[k]["Numbers"]["sequence"] for k in ids] == [number, number + 1]
              and all(result[k]["Text"]["route_id"] == route for k in ids)
              and result[ids[side]]["Text"]["raw_label"] == "新店", "Cross-route shortcut")
    empty = query("yitong.v02.r16")
    check(empty["route/yitong.v02.r16"]["Refs"] == [], "Filled an empty route")
    distance = query("yitong.v01.r04.s001")["distance/yitong.v01.r04.s001"]
    check(distance["Refs"] == ["node/yitong.v01.r04.n061", "node/yitong.v01.r04.n068"]
          and distance["Text"]["distance_kind"] == "explicit_section_total", "Expanded a section total")
    ocr = "yitong.v05.r04b.s004"
    check(query(ocr)["distance/" + ocr]["Text"]["reading"] == "ocr_numeral_review", "Lost OCR review")
    check(query("admin/mingshi.dili.40.0240")["transport_evidence"]["Numbers"]["matches"] == 7,
          "Missing source-scoped unit link")
    check(query("suzhou>songjiang")["transport_evidence"]["Numbers"]["matches"] == 0, "Accepted runtime edge")
    duplicate = work / "duplicate.tsv"
    duplicate.write_bytes(index.read_bytes())
    run("--load", save, "--transport-evidence", duplicate, "yitong.v02.r16", "--save", duplicate, reject=True)
    check(sha256(duplicate.read_bytes()).hexdigest() == digest, "Replaced private evidence file")
    corrupt = bytearray(index.read_bytes())
    corrupt[-2] ^= 1
    other = work / "changed.tsv"
    other.write_bytes(corrupt)
    run("--load", save, "--transport-evidence", other, "yitong.v02.r16", reject=True)
    run("--load", save, "--transport-evidence", index, "label:", reject=True)
    run("--load", save, "--transport-evidence", index, "yitong.v02.r16", "--map", reject=True)
    check(save.read_bytes() == initial and sha256(index.read_bytes()).hexdigest() == digest, "Input modified")
    print("PASS occurrence identity, gaps, empty route, distance scope, OCR review, administrative links, archive isolation")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("cli", type=Path)
    parser.add_argument("index", type=Path)
    args = parser.parse_args()
    with tempfile.TemporaryDirectory() as tmp:
        verify(args.cli, args.index, Path(tmp))
