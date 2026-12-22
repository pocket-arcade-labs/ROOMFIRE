"""
Bastion12 v2 close-ups: the views and states; partcloseups.py (one folder up) renders them.

    <blender python> -I tools/art/blender/v2/bastion/closeups.py <root> <out dir> [--views a,b] [--samples 48]
"""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
import partcloseups  # noqa: E402

# name: (state, camera Unity mm, target Unity mm, lens mm, label). Unity model space: x right, y up,
# z forward, origin on the trigger blade.
VIEWS = {
    "sights": ("rest", (0.0, 66.5, -304.0), (0.0, 64.7, 656.0), 120, "sight picture from the eye (ghost ring and blade)"),
    "receiver_rear": ("rest", (120.0, 150.0, -210.0), (0.0, 35.0, 40.0), 55, "receiver from the shooter: safety, ghost ring, port"),
    "port": ("rest", (150.0, 75.0, 60.0), (10.0, 32.0, 104.0), 60, "ejection port, bolt, extractor"),
    "receiver_left": ("rest", (-260.0, 70.0, 20.0), (-10.0, 15.0, 60.0), 55, "left side: markings, pins, action release"),
    "shield": ("rest", (150.0, 150.0, 250.0), (0.0, 30.0, 400.0), 50, "heat shield and forend"),
    "forend": ("rest", (-230.0, 40.0, 340.0), (0.0, 5.0, 370.0), 60, "forend ribs, left"),
    "muzzle": ("rest", (150.0, 80.0, 800.0), (0.0, 20.0, 620.0), 60, "muzzle, front sight, lugs, magazine cap"),
    "stock": ("rest", (330.0, 120.0, -480.0), (0.0, -50.0, -190.0), 42, "stock, grip panel, pad"),
    "under": ("rest", (140.0, -160.0, 160.0), (0.0, -10.0, 60.0), 50, "loading port, elevator, guard"),
    "pumped": ("pumped", (170.0, 110.0, -30.0), (0.0, 20.0, 130.0), 42, "forend back, bolt open"),
}
STATES = {
    "rest": {},
    "pumped": {"forend": 1.0, "bolt": 1.0, "elevator": 1.0, "trigger": 0.0},
}

if __name__ == "__main__":
    partcloseups.main("Bastion12", VIEWS, STATES)
