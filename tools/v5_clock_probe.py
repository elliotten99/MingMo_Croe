"""Exercise the actual CLI across arbitrary instants, day boundaries and save files."""
import argparse
import json
from pathlib import Path
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parents[1]
CLI = ROOT / "src/MingMo.Cli"


def run(no_build=False):
    if not no_build:
        subprocess.run(["dotnet", "build", "-c", "Release", CLI], check=True, cwd=ROOT)
    exe = ["dotnet", CLI / "bin/Release/net8.0/MingMo.Cli.dll"]
    given = ["--world-baseline", "daily-world-v5", "--start-year", "1627"]

    def invoke(*args, reject=False):
        p = subprocess.run([*exe, *args], cwd=ROOT, text=True, capture_output=True)
        if reject:
            assert p.returncode != 0 and not p.stdout, (p.stdout[:120], p.stderr)
            return
        if p.returncode:
            raise RuntimeError(p.stderr)
        return json.loads(p.stdout)

    with tempfile.TemporaryDirectory() as tmp:
        save = Path(tmp) / "paused.mms"
        cfg = Path(tmp) / "ledger.json"
        terms = {"from": "suzhou", "to": "songjiang", "claim": "debt1", "route": "suzhou>songjiang",
                 "silver": 5, "start_second": 30121, "due_day": 1}
        cfg.write_text(json.dumps({"v5/debt/x": terms}), encoding="utf8")
        args = [*given, "--world-input", cfg]
        initial = invoke(*args, "--at-second", "30120", "--save", save)
        assert initial["now"] == 30120 and initial["closed_day"] == 0
        assert "journey/due/debt1" not in initial["timeline"]
        assert save.read_bytes().startswith(b"MINGMODAY3.")
        paused = invoke("--load", save, "--clock")
        assert paused == initial
        near = invoke("--load", save, "--at", "3", "08:22:00", "--save", save)
        assert near["timeline"]["journey/due/debt1"]["Numbers"]["remaining"] == 1
        assert near["now"] == 30120 + 2 * 86400
        invoke("--load", save, "--at", "3", "08:21:59", "--save", save, reject=True)
        assert invoke("--load", save, "--clock") == near
        finished = invoke("--load", save, "--at-second", str(30121 + 2 * 86400))
        assert finished["timeline"]["journey/due/debt1"]["Text"]["state"] == "delivered"
        day = invoke("--load", save, "--day", "31", "--clock")
        assert day == invoke(*args, "--day", "31", "--clock")
        assert day["totals"]["silver"] == initial["totals"]["silver"]
        cut = invoke(*given, "--day", "30", "--phase", "P1", "--save", save)
        assert cut["save_format"] == "MINGMODAY3" and cut["completed_day"] == 29
        done = invoke("--load", save, "--day", "30", "--phase", "P2", "--save", save)
        assert done["completed_day"] == 30 and done["open_day"] == 0
        invoke(*given, "--at-second", "-1", reject=True)
        invoke(*given, "--at", "3", "24:00:00", reject=True)
        invoke(*given, "--day", "1", "--at-second", "100", reject=True)
        invoke(*given, "--at", "1", "16:10:02", "--actor", "region:suzhou", reject=True)
        invoke("--at-second", "1", reject=True)
        linked = ["--whole", "--start-year", "1627"]
        cfg.write_text('{"v5/opening/carry":{"basis":"synthetic_prior_cycle","yield_bp":8500}}', encoding="utf8")
        world = invoke(*linked, "--world-input", cfg, "--at", "2", "15:01:27", "--save", save)
        assert invoke("--load", save, "--clock") == world
        tail = invoke("--load", save, "--journal", "--day", "3")
        full = invoke(*linked, "--world-input", cfg, "--journal", "--day", "3")
        assert full["journal"][1:] == tail["journal"]
        assert [d["Numbers"]["day"] for d in tail["journal"]] == [2, 3]
        assert all(d["Refs"][-1] == "86400/close" for d in full["journal"])
        assert full["state_sha256"] == tail["state_sha256"]
        assert invoke("--load", save, "--journal")["journal"] == []
        for key in ("v5/vital/typo", "v5/garden/missing", "v5/textile/missing", "v5/trade/invalid_region"):
            cfg.write_text(json.dumps({key: {"enabled": 1}}), encoding="utf8")
            invoke(*linked, "--world-input", cfg, "--clock", reject=True)
        cfg.write_text('{"v5/sowing":{"enabled":1}}', encoding="utf8")
        crop = invoke(*linked, "--world-input", cfg, "--at", "1", "14:15:13", "--save", save)
        booking = crop["timeline"]["sowing/southeast"]["Numbers"]
        assert booking["held"] > 0 and booking["work_today"] > 0 and booking.get("area", 0)==0
        assert invoke("--load", save, "--clock") == crop
        done = invoke("--load", save, "--at", "1", "17:00:00")
        field = done["timeline"]["sowing/southeast"]["Numbers"]
        assert field.get("held", 0)==0 and field["area"]>0 and field["used_today"]>0
        assert done == invoke(*linked, "--world-input", cfg, "--at", "1", "17:00:00")
        geo = invoke(*linked, "--map", "--at", "1", "01:23:45", "--save", save)
        meta=geo["data"]["map"]
        assert meta["Numbers"]["enabled"]==1 and len(meta["Text"]["source_sha256"])==64
        assert invoke("--load", save, "--map")==geo
        original = save.read_bytes()
        overlay = invoke("--load", save, "--admin-transport", "site/suzhou", "--save", Path(tmp) / "observed.mms")
        assert overlay["scope"] == "admin-transport" and overlay["state_sha256"] == geo["state_sha256"]
        assert original == save.read_bytes() == (Path(tmp) / "observed.mms").read_bytes()
        rows = overlay["data"]
        assert rows["transport"]["Numbers"]["as_of"] == geo["now"]
        assert rows["transport"]["Text"]["atlas_sha256"] == meta["Text"]["source_sha256"]
        assert rows["admin/mingshi.dili.40.0240"]["Text"]["atlas_site"] == "site/suzhou"
        assert rows["edge/suzhou>songjiang"]["Refs"] == geo["data"]["edge/suzhou>songjiang"]["Refs"]
        invoke("--load", save, "--admin-transport", "site/suzhou", "--map", reject=True)
        minimal=invoke(*given, "--map")["data"]
        assert minimal["map"]["Numbers"]["enabled"]==1
        assert all(minimal[k]["Numbers"]["service_days"]==r["Numbers"]["service_days"]
                   for k,r in geo["data"].items() if k.startswith("edge/"))
        before=invoke("--load", save, "--place-history", "0")
        assert before["state_sha256"]==geo["state_sha256"] and before["data"]["history"]["Numbers"]["as_of"]==0
        regions = {k[7:] for k in minimal if k.startswith("region/")}
        assert regions and regions == {k[7:] for k in geo["data"] if k.startswith("region/")}
        assert {k for k in before["data"] if k.startswith("term/")} == {
            f"term/{region}/{role}/0" for region in regions for role in ("legal_polity", "controller", "collector")}
        invoke("--load", save, "--place-history", str(geo["now"]+1), "--save", save, reject=True)
        assert invoke("--load", save, "--map")==geo
        cfg.write_text(json.dumps({"v5/garden":{"enabled":1}, "v5/garden/sichuan":{"enabled":0},
            "v5/textile/suzhou":{"qualified":1, "locality":"synthetic_probe"}}), encoding="utf8")
        regional=invoke(*linked, "--world-input", cfg, "--day", "1", "--clock")["timeline"]
        assert "sichuan" in regions and {k[7:] for k in regional if k.startswith("garden/")} == regions - {"sichuan"}
        city=invoke("--load", save, "--site-route", "suzhou", "qingpu")
        place=invoke("--load", save, "--region-route", "suzhou", "songjiang")
        assert city["state_sha256"]==place["state_sha256"]==geo["state_sha256"]
        assert city["data"]["Numbers"]["metres"]>0 and place["data"]["Numbers"]["service_days"]>0
        terrain=invoke("--load", save, "--terrain-e5", "12059538", "3130408")
        assert terrain["data"]["Text"]["cell"]==geo["data"]["site/suzhou"]["Text"]["cell"]
        invoke("--load", save, "--site-route", "unknown", "suzhou", "--save", save, reject=True)
        assert invoke("--load", save, "--map")==geo
        invoke("--load", save, "--map", "--journal", reject=True)
        invoke("--load", save, "--terrain-e5", "1", "2", reject=True)
        cfg.write_text('{"v5/atlas":{"enabled":0}}', encoding="utf8")
        assert invoke(*linked, "--world-input", cfg, "--map")["data"]["map"]["Numbers"]["enabled"]==0
        cfg.write_text('{"v5/sowing":{"enabled":2}}', encoding="utf8")
        invoke(*linked, "--world-input", cfg, "--clock", reject=True)
        timeline = world["timeline"]
        assert {k for k in timeline if k.startswith("asset/")} == {
            f"asset/{region}/{family}" for region in regions
            for family in ("housing", "public_service", "granary", "waterworks")}
        assert {k for k in timeline if k.startswith("society/")} == {"society/"+r for r in regions}
        assert timeline["season"]["Numbers"]["year"] == 1627
        assert timeline["provision/suzhou"]["Numbers"]["harvest_cut"] == 150
        assert {k for k in timeline if k.startswith("opening_balance/")} == {"opening_balance/"+r for r in regions}
        for region in regions:
            ledger = timeline["opening_balance/"+region]["Numbers"]
            assert ledger["yield_bp"] == 8500 and ledger["periods"] == 12
            assert ledger["start"] + ledger["harvest"] - ledger["used"] == ledger["end"] == ledger["balance/12"]
        invoke(*linked, "--world-baseline", "monthly-legacy", "--clock", reject=True)
        invoke("--load", save, "--whole", "--clock", reject=True)
        cfg.write_text('{"v5/debt/x":{"silver":2,"silver":1}}', encoding="utf8")
        invoke(*args, "--clock", reject=True)
    print("PASS native CLI clock, pause, atomic recovery, physical handover, conflicts and month-end")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--no-build", action="store_true")
    run(parser.parse_args().no_build)
