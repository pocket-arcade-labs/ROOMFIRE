"""
TallowDMR v2 close-ups: the views and states; partcloseups.py (one folder up) renders them.

    <blender python> -I tools/art/blender/v2/tallow/closeups.py <root> <out dir> [--views a,b] [--samples 48]
"""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
import partcloseups  # noqa: E402

# name: (state, camera Unity mm, target Unity mm, lens mm, label). Unity model space: x right, y up,
# z forward, origin on the trigger blade.
VIEWS = {
    "sights": ("rest", (0.0, 66.0, -284.0), (0.0, 66.0, 682.0), 120, "sight picture from the eye (aperture and winged post)"),
    "receiver_rear": ("rest", (130.0, 170.0, -190.0), (0.0, 38.0, 30.0), 50, "receiver from the shooter: heel, rear sight, bolt"),
    "action": ("rest", (170.0, 130.0, 60.0), (8.0, 36.0, 80.0), 55, "bolt, roller, operating rod's handle"),
    "receiver_left": ("rest", (-240.0, 80.0, 40.0), (-10.0, 24.0, 40.0), 50, "left side: knob, bolt lock, mount groove"),
    "heel": ("rest", (10.0, 150.0, -110.0), (0.0, 38.0, -28.0), 70, "the heel's engraving"),
    "handguard": ("rest", (220.0, 130.0, 330.0), (0.0, 24.0, 260.0), 45, "wooden handguard and forend"),
    "front": ("rest", (190.0, 110.0, 640.0), (0.0, 28.0, 540.0), 50, "front band, gas cylinder and its lock"),
    "muzzle": ("rest", (150.0, 110.0, 840.0), (0.0, 42.0, 720.0), 60, "flash suppressor and front sight"),
    "stock": ("rest", (330.0, 130.0, -480.0), (0.0, -50.0, -210.0), 45, "walnut stock and butt plate"),
    "wrist": ("rest", (240.0, 40.0, -120.0), (0.0, -30.0, -40.0), 50, "wrist, guard, trigger, magazine"),
    "empty": ("empty", (170.0, 140.0, 20.0), (0.0, 24.0, 70.0), 45, "bolt and rod back, magazine out"),
}
STATES = {
    "rest": {},
    "empty": {"bolt_carrier": 1.0, "magazine": 0.5, "mag_release": 1.0},
}

if __name__ == "__main__":
    partcloseups.main("TallowDMR", VIEWS, STATES)
