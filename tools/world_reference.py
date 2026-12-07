"""Build a derived SQLite index from the released C# opening, and query it offline."""
import argparse
from contextlib import closing
import json
import os
from pathlib import Path
import sqlite3
import subprocess
import sys
import tempfile
from urllib.parse import quote

# Public query enum, matching OpeningEvidence.ValidateHistoricalInput. A grade may
# be valid even when the selected database has no entries in that class.
EVIDENCE_GRADES = ("primary", "secondary", "inferred", "model_parameter",
                   "synthetic", "unverified", "runtime_derived")


class QueryInputError(ValueError):
    def __init__(self, code, message, **details):
        super().__init__(message)
        self.code = code
        self.details = details


SCHEMA = """
PRAGMA foreign_keys=ON;
CREATE TABLE release(year INTEGER PRIMARY KEY, content_version TEXT NOT NULL, rules_sha TEXT NOT NULL);
CREATE TABLE entry(year INTEGER NOT NULL REFERENCES release, id TEXT NOT NULL, kind TEXT NOT NULL,
    region TEXT NOT NULL, title TEXT NOT NULL, grade TEXT NOT NULL, locator TEXT NOT NULL, unit TEXT NOT NULL,
    date_scope TEXT NOT NULL, source_from INTEGER, source_to INTEGER, quality TEXT NOT NULL,
    source_url TEXT, data_version TEXT NOT NULL, payload TEXT NOT NULL, PRIMARY KEY(year,id),
    CHECK((source_from IS NULL)=(source_to IS NULL)), CHECK(source_to>=source_from));
CREATE TABLE reference(year INTEGER NOT NULL, entry_id TEXT NOT NULL, target TEXT NOT NULL,
    PRIMARY KEY(year,entry_id,target),
    FOREIGN KEY(year,entry_id) REFERENCES entry(year,id), FOREIGN KEY(year,target) REFERENCES entry(year,id));
CREATE INDEX on_source ON reference(year,target);
CREATE TABLE keyword(year INTEGER NOT NULL, entry_id TEXT NOT NULL, term TEXT NOT NULL,
    PRIMARY KEY(year,entry_id,term), FOREIGN KEY(year,entry_id) REFERENCES entry(year,id));
CREATE TABLE opening_input(year INTEGER NOT NULL, id TEXT NOT NULL, section TEXT NOT NULL,
    subject TEXT NOT NULL, field TEXT NOT NULL, value_json TEXT NOT NULL, evidence_id TEXT NOT NULL,
    PRIMARY KEY(year,id), UNIQUE(year,section,subject,field), FOREIGN KEY(year,evidence_id) REFERENCES entry(year,id));
CREATE INDEX by_place ON entry(year,region,kind);
"""

def packed(value):
    return json.dumps(value, ensure_ascii=False, sort_keys=True, separators=(",", ":"))

def scope_for(section, subject):
    if section == "Regions":
        return "binding/" + subject + "/opening"
    if section == "HistoryTemplates":
        return "input/" + subject
    return "parameter/aggregate_opening"

def add_year(db, compiled):
    opening = compiled["opening"]
    year = opening["StartYear"]
    db.execute("INSERT INTO release VALUES(?,?,?)", (year, opening["Version"], compiled["rules_source"]))
    rows = opening["Evidence"]
    for key, row in sorted(rows.items()):
        text, numbers = row["Text"], row["Numbers"]
        for name in ("evidence_class", "kind", "region_scope", "time_scope", "locator", "unit", "version", "quality_level"):
            if not text.get(name):
                raise ValueError(f"Missing {name} in {key}")
        title = text.get("title") or text.get("scope") or text["id"]
        db.execute("INSERT INTO entry VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)", (
            year, key, text["kind"], text["region_scope"], title, text["evidence_class"],
            text["locator"], text["unit"], text["time_scope"], numbers.get("source_year_first"),
            numbers.get("source_year_last"), text["quality_level"], text.get("url"), text["version"], packed(row)))
        words = {key, key.split("/")[-1], title}
        for name in ("alias", "aliases", "alternate_names"):
            words.update(part.strip() for part in text.get(name, "").split("|") if part.strip())
        words.update(text[name] for name in ("material_place", "supports", "domain") if text.get(name))
        db.executemany("INSERT INTO keyword VALUES(?,?,?)", ((year, key, word) for word in sorted(words)))
    for key, row in sorted(rows.items()):
        for target in sorted(set(row["Refs"])):
            resolved = target if target in rows else "source/" + target
            if resolved not in rows:
                raise ValueError(f"Broken reference {key} -> {target}")
            db.execute("INSERT INTO reference VALUES(?,?,?)", (year, key, resolved))
            if row["Text"]["kind"] == "source_alias":
                db.execute("INSERT OR IGNORE INTO keyword VALUES(?,?,?)", (year, resolved, row["Text"]["id"]))
    object_sections = ("Regions", "Routes", "Basins", "Polities", "PrivateHolders", "HistoryTemplates")
    scalars = ("StartYear", "StartMonth", "Seed", "Profile", "Version")
    expected = {*object_sections, *scalars, "Evidence", "NaturePolicy", "Metadata"}
    if set(opening) != expected:
        raise ValueError("Unmapped opening sections: " + str(set(opening).symmetric_difference(expected)))
    sections = {section: opening[section] for section in object_sections}
    sections["NaturePolicy"] = {"world": opening["NaturePolicy"]}
    sections["Metadata"] = {"world": opening["Metadata"]}
    sections["Opening"] = {"world": {field: opening[field] for field in scalars}}
    for section, entities in sections.items():
        for subject, data in sorted(entities.items()):
            for field, value in sorted(data.items()):
                fields = ((field + "." + sub, v) for sub, v in sorted(value.items())) if isinstance(value, dict) else [(field, value)]
                for name, content in fields:
                    evidence_id = scope_for(section, subject)
                    if section == "Regions" and name.startswith(("Numbers.asset/","Text.asset/")):
                        family = name.split("/",2)[1]
                        evidence_id = data["Text"]["asset/"+family+"/basis"]
                        binding = rows[evidence_id]
                        if binding["Text"].get("region") != subject or binding["Text"].get("domain") != "asset/"+family:
                            raise ValueError(f"Building configuration has a mismatched regional binding: {subject} {name}")
                    if section == "Metadata" and name.startswith("Numbers.history_crisis/"):
                        evidence_id = "parameter/" + name[len("Numbers."):]
                    identifier = "/".join(quote(token, safe="") for token in ("opening", section, subject, name))
                    db.execute("INSERT INTO opening_input VALUES(?,?,?,?,?,?,?)", (
                        year, identifier, section, subject, name, packed(content), evidence_id))

def build(args):
    if not 1627 <= args.first <= args.last <= 1644:
        raise ValueError("Opening years must be within 1627–1644.")
    with tempfile.NamedTemporaryFile(dir=args.output.parent, suffix=".sqlite", delete=False) as temp:
        name = temp.name
    try:
        db = sqlite3.connect(name)
        try:
            with db:
                db.executescript(SCHEMA)
                for year in range(args.first, args.last + 1):
                    flags = ["--building-assets"] if args.building_assets else []
                    raw = subprocess.check_output([args.dotnet, str(args.cli), "--start-year", str(year), *flags, "--content-pack"])
                    add_year(db, json.loads(raw))
                if list(db.execute("PRAGMA foreign_key_check")) or db.execute("PRAGMA integrity_check").fetchone()[0] != "ok":
                    raise ValueError("Index integrity failed")
                counts = {table: db.execute("SELECT COUNT(*) FROM " + table).fetchone()[0]
                          for table in ("release", "entry", "reference", "opening_input", "keyword")}
        finally:
            db.close()
        os.replace(name, args.output)
        print(packed(counts))
    finally:
        Path(name).unlink(missing_ok=True)

def query(args):
    if args.grade is not None and args.grade not in EVIDENCE_GRADES:
        raise QueryInputError("invalid_evidence_grade", "Unknown evidence grade: " + repr(args.grade),
                              allowed_grades=list(EVIDENCE_GRADES))
    uri = args.database.resolve().as_uri() + "?mode=ro"
    with closing(sqlite3.connect(uri, uri=True)) as db:
        db.row_factory = sqlite3.Row
        conditions, params = ["e.year=?"], [args.year]
        if args.id:
            conditions.append("e.id=?")
            params.append(args.id)
        if args.region:
            # A link from a locality is reported as a binding. It does not expand the source's own geography.
            conditions.append("""(e.region=? OR EXISTS(SELECT 1 FROM reference r JOIN entry b
                     ON b.year=r.year AND b.id=r.entry_id WHERE r.year=e.year AND r.target=e.id AND b.region=?))""")
            params.extend([args.region, args.region])
        if args.source_year is not None:
            conditions.append("? BETWEEN e.source_from AND e.source_to")
            params.append(args.source_year)
        if args.grade:
            conditions.append("e.grade=?")
            params.append(args.grade)
        if args.term:
            conditions.append("""EXISTS(SELECT 1 FROM keyword k WHERE k.year=e.year AND
                                k.entry_id=e.id AND instr(lower(k.term),lower(?))>0)""")
            params.append(args.term)
        if len(conditions) == 1:
            raise ValueError("Supply an ID, search term, locality, material year or evidence class.")
        if args.collection == "materials":
            conditions.append("e.kind='source' AND e.grade NOT IN ('synthetic','model_parameter','unverified','runtime_derived')")
        elif args.collection == "configuration":
            conditions.append("(e.kind<>'source' OR e.grade IN ('synthetic','model_parameter'))")
        loaded_years = [row[0] for row in db.execute("SELECT year FROM release ORDER BY year")]
        if args.year not in loaded_years:
            # A valid year without an installed opening is still an empty query,
            # but must not be confused with a loaded opening that has no match.
            print(packed({"view": "content_research", "collection": args.collection,
                          "opening_year": args.year, "entries": [],
                          "query_status": "opening_version_not_loaded",
                          "loaded_opening_years": loaded_years}))
            return
        entries = []
        for row in db.execute("SELECT e.* FROM entry e WHERE " + " AND ".join(conditions) + " ORDER BY e.id LIMIT 100", params):
            item = dict(row)
            item["payload"] = json.loads(item["payload"])
            item["sources"] = [x[0] for x in db.execute("SELECT target FROM reference WHERE year=? AND entry_id=? ORDER BY target", (args.year, item["id"]))]
            entries.append(item)
        print(packed({"view": "content_research", "collection": args.collection, "opening_year": args.year,
                      "entries": entries, "query_status": "matched" if entries else "no_match"}))

if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(required=True)
    build_args = commands.add_parser("build")
    build_args.add_argument("--cli", required=True, type=Path)
    build_args.add_argument("--dotnet", default="dotnet")
    build_args.add_argument("--building-assets", action="store_true", help="Index the declared synthetic building scenario and regional units.")
    build_args.add_argument("--first", type=int, default=1627)
    build_args.add_argument("--last", type=int, default=1644)
    build_args.add_argument("--output", type=Path, required=True)
    build_args.set_defaults(run=build)
    query_args = commands.add_parser("query")
    query_args.add_argument("database", type=Path)
    query_args.add_argument("--year", required=True, type=int, help="Versioned opening year.")
    query_args.add_argument("--source-year", type=int, help="Covered material year. Undated materials do not match.")
    query_args.add_argument("--collection", choices=("materials", "configuration", "all"), default="materials")
    for field in ("id", "region", "grade", "term"):
        query_args.add_argument("--" + field)
    query_args.set_defaults(run=query)
    args = parser.parse_args()
    try:
        args.run(args)
    except QueryInputError as error:
        print(packed({"view": "content_research", "collection": args.collection,
                      "opening_year": args.year, "query_status": "invalid_filter",
                      "error": error.code, "message": str(error), **error.details}))
        sys.exit(2)
