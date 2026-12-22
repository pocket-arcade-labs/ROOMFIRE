"""
TallowDMR v2 builder: the M14-pattern marksman rifle in parts. The stages and the options are
partbuild.py's (one folder up); this file holds what is this rifle's own: finishes, texel density, the rig
file's sights and states, the look renders.

    <blender python> -I tools/art/blender/v2/tallow/build.py <stages> --out DIR [options, see partbuild.py]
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

FINISH = {
    "receiver": "phosphate", "stock": "walnut_oiled", "buttplate": "phosphate", "swivels": "black_oxide", "escutcheon": "phosphate",
    "lock": "phosphate_oiled", "guide": "phosphate", "bolt_carrier": "phosphate_oiled", "oprod": "phosphate", "rear_sight": "phosphate",
    "knobs": "phosphate", "aperture": "black_oxide", "magazine": "phosphate", "round": "brass", "guard": "phosphate", "trigger": "black_oxide",
    "mag_release": "phosphate", "handguard": "walnut_oiled", "bands": "phosphate", "barrel": "phosphate", "gas": "phosphate",
    "gaslock": "phosphate", "suppressor": "phosphate", "nut": "phosphate", "front_sight": "black_oxide",
}
HIGH_KEEP = {"receiver": 0.4, "stock": 0.4, "handguard": 0.5, "magazine": 0.5, "buttplate": 0.5}
# pixels per mm at 2048 before the atlas is scaled to fit: the receiver, the sights and the handguard are what
# the first-person camera is close to; the wood behind the wrist ends up behind it
DENSITY = {"hero": 5.4, "mid": 3.9, "low": 2.4}


def hidden_face(part, c, n):
    """Faces the player never sees: they keep a low texel density. c, n in the kit frame (mm)."""
    x, y, z = c
    if part == "receiver":
        if z < -17.0 or y > 490.8:
            return True
        if abs(x) <= 15.7 and z < -15.2:
            return True
        return x * x + z * z < 100.0 and not (397.0 < y < 447.0) and n[1] == 0.0 and (x * n[0] + z * n[2]) < 0
    if part == "stock":
        return (291.5 < y < 488.5 and abs(x) < 16.0 and z > -30.0) or (395.0 <= y <= 474.5 and abs(x) < 13.7) or y < 6.8 and n[1] < -0.8 or y > 808.5
    if part == "handguard":
        return n[2] < -0.95 or y > 812.5 or y < 490.5
    if part == "bolt_carrier":
        return z < -2.5 or y > 461.0
    if part == "oprod":
        return n[0] < -0.8
    if part == "guard":
        return z > -62.4
    if part == "magazine":
        return z > -50.0
    if part == "rear_sight":
        return n[2] < -0.9
    if part == "barrel":
        return y < 821.0 or n[1] > 0.9
    if part == "suppressor":
        return x * x + z * z < 36.0 and y < 1116.0
    if part == "escutcheon":
        return abs(n[0]) < 0.5
    return False


def seen_bias(part, c, n):
    """Texel-density factor on what the first-person camera looks at most: the sights, the receiver's top
    and left side, the handguard's top; the butt is behind the camera."""
    x, y, z = c
    if part in ("rear_sight", "aperture", "knobs"):
        return 1.35
    if part == "receiver" and (z > 2.0 or x < 0):
        return 1.2
    if part == "stock":
        if y < 210.0:
            return 0.62
        if z < -40.0:
            return 0.8
    if part == "handguard" and y < 640.0:
        return 1.05
    return 1.0


def facts():
    return {
        "muzzle": B.model_point(P.MUZZLE, 0.0, 0.0),
        "lengthM": round(1121.0 / 1000.0, 4),
        "aim": [0.0, -round((P.SIGHT_Z + 35.0) / 1000.0, 4), 0.2839],
        "aimRot": [0.0, 0.0, 0.0],
        "eject": B.model_point(425.0, 12.0, 8.0),
        "rearSight": B.model_point(P.APERTURE_X, 0.0, P.SIGHT_Z),
        "frontSight": B.model_point(P.POST_X, 0.0, P.SIGHT_Z),
        "states": {
            "ready": "every part at rest: bolt closed, operating rod forward, magazine in",
            "fire": "the bolt and the operating rod run back 70 mm and forward",
            "reload": "catch lever pressed, magazine straight down along its rake; the bolt stays back on an empty rifle until the new magazine is in",
        },
    }


VIEWS = [("right", (0.0, 560.0, -60.0), (1, 0, 0), 1160.0, True),
         ("left", (0.0, 560.0, -60.0), (-1, 0, 0), 1160.0, True),
         ("rec_right", (0.0, 400.0, -20.0), (1, 0, 0), 260.0, True),
         ("rec_left", (0.0, 400.0, -20.0), (-1, 0, 0), 260.0, True),
         ("shooter", (0.0, 390.0, 5.0), (-0.42, -0.85, 0.46), 330.0, False),
         ("fore", (0.0, 640.0, -10.0), (-0.75, 0.25, 0.45), 420.0, False),
         ("front", (0.0, 1010.0, 0.0), (0.75, 0.6, 0.25), 260.0, False),
         ("stock", (0.0, 170.0, -80.0), (0.75, -0.55, 0.3), 460.0, False),
         ("top", (0.0, 420.0, 10.0), (0.0, -0.05, 1.0), 300.0, False)]

if __name__ == "__main__":
    B.main(B.Weapon("TallowDMR", P, (345.0, -35.0), FINISH, facts, hidden_face, seen_bias, VIEWS, low_budget=14200,
                    density=DENSITY, hidden_density=0.8, high_keep=HIGH_KEEP))
