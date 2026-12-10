"""Prepare the Unity project and optionally compare a real Player against the CLI."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

PROJECT = Path(__file__).resolve().parent
REPO = PROJECT.parent
CORE = REPO / "src" / "MingMo.Core"
CLI = REPO / "src" / "MingMo.Cli" / "MingMo.Cli.csproj"
EDITOR_VERSION = "6000.0.85f2"
OFFLINE_RESTORE = f"-p:RestoreSources={PROJECT / 'Packages'}"


def run(*args, capture=False, timeout=300):
    return subprocess.run(
        [os.fspath(arg) for arg in args],
        cwd=REPO, check=True, capture_output=capture, text=True, encoding="utf-8",
        timeout=timeout,
    ).stdout


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def prepare(dotnet):
    fingerprint = run(sys.executable, REPO / "tools/core_identity.py", capture=True).strip()
    generated = PROJECT / "Assets" / "GeneratedCore"
    temp = PROJECT / "Temp"
    temp.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="mingmo-core-", dir=temp) as staging:
        run(dotnet, "build", CORE / "MingMo.Core.csproj", "-c", "Release",
            "-o", staging, "-p:NuGetAudit=false", OFFLINE_RESTORE)
        generated.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(Path(staging) / "MingMo.Core.dll", generated / "MingMo.Core.dll")
        shutil.copyfile(CORE / "link.xml", generated / "link.xml")
    return fingerprint, generated / "MingMo.Core.dll"


def checkout_identity(*paths):
    changes = run("git", "status", "--porcelain=v1", "--untracked-files=all",
                  "--", *paths, capture=True)
    if changes:
        raise ValueError("Verification inputs must match the checked-out commit:\n" + changes)
    return {
        "head": run("git", "rev-parse", "HEAD", capture=True).strip(),
        "tree": run("git", "rev-parse", "HEAD^{tree}", capture=True).strip(),
    }


def read_receipt(path):
    return dict(line.split("=", 1) for line in path.read_text(encoding="utf-8").splitlines())


def verify(dotnet, editor, output, backend, fingerprint, dll, identity):
    if identity != checkout_identity("unity", "src", "tools/core_identity.py"):
        raise ValueError("Checked-out revision changed during core preparation")
    output.mkdir(parents=True, exist_ok=False)
    windows = sys.platform == "win32"
    target = "Win64" if windows else "Linux64"
    player = output / ("MingMoSmoke.exe" if windows else "MingMoSmoke.x86_64")
    run(editor, "-batchmode", "-nographics", "-quit", "-projectPath", PROJECT,
        "-buildTarget", target, "-executeMethod", "MingMo.UnityHost.WorldSmokeEditor.Build",
        "-mingmoBuild", player, "-mingmoBackend", backend, "-logFile", output / "editor.log",
        timeout=1800)
    if not player.is_file():
        raise FileNotFoundError(f"Editor exited without building {player}")
    editor_receipt = read_receipt(output / "editor-receipt.txt")
    expected_editor = {
        "unity": EDITOR_VERSION, "backend": "Mono2x" if backend == "Mono" else "IL2CPP",
        "api_compatibility": "NET_Standard",
        "target": "StandaloneWindows64" if windows else "StandaloneLinux64",
    }
    if editor_receipt != expected_editor:
        raise ValueError("Editor did not attest the requested version, backend, target and API profile")

    run(dotnet, "build", CLI, "-c", "Release", "-p:NuGetAudit=false", OFFLINE_RESTORE)
    cli = CLI.parent / "bin/Release/net8.0/MingMo.Cli.dll"
    cli_core = cli.parent / dll.name
    if digest(cli_core) != digest(dll):
        raise ValueError("Unity input and CLI resolved different core DLLs")

    cli_359 = output / "cli359.mms"
    cli_720 = output / "cli720.mms"
    resumed = output / "resumed720.mms"
    result_dir = output / "player"
    run(dotnet, cli, "--seed", "7", "--day", "359", "--save", cli_359, capture=True)
    direct = json.loads(run(dotnet, cli, "--seed", "7", "--day", "720", "--save", cli_720, capture=True))
    run(player, "-batchmode", "-nographics", "-logFile", output / "player.log",
        "-mingmoSmoke", result_dir, "-mingmoLoad", cli_359, timeout=900)
    other = json.loads(run(dotnet, cli, "--load", result_dir / "day359.mms",
                           "--day", "720", "--save", resumed, capture=True))

    keys = read_receipt(result_dir / "receipt.txt")
    expected = {
        "unity": EDITOR_VERSION, "backend": backend, "rules": fingerprint,
        "seed": "7", "checkpoint_day": "359", "final_day": "720", "state_sha256": direct["state_sha256"],
    }
    if keys != expected or other["state_sha256"] != direct["state_sha256"]:
        raise ValueError("Editor/Player identity or final world hash differs")
    if cli_359.read_bytes() != (result_dir / "day359.mms").read_bytes():
        raise ValueError("CLI and Player checkpoints differ")
    if not cli_720.read_bytes() == (result_dir / "day720.mms").read_bytes() == resumed.read_bytes():
        raise ValueError("CLI direct, CLI-to-Player and Player-to-CLI final saves differ")
    # The Editor can normalize settings and package lock files during import.
    if identity != checkout_identity("src", "tools/core_identity.py",
                                     "unity/Assets", "unity/Packages/manifest.json", "unity/world_smoke.py"):
        raise ValueError("Checked-out revision changed during verification")
    return {
        **expected,
        **identity,
        "editor_settings": editor_receipt,
        "host": sys.platform,
        "core_input_dll_sha256": digest(dll),
        "day359_save_sha256": digest(cli_359),
        "day720_save_sha256": digest(cli_720),
        "editor_exit": 0,
        "player_exit": 0,
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet", help=".NET 8 SDK command or path")
    parser.add_argument("--editor", type=Path, help=f"path to Unity {EDITOR_VERSION}")
    parser.add_argument("--backend", choices=("Mono", "IL2CPP"), default="Mono")
    parser.add_argument("--output", type=Path, help="fresh directory for the Player and run output")
    args = parser.parse_args()
    if (args.editor is None) != (args.output is None):
        parser.error("--editor and --output must be supplied together")
    if args.editor and sys.platform not in ("win32", "linux"):
        parser.error("Player verification supports Windows and Linux")
    if args.editor and not args.editor.is_file():
        parser.error("--editor must refer to a Unity executable")

    identity = checkout_identity("unity", "src", "tools/core_identity.py") if args.editor else None
    fingerprint, dll = prepare(args.dotnet)
    if args.editor:
        output = args.output.resolve()
        receipt = verify(args.dotnet, args.editor.resolve(), output, args.backend, fingerprint, dll, identity)
        (output / "verification.json").write_text(json.dumps(receipt, indent=2) + "\n", encoding="utf-8")
    else:
        receipt = {"rules": fingerprint, "core_input_dll_sha256": digest(dll), "prepared": True}
    print(json.dumps(receipt, indent=2))


if __name__ == "__main__":
    main()
