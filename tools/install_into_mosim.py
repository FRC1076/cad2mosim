# SPDX-License-Identifier: GPL-3.0-or-later
"""Copy cad2mosim's Unity editor scripts into a MoSimBuilder working copy.

The scripts' home is this repo's unity/ folder. They go into <MoSimBuilder>/Assets/cad2mosim/, our own folder,
so nothing of MoSimBuilder's is edited and our files are easy to lift out again.

Usage: uv run tools/install_into_mosim.py <MoSimBuilder folder>
"""

import shutil
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent.parent / "unity"


def main(mosim: Path) -> int:
    version = mosim / "ProjectSettings" / "ProjectVersion.txt"
    if not version.is_file() or not (mosim / "Assets" / "Scripts" / "Builders" / "BuildElevator.cs").is_file():
        print(f"{mosim} doesn't look like a MoSimBuilder project: I can't find ProjectSettings/ProjectVersion.txt "
              "and Assets/Scripts/Builders/BuildElevator.cs there. Point me at the folder you cloned MoSimBuilder into.")
        return 2
    target = mosim / "Assets" / "cad2mosim"
    for src in sorted(p for p in HERE.rglob("*") if p.suffix in (".cs", ".asmdef")):
        dst = target / src.relative_to(HERE)
        dst.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(src, dst)
        print(f"copied {src.relative_to(HERE.parent)} -> {dst}")
    return 0


if __name__ == "__main__":
    if len(sys.argv) != 2:
        print(__doc__)
        sys.exit(2)
    sys.exit(main(Path(sys.argv[1]).expanduser()))
