"""
The game's first-person view-model camera, in one place for every art tool (fp_preview,
quality_gate, weapon_from_mesh, build_corvin_ar7). tools/ci/repo_checks.py fails if VIEW_MODEL_FOV
no longer equals ArRig.ViewModelFov.

The game runs in landscape only (DECISIONS 85). The view-model camera keeps a fixed vertical field
of view, so a weapon sits at the same place against the bottom edge on every phone and a wider phone
only shows more room at the sides. REVIEW_SIZE is a 19.5:9 phone on its side (iPhone 12 to 16, most
current Androids); NARROW_ASPECT is the 16:9 phone, the narrowest the game supports, where the
weapon has the least room.

Hip poses are solved from where the trigger should land on the screen rather than typed in metres:
a fraction of the half-extents (x right, y up; -1 is the bottom edge) at a depth in metres, on the
narrow phone, plus Unity euler angles. The aim pose does not depend on any of this: it puts the
sights on the centre ray at any field of view and aspect.
"""
import math

VIEW_MODEL_FOV = 30.0                 # degrees, top to bottom (ArRig.ViewModelFov)
REVIEW_SIZE = (2340, 1080)            # review renders: a 19.5:9 phone in landscape
NARROW_ASPECT = 16.0 / 9.0

# class: (screen x, screen y, depth m) for the trigger, and hipRot (pitch, yaw, roll) degrees.
# Chosen from fp_preview renders at 26, 30 and 34 degrees over the room photo (DECISIONS 85): the
# trigger sits below the bottom edge, so the weapon comes up from the lower right with its top line
# a little under the middle of the screen and the muzzle pointing in towards the crosshair.
# A weapon config may set "hip_screen" [x, y, depth] and "hip_rot" to differ (MorrowM60R's tall
# feed cover sits lower and further out).
HIP_TARGETS = {
    "long": ((0.80, -1.50, 0.32), (-2.0, -5.0, 5.0)),
    # Higher than a long gun's: the grip hand's knuckles and the support thumb must be on screen,
    # or the pistol floats with no hand at all (item 9 review).
    "pistol": ((0.55, -0.62, 0.36), (-3.0, -6.0, 3.0)),
}


def half_v(fov=VIEW_MODEL_FOV):
    """tan of half the vertical field of view."""
    return math.tan(math.radians(fov) / 2.0)


def half_h(aspect=REVIEW_SIZE[0] / REVIEW_SIZE[1], fov=VIEW_MODEL_FOV):
    """tan of half the horizontal field of view on a screen of the given width / height."""
    return half_v(fov) * aspect


def hip_from_screen(sx, sy, depth, aspect=NARROW_ASPECT, fov=VIEW_MODEL_FOV):
    """Camera-space position (metres, Unity axes) of a point seen at (sx, sy) of the half-extents."""
    return [round(depth * sx * half_h(aspect, fov), 4), round(depth * sy * half_v(fov), 4), round(depth, 4)]


def hip_pose(weapon_class):
    """(hip, hipRot) for a weapon class ("long" or "pistol")."""
    (sx, sy, depth), rot = HIP_TARGETS.get(weapon_class, HIP_TARGETS["long"])
    return hip_from_screen(sx, sy, depth), [float(v) for v in rot]
