"""Project the verified private transport archive into an observer-only index outside Git."""
import argparse
import csv
from hashlib import sha256
from io import BytesIO, StringIO
import json
import os
from pathlib import Path
from zipfile import ZipFile

ARCHIVE = "f99b6aa2bd21f4856fa9c94101427bc34477c94921f7e1019cd06614fdfacc86"
ROOT = "MingMo_Transport_Addon_20270101/"
REPO = Path(__file__).resolve().parents[2]


def require(ok, reason):
    if not ok:
        raise ValueError(reason)


def pairs(nodes, gaps, links):
    """Check both endpoints against the original order, including gaps without geometry."""
    by_position = {(n["route_id"], int(n["sequence"])): n["node_id"] for n in nodes}
    require(len(nodes) == len(by_position), "Duplicate route position")
    require(all(seq == 1 or seq > 1 and (route, seq - 1) in by_position for route, seq in by_position),
            "Discontinuous route sequence")
    require(len({n["node_id"] for n in nodes}) == len(nodes), "Repeated occurrence ID")
    expected = {(route, seq): (node, by_position[route, seq + 1])
                for (route, seq), node in by_position.items() if (route, seq + 1) in by_position}
    for row in [*gaps, *links]:
        key = row["route_id"], int(row["sequence"])
        actual = row["left_node_id"], row["right_node_id"]
        require(expected.pop(key, None) == actual, "Missing, duplicate or misbound pair " + str(key))
    require(not expected, "Unclassified route adjacency")


def project(data):
    require(len(data) == 5172544 and sha256(data).hexdigest() == ARCHIVE, "Unexpected transport archive")
    with ZipFile(BytesIO(data)) as archive:
        def table(name):
            text = archive.read(ROOT + name + ".csv").decode("utf-8-sig")
            return list(csv.DictReader(StringIO(text, newline="")))

        coverage = {r["route_id"]: r for r in table("analysis/route_coverage")}
        routes = [r for r in table("transport/routes") if r["source_class"] == "historical_itinerary"]
        nodes = table("transport/route_nodes")
        distances = table("transport/route_segments")
        stations = table("transport/stations")
        gaps = table("analysis/unlinked_pairs")
        features = json.loads(archive.read(ROOT + "transport/historical_route_links.geojson"))["features"]
    for route in routes:
        info = coverage[route["route_id"]]
        require(route["late_ming_status"] == "not_verified_for_chongzhen" and
                info["transcription_status"] == "machine_ocr_unverified", "Unreviewed dating")
        route.update({k: info[k] for k in ("volume", "section_label", "transcription_status")})
    links = []
    for feature in features:
        p = feature["properties"]
        require(p["geometry_nature"] == "admin_unit_reference_connection", "Unexpected geometry")
        links.append(dict(p, pair_id=p["route_id"] + ".ref." + str(p["sequence"]),
                          left_node_id=p["from_node_id"], right_node_id=p["to_node_id"]))
    pairs(nodes, gaps, links)
    for record in [*nodes, *stations]:
        record["reported_location_status"] = record["location_status"]
    for record in distances:
        record["reading"] = ("ocr_numeral_review" if "乙百" in record["distance_text"]
                             else "unverified_transcription")
    # No OCR passages, geometry, coordinates, implementation payloads or runtime network.
    lines = ["mingmo-transport-evidence/1\t" + ARCHIVE]

    def emit(kind, records, count, fields):
        names = fields.split()
        require(len({r[names[0]] for r in records}) == len(records) == count, "Invalid " + kind + " identities")
        lines.append("\t".join(["@" + kind, *names]))
        for row in records:
            cells = [str(row[k]) for k in names]
            require(all(not any(c in s for c in "\t\r\n\0") for s in cells), "Invalid cell")
            lines.append("\t".join(cells))

    emit("route", routes, 239, "route_id volume section_label title mode date_scope transcription_status late_ming_status source_url")
    emit("node", nodes, 5704, "node_id route_id sequence raw_label node_type unit_id unit_path match_confidence reported_location_status source_url")
    common = "pair_id route_id sequence left_node_id right_node_id source_url "
    emit("gap", gaps, 5378, common + "reason review_status")
    emit("reference", links, 89, common + "geometry_nature evidence_class")
    emit("distance", distances, 220, "segment_id route_id sequence from_node_id to_node_id mode distance_li "
         "distance_text distance_kind evidence_class extraction_method reading source_url")
    emit("station", stations, 2906, "station_id source_class source_record_id name raw_label station_type unit_id "
         "unit_path reported_location_status confidence source_url")
    return ("\n".join(lines) + "\n").encode("utf-8")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("archive", type=Path)
    parser.add_argument("index", type=Path)
    args = parser.parse_args()
    target = args.index.resolve()
    require(not target.is_relative_to(REPO) and not any((p / ".git").exists() for p in target.parents),
            "Keep private transport evidence outside the repository")
    require(args.archive.stat().st_size == 5172544, "Unexpected transport archive size")
    data = project(args.archive.read_bytes())
    with open(target, "xb", opener=lambda path, flags: os.open(path, flags, 0o600)) as stream:
        stream.write(data)
    print("Transport evidence", len(data), sha256(data).hexdigest())


if __name__ == "__main__":
    main()
