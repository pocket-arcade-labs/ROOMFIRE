"""
The game's first-person view-model camera, in one place for every art tool (fp_preview,
quality_gate, weapon_from_mesh, build_corvin_ar7, hand_poses). tools/ci/repo_checks.py fails if
VIEW_MODEL_FOV no longer equals ArRig.ViewModelFov.

The game runs in landscape only (DECISIONS 85). The view-model camera keeps a fixed vertical field
of view, so a weapon sits at the same place against the bottom edge on every phone and a wider phone
only shows more room at the sides. REVIEW_SIZE is a 19.5:9 phone on its side (iPhone 12 to 16, most
current Androids) and REFERENCE_ASPECT its aspect: hip poses are framed for it. On a narrower screen
ViewModelMotion scales the hip x by min(1, aspect / REFERENCE_ASPECT), so the weapon lands on the
same fractions of the screen there; NARROW_ASPECT is the 16:9 phone, the narrowest the game designs
for, where the gate and the review boards check that framing too.

Hip poses are solved from where the trigger should land on the screen rather than typed in metres:
a fraction of the half-extents of the reference screen (x right, y up; -1 is the bottom edge) at a
depth in metres, plus Unity euler angles. A weapon config ("hip_screen" [x, y, depth], "hip_rot"
[pitch, yaw, roll]) can differ from its class's target; hip_for(config) is the one solve every
builder and the rig-only stage use, so a rig file's hip and hipRot always come from a tool. The aim
pose does not depend on any of this: it puts the sights on the centre ray at any field of view and
aspect.
"""
import math

VIEW_MODEL_FOV = 30.0                 # degrees, top to bottom (ArRig.ViewModelFov)
REVIEW_SIZE = (2340, 1080)            # review renders: a 19.5:9 phone in landscape
REFERENCE_ASPECT = 19.5 / 9.0         # the hip poses' screen (ViewModelMotion's reference aspect)
NARROW_ASPECT = 16.0 / 9.0
NARROW_SIZE = (1920, 1080)            # the 16:9 check renders: same height, so the same pixels per degree

# class: (screen x, screen y, depth m) for the trigger on the 19.5:9 reference, and hipRot (pitch,
# yaw, roll) degrees. Side-on hip framing (Phase A, framing audit): the weapon is turned about 9
# degrees in and seen mostly from its left side, so the barrel line runs at 13 to 24 degrees on the
# screen instead of 35 to 39, the handguard reads along its length and the muzzle ends lower right of
# the crosshair (about 20 to 30 % of the half width right of centre), never under it. The trigger is
# below the bottom edge; deeper (0.44 m) than before (0.32) so the whole weapon, sights included,
# stays in frame. The nose is up about 5 degrees so the barrel's line on the screen runs through the
# crosshair: the tracer leaves the muzzle along the barrel (2 to 4 degrees off it on both aspects,
# 16 to 30 with the nose level) and the bore stays 15 degrees or more off the eye's ray on 16:9
# (DECISIONS 105). Per weapon configs adjust it (HaldenPDW4 turns further in; CorvinAR7 sits nearer).
HIP_TARGETS = {
    "long": ((0.95, -1.40, 0.44), (-5.5, -9.0, 4.0)),
    # The pistol further out and higher, turned in: the slide's side, the muzzle and both hands show
    # (the gun hand's knuckles, the support thumb), not the back of the slide.
    "pistol": ((0.42, -0.55, 0.52), (-3.0, -11.0, 4.0)),
}


def half_v(fov=VIEW_MODEL_FOV):
    """tan of half the vertical field of view."""
    return math.tan(math.radians(fov) / 2.0)


def half_h(aspect=REVIEW_SIZE[0] / REVIEW_SIZE[1], fov=VIEW_MODEL_FOV):
    """tan of half the horizontal field of view on a screen of the given width / height."""
    return half_v(fov) * aspect


def hip_from_screen(sx, sy, depth, aspect=REFERENCE_ASPECT, fov=VIEW_MODEL_FOV):
    """Camera-space position (metres, Unity axes) of a point seen at (sx, sy) of the half-extents."""
    return [round(depth * sx * half_h(aspect, fov), 4), round(depth * sy * half_v(fov), 4), round(depth, 4)]


def weapon_class(cfg):
    """"pistol" or "long": the config's "class", else by overall length (a pistol is under 320 mm)."""
    return cfg.get("class") or ("pistol" if float(cfg.get("overall_length_mm", 1000.0)) < 320 else "long")


def hip_for(cfg):
    """(hip, hipRot) for a weapon config: its "hip_screen" / "hip_rot", else its class's target."""
    (sx, sy, depth), rot = HIP_TARGETS[weapon_class(cfg)]
    sx, sy, depth = (float(v) for v in cfg.get("hip_screen", (sx, sy, depth)))
    return hip_from_screen(sx, sy, depth), [float(v) for v in cfg.get("hip_rot", rot)]


def hip_pose(weapon_class_name):
    """(hip, hipRot) for a weapon class ("long" or "pistol") with no per-weapon override."""
    return hip_for({"class": weapon_class_name})


def hip_on_screen(hip, aspect):
    """The hip position ViewModelMotion uses on a screen of this aspect: x scaled in on a screen
    narrower than the reference, so the weapon keeps its place on the screen."""
    k = min(1.0, aspect / REFERENCE_ASPECT)
    return [hip[0] * k, hip[1], hip[2]]
