# SPDX-License-Identifier: GPL-3.0-or-later
"""Turn a cad2ascope robot folder into Collada (.dae) parts and a placement.json for the Unity builder.

It writes base.dae (robot frame, origin at ascope_origin) and one .dae per elevator, with its origin at the joint.
Coordinates go from WPILib (+X front, +Y left, +Z up, right-handed) to a Y-up right-handed file frame. Unity's importer
turns that into its own left-handed frame by negating X (confirmed, docs/findings.md):

    file = (Y_wpi, Z_wpi, X_wpi)   ->   Unity after import = (-Y_wpi, Z_wpi, X_wpi) = (right, up, front)

The Unity builder (unity/Editor/Cad2MosimRobotBuilder.cs) makes vertical elevators that sit straight on the robot. It
refuses a robot with anything else, so a mechanism it can't make stays in the model but doesn't move: its shapes join
the part it rides on, in the pose Onshape exported.
"""

from __future__ import annotations

import argparse
import json
import re
from dataclasses import asdict, dataclass
from pathlib import Path

import numpy as np
import trimesh

from cad2mosim import __version__

# WPILib robot frame -> Y-up right-handed file frame (a proper rotation: det = +1).
TO_FILE = np.array([[0, 1, 0, 0], [0, 0, 1, 0], [1, 0, 0, 0], [0, 0, 0, 1]], dtype=float)
# The builder's own limit is 0.5 degrees from straight up; stay inside it so rounding can't tip a joint over.
VERTICAL_DEGREES = 0.45
MIN_TRAVEL_M = 0.001


class ConvertError(Exception):
    """A problem the student can fix, in their words."""


@dataclass
class Mechanism:
    joint: str
    moves: bool
    travel_m: float = 0.0
    reason: str = ""  # why it doesn't move in MoSim
    rides_on: str = ""  # the moving mechanism its shapes were joined to, or "" for the robot itself


def unity_vector(v_wpi) -> list[float]:
    """A WPILib-frame vector as Unity shows it in the Inspector (the importer negates X)."""
    x, y, z = (float(v) for v in v_wpi)
    return [round(v, 4) + 0.0 for v in (-y, z, x)]


def safe_name(text: str) -> str:
    """A name that works as a folder, a file and a Unity prefab. The builder keeps the same characters."""
    return re.sub(r"[^A-Za-z0-9_-]+", "_", text).strip("_-")


def elevator_travel(component: dict) -> tuple[np.ndarray, float, float] | str:
    """(upward direction in the robot frame, lowest and highest position in meters from the exported pose), or why this
    mechanism can't be an elevator in MoSim."""
    if component["type"] != "prismatic":
        return "cad2mosim can't build turning mechanisms yet (arms, wrists, rollers), only elevators."
    t0 = np.array(component["T0"], dtype=float)
    axis = t0[:3, :3] @ np.array(component["axis"], dtype=float)
    axis /= np.linalg.norm(axis)
    if np.degrees(np.arccos(np.clip(abs(axis[2]), -1.0, 1.0))) > VERTICAL_DEGREES:
        return "cad2mosim can only build elevators that go straight up and down so far, and this one is tilted."
    if component["parent_component"] is not None:
        return "cad2mosim can only build elevators mounted straight to the robot so far, and this one rides on another mechanism."
    if component["limits"] is None or None in component["limits"]:
        return (
            "The mate has no limits, so its travel isn't known. Set minimum and maximum limits on the mate in Onshape."
        )
    lo, hi = (float(v) for v in component["limits"])
    if axis[2] < 0:  # the mate's axis points down: measure upward instead
        axis, lo, hi = -axis, -hi, -lo
    if hi - lo < MIN_TRAVEL_M:
        return "The mate's limits leave no room to move. Check its minimum and maximum limits in Onshape."
    return axis, lo, hi


def load(path: Path) -> list[trimesh.Trimesh]:
    return list(trimesh.load(path, force="scene").dump(concatenate=False))


def name_materials_by_color(text: str) -> str:
    """trimesh names every Collada material "pbrmaterial", and Unity merges materials that share a name, so the whole
    robot would import in one color. Name each material after its color instead: cad_RRGGBB, or cad_RRGGBBAA if it is
    see-through."""
    colors = {}
    for m in re.finditer(r'<effect id="([^"]+)".*?</effect>', text, re.S):
        c = re.search(r"<diffuse>\s*<color>([^<]*)</color>", m.group(0))
        if c:
            rgba = [min(255, max(0, round(float(v) * 255))) for v in c.group(1).split()]
            colors[m.group(1)] = "cad_" + "".join(f"{v:02X}" for v in (rgba if rgba[3] < 255 else rgba[:3]))

    def rename(m: re.Match) -> str:
        material_id, old_name, effect_ref, effect_id = m.groups()
        return f'<material id="{material_id}" name="{colors.get(effect_id, old_name)}">{effect_ref}'

    return re.sub(r'<material id="([^"]+)" name="([^"]*)">(\s*<instance_effect url="#([^"]+)")', rename, text)


def repeatable(text: str) -> str:
    """Replace the exporter's time stamps and random IDs, so the same robot always gives the same file."""
    text = re.sub(r"<(created|modified)>[^<]*</\1>", r"<\1>2026-01-01T00:00:00</\1>", text)
    ids: dict[str, str] = {}
    return re.sub(r"\b[0-9a-f]{32}\b", lambda m: ids.setdefault(m[0], f"id{len(ids)}"), text)


def write_dae(meshes: list[trimesh.Trimesh], transform: np.ndarray, out: Path) -> dict:
    moved = [m.copy() for m in meshes]
    for m in moved:
        m.apply_transform(transform)
    data = trimesh.exchange.dae.export_collada(moved)
    text = data.decode("utf-8") if isinstance(data, bytes) else data
    out.write_text(repeatable(name_materials_by_color(text)), encoding="utf-8", newline="\n")
    bounds = np.array([m.bounds for m in moved])
    return {
        "file": out.name,
        "triangles": int(sum(len(m.faces) for m in moved)),
        "bounds_file_frame": (np.round([bounds[:, 0].min(axis=0), bounds[:, 1].max(axis=0)], 4) + 0.0).tolist(),
    }


def convert(folder: Path, out: Path) -> list[Mechanism]:
    """Write the MoSim parts for the cad2ascope robot in ``folder`` into ``out``. Returns what each mechanism became."""
    manifest_path = folder / "manifest.json"
    if not manifest_path.is_file():
        raise ConvertError(f"I can't find manifest.json in {folder}. Point me at the robot folder cad2ascope made.")
    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    components = manifest["components"]  # a component always comes after the one it rides on
    travels = [elevator_travel(c) for c in components]

    # Each mechanism's shapes go into its own part if it moves, else into the part of whatever it rides on.
    base = -1
    home: list[int] = []
    for i, c in enumerate(components):
        parent = c["parent_component"]
        home.append(i if not isinstance(travels[i], str) else base if parent is None else home[parent])
    groups: dict[int, list[trimesh.Trimesh]] = {base: load(folder / manifest["base"]["file"])}
    for i, c in enumerate(components):
        groups.setdefault(home[i], []).extend(load(folder / c["file"]))

    out.mkdir(parents=True, exist_ok=True)
    sheet = {"cad2mosim": __version__, "base": write_dae(groups[base], TO_FILE, out / "base.dae"), "components": []}
    mechanisms = []
    for i, c in enumerate(components):
        travel = travels[i]
        if isinstance(travel, str):
            rides_on = "" if home[i] == base else components[home[i]]["joint"]
            mechanisms.append(Mechanism(c["joint"], False, reason=travel, rides_on=rides_on))
            continue
        up, lo, hi = travel
        # The part keeps the robot's axes and has its origin at the joint. Set point 0 is the bottom of the travel, which
        # is where the elevator object goes; the exported pose is `-lo` above that.
        joint = np.array(c["T0"], dtype=float)[:3, 3]
        bottom = joint + up * lo
        to_joint = np.eye(4)
        to_joint[:3, 3] = -joint
        info = write_dae(groups[i], TO_FILE @ to_joint, out / f"{safe_name(c['joint'])}.dae")
        info |= {
            "joint": c["joint"],
            "type": c["type"],
            "position_unity_m": unity_vector(bottom),
            "travel_direction_unity": unity_vector(up),
            "travel_m": round(hi - lo, 4),
            "parent_component": None,
        }
        sheet["components"].append(info)
        mechanisms.append(Mechanism(c["joint"], True, travel_m=info["travel_m"]))
    sheet["fixed"] = [asdict(m) for m in mechanisms if not m.moves]
    (out / "placement.json").write_text(json.dumps(sheet, indent=2) + "\n", encoding="utf-8", newline="\n")
    return mechanisms


def cli(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(
        prog="cad2mosim", description="Turn a cad2ascope robot folder into MoSim Builder parts."
    )
    ap.add_argument("folder", type=Path, help="the robot folder cad2ascope made (it has manifest.json)")
    ap.add_argument("out", type=Path, help="the folder to write; its name becomes the robot's name in MoSim")
    args = ap.parse_args(argv)
    try:
        mechanisms = convert(args.folder, args.out)
    except ConvertError as e:
        print(e)
        return 2
    for m in mechanisms:
        print(f"{m.joint}: moves {m.travel_m} m" if m.moves else f"{m.joint}: does not move. {m.reason}")
    print(f"Wrote {args.out}")
    return 0


if __name__ == "__main__":
    raise SystemExit(cli())
