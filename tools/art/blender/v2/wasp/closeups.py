"""
WaspVK9 v2 close-ups: the views and states; partcloseups.py (one folder up) renders them.

    <blender python> -I tools/art/blender/v2/wasp/closeups.py <root> <out dir> [--views a,b] [--samples 48]
"""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
import partcloseups  # noqa: E402

# name: (state, camera Unity mm, target Unity mm, lens mm, label). Unity model space: x right, y up,
# z forward, origin on the trigger blade.
VIEWS = {
    "sights": ("rest", (0.0, 50.5, -330.0), (0.0, 47.0, 104.0), 135, "sight picture from the eye (3 dots)"),
    "slide_rear": ("rest", (55.0, 85.0, -150.0), (4.0, 33.0, -62.0), 70, "slide rear: hammer, safety, rear sight, serrations"),
    "serrations_left": ("rest", (-95.0, 45.0, -95.0), (-10.0, 33.0, -52.0), 70, "left: serrations, safety, slide markings"),
    "grip_right": ("rest", (110.0, -30.0, -20.0), (8.0, -42.0, -62.0), 55, "right grip panel checkering"),
    "grip_left": ("rest", (-110.0, -30.0, -20.0), (-8.0, -42.0, -62.0), 55, "left grip panel, magazine release"),
    "open_top": ("rest", (45.0, 125.0, 15.0), (0.0, 40.0, 25.0), 60, "open top: barrel, chamber, extractor"),
    "muzzle": ("rest", (45.0, 65.0, 230.0), (0.0, 30.0, 112.0), 70, "muzzle, front sight, dust cover"),
    "trigger": ("rest", (85.0, -5.0, 40.0), (2.0, -2.0, -2.0), 60, "trigger, guard, slide stop, takedown"),
    "locked_back": ("locked", (90.0, 95.0, -20.0), (0.0, 30.0, 0.0), 50, "empty: slide locked back, magazine out"),
    "safe": ("safe", (60.0, 80.0, -140.0), (4.0, 33.0, -62.0), 70, "safety down, hammer decocked"),
    "decocking": ("decocking", (60.0, 80.0, -140.0), (4.0, 33.0, -62.0), 70, "mid decock: hammer and safety half way"),
}
STATES = {
    "rest": {},
    "locked": {"slide": 1.0, "barrel": 1.0, "slide_stop": 1.0, "magazine": 1.0},
    "safe": {"safety": 1.0, "hammer": 1.0, "trigger": -6.5 / 12.0},
    "decocking": {"safety": 0.5, "hammer": 0.5, "trigger": -3.25 / 12.0},
}

if __name__ == "__main__":
    partcloseups.main("WaspVK9", VIEWS, STATES)
