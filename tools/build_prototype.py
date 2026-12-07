"""Build the offline OMG web-preview ZIP from a verified local Pyodide release."""
import argparse
import base64
import hashlib
import io
from pathlib import Path
import tarfile
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo


ROOT = Path(__file__).resolve().parents[1]
SRI = "RUSVJlhQdfWfgO9hVHCiXoG+nVZQRS5D9FzgpLJ/VcgGBLSAKoPL8kTiOikxbHQm1kRISeWUBdulEgO26qpSRA=="
RUNTIME_FILES = ("pyodide.js", "pyodide.asm.js", "pyodide.asm.wasm", "pyodide-lock.json", "python_stdlib.zip")


def archive(files):
    result = io.BytesIO()
    with ZipFile(result, "w") as out:
        for name, content in sorted(files.items()):
            info = ZipInfo(name, date_time=(2026, 1, 1, 0, 0, 0))
            info.compress_type = ZIP_DEFLATED
            out.writestr(info, content)
    return result.getvalue()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("runtime", type=Path, help="pyodide-0.27.7.tgz")
    parser.add_argument("output", type=Path, help="output ZIP")
    args = parser.parse_args()
    package = args.runtime.read_bytes()
    if base64.b64encode(hashlib.sha512(package).digest()).decode() != SRI:
        raise SystemExit("Pyodide package checksum differs from release 0.27.7")
    modules = {p.relative_to(ROOT).as_posix(): p.read_bytes()
               for p in (ROOT / "mingmo_core").glob("*.py")}
    for p in ("prototype/session.py", "prototype/controller.py"):
        modules[p] = (ROOT / p).read_bytes()
    with tarfile.open(fileobj=io.BytesIO(package)) as tp:
        files = {"runtime/" + name: tp.extractfile("package/" + name).read()
                 for name in RUNTIME_FILES}
    files.update(modules)
    files["workshop.zip"] = archive(modules)
    html = (ROOT / "prototype/index.html").read_text()
    scripts = '<script src="./runtime/pyodide.js"></script><script src="./offline.js"></script>'
    if html.count("</head>") != 1:
        raise SystemExit("cannot locate HTML head")
    files["index.html"] = html.replace("</head>", scripts + "</head>").encode()
    files["prototype/index.html"] = html.encode()
    for src, dest in (("prototype/offline.js", "offline.js"), ("prototype/server.py", "prototype/server.py"),
                      ("prototype/start-workshop.cmd", "start-workshop.cmd"),
                      ("docs/prototype/PLAY.md", "先读-试玩交接.md")):
        files[dest] = (ROOT / src).read_bytes()
    for license_file in (ROOT / "docs/prototype").glob("*LICENSE.txt"):
        files["licenses/" + license_file.name] = license_file.read_bytes()
    buf = archive(files)
    args.output.write_bytes(buf)
    print(f"{args.output.name}  {len(buf)} bytes  sha256={hashlib.sha256(buf).hexdigest()}")


if __name__ == "__main__":
    main()
