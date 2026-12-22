# SPDX-License-Identifier: GPL-3.0-or-later
"""The converter: which mechanisms move, and that every shape ends up where cad2ascope had it."""

from __future__ import annotations

import json

import numpy as np
import pytest
import trimesh
from cad2ascope.check import run_check
from sample_robot import BOXES, write

from cad2mosim.convert import cli, convert


def build(tmp_path, **sample):
    result = run_check(write(tmp_path / "sample.zip", **sample), tmp_path / "model", "starter")
    out = tmp_path / "Sample"
    mechanisms = {m.joint: m for m in convert(result.robot_folder, out)}
    return mechanisms, json.loads((out / "placement.json").read_text(encoding="utf-8")), out


def shapes_in_robot_frame(sheet, out, height=0.0):
    """Every box's bounds in the WPILib robot frame, by color, as MoSim shows them with the elevator `height` up."""
    found = {}
    lifts = [(sheet["base"], np.zeros(3))]
    for c in sheet["components"]:
        x, y, z = c["position_unity_m"]
        lifts.append((c, np.array([z, -x, y + height])))  # Unity (right, up, front) -> WPILib (front, left, up)
    for part, offset in lifts:
        for mesh in trimesh.load(out / part["file"], force="scene").dump(concatenate=False):
            wpi = np.asarray(mesh.vertices)[:, [2, 0, 1]] + offset  # file (Y, Z, X) -> WPILib
            color = tuple(int(v) for v in mesh.visual.material.main_color[:3])
            found[color] = (wpi.min(axis=0), wpi.max(axis=0))
    return found


def expected(name, position):
    size, center, color = BOXES[name]
    middle = np.array(center) + position
    return color[:3], middle - np.array(size) / 2, middle + np.array(size) / 2


def assert_at(found, name, position):
    color, lo, hi = expected(name, position)
    assert np.allclose(found[color], (lo, hi), atol=2e-4), name


def test_the_elevator_moves_and_the_rest_stays_attached(tmp_path):
    mechanisms, sheet, out = build(tmp_path)
    assert mechanisms["j_elevator"].moves and mechanisms["j_elevator"].travel_m == 1.2
    assert not mechanisms["j_arm"].moves and mechanisms["j_arm"].rides_on == "j_elevator"
    assert not mechanisms["j_flap"].moves and mechanisms["j_flap"].rides_on == ""
    assert sorted(p.name for p in out.iterdir()) == ["base.dae", "j_elevator.dae", "placement.json"]
    # The Unity builder refuses anything but these.
    (lift,) = sheet["components"]
    assert (lift["type"], lift["parent_component"], lift["travel_direction_unity"]) == ("prismatic", None, [0, 1, 0])
    for height in (0.0, 1.2):
        found = shapes_in_robot_frame(sheet, out, height)
        assert_at(found, "chassis", (0, 0, 0))
        assert_at(found, "mast", (-0.10, 0, 0.14))
        assert_at(found, "flap", (-0.30, 0, 0.14))
        assert_at(found, "carriage", (-0.04, 0, 0.29 + height))
        assert_at(found, "arm", (-0.01, 0, 0.29 + height))


@pytest.mark.parametrize(
    ("axis", "limits"), [("0 0 1", (-0.3, 0.9)), ("0 0 -1", (-0.9, 0.3))], ids=["axis up", "axis down"]
)
def test_an_elevator_exported_partway_up_keeps_its_whole_travel(tmp_path, axis, limits):
    _, sheet, out = build(tmp_path, lift_axis=axis, lift_limits=limits)
    assert sheet["components"][0]["travel_m"] == 1.2
    assert_at(shapes_in_robot_frame(sheet, out, 0.0), "carriage", (-0.04, 0, 0.29 - 0.3))
    assert_at(shapes_in_robot_frame(sheet, out, 0.3), "carriage", (-0.04, 0, 0.29))  # the exported pose
    assert_at(shapes_in_robot_frame(sheet, out, 1.2), "carriage", (-0.04, 0, 0.29 + 0.9))


@pytest.mark.parametrize(
    ("axis", "limits", "says"),
    [
        ("0 0.1 1", (0, 1.2), "this one is tilted"),
        ("0 0 1", (0, 0), "no room to move"),
        ("0 0 1", None, "no limits"),
    ],
)
def test_an_elevator_mosim_cannot_make_stays_in_the_model(tmp_path, axis, limits, says):
    mechanisms, sheet, out = build(tmp_path, lift_axis=axis, lift_limits=limits)
    assert says in mechanisms["j_elevator"].reason
    assert sheet["components"] == []
    assert len(shapes_in_robot_frame(sheet, out)) == len(BOXES)


def test_each_color_is_its_own_material_and_files_repeat(tmp_path):
    _, _, out = build(tmp_path)
    text = (out / "base.dae").read_text(encoding="utf-8")
    assert 'name="cad_283CA0"' in text and "pbrmaterial" not in text.split("<library_materials>")[1].split("name=")[1]
    (tmp_path / "again").mkdir()
    _, _, again = build(tmp_path / "again")
    assert (again / "base.dae").read_bytes() == (out / "base.dae").read_bytes()


def test_the_command_says_what_is_wrong_with_the_folder(tmp_path, capsys):
    assert cli([str(tmp_path), str(tmp_path / "out")]) == 2
    assert "manifest.json" in capsys.readouterr().out
