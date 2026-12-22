# SPDX-License-Identifier: GPL-3.0-or-later
# /// script
# requires-python = ">=3.10"
# dependencies = ["numpy", "scipy", "trimesh", "pycollada"]
# ///
"""The first spike's command, kept because other instructions use it. The converter is now src/cad2mosim/convert.py.

Usage: uv run tools/mosim_spike.py <robot folder> <out folder>
"""

import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent.parent / "src"))

from cad2mosim.convert import cli  # noqa: E402

if __name__ == "__main__":
    sys.exit(cli())
