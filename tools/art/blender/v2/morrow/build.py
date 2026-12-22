"""
MorrowM60R v2 builder: the M60-pattern machine gun in parts. The stages and the options are partbuild.py's
(one folder up); this file holds what is this gun's own: finishes, texel density, the rig file's sights
and states, the look renders.

    <blender python> -I tools/art/blender/v2/morrow/build.py <stages> --out DIR [options, see partbuild.py]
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
    "receiver": "phosphate", "stock": "polymer_furniture", "buttplate": "phosphate", "shoulder_rest": "phosphate", "tunnel": "paint_baked",
    "feed_cover": "paint_baked", "feed_plate": "phosphate_oiled", "tray": "phosphate", "bolt_carrier": "phosphate_oiled", "charging_handle": "phosphate",
    "magazine": "canvas_od", "cases": "brass", "bullets": "copper_jacket", "links": "phosphate_oiled", "grip": "polymer_furniture", "housing": "phosphate",
    "trigger": "black_oxide", "rear_sight": "phosphate", "leaf": "black_oxide", "slide": "black_oxide", "forearm": "polymer_furniture", "liner": "phosphate",
    "shield": "phosphate", "swivel": "black_oxide", "barrel": "phosphate", "gas": "phosphate", "flash_hider": "phosphate", "front_sight": "phosphate",
    "yoke": "phosphate", "legs": "phosphate", "carry_handle": "phosphate", "carry_grip": "polymer_furniture",
}
HIGH_KEEP = {"receiver": 0.4, "stock": 0.45, "forearm": 0.5, "magazine": 0.5, "buttplate": 0.5, "tunnel": 0.5}
# pixels per mm at 2048 before the atlas is scaled to fit: the feed cover, the sight, the belt and the
# shield are what the first-person camera is close to; the butt is behind it, the bandoleer under the frame
DENSITY = {"hero": 5.2, "mid": 3.6, "low": 2.2}


def hidden_face(part, c, n):
    """Faces the player never sees: they keep a low texel density. c, n in the kit frame (mm)."""
    x, y, z = c
    if part == "receiver":
        if abs(x) < 12.7 and 236.1 < y < 403.0:
            return True
        return (z > 6.0 and y < 404.0) or y > 440.9 and z < 8.0 or (z < -39.0 and n[2] < -0.9 and y > 350.0)
    if part == "stock":
        return y < 32.0 and n[1] < -0.8 or (y > 90.5 and n[2] > 0.9) or y > 147.9
    if part == "buttplate":
        return n[1] > 0.9
    if part == "tunnel":
        return z < 7.0 or y > 221.5 or y < 82.7
    if part == "feed_cover":
        return n[2] < -0.9 or (abs(x) < 24.0 and z < 34.0 and y < 330.0)
    if part == "feed_plate":
        return n[2] > 0.9
    if part == "tray":
        return (n[2] < -0.9 and z < 2.0) or (n[0] > 0.9 and x < -40.0)
    if part == "bolt_carrier":
        return z < -4.0
    if part == "magazine":
        return n[0] > 0.9 and x > -60.0 or n[2] < -0.9
    if part == "links":
        return False
    if part == "grip":
        return z > -40.0
    if part == "housing":
        return z > -40.0 or y < 350.4
    if part == "forearm":
        return abs(n[1]) > 0.9 or n[2] > 0.9
    if part == "liner":
        return abs(x) < 24.1 and -14.2 < z < -4.8 and y < 703.0 or (y < 433.2) or (505.0 < y < 507.0)
    if part == "shield":
        return x * x + (z - P.SHIELD_C) ** 2 < 24.6 ** 2 and n[0] * x + n[2] * (z - P.SHIELD_C) < 0
    if part == "barrel":
        return y < 505.0 or y > 997.0
    if part == "gas":
        return y < 712.0
    if part == "flash_hider":
        return x * x + z * z < 36.0 and y < 1090.0
    if part == "yoke":
        return x * x + z * z < 121.0
    if part == "legs":
        return n[0] * x < 0 and abs(n[0]) > 0.8
    if part == "carry_handle":
        return z < 24.0 and abs(x) < 8.0
    return False


def seen_bias(part, c, n):
    """Texel-density factor on what the first-person camera looks at most: the sight, the cover's top, the
    shield's crest and left side; the butt is behind the camera."""
    x, y, z = c
    if part in ("leaf", "slide", "rear_sight"):
        return 1.3
    if part == "feed_cover" and (n[2] > 0.3 or n[0] < -0.5):
        return 1.15
    if part == "shield":
        return 1.0 if n[0] < 0.3 else 0.8
    if part == "receiver":
        if y < 230.0:
            return 0.7
        if n[0] > 0.7:
            return 0.75
        return 1.0
    if part == "stock":
        return 0.8 if y < 60.0 else 1.0
    if part in ("cases", "links", "bullets"):
        return 1.2 if z > -4.0 else 0.7
    return 1.0


def facts():
    return {
        "muzzle": B.model_point(P.MUZZLE, 0.0, 0.0),
        "lengthM": round((1105.0 - 1.7) / 1000.0, 4),
        "aim": [0.0, -round((P.SIGHT_Z + 35.0) / 1000.0, 4), 0.1958],
        "aimRot": [0.0, 0.0, 0.0],
        "gripHand": [0.0, -0.062, -0.068],
        "supportHand": [0.0, -0.011, 0.235],
        "eject": B.model_point(342.0, 23.0, -1.0),
        "rearSight": B.model_point(P.APERTURE_X, 0.0, P.SIGHT_Z),
        "frontSight": B.model_point(P.POST_X, 0.0, P.SIGHT_Z),
        "states": {
            "ready": "every part at rest: bolt held back on the sear, cocking handle forward, cover shut, belt in the tray",
            "fire": "the bolt runs forward 100 mm and back; after the last round it stays forward",
            "reload": "cover up, bandoleer and belt off to the left, a full one on, cover down; an empty gun is cocked with the handle on the right",
        },
    }


VIEWS = [("right", (0.0, 552.0, -30.0), (1, 0, 0), 1160.0, True),
         ("left", (0.0, 552.0, -30.0), (-1, 0, 0), 1160.0, True),
         ("rec_right", (0.0, 360.0, -20.0), (1, 0, 0), 300.0, True),
         ("rec_left", (0.0, 360.0, -20.0), (-1, 0, 0), 300.0, True),
         ("shooter", (0.0, 400.0, 20.0), (-0.42, -0.85, 0.46), 360.0, False),
         ("belt", (-30.0, 370.0, 10.0), (-0.85, 0.1, 0.52), 260.0, False),
         ("fore", (0.0, 610.0, -10.0), (-0.75, 0.25, 0.45), 420.0, False),
         ("front", (0.0, 900.0, -10.0), (0.75, 0.6, 0.25), 460.0, False),
         ("stock", (0.0, 170.0, -20.0), (0.75, -0.55, 0.3), 420.0, False),
         ("top", (0.0, 400.0, 10.0), (0.0, -0.05, 1.0), 340.0, False)]

if __name__ == "__main__":
    B.main(B.Weapon("MorrowM60R", P, (376.0, -35.0), FINISH, facts, hidden_face, seen_bias, VIEWS, low_budget=14800,
                    density=DENSITY, hidden_density=0.8, high_keep=HIGH_KEEP))
