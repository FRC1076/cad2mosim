# SPDX-License-Identifier: GPL-3.0-or-later
"""The web page's Python, in desktop Python and, against a built site, under Pyodide in Node.

Set CAD2MOSIM_SITE to a site built by scripts/build-web.py to run the Pyodide test. Without it, that test skips.
"""

from __future__ import annotations

import json
import os
import subprocess
import zipfile
from pathlib import Path

import pytest
from sample_robot import write

from cad2mosim import web

ROOT = Path(__file__).resolve().parent.parent


@pytest.fixture
def sample(tmp_path):
    return write(tmp_path / "sample.zip")


def contents(path):
    with zipfile.ZipFile(path) as z:
        return {n: z.read(n) for n in z.namelist()}


def test_an_export_becomes_a_mosim_zip(sample, tmp_path):
    result = web.run(sample, tmp_path / "work", robot_name="Our Robot 2027!")
    files = contents(tmp_path / "work" / "mosim.zip")
    assert (result["name"], result["zip_name"]) == ("Our_Robot_2027", "cad2mosim-Our_Robot_2027.zip")
    placement = json.loads(files["Our_Robot_2027/placement.json"])
    for part in [placement["base"], *placement["components"]]:
        assert f"Our_Robot_2027/{part['file']}" in files
    assert files["unity/Cad2MosimRobotBuilder.cs"] == (ROOT / "unity/Editor/Cad2MosimRobotBuilder.cs").read_bytes()
    assert b"GNU GENERAL PUBLIC LICENSE" in files["unity/LICENSE.txt"]
    readme = files["README.txt"].decode()
    assert "j_elevator moves: an elevator with 1.20 m of travel." in readme and "Our_Robot_2027" in readme
    assert "j_arm (rides on j_elevator)" in readme
    assert files["report.md"].startswith(b"# In MoSim Builder")
    pictures = {n for n in files if n.startswith("previews/")}
    assert pictures == {f"previews/preview_{n}.png" for n in ("zero", "elevator_min", "elevator_max")}
    assert {p["file"] for p in result["previews"]} == pictures


def test_the_config_in_a_zip_builds_the_same_robot_again(sample, tmp_path):
    web.run(sample, tmp_path / "a", robot_name="Bot")
    first = contents(tmp_path / "a" / "mosim.zip")
    web.run(sample, tmp_path / "b", config_text=first["advantagescope.yaml"].decode())
    assert contents(tmp_path / "b" / "mosim.zip")["Bot/base.dae"] == first["Bot/base.dae"]


def test_problems_come_back_as_messages(tmp_path, sample, monkeypatch):
    monkeypatch.setattr(web, "_work", tmp_path / "work")
    not_a_zip = tmp_path / "notes.zip"
    not_a_zip.write_text("hello", encoding="utf-8")
    result = json.loads(web.build(str(not_a_zip)))
    assert result["error"] and result["fatal"] is False
    assert "letter or number" in json.loads(web.build(str(sample), robot_name="!!!"))["error"]


def test_pyodide_builds_the_same_zip(sample, tmp_path):
    site = os.environ.get("CAD2MOSIM_SITE")
    if not site:
        pytest.skip("CAD2MOSIM_SITE does not name a built site")
    native = web.run(sample, tmp_path / "work", robot_name="Bot")
    made = tmp_path / "browser.zip"
    done = subprocess.run(
        ["node", ROOT / "tests/pyodide_runner.mjs", Path(site).resolve(), sample, "Bot", made],
        capture_output=True,
        text=True,
    )
    assert done.returncode == 0, done.stderr
    result = json.loads(done.stdout)
    assert "error" not in result
    assert (result["summary"], result["triangles"]) == (native["summary"], native["triangles"])
    assert "Making the MoSim parts" in result["stages"]
    assert contents(made) == contents(tmp_path / "work" / "mosim.zip")
