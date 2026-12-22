"""
Bastion12 v2 builder: the 590A1-pattern pump shotgun in parts. The stages and the options are
partbuild.py's (one folder up); this file holds what is the shotgun's own: finishes, texel density, the
rig file's sights and states, the look renders.

    <blender python> -I tools/art/blender/v2/bastion/build.py <stages> --out DIR [options, see partbuild.py]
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

HIGH_KEEP = {"receiver": 0.4, "stock": 0.5, "pad": 0.5, "forend": 0.5, "barrel": 0.3, "shield": 0.5, "lugs": 0.5}
# pixels per mm at 2048 before the atlas is scaled to fit: the receiver and the sights are what the
# first-person camera is close to; the shield and the forend lie half a metre further; the stock is behind it
DENSITY = {"hero": 5.6, "mid": 4.2, "low": 2.5}


def hidden_face(part, c, n):
    """Faces the player never sees: they keep a low texel density. c, n in the kit frame (mm)."""
    x, y, z = c
    r = (x * x + z * z) ** 0.5
    if part == "receiver":
        return abs(x) < 14.6 and -34.0 < z < 7.0 and 325.0 < y < 514.0        # the inside
    if part == "shield":
        return r < 14.2 and (x * n[0] + z * n[2]) < 0
    if part == "barrel":
        return y < 514.0 or (r < 9.6 and y < 1030.0) or (z > 0.0 and 530.0 < y < 870.0)
    if part == "tube":
        return y < 514.0 or 640.0 < y < 815.0 or 889.0 < y < 912.0
    if part == "bolt":
        return x < 8.0
    if part == "forend":
        return r < 14.0
    if part == "stock":
        return abs(n[1]) > 0.8 and y > 300.0
    if part == "bars":
        return y < 514.0
    return False


def seen_bias(part, c, n):
    """Texel-density factor on what the first-person camera looks at most: the sights, the receiver's
    top and rear."""
    x, y, z = c
    if part in ("aperture", "front_sight"):
        return 1.9
    if part in ("rear_sight", "safety"):
        return 1.5
    if part == "receiver" and z > 3.0:
        return 1.25
    if part == "stock" and y > 235.0:
        return 1.35
    return 1.0


FINISH = {"receiver": "anod_hardcoat", "housing": "anod_hardcoat", "trigger": "black_oxide", "release": "phosphate", "safety": "anod_hardcoat",
          "bolt": "bare_steel", "elevator": "phosphate_oiled", "barrel": "phosphate", "shield": "phosphate", "clamp": "phosphate",
          "screws": "black_oxide", "tube": "phosphate", "lugs": "phosphate", "cap": "phosphate", "forend": "polymer_furniture",
          "bars": "phosphate_oiled", "stock": "polymer_furniture", "pad": "rubber", "stud": "black_oxide", "rear_sight": "phosphate",
          "aperture": "phosphate", "front_sight": "phosphate"}


def facts():
    return {
        "muzzle": B.model_point(P.MUZZLE, 0.0, 0.0),
        "lengthM": 1.0514,
        "front": round((1051.4 - 356.0) / 1000.0, 4),      # the magazine cap's sling stud, 10 mm ahead of the muzzle
        "rearSight": B.model_point(P.REAR_SIGHT_X, 0.0, P.SIGHT_Z),
        "frontSight": B.model_point(1010.4, 0.0, P.SIGHT_Z),
        "states": {
            "ready": "every part at rest: forend forward, bolt closed, safety forward (fire)",
            "pump": "forend back 96 mm with the bolt 78 mm behind it, the hull out of the port at the back; forward again, "
                    "the elevator lifting a shell on the way",
            "safe": "safety back 6 mm along the tang",
        },
    }


VIEWS = [("right", (0.0, 520.0, -60.0), (1, 0, 0), 1090.0, True),
         ("left", (0.0, 520.0, -60.0), (-1, 0, 0), 1090.0, True),
         ("rec_right", (0.0, 420.0, -28.0), (1, 0, 0), 260.0, True),
         ("rec_left", (0.0, 420.0, -28.0), (-1, 0, 0), 260.0, True),
         ("shooter", (0.0, 430.0, 0.0), (0.42, -0.85, 0.46), 330.0, False),
         ("fore", (0.0, 740.0, -20.0), (0.75, 0.25, 0.45), 330.0, False),
         ("front", (0.0, 960.0, -20.0), (0.7, 0.7, 0.2), 240.0, False),
         ("stock", (0.0, 170.0, -80.0), (0.75, -0.55, 0.3), 420.0, False),
         ("under", (0.0, 430.0, -40.0), (0.55, 0.35, -0.75), 260.0, False)]

if __name__ == "__main__":
    B.main(B.Weapon("Bastion12", P, (356.0, -35.0), FINISH, facts, hidden_face, seen_bias, VIEWS, low_budget=14000,
                    density=DENSITY, hidden_density=0.9, high_keep=HIGH_KEEP))
