"""Write a private historical gazetteer and separate modern point layer to a new GeoPackage."""
import argparse
from collections import Counter
import csv
from io import BytesIO, StringIO
import os
from pathlib import Path
import sqlite3
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from check import HERE, POINTS, UNITS, inputs, read, require, validate, validate_periods
from transport import ARCHIVE, REPO, ROOT, project
from map_text import names, locations, nature, waters


def tables(data):
    # project checks the exact archive digest, ordered occurrences and pair coverage.
    groups = {}
    for line in project(data).decode().splitlines()[1:]:
        key, *cells = line.split("\t")
        if key.startswith("@"):
            rows = groups[key[1:]] = []
            fields = cells
        else:
            rows.append(dict(zip(fields, [key, *cells], strict=True)))
    with ZipFile(BytesIO(data)) as archive:
        def records(name):
            text = archive.read(ROOT + "transport/" + name + ".csv").decode("utf-8-sig")
            return list(csv.DictReader(StringIO(text, newline="")))

        db = sqlite3.connect(":memory:")
        try:
            db.deserialize(archive.read(ROOT + "db/ming_admin.sqlite"))
            db.row_factory = sqlite3.Row
            source = {r["unit_id"]: dict(r) for r in db.execute("SELECT * FROM units")}
        finally:
            db.close()
        for name in ("mingshi_transport_mentions", "mingshi_station_candidates",
                     "yitong_routes", "yitong_route_nodes"):
            groups[name] = records(name)
    return source, groups


def collect(data):
    raw, points = inputs()
    units = validate(raw, points)
    periods = read(HERE / "periods.csv")
    validate_periods(units, periods)
    editions = {r["chapter"]: r["url"] for r in read(HERE.parent / "atlas/volumes.csv")}
    source, groups = tables(data)
    require(source.keys() == units.keys(), "Unit register changed")
    texts = {k: r["text"] for k, r in source.items() if r["text"]}
    frequency = Counter(texts.values())
    for key, row in units.items():
        original = source[key]
        for col in ("name", "kind", "admin_level", "level", "parent_unit_id", "path",
                    "source_volume", "source_url", "record_type"):
            value = "" if original[col] is None else str(original[col])
            require(value == row[col], key + " " + col)
        row.update(edition_url=editions[row["source_volume"]], declared_states=original["declared_states"],
                   declared_counties=original["declared_counties"], text_copies=frequency.get(texts.get(key), 0))
    for r in points:
        ref = source[r["unit_id"]]
        require(ref["coordinate_source_url"] == r["source_url"] and
                str(ref["source_record_id"]) == r["source_record_id"] and
                all(float(ref[k]) == float(r[k]) for k in ("latitude", "longitude")), "Point disagreement")
        r.update(modern_name=ref["modern_name"], unit_path=units[r["unit_id"]]["path"])

    def cite(row):
        unit = units[row["unit_id"]]
        row.update(unit_path=unit["path"], volume=unit["source_volume"], source_url=unit["source_url"],
                   shared_text=unit["text_copies"] > 1)
        return row

    # Each occurrence belongs to a text, never to a guessed point or an inferred year.
    features = []
    for group, reader in (("natural", nature), ("water_phrase", waters), ("location", locations), ("name", names)):
        for key, start, end, label, marker, *bearing in reader.extract(texts):
            require(0 <= start < end and texts[key][start:end] == label, "Bad text span " + key)
            heading = texts[key][:start].strip().rstrip("，,").strip() if group == "location" else ""
            status = "candidate"
            if heading and heading != units[key]["name"]:
                status = "heading_disagrees"
            if group == "name":
                require(texts[key].lstrip().startswith(units[key]["name"]) and
                        texts[key][:start].endswith(marker), "Unclear heading or alias " + key)
            features.append(cite(dict(occurrence_id=f"{key}/{group}/{start}-{end}", unit_id=key,
                                     category=group, label=label, marker=marker, bearing=bearing[0] if bearing else "",
                                     source_start=start, source_end=end, source_heading=heading, review_status=status)))
    notes = []
    for key, ref in source.items():
        if ref["late_ming_note"]:
            notes.append(cite(dict(unit_id=key, note=ref["late_ming_note"], review_status="source_note_only")))

    mentions = groups["mingshi_transport_mentions"]
    by_id = {r["mention_id"]: r for r in mentions}
    require(len(mentions) == len(by_id) == 1856, "Mention count")
    for r in mentions:
        key = r["unit_id"]
        require(r["source_field"] == "text" and r["path"] == units[key]["path"] and
                r["source_url"] == units[key]["source_url"] and
                texts[key][int(r["source_start"]):int(r["source_end"])] == r["source_sentence"], r["mention_id"])
        cite(r)
        r["review_status"] = "source_mention_unreviewed"

    candidates = {r["candidate_id"]: r for r in groups["mingshi_station_candidates"]}
    require(len(candidates) == 1802, "Candidate count")
    citation = []
    for key, r in candidates.items():
        start, end = int(r["evidence_start"]), int(r["evidence_end"])
        require(texts[r["unit_id"]][start:end] == r["source_evidence"], key)
        for m in r["mention_ids"].split("|"):
            ref = by_id[m]
            require(ref["unit_id"] == r["unit_id"], key + " " + m)
            primary = m == r["mention_id"]
            if primary:
                require(int(ref["source_start"]) <= start < end <= int(ref["source_end"]), key)
            citation.append(dict(candidate_id=key, mention_id=m, role="evidence" if primary else "also_indexed"))
    require(sum(r["role"] == "evidence" for r in citation) == len(candidates), "Primary citations")
    nodes = {r["node_id"]: r for r in groups["yitong_route_nodes"]}
    routes = {r["route_id"]: r for r in groups["yitong_routes"]}
    for node in nodes.values():
        key = node["matched_unit_id"]
        require(not key or units[key]["path"] == node["matched_unit_path"], node["node_id"])
        require(routes[node["route_id"]]["source_url"] == node["source_url"], node["node_id"])
    for r in groups["station"]:
        key = r["source_record_id"]
        station = candidates.get(key)
        require((station is not None) == (r["source_class"] == "mingshi_station_candidate"), key)
        r["candidate_id"] = key if station else ""
        r["node_id"] = "" if station else key
        require(r["unit_id"] == (station["unit_id"] if station else nodes[key]["matched_unit_id"])
                and r["source_url"] == (station or nodes[key])["source_url"], key)
    for r in groups["distance"]:
        a, b = (nodes[r[k]] for k in ("from_node_id", "to_node_id"))
        require(a["route_id"] == b["route_id"] == r["route_id"], r["segment_id"])
    require(len({r["occurrence_id"] for r in features}) == len(features), "Duplicate text occurrence")
    sources = [dict(source_file="20261230/ming_admin_units.csv", sha256=UNITS, scope="administrative_compilation"),
               dict(source_file="20261230/ming_admin_reference_points.csv", sha256=POINTS, scope="modern_only"),
               dict(source_file=ROOT[:-1] + ".zip", sha256=ARCHIVE, scope="source_evidence")]
    return [
        ("provenance", sources, None, "核对来源，CSV 按 LF 校验"),
        ("units", raw, None, "跨代汇编及原书领数，派生根另标，卷次版本供核文"),
        ("parent_periods", periods, None, "分年名义上级证据，空档不外推"),
        ("modern_reference", points, None, "今地参考点，非古治所，允许多条记录共点"),
        ("place_text", features, None, "条内山川、位置、名称待核摘词，方位仅记原词"),
        ("late_ming_notes", notes, None, "原表晚明备注，未经断代裁决"),
        ("mentions", mentions, "mention_id unit_id unit_path category matched_terms volume source_field "
         "source_start source_end source_sentence source_url shared_text review_status", "明史地理志逐句线索"),
        ("station_candidates", list(candidates.values()), "candidate_id unit_id path candidate_type candidate_name "
         "candidate_label matched_term name_extraction_rule confidence review_status evidence_start evidence_end "
         "volume source_url", "驿与巡检司候选，空名不补"),
        ("candidate_sources", citation, None, "候选与原书线索多对多出处"),
        ("stations", groups["station"], None, "按来源出现计，非独立站址"),
        ("itineraries", list(routes.values()), "route_id volume section_label title origin_text destination_text "
         "mode date_scope transcription_status late_ming_status source_url review_status", "一统路程图记篇目，保留空篇"),
        ("itinerary_nodes", list(nodes.values()), "node_id route_id sequence raw_label normalized_label node_type "
         "matched_unit_id matched_unit_path match_method match_confidence source_url review_status", "原书次序，机器转录待核"),
        ("reported_distances", groups["distance"], None, "里数辨明原载与分程展开，不折算"),
        ("reference_pairs", groups["reference"], None, "仅行政今地参考，未赋予历史线形"),
        ("unlocated_pairs", groups["gap"], None, "原有次序与缺证原因，不补线"),
    ]


def write(path, layers):
    from osgeo import ogr, osr

    ogr.UseExceptions()
    srs = osr.SpatialReference()
    srs.ImportFromEPSG(4326)
    srs.SetAxisMappingStrategy(osr.OAMS_TRADITIONAL_GIS_ORDER)
    ds = ogr.GetDriverByName("GPKG").CreateDataSource(str(path))
    integers = set("source_start source_end evidence_start evidence_end sequence shared_text text_copies "
                   "level declared_states declared_counties first_year last_year".split())
    for table, records, selected, description in layers:
        spatial = table == "modern_reference"
        layer = ds.CreateLayer(table, srs if spatial else None, ogr.wkbPoint if spatial else ogr.wkbNone,
                               options=["DESCRIPTION=" + description])
        fields = selected.split() if selected else list(records[0])
        for name in fields:
            layer.CreateField(ogr.FieldDefn(name, ogr.OFTInteger if name in integers else ogr.OFTString))
        layer.StartTransaction()
        for r in records:
            f = ogr.Feature(layer.GetLayerDefn())
            for name in fields:
                if r[name] is not None and r[name] != "":
                    f.SetField(name, int(r[name]) if name in integers else r[name])
            if spatial:
                geometry = ogr.Geometry(ogr.wkbPoint)
                geometry.AddPoint_2D(float(r["longitude"]), float(r["latitude"]))
                f.SetGeometry(geometry)
            layer.CreateFeature(f)
        layer.CommitTransaction()
        layer = None
    ds = None


def verify(path, layers):
    from osgeo import ogr

    ds = ogr.Open(str(path), 0)
    require(ds.GetLayerCount() == len(layers), "Missing layers")
    for table, records, selected, _ in layers:
        layer = ds.GetLayerByName(table)
        require(layer.GetFeatureCount() == len(records), table)
        fields = selected.split() if selected else list(records[0])
        for r, f in zip(records, layer, strict=True):
            for key in fields:
                original = r[key]
                expected = None if original in ("", None) else str(int(original) if isinstance(original, bool) else original)
                require(f.GetField(key) == expected or str(f.GetField(key)) == expected, table + "/" + key)
            point = f.GetGeometryRef()
            if table == "modern_reference":
                require(point.GetX() == float(r["longitude"]) and point.GetY() == float(r["latitude"]), table)
            else:
                require(point is None, table)
        print(table, len(records))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("archive", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    target = args.output.absolute()
    folder = target.parent.resolve(strict=True)
    require(target.suffix == ".gpkg" and not target.exists() and not target.is_symlink(), "Choose a new .gpkg")
    require(not folder.is_relative_to(REPO) and not any((p / ".git").exists() for p in [folder, *folder.parents]),
            "Private data must stay outside Git")
    require(args.archive.stat().st_size == 5172544, "Unexpected source archive size")
    layers = collect(args.archive.read_bytes())
    with TemporaryDirectory(dir=folder) as temp:
        part = Path(temp) / "geography.gpkg"
        write(part, layers)
        os.chmod(part, 0o600)
        verify(part, layers)
        os.link(part, target)


if __name__ == "__main__":
    main()
