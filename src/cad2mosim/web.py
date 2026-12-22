# SPDX-License-Identifier: GPL-3.0-or-later
"""What the web page's worker calls under Pyodide (web/python.js): one Onshape export in, one zip for MoSim Builder out.

cad2ascope, from its pinned release, reads the export and builds the robot model. cad2mosim turns that into MoSim parts.
Calls take and return JSON text and bytes, so JavaScript never touches Python objects. Everything runs in Pyodide's
in-memory file system, so nothing leaves the student's computer. It also runs in desktop Python, which is how most of
the tests check it.
"""

from __future__ import annotations

import json
import shutil
import traceback
import zipfile
from dataclasses import asdict
from pathlib import Path

from cad2ascope import __version__ as ascope_version
from cad2ascope.check import run_check
from cad2ascope.errors import CadError

from cad2mosim import __version__
from cad2mosim.convert import ConvertError, Mechanism, convert, safe_name

BUILDER = "Cad2MosimRobotBuilder.cs"
ZIP_TIME = (1980, 1, 1, 0, 0, 0)  # fixed, so the same export always zips to the same bytes
TOO_BIG = (
    "The browser ran out of memory. Export again with Coarse chosen in Onshape's export window, close other tabs and "
    "try again."
)

README = """\
{name}: a robot for MoSim Builder, made by cad2mosim {version} (with cad2ascope {ascope})

WHAT'S HERE
  {name}/            the robot: its 3D parts (.dae) and placement.json, which says where they go
  unity/             the script that builds the robot inside Unity, and its license (GPL-3.0)
  previews/          pictures of the robot
  report.md          the full report on the export
  advantagescope.yaml  the settings used; choose it on the web page to build the same robot again

WHAT MOVES IN MOSIM
{mechanisms}

ONE TIME ONLY: ADD THE SCRIPT TO MOSIM BUILDER
  1. In your MoSimBuilder folder, open Assets. Make a folder named cad2mosim, and inside it a folder named Editor.
  2. Copy unity/{builder} into Assets/cad2mosim/Editor. If one is already there, replace it.
     Copy just that one file. Don't replace the whole cad2mosim folder: your other robots' colors are in it.

EVERY ROBOT
  1. Unzip this file. Unity can't read a robot that is still inside a zip.
  2. Open MoSimBuilder in Unity 2023.2.22f1. Don't use a newer Unity: it would change the whole project.
  3. If Unity is in Play mode, stop it. Then choose cad2mosim > Build Robot From Folder... in the menu bar.
  4. Pick the folder {name} (the one with placement.json in it). The first build can take a few minutes.
  5. Open the scene Assets/Scenes/{scene}. In the GameManager, choose {name}, then press Play.

DRIVE IT
  W A S D drives, and J and L turn. Every elevator goes to the same three heights:
  key 1 is down, key 2 is halfway, key 3 is all the way up. (On a controller: B, X and Y.)

The robot files hold your team's CAD. Don't post them or push them to a public repo.
"""
SCENE = "FieldScene"


def mechanism_lines(mechanisms: list[Mechanism]) -> list[str]:
    """What moves and what doesn't, one line per elevator and one per reason, for the page, the readme and the report."""
    lines = [f"{m.joint} moves: an elevator with {m.travel_m:.2f} m of travel." for m in mechanisms if m.moves]
    fixed: dict[str, list[str]] = {}
    for m in mechanisms:
        if not m.moves:
            fixed.setdefault(m.reason, []).append(m.joint + (f" (rides on {m.rides_on})" if m.rides_on else ""))
    for reason, joints in fixed.items():
        lines.append(f"{', '.join(joints)}: in the model, but held in the exported pose. {reason}")
    if not mechanisms:
        lines.append(
            "Nothing moves. To make an elevator move, name its slider mate j_elevator in Onshape, then export again."
        )
    return lines


def for_mosim(warning: str) -> bool:
    """False for cad2ascope warnings that are only about robot code and AdvantageScope's cameras."""
    return not (warning.startswith("Camera ") or "assets/photonvision" in warning)


def data_file(name: str, source: str) -> bytes:
    """A file the wheel carries in data/, or its original in this repo when running from a checkout."""
    packed = Path(__file__).parent / "data" / name
    return (packed if packed.is_file() else Path(__file__).resolve().parents[2] / source).read_bytes()


def run(zip_path: Path, work: Path, config_text: str = "", robot_name: str = "", progress=None) -> dict:
    """Build the MoSim zip for one export, in ``work``. Raises CadError or ConvertError for what a student must fix."""
    stage = progress or (lambda _text: None)
    shutil.rmtree(work, ignore_errors=True)
    model = work / "model"
    robot_name = robot_name.strip()
    if robot_name and not safe_name(robot_name):
        raise ConvertError("The robot's name needs at least one letter or number, for example Robot2027.")
    result = run_check(
        zip_path, model, "text" if config_text else "starter", config_text, robot_name=robot_name, progress=stage
    )
    name = safe_name(robot_name or result.robot_name) or "Robot"
    stage("Making the MoSim parts")
    mechanisms = convert(result.robot_folder, work / "parts" / name)
    manifest = json.loads((result.robot_folder / "manifest.json").read_text(encoding="utf-8"))
    placement = json.loads((work / "parts" / name / "placement.json").read_text(encoding="utf-8"))

    stage("Making the zip")
    lines = mechanism_lines(mechanisms)
    readme = README.format(
        name=name,
        version=__version__,
        ascope=ascope_version,
        builder=BUILDER,
        scene=SCENE,
        mechanisms="\n".join("  - " + line for line in lines),
    )
    files = {"README.txt": readme.encode("utf-8")}
    for path in sorted((work / "parts" / name).iterdir()):
        files[f"{name}/{path.name}"] = path.read_bytes()
    files[f"unity/{BUILDER}"] = data_file(BUILDER, f"unity/Editor/{BUILDER}")
    files["unity/LICENSE.txt"] = data_file("LICENSE.txt", "LICENSE")
    # cad2ascope draws every mechanism at its limits. Leave out the ones that don't move in MoSim.
    moving = {m.joint for m in mechanisms if m.moves}
    still = {c["signal"] for c in manifest["components"]} - {
        c["signal"] for c in manifest["components"] if c["joint"] in moving
    }
    unused = {f"previews/preview_{signal}_{end}.png" for signal in still for end in ("min", "max")}
    previews = [p for p in result.previews if p["file"] not in unused]
    for preview in previews:
        files[preview["file"]] = (model / preview["file"]).read_bytes()
    report = "# In MoSim Builder\n\n" + "\n".join("- " + line for line in lines)
    report += "\n\nThe rest of this report is from cad2ascope, which read the export.\n\n"
    files["report.md"] = (report + result.report.split("\n## Previews")[0].rstrip() + "\n").encode("utf-8")
    files["advantagescope.yaml"] = (model / result.config_file).read_bytes()
    with zipfile.ZipFile(work / "mosim.zip", "w", zipfile.ZIP_DEFLATED) as z:
        for rel, data in files.items():
            entry = zipfile.ZipInfo(rel, ZIP_TIME)
            entry.compress_type = zipfile.ZIP_DEFLATED
            entry.external_attr = 0o644 << 16
            z.writestr(entry, data)
    return {
        "name": name,
        "zip_name": f"cad2mosim-{name}.zip",
        "mechanisms": [asdict(m) for m in mechanisms],
        "summary": lines,
        "triangles": placement["base"]["triangles"] + sum(c["triangles"] for c in placement["components"]),
        "warnings": [w for w in manifest["warnings"] if for_mosim(w)],
        "previews": previews,
    }


# ---- what the worker calls ----

_work = Path("/work/out")


def build(zip_path: str, config_text: str = "", robot_name: str = "", progress=None) -> str:
    """Build one robot. JSON: the page's result, or {"error", "fatal"}; after a fatal one, Python can't be trusted."""
    try:
        return json.dumps(run(Path(zip_path), _work, config_text, robot_name, progress))
    except (CadError, ConvertError) as e:
        return json.dumps({"error": str(e), "fatal": False})
    except MemoryError:
        return json.dumps({"error": TOO_BIG, "fatal": True})
    except Exception as e:  # noqa: BLE001 (every failure goes back to the page as a message)
        detail = "".join(traceback.format_exception_only(type(e), e)).strip()
        return json.dumps(
            {"error": f"Something went wrong inside cad2mosim ({detail}). Please show a mentor.", "fatal": True}
        )


def preview(rel: str) -> bytes:
    """A preview picture from the last build, by the path the result gave."""
    return (_work / "model" / rel).read_bytes()


def download() -> bytes:
    """The last build's zip."""
    return (_work / "mosim.zip").read_bytes()
