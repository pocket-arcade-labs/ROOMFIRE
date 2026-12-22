"""
MorrowM60R v2 close-ups: the views and states; partcloseups.py (one folder up) renders them.

    <blender python> -I tools/art/blender/v2/morrow/closeups.py <root> <out dir> [--views a,b] [--samples 48]
"""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
import partcloseups  # noqa: E402

# name: (state, camera Unity mm, target Unity mm, lens mm, label). Unity model space: x right, y up,
# z forward, origin on the trigger blade.
VIEWS = {
    "sights": ("rest", (0.0, 119.5, -137.0), (0.0, 119.5, 614.0), 60, "sight picture from the eye (raised leaf's peep and the front blade)"),
    "cover": ("rest", (-190.0, 200.0, -150.0), (-10.0, 60.0, -20.0), 50, "feed cover, belt and tray from the shooter's left"),
    "belt": ("rest", (-190.0, 120.0, 60.0), (-38.0, 44.0, -8.0), 60, "belt over the hanger's lip into the tray"),
    "rear_sight": ("rest", (-120.0, 170.0, -40.0), (0.0, 95.0, 62.0), 60, "rear sight, leaf raised, slide and knobs"),
    "receiver_left": ("rest", (-420.0, 60.0, -30.0), (-20.0, 10.0, -30.0), 50, "left side: rivets, bead, grip and housing, bandoleer"),
    "receiver_right": ("rest", (380.0, 120.0, -60.0), (10.0, 20.0, -10.0), 50, "right side: cocking handle and its way, link opening"),
    "forearm": ("rest", (-250.0, 150.0, 330.0), (0.0, 22.0, 230.0), 45, "slotted shield, ribbed forearm and its rails"),
    "gas": ("rest", (-210.0, 90.0, 520.0), (0.0, 5.0, 460.0), 45, "gas cylinder, clamps, folded bipod"),
    "muzzle": ("rest", (-170.0, 130.0, 800.0), (0.0, 50.0, 640.0), 50, "flash hider, front sight, bipod yoke"),
    "stock": ("rest", (330.0, 150.0, -560.0), (0.0, 0.0, -300.0), 45, "ribbed butt, steel plate and shoulder rest"),
    "open": ("open", (-230.0, 260.0, -170.0), (-20.0, 70.0, 0.0), 45, "cover up, belt out: tray, bolt, inner plate"),
}
STATES = {
    "rest": {},
    "open": {"feed_cover": 1.0, "magazine": 0.9},
}

if __name__ == "__main__":
    partcloseups.main("MorrowM60R", VIEWS, STATES)
