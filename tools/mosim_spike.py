# SPDX-License-Identifier: GPL-3.0-or-later
# /// script
# requires-python = ">=3.10"
# dependencies = ["numpy", "scipy", "trimesh", "pycollada"]
# ///
"""Spike: turn a cad2ascope robot folder into Collada (.dae) parts for MoSim Builder.

Writes base.dae (robot frame, origin at ascope_origin) and one .dae per component in that component's own frame,
so the component's origin is its joint (the zeroed frame cad2ascope already computes). Coordinates are converted
from WPILib (+X front, +Y left, +Z up, right-handed) to a Y-up right-handed file frame that Unity's importer turns
into Unity's left-handed frame (+X right, +Y up, +Z forward) by negating X:

    file = (Y_wpi, Z_wpi, X_wpi)   ->  Unity after import = (-Y_wpi, Z_wpi, X_wpi) = (right, up, front)

Usage: uv run tools/mosim_spike.py <robot folder> <out folder>
"""

import json
import re
import sys
from pathlib import Path

import numpy as np
import trimesh

# WPILib robot frame -> Y-up right-handed file frame (a proper rotation: det = +1).
TO_FILE = np.array([[0, 1, 0, 0], [0, 0, 1, 0], [1, 0, 0, 0], [0, 0, 0, 1]], dtype=float)
assert np.isclose(np.linalg.det(TO_FILE[:3, :3]), 1.0)


def unity_vector(v_wpi):
    """A WPILib-frame vector as Unity shows it in the Inspector, assuming the importer negates X."""
    x, y, z = v_wpi
    return (-y, z, x)


def load(path: Path) -> trimesh.Scene:
    return trimesh.load(path, force="scene")


def name_materials_by_color(text: str) -> str:
    """trimesh names every Collada material "pbrmaterial", and Unity merges materials that share a name, so the
    whole robot imports in one color. Name each material after its diffuse color instead (cad_RRGGBB, or
    cad_RRGGBBAA if see-through): one Unity material per CAD color."""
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


def write_dae(scene: trimesh.Scene, transform: np.ndarray, out: Path) -> dict:
    s = scene.copy()
    s.apply_transform(transform)
    data = trimesh.exchange.dae.export_collada(list(s.dump(concatenate=False)))
    text = name_materials_by_color(data.decode() if isinstance(data, bytes) else data)
    out.write_text(text)
    b = s.bounds
    return {"file": out.name, "triangles": int(sum(len(g.faces) for g in s.dump(concatenate=False))),
            "bounds_file_frame": np.round(b, 4).tolist()}


def main(folder: Path, out: Path) -> None:
    out.mkdir(parents=True, exist_ok=True)
    manifest = json.loads((folder / "manifest.json").read_text())
    sheet = {"base": write_dae(load(folder / "model.glb"), TO_FILE, out / "base.dae"), "components": []}
    for c in manifest["components"]:
        t0 = np.array(c["T0"], dtype=float)
        # Mesh is in robot frame at the export pose; inv(T0) puts the component's joint frame at the origin.
        info = write_dae(load(folder / c["file"]), TO_FILE @ np.linalg.inv(t0), out / f"{c['joint']}.dae")
        axis = np.array(c["axis"], dtype=float)
        lo, hi = c["limits"]
        # Travel direction for increasing extension, in robot frame: the axis times the sign that leads away from 0.
        travel_sign = 1.0 if abs(hi) >= abs(lo) else -1.0
        travel_robot = t0[:3, :3] @ (axis * travel_sign)
        info.update({
            "joint": c["joint"],
            "type": c["type"],
            "position_unity_m": np.round(unity_vector(t0[:3, 3]), 4).tolist(),
            "travel_direction_unity": np.round(unity_vector(travel_robot), 4).tolist(),
            "travel_m": round(max(abs(lo), abs(hi)), 4),
            "parent_component": c["parent_component"],
        })
        sheet["components"].append(info)
    (out / "placement.json").write_text(json.dumps(sheet, indent=2) + "\n")
    print(json.dumps(sheet, indent=2))


if __name__ == "__main__":
    main(Path(sys.argv[1]), Path(sys.argv[2]))
