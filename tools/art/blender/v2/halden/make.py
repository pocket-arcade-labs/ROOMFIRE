"""
HaldenPDW4 (MP5A3-pattern submachine gun), art pipeline v2: the one entry point; stages and options are
partmake.py's (one folder up).

    python3 -I tools/art/blender/v2/halden/make.py --blender <blender python> --work DIR [options]
"""
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.dirname(HERE))
import partmake  # noqa: E402

if __name__ == "__main__":
    partmake.main(HERE, "HaldenPDW4", "halden_bake.json")
