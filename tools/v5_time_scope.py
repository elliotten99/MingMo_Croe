"""Time audit of daily-world-v5 at 9d9a3da, independent of the default profile.

Each R joins V5Coverage. basis = chapter:physical line in whole-v5 markdown (| joins references),
source = Core file#method (nearest boundary for a gap). start through review
are obligations. clock and observed describe only the pinned implementation.
day = daily slice, mixed = daily precursor and coarser result, jump = physical
change gated by a batch, gap = missing mechanism, cadence = legitimate review
or reporting frequency. No classification grants acceptance.

Default checks local declarations. --frozen checks the actual pinned sources.
--book DIR verifies the external design anchors. --probe separately builds the
pinned Core in a disposable directory and reports observed changes, not proofs
of cause. Use --probe --current to repeat measurements on the working tree.
"""
import argparse
import csv
import hashlib
import json
import re
import subprocess
import tempfile
from collections import Counter
from functools import lru_cache
from pathlib import Path

if __package__:
    from . import v5_coverage as coverage
else:
    import v5_coverage as coverage

BASE = "9d9a3da9b9c71419db082635ed9ffab4ada13178"
TREE = "2102e84df925d780476173ff0dc7b0212f1352d5"
ROWS = coverage.ROOT / "docs/V5TimeScope.csv"
CORE = "src/MingMo.Core"
FIELDS = "id process basis source start progress read_limit invalid_if review clock observed counterexample repair"
CLOCKS = {"day", "mixed", "jump", "gap", "cadence"}
# Required process keys per responsibility, in chapter order. A row count alone
# would let a duplicate hide a missing process.
REQUIRED = (
    "place build access space contact",
    "season rain cold shock flood warning",
    "basin flow soil right silt fertility canal inspect",
    "birth death age form kin identity estate title",
    "ration reserve wallet restock durable domestic",
    "health illness prevent carer treat aid",
    "lease choice sow grow harvest fiber stock forest fish",
    "chain extract tools procure site wear invent",
    "literacy clerk spread master repeat",
    "offer work canal exam seat",
    "relation union willing substitute public",
    "need search quote award price other",
    "currency loan repay opening firm cross",
    "room pool back cloth post special",
    "hours seal court enforce inspect permit",
    "assess collect remit budget aid work rebuild",
    "supply arrive duty renew return",
    "agenda order control succession foreign relay",
    "choice leave trip receive record long",
    "know memory history resume review preview",
)
BOOKS = ("01",)*4 + ("02",)*3 + ("03",)*3 + ("04",)*5 + ("05",)*3 + ("06",)*6 + ("07",)*5


BOOK_HASH = {
    "01": "f8466def716418a11623f9d68723b6a9c1727182efb09339802e629345401893",
    "02": "14021805a8910f0de892ed4f52f8c701df18112d010032e28113cd52dd3e62d4",
    "03": "f8de50d8ec6ea532a435a71dec0c34b6b8ecd2267de7fcd9f77ce92df75b7dc7",
    "04": "c5db98e9c02a3a292b40e3c869401ed1a147cce261af665f96225d98e8fe28ac",
    "05": "13403bd5a736c0f161a18b908b1a165e97b7fda0e57498dc3650d3fb47c3021e",
    "06": "bfd53f253853c6de40f84f7bad88732bbffd2d60997fb427a293b5e5458ccea7",
    "07": "7a80bc2943e60d42c3ddeeb581fe0ed34bf0866b182a5066d53e8d7d5c54b0bc",
}


def frozen(name):
    return coverage.git("show", f"{BASE}:{name}")


def book_lines(path, chapter):
    part = BOOKS[chapter-1]
    matches = list(path.glob(f"{part}-*.md"))
    if len(matches) != 1:
        raise ValueError(f"expected one {part}-*.md in {path}")
    data = matches[0].read_bytes()
    if hashlib.sha256(data).hexdigest() != BOOK_HASH[part]:
        raise ValueError(f"design source changed: {matches[0]}")
    lines = data.decode("utf-8-sig").splitlines()
    inside = False
    selected = {}
    for line, value in enumerate(lines, 1):
        if value.startswith("## "):
            inside = value.startswith(f"## {chapter:02}　")
        elif inside and value.strip() and not value.startswith("#"):
            selected[line] = value
    return selected


# Keep the process inventory and observed results pinned. Resolve moved
# declarations only when validating current sources, including a Git-free export.
MOVED = {("R03.flow", "Continuity/Water/WaterClock.cs#ValidateTrip"):
         "Continuity/Water/RiverReaches.cs#Pending",
         ("R06.health", "Continuity/Households/HouseholdClock.cs#Health"):
         "Continuity/Nutrition/NutritionCohorts.cs#Issue"}


def declaration(row, current):
    ref = row["source"]
    return MOVED.get((row["id"], ref), ref) if current else ref


def inventory(path=ROWS, read=coverage.local, book=None):
    current = read is coverage.local
    read = lru_cache(maxsize=None)(read)
    parents = coverage.inventory(read=read)["rows"]
    keys = [row["id"] + "." + key for row, group in zip(parents, REQUIRED, strict=True)
            for key in group.split()]
    rows = coverage.table(path, FIELDS, keys)
    chapters = lru_cache(maxsize=None)(book_lines)
    seen = set()
    for row in rows:
        key = row["id"]
        if row["clock"] not in CLOCKS or row["process"] in seen:
            raise ValueError(f"{key}: invalid clock or duplicate process")
        seen.add(row["process"])
        ref = declaration(row, current)
        if not re.fullmatch(r"(?:[A-Za-z]\w*/)*[A-Za-z][\w.]*\.cs#\w+", ref):
            raise ValueError(f"{key}: invalid Core path")
        folder, _, method = ref.rpartition("/")
        coverage.anchor(read, CORE + ("/" + folder if folder else ""), method)
        for index, location in enumerate(row["basis"].split("|")):
            match = re.fullmatch(r"(\d{2}):([1-9]\d*)", location)
            if not match or not 1 <= int(match[1]) <= len(BOOKS):
                raise ValueError(f"{key}: invalid design location")
            chapter = int(match[1])
            if index == 0 and chapter != int(key[1:3]) + 4:
                raise ValueError(f"{key}: wrong primary chapter")
            if book and int(match[2]) not in chapters(book, chapter):
                raise ValueError(f"{key}: missing design line {location}")
    return rows


PROBE = """
using MingMo.Core;
using System.Text.Json;
var options = new WorldOptions();
var world = Game.OpenNew(options, "daily-world-v5");
var map = Geography.Create(Game.PrepareNewOptions(options, "daily-world-v5"));
var before = new Dictionary<string,long>();
var changes = new SortedDictionary<string,List<int>>();
var departures = new Dictionary<string,int>();
var completed = new SortedDictionary<string,int>();
var journeys = new Dictionary<string, object>();
for (int day = 0; day <= 121; day++)
{
    world.AdvanceTo(day);
    var s = world.State;
    var a = map.Regions.Keys.Select(id => s.Accounts[id]).ToArray();
    var frame = s.Domains["day_frame"].Rows;
    if (s.Day != day || frame["clock"].N("day") != day || map.Regions.Count != 19)
        throw new Exception("unexpected read cut");
    void Sample(string key, long value)
    {
        if (day == 0) changes[key] = new List<int>();
        else if (value != before[key]) changes[key].Add(day);
        before[key] = value;
    }
    Sample("house_work_days", map.Regions.Keys.Sum(id => frame["local/"+id].N("house_work_days")));
    Sample("soil_water", map.Regions.Keys.Sum(id => s.Domains["environment"].Rows["region/"+id].N("soil_water")));
    Sample("consumed", a.Sum(x => x.Consumed));
    Sample("births", a.Sum(x => x.Births));
    Sample("deaths", a.Sum(x => x.Deaths));
    Sample("migration_out", a.Sum(x => x.MigrationOut));
    Sample("migration_in", a.Sum(x => x.MigrationIn));
    Sample("medicine", a.Sum(x => x.MedicineConsumed));
    Sample("qualified", a.Sum(x => x.QualifiedWorkers));
    Sample("farm_output", a.Sum(x => x.Produced));
    Sample("cloth_output", a.Sum(x => x.ClothProduced));
    Sample("industry_food", a.Sum(x => x.IndustryFoodProduced));
    Sample("tax_sent", a.Sum(x => x.TaxRemitted));
    Sample("service_workers", a.Sum(x => x.ServiceWorkers));
    Sample("asset_projects", s.AssetProjects.Count);
    Sample("local_reviews", frame["clock"].N("local_reviews"));
    Sample("general_reviews", frame["clock"].N("general_reviews"));
    foreach (var pool in s.FlowPools.Values.Where(p => p.Route.Count > 0))
    {
        if (pool.Status == "in_transit") departures.TryAdd(pool.Id, day);
        if (pool.Status != "settled" || !departures.Remove(pool.Id, out var sent)) continue;
        completed[pool.Kind] = completed.GetValueOrDefault(pool.Kind) + 1;
        int distance = pool.Route.Sum(id => map.Routes[id].TravelDays);
        if (!journeys.ContainsKey(pool.Kind) && day > sent + distance)
            journeys[pool.Kind] = new {pool.Id, firstSeenInTransit=sent, travelDays=distance, firstSeenSettled=day};
    }
    if (day == 29)
    {
        var token = world.CommitDayPhase(30, "P1", world.DayPhaseToken());
        if (world.State.Day != 29) throw new Exception("P1 exposed unsettled day");
        world = Game.Restore(world.Save());
        world.CommitDayPhase(30, "P2", token.ResultToken);
    }
}
var direct = Game.OpenNew(options, "daily-world-v5");
direct.AdvanceTo(121);
if (direct.StateHash() != world.StateHash()) throw new Exception("different split result");
Console.WriteLine(JsonSerializer.Serialize(new {changedDays=changes, completed, firstBeyondTravelDays=journeys, restoredAt="30/P1", comparedAt=121}));
"""


def probe(current):
    with tempfile.TemporaryDirectory() as tmp:
        root = Path(tmp)
        # Use only the selected snapshot, never stale bin/obj in another lane.
        if current:
            if __package__:
                from .core_source_inventory import rule_roots, core_source_files
            else:
                from core_source_inventory import rule_roots, core_source_files
            paths = []
            for _, folder in rule_roots(coverage.ROOT / CORE):
                paths.extend(p.relative_to(coverage.ROOT).as_posix() for _, p in core_source_files(folder))
                paths.append((folder / (folder.name + ".csproj")).relative_to(coverage.ROOT).as_posix())
        else:
            paths = coverage.git("ls-tree", "-r", "--name-only", BASE, CORE).decode().splitlines()
        for name in ["NuGet.Config", *paths]:
            target = root / name
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes((coverage.local if current else frozen)(name))
        app = root / "probe"
        app.mkdir()
        (app / "Program.cs").write_text(PROBE, encoding="utf-8")
        (app / "Probe.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net8.0</TargetFramework><OutputType>Exe</OutputType>
    <ImplicitUsings>enable</ImplicitUsings></PropertyGroup>
  <ItemGroup><ProjectReference Include="../{CORE}/MingMo.Core.csproj" /></ItemGroup>
</Project>""", encoding="utf-8")
        subprocess.run(["dotnet", "run", "--configuration", "Release"], cwd=app, check=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--book", type=Path)
    parser.add_argument("--probe", action="store_true")
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--current", action="store_true", help="probe working sources instead of pinned")
    mode.add_argument("--frozen", action="store_true")
    args = parser.parse_args()
    try:
        pinned = args.frozen or (args.probe and not args.current)
        if pinned:
            if coverage.git("rev-parse", BASE + "^{tree}").decode().strip() != TREE:
                raise ValueError("unexpected snapshot")
        rows = inventory(read=frozen if pinned else coverage.local, book=args.book)
        print(f"Audit at {BASE}, {len(rows)} processes. Declarations in "
              f"{BASE if pinned else 'working tree'}. Book {'checked' if args.book else 'not supplied'}. "
              f"{json.dumps(Counter(row['clock'] for row in rows))}. No acceptance inferred.", flush=True)
        if not pinned:
            for row in rows:
                if (updated := declaration(row, True)) != row["source"]:
                    print(f"{row['id']} {row['source']} -> {updated} (declaration only)")
        if args.probe:
            print(f"Probe {'working tree' if args.current else BASE}. Empty lists mean no observed net change.", flush=True)
            probe(args.current)
    except (ValueError, OSError, csv.Error, subprocess.CalledProcessError) as error:
        parser.error(str(error))


if __name__ == "__main__":
    main()
