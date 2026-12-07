"""Read-only development reports for the same World used by the command line."""
from collections import Counter
from .regional_demo import digest


def summarize(world):
    data = world.regional_state
    macro = world.macro_state
    offices = macro["polities"]["jurisdictions"]
    cabinets = macro["polities"]["cabinets"]
    return dict(
        edition=3, day=world.day, month=macro["month"], year=macro["year"],
        month_of_year=macro["month_of_year"], synthetic_parameters=True,
        historical_pressure=data["shock"], world_sha256=digest(world),
        regions={rid:dict(people=a["people"], grain_on_hand=a["grain"], spendable_silver=a["silver"],
                          production=a["produced"], consumption=a["consumed"], shortfall=a["shortfall"],
                          legal_polity=offices[rid]["legal_polity"], collector=offices[rid]["collector"],
                          controller=offices[rid]["controller"]) for rid,a in sorted(data["accounts"].items())},
        polities={pid:dict(silver=a["silver"], active=cabinets[pid]["active"], last_choice=cabinets[pid]["last_choice"])
                  for pid,a in sorted(data["treasuries"].items())},
        completed_transfers=dict(Counter(t["kind"] for t in data["transfers"].values() if t["accepted"] is not None)),
        in_transit=sum(t["accepted"] is None for t in data["transfers"].values()),
        actual_outcomes=dict(Counter(f["topic"] for record in macro["monthly"].values()
                                     for f in record["facts"]["polities"])),
    )


def source_records(pack, prefix):
    """Each record binds data scope, units/source class and as-of date."""
    records = []
    year = pack["start_year"]
    for group, data in (("region",pack["regions"]), ("polity",pack["polities"]), ("basin",pack["basins"]),
                        ("route",{r["id"]:r for r in pack["routes"]}), ("nature",{"parameters":pack["nature_policy"]})):
        for key,row in data.items():
            for field,value in row.items():
                path = "/".join((group,key,field))
                if path.startswith(prefix):
                    records.append(dict(path=path, value=value, classification="synthetic", scope=key,
                                        source="aggregate opening v1", start_year=year))
    for field in ("unknown_historical_population","unknown_historical_cash"):
        path = "historical/"+field
        if path.startswith(prefix):
            records.append(dict(path=path,value=None,classification="unverified",scope="all regions",start_year=year))
    return {"records":records, "interpretation":"Scenario parameters. Historical scope and bibliography are in --provenance."}
