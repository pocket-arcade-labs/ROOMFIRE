"""
HaldenPDW4 v2 close-ups: the views and states; partcloseups.py (one folder up) renders them.

    <blender python> -I tools/art/blender/v2/halden/closeups.py <root> <out dir> [--views a,b] [--samples 48]
"""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
import partcloseups  # noqa: E402

# name: (state, camera Unity mm, target Unity mm, lens mm, label). Unity model space: x right, y up,
# z forward, origin on the trigger blade.
VIEWS = {
    "sights": ("rest", (0.0, 89.3, -306.0), (0.0, 89.3, 286.0), 120, "sight picture from the eye (aperture and hooded post)"),
    "receiver_rear": ("rest", (140.0, 170.0, -230.0), (0.0, 50.0, 0.0), 50, "receiver from the shooter: drum sight, end cap, port"),
    "port": ("rest", (150.0, 100.0, 10.0), (10.0, 52.0, 60.0), 55, "ejection port, bolt, extractor"),
    "receiver_left": ("rest", (-260.0, 60.0, 10.0), (-10.0, 20.0, 30.0), 50, "left side: markings, selector, magazine release"),
    "cocking": ("rest", (-190.0, 160.0, 250.0), (-10.0, 60.0, 215.0), 60, "cocking tube, its slot and handle"),
    "handguard": ("rest", (200.0, 40.0, 300.0), (0.0, 30.0, 190.0), 50, "handguard and front sight, right"),
    "muzzle": ("rest", (150.0, 110.0, 500.0), (0.0, 50.0, 320.0), 60, "front hood, barrel, flash hider"),
    "stock": ("rest", (240.0, 130.0, -470.0), (0.0, 10.0, -200.0), 45, "sliding stock, struts, end cap"),
    "grip": ("rest", (230.0, -60.0, -120.0), (0.0, -40.0, -20.0), 50, "grip, guard, trigger, magazine"),
    "empty": ("empty", (170.0, 130.0, -40.0), (0.0, 40.0, 70.0), 45, "bolt back, port open, handle back, magazine out"),
}
STATES = {
    "rest": {},
    "empty": {"bolt_carrier": 1.0, "charging_handle": 1.0, "paddle": 1.0, "magazine": 0.5},
}

if __name__ == "__main__":
    partcloseups.main("HaldenPDW4", VIEWS, STATES)
