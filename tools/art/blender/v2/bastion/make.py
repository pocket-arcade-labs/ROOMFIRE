"""
Bastion12 (590A1-pattern pump shotgun), art pipeline v2: the one entry point; stages and options are
partmake.py's (one folder up).

    python3 -I tools/art/blender/v2/bastion/make.py --blender <blender python> --work DIR [options]
"""
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.dirname(HERE))
import partmake  # noqa: E402

if __name__ == "__main__":
    partmake.main(HERE, "Bastion12", "bastion_bake.json")
