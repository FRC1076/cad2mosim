# SPDX-License-Identifier: GPL-3.0-or-later
"""A small made-up robot in the layout Onshape exports: the tests' robot, and the web page's "small sample robot".

An elevator (j_elevator, 1.2 m) sits on a square chassis. An arm (j_arm) turns on its carriage, and a flap (j_flap)
turns on the chassis. MoSim gets the elevator moving; the arm rides it and the flap stays on the chassis.

Usage: python tests/sample_robot.py <zip to write>
"""

from __future__ import annotations

import sys
import zipfile
from pathlib import Path

import trimesh

# link: (size, center in the link's frame, color)
BOXES = {
    "chassis": ((0.70, 0.60, 0.10), (0, 0, 0.09), (40, 60, 160, 255)),
    "mast": ((0.05, 0.40, 1.30), (0, 0, 0.65), (170, 170, 175, 255)),
    "carriage": ((0.06, 0.36, 0.20), (0, 0, 0), (200, 40, 40, 255)),
    "arm": ((0.40, 0.08, 0.05), (0.20, 0, 0), (240, 180, 30, 255)),
    "flap": ((0.05, 0.30, 0.20), (0, 0, 0.10), (30, 150, 70, 255)),
}
INERTIAL = '<inertial><mass value="2"/><origin xyz="0 0 0" rpy="0 0 0"/><inertia ixx="0.1" ixy="0" ixz="0" iyy="0.1" iyz="0" izz="0.1"/></inertial>'


def joint(name: str, kind: str, parent: str, child: str, xyz: str, axis: str = "", limits: tuple | None = None) -> str:
    inside = f'<parent link="{parent}"/><child link="{child}"/><origin xyz="{xyz}" rpy="0 0 0"/>'
    if axis:
        inside += f'<axis xyz="{axis}"/>'
    if limits:
        inside += f'<limit lower="{limits[0]}" upper="{limits[1]}" effort="0" velocity="0"/>'
    return f'<joint name="{name}" type="{kind}">{inside}</joint>'


def write(path: Path, lift_axis: str = "0 0 1", lift_limits: tuple | None = (0, 1.2)) -> Path:
    links = [
        f'<link name="{n}"><visual><origin xyz="0 0 0" rpy="0 0 0"/><geometry><mesh filename="meshes/{n}.glb"/></geometry></visual>{INERTIAL}</link>'
        for n in BOXES
    ]
    joints = [
        joint("ascope_origin_frame", "fixed", "chassis", "ascope_origin", "0 0 0"),
        joint("mast_mount", "fixed", "chassis", "mast", "-0.10 0 0.14"),
        joint("j_elevator", "prismatic", "mast", "carriage", "0.06 0 0.15", lift_axis, lift_limits),
        joint("j_arm", "revolute", "carriage", "arm", "0.03 0 0", "0 1 0", (-1.5, 0.5)),
        joint("j_flap", "revolute", "chassis", "flap", "-0.30 0 0.14", "0 1 0", (-1.0, 0)),
    ]
    urdf = '<?xml version="1.0"?>\n<robot name="sample_elevator">\n' + "\n".join(
        [*links, f'<link name="ascope_origin">{INERTIAL}</link>', *joints, "</robot>\n"]
    )
    with zipfile.ZipFile(path, "w", zipfile.ZIP_DEFLATED) as z:
        z.writestr(zipfile.ZipInfo("robot.urdf"), urdf)
        for name, (size, center, color) in BOXES.items():
            box = trimesh.creation.box(size)
            box.apply_translation(center)
            box.visual = trimesh.visual.TextureVisuals(
                material=trimesh.visual.material.PBRMaterial(baseColorFactor=color)
            )
            z.writestr(zipfile.ZipInfo(f"meshes/{name}.glb"), box.export(file_type="glb"))
    return path


if __name__ == "__main__":
    write(Path(sys.argv[1]))
