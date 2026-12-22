# SPDX-License-Identifier: GPL-3.0-or-later
"""Put the web page together in a folder that any static host can serve.

The site is web/, a sample robot, cad2mosim's own wheel, pycollada's, and what cad2ascope's site already has: its
wheels and its copy of Pyodide. cad2ascope's site is built by its own script, from the tag pinned in pyproject.toml.

Usage: uv run python scripts/build-web.py [--out _site] [--fs-wheel <fast_simplification...wasm32.whl>]

Without --fs-wheel, cad2ascope's script compiles that wheel, which takes a few minutes and needs a C++ toolchain.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import re
import shutil
import subprocess
import sys
import tempfile
import tomllib
import urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
LICENSES = """\
This site contains:

cad2mosim: GPL-3.0-or-later. Source: https://github.com/FRC1076/cad2mosim. The full text follows.
cad2ascope: BSD 3-Clause, Copyright (c) 2026, The Pioneer Robotics Developers. https://github.com/FRC1076/cad2ascope
Pyodide: Mozilla Public License 2.0, https://github.com/pyodide/pyodide/blob/main/LICENSE
pycollada: BSD 3-Clause. trimesh and fast-simplification: MIT License
numpy, scipy, PyYAML, jsonschema, Jinja2 and the other Python packages: their licenses are inside their wheels

"""


def run(*args: str | Path, cwd: Path = ROOT) -> str:
    return subprocess.run([str(a) for a in args], cwd=cwd, check=True, stdout=subprocess.PIPE, text=True).stdout.strip()


def fetch(url: str, sha256: str) -> bytes:
    with urllib.request.urlopen(url, timeout=120) as r:
        data = r.read()
    if hashlib.sha256(data).hexdigest() != sha256:
        raise SystemExit(f"{url} does not match its hash. Not using it.")
    return data


def cad2ascope_site(work: Path, fs_wheel: Path | None) -> Path:
    project = tomllib.loads((ROOT / "pyproject.toml").read_text(encoding="utf-8"))
    (pin,) = [d for d in project["dependency-groups"]["dev"] if d.startswith("cad2ascope")]
    url, tag = re.fullmatch(r"cad2ascope @ git\+(https://.+)@(v[\d.]+)", pin).groups()
    source, site = work / "cad2ascope", work / "ascope-site"
    run("git", "clone", "--quiet", "--depth", "1", "--branch", tag, url, source)
    if fs_wheel is None:
        fs_wheel = Path(run("bash", "scripts/build-pyodide-wheel.sh", work / "fs", cwd=source).splitlines()[-1])
    run("uv", "run", "--locked", "python", "scripts/build-web.py", "--fs-wheel", fs_wheel, "--out", site, cwd=source)
    return site


def add_pyodide_package(site: Path, name: str) -> None:
    """Add a package, and what it needs, to the site's copy of Pyodide."""
    lock = json.loads((site / "pyodide" / "pyodide-lock.json").read_text(encoding="utf-8"))
    base = json.loads((site / "ascope-info.json").read_text(encoding="utf-8"))["pyodide_cdn"]
    info = lock["packages"][name]
    dest = site / "pyodide" / info["file_name"]
    if not dest.exists():
        dest.write_bytes(fetch(base + info["file_name"], info["sha256"]))
    for need in info["depends"]:
        add_pyodide_package(site, need)


def locked_wheel(name: str) -> tuple[str, str]:
    """The URL and sha256 of the pure-Python wheel uv.lock pins."""
    lock = tomllib.loads((ROOT / "uv.lock").read_text(encoding="utf-8"))
    (package,) = [p for p in lock["package"] if p["name"] == name]
    (wheel,) = [w for w in package["wheels"] if w["url"].endswith("-none-any.whl")]
    return wheel["url"], wheel["hash"].removeprefix("sha256:")


def main() -> None:
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("--out", type=Path, default=ROOT / "_site")
    ap.add_argument("--fs-wheel", type=Path, help="a fast-simplification wheel already compiled for this Pyodide")
    args = ap.parse_args()
    out, fs_wheel = args.out.resolve(), args.fs_wheel and args.fs_wheel.resolve()
    if out.exists() and not (out / "site-info.json").is_file():
        raise SystemExit(f"{out} exists and is not a site this script made. Choose another --out.")

    with tempfile.TemporaryDirectory() as tmp:
        ascope = cad2ascope_site(Path(tmp), fs_wheel)
        shutil.rmtree(out, ignore_errors=True)
        shutil.copytree(ROOT / "web", out)
        for name in ("wheels", "pyodide"):
            shutil.copytree(ascope / name, out / name)
        shutil.copy(ascope / "site-info.json", out / "ascope-info.json")
    info = json.loads((out / "ascope-info.json").read_text(encoding="utf-8"))
    add_pyodide_package(out, "python-dateutil")  # pycollada needs it
    (out / "ascope-info.json").unlink()

    url, sha256 = locked_wheel("pycollada")
    collada = "wheels/" + url.rsplit("/", 1)[1]
    (out / collada).write_bytes(fetch(url, sha256))
    run("uv", "build", "--quiet", "--wheel", "--out-dir", out / "wheels")
    (wheel,) = (out / "wheels").glob("cad2mosim-*.whl")
    (out / "wheels" / ".gitignore").unlink(missing_ok=True)  # uv build adds one
    run(sys.executable, "tests/sample_robot.py", out / "sample.zip")
    (out / "licenses.txt").write_text(LICENSES + (ROOT / "LICENSE").read_text(encoding="utf-8"), encoding="utf-8")
    site_info = {
        "cad2mosim": wheel.name.split("-")[1],
        "commit": run("git", "rev-parse", "--short", "HEAD"),
        "cad2ascope": info["cad2ascope"],
        "pyodide_packages": [*info["pyodide_packages"], "python-dateutil"],
        "wheels": info["wheels"] | {"pycollada": collada, "cad2mosim": f"wheels/{wheel.name}"},
    }
    (out / "site-info.json").write_text(json.dumps(site_info, indent=2) + "\n", encoding="utf-8", newline="\n")
    size = sum(f.stat().st_size for f in out.rglob("*") if f.is_file())
    print(f"Wrote {out} ({size / 1e6:.0f} MB)")


if __name__ == "__main__":
    main()
