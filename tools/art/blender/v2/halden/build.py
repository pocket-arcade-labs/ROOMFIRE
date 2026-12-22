"""
HaldenPDW4 v2 builder: the MP5A3-pattern submachine gun in parts. The stages and the options are
partbuild.py's (one folder up); this file holds what is this gun's own: finishes, texel density, the rig
file's sights and states, the look renders.

    <blender python> -I tools/art/blender/v2/halden/build.py <stages> --out DIR [options, see partbuild.py]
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
    "receiver": "paint_baked", "endcap": "paint_baked", "lever": "paint_baked", "struts": "paint_baked",
    "butt": "rubber", "lower": "polymer_furniture", "trigger": "paint_baked", "selector": "polymer_furniture",
    "pins": "black_oxide", "mag_release": "black_oxide", "paddle": "black_oxide", "magazine": "phosphate", "round": "brass",
    "bolt_carrier": "bare_steel", "cocktube": "paint_baked", "charging_handle": "polymer_furniture", "handguard": "polymer_furniture",
    "front_sight": "paint_baked", "barrel": "phosphate", "flash_hider": "phosphate", "rear_sight": "paint_baked", "drum": "black_oxide",
}
HIGH_KEEP = {"receiver": 0.4, "butt": 0.5, "lower": 0.4, "handguard": 0.4, "magazine": 0.5, "endcap": 0.5}
# pixels per mm at 2048 before the atlas is scaled to fit: the receiver, the sights and the handguard's near
# side are what the first-person camera is close to; the stock ends up behind it
DENSITY = {"hero": 5.6, "mid": 4.2, "low": 2.6}


def hidden_face(part, c, n):
    """Faces the player never sees: they keep a low texel density. c, n in the kit frame (mm)."""
    x, y, z = c
    if part == "receiver":
        if y < 257.9 or y > 479.0:
            return True
        return abs(x) < 14.2 and 11.0 < z < 38.2 and 317.0 < y < 445.0 and (x * n[0] + (z - 24.0) * n[2]) < 0 or \
            (abs(x) < 12.6 and z < 11.5 and 404.0 < y < 446.0 and abs(n[2]) < 0.9)
    if part == "lower":
        return z > -14.5
    if part == "struts":
        return y > 212.0
    if part == "cocktube":
        return y < 479.0 or (z < 24.0 and 484.0 < y < 624.0)
    if part == "handguard":
        return x * x + (z - 29.4) ** 2 < 88.0 or y < 483.9
    if part == "barrel":
        return y < 640.0 or y > 645.6
    if part == "flash_hider":
        return x * x + z * z < 70.0 and y < 733.0
    if part == "bolt_carrier":
        return x < 5.0 or y < 380.0 or y > 424.0
    if part == "magazine":
        return z > -44.0
    if part == "endcap":
        return y > 257.5
    if part == "drum":
        return False
    return False


def seen_bias(part, c, n):
    """Texel-density factor on what the first-person camera looks at most: the sights, the receiver's
    top and left side."""
    x, y, z = c
    if part in ("drum", "rear_sight"):
        return 1.5
    if part == "receiver" and z > 24.0:
        return 1.25
    if part == "receiver" and x > 0 and z < 24.0:
        return 0.85
    if part == "endcap" and z > 9.0:
        return 1.2
    return 1.0


def facts():
    return {
        "muzzle": B.model_point(P.MUZZLE, 0.0, 0.0),
        "lengthM": round((P.MUZZLE + 0.6) / 1000.0, 4),
        "aim": [0.0, -round((P.SIGHT_Z + 35.0) / 1000.0, 4), 0.306],
        "eject": B.model_point(402.0, 18.0, 21.0),
        "gripHand": [0.0, -0.0606, -0.0625],       # the web of the hand up under the lower's tail
        "rearSight": B.model_point(P.DRUM_X - 9.0, 0.0, P.SIGHT_Z),
        "frontSight": B.model_point(P.POST_X, 0.0, P.SIGHT_Z),
        "states": {
            "ready": "every part at rest: bolt closed, cocking handle forward, selector on S",
            "fire": "the bolt runs back 74 mm and forward; the cocking handle stays where it is",
            "reload": "paddle pressed, magazine down and forward along its rake; the cocking handle back 60 mm and let go",
        },
    }


VIEWS = [("right", (0.0, 338.0, -70.0), (1, 0, 0), 720.0, True),
         ("left", (0.0, 338.0, -70.0), (-1, 0, 0), 720.0, True),
         ("rec_right", (0.0, 330.0, 0.0), (1, 0, 0), 260.0, True),
         ("rec_left", (0.0, 400.0, 0.0), (-1, 0, 0), 300.0, True),
         ("shooter", (0.0, 380.0, 10.0), (-0.42, -0.85, 0.46), 330.0, False),
         ("fore", (0.0, 560.0, 10.0), (-0.75, 0.25, 0.45), 300.0, False),
         ("front", (0.0, 610.0, 10.0), (0.7, 0.7, 0.2), 200.0, False),
         ("stock", (0.0, 120.0, -20.0), (0.75, -0.55, 0.3), 330.0, False),
         ("top", (0.0, 400.0, 20.0), (0.0, -0.05, 1.0), 330.0, False)]

if __name__ == "__main__":
    B.main(B.Weapon("HaldenPDW4", P, (344.0, -35.0), FINISH, facts, hidden_face, seen_bias, VIEWS, low_budget=14000,
                    density=DENSITY, hidden_density=0.9, high_keep=HIGH_KEEP))
