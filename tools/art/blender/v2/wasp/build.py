"""
WaspVK9 v2 builder (art pipeline v2, Phase B task B2): the M9-pattern sidearm in parts. The stages and
the options are partbuild.py's (one folder up); this file holds what is the pistol's own: finishes,
texel density, the rig file's sights and states, the look renders.

    <blender python> -I tools/art/blender/v2/wasp/build.py <stages> --out DIR [options, see partbuild.py]

The orchestration (trace, build, bake, compose, gate, board) is make.py next to this file.
"""
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
V2 = os.path.dirname(HERE)
for p in (os.path.dirname(V2), V2, HERE):
    if p not in sys.path:
        sys.path.insert(0, p)
import partbuild as B  # noqa: E402
import parts as P  # noqa: E402

# Further collapse of the cached (0.25) SDF highs, per part.
HIGH_KEEP = {"frame": 0.4, "slide": 0.45, "barrel": 0.35, "magazine": 0.3, "grip_r": 0.5, "grip_l": 0.5}


def hidden_face(part, c, n):
    """Faces the player never sees (in battery, in hand, or with the slide back): they keep a low texel
    density. c, n in the kit frame (mm)."""
    x, y, z = c
    if part == "slide":
        return n[2] < -0.9 and z < -13.0
    if part == "frame":
        if n[2] > 0.9 and z > -14.6 and y < 150.0:
            return True                                     # frame top under the slide (seen from 150 forward at lock-back)
        if abs(n[0]) > 0.9 and abs(x) > 15.5 and -114.0 < z < -29.0 and y < 60.0:
            return True                                     # grip flanks under the panels
        return False
    if part in ("grip_r", "grip_l"):
        return abs(n[0]) > 0.9 and abs(x) < P.PANEL_IN + 0.3
    return False


def seen_bias(part, c, n):
    """Texel-density factor on faces the first-person camera looks at most (round 1 review: the atlas
    spread its texels evenly, the hip and aim views see the slide rear, the frame tang, the sights and
    the levers): the sights x 2 (a 1.9 mm dot is 12 texels across at 6.4 px/mm), the rear of the gun
    x 1.35. The atlas is scaled to fit afterwards, so this moves texels, it adds none."""
    x, y, z = c
    if part == "rear_sight" or (part == "slide" and y > 196.0 and z > 8.0):
        return 2.0
    if part in ("safety", "hammer") or (part == "slide" and y < 95.0) or (part == "frame" and y < 60.0 and z > -45.0):
        return 1.35
    return 1.0


FINISH = {"frame": "anod_type2", "slide": "resin_coat", "rear_sight": "phosphate", "extractor": "black_oxide",
          "safety": "phosphate", "barrel": "phosphate", "hammer": "phosphate", "trigger": "phosphate",
          "slide_stop": "phosphate", "mag_release": "phosphate", "grip_r": "polymer_grip", "grip_l": "polymer_grip",
          "screw_grip": "black_oxide", "takedown_lever": "phosphate", "takedown_btn_r": "phosphate",
          "trigger_bar": "phosphate", "pins": "black_oxide", "lanyard_loop": "black_oxide", "magazine": "phosphate",
          "mag_base": "polymer_furniture", "mag_round": "brass"}


def facts():
    x0 = min(p[0] for p in P.OL["frame"]["hi"][0])
    return {
        "muzzle": B.model_point(216.8, 0.0, 0.0),
        "lengthM": round((216.8 - x0) / 1000.0, 4),
        "rearSight": B.model_point(41.8, 0.0, 13.6),
        "frontSight": B.model_point(201.4, 0.0, 13.2),
        "states": {
            "ready": "every part at rest: slide in battery, hammer cocked, safety up (fire), magazine seated",
            "fire_cycle": "slide and barrel back together 8 mm, the slide on to 43 mm and home; hammer recocked by the slide",
            "empty_locked_back": "slide at its full 43 mm travel, barrel at 8 mm, slide_stop at +5 deg holding it",
            "reload": "mag_release pressed 3 mm, magazine out along its axis 120 mm, a full one in; slide_stop down, slide home",
            "decocked": "safety at 55 deg, hammer at +13.3 deg (down), trigger at -6.5 deg (the double-action rest: "
                        "its tip 3.2 mm forward of the single-action rest, parts.json trigger; the 12 deg pull is the "
                        "single-action pull, the pack's 20 deg double-action pull less this 6.5 deg offset is 13.5)"},
    }


VIEWS = [("right", (0.0, 108.0, -55.0), (1, 0, 0), 235.0, True),
         ("left", (0.0, 108.0, -55.0), (-1, 0, 0), 235.0, True),
         ("top", (0.0, 108.0, 0.0), (0, 0, 1), 235.0, True),
         ("shooter", (0.0, 90.0, -10.0), (0.35, -0.85, 0.42), 200.0, False),
         ("q_front_left", (0.0, 110.0, -40.0), (-0.6, 0.6, 0.35), 240.0, False),
         ("rear_close", (0.0, 32.0, 0.0), (0.55, -0.6, 0.55), 70.0, False),
         ("grip_r", (17.0, 35.0, -70.0), (1.0, 0.0, 0.05), 110.0, True),
         ("front_strap", (0.0, 60.0, -85.0), (0.45, 0.85, -0.1), 90.0, False)]

if __name__ == "__main__":
    B.main(B.Weapon("WaspVK9", P, (97.0, -35.0), FINISH, facts, hidden_face, seen_bias, VIEWS, low_budget=12000,
                    high_keep=HIGH_KEEP))
