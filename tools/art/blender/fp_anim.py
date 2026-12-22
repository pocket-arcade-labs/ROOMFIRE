"""
The game's procedural first-person animation (DECISIONS 88) in numpy, for fp_preview.py --anim:
a mirror of Roomfire.Core.ViewModelTimeline (timing), WeaponAnimProfile.For (sizes),
WeaponAnimator (weapon offset, moving parts) and ViewModelHands (hand blends and the trigger
finger), so a review render shows the frame the phone shows at that instant. Keep the numbers in
step with those files; a change there that is not made here shows up as a preview that disagrees
with the game.

Spaces are Unity's (metres, x right, y up, z forward): the weapon offset in camera space, parts
and hands in the weapon's model space.

    anim = fp_anim.State(kind, t, weapon_class, parts)   kind: fire | reload | reload-empty | inspect
    anim.offset()        -> (camera-space position, euler degrees) added over the hip/aim pose
    anim.part_amounts()  -> {part name: amount 0..1 of its travel} (magazine: see magazine_displacement)
    anim.hands(pose_set, bones, parents, heads, quat_matrix) -> {"R": (D, P), "L": (D, P)} per-bone rotations and heads
"""
import json
import math
import os

import numpy as np

# ViewModelTimeline constants.
BOLT_BACK_SHARE = 0.35
MAX_BOLT_CYCLE = 0.075
TRIGGER_HOLD, TRIGGER_RELEASE = 0.05, 0.09
MAG_RELEASE_AT = 0.15
MAG_OUT_START, MAG_OUT_END = 0.18, 0.27
AWAY_START, AWAY_OUT, AWAY_BACK, AWAY_END = 0.26, 0.36, 0.40, 0.50
MAG_IN_START, MAG_SEATED = 0.50, 0.58
CHARGE_HAND_START, CHARGE_HAND_ON = 0.62, 0.70
CHARGE_PULL_START, CHARGE_PULLED, CHARGE_RELEASE, CHARGE_HOME = 0.71, 0.76, 0.78, 0.80
CHARGE_HAND_OFF, CHARGE_HAND_HOME = 0.84, 0.94
CHARGE_LOWER = 0.8                      # WeaponAnimator.ChargeLower
PARTS_LOWER_START, PARTS_LOWER_END = 0.66, 0.84
BELT_COCK_START, BELT_COCKED = 0.03, 0.07
COVER_HAND_START, COVER_HAND_ON, COVER_LIFT, COVER_UP = 0.02, 0.11, 0.12, 0.21
BELT_HAND_ON, BELT_OUT_START, BELT_OUT_END = 0.31, 0.33, 0.41
BELT_AWAY_START, BELT_AWAY_OUT, BELT_AWAY_BACK, BELT_AWAY_END = 0.40, 0.48, 0.52, 0.60
BELT_IN_START, BELT_SEATED = 0.60, 0.68
COVER_HAND_BACK, COVER_DROP, COVER_SHUT = 0.765, 0.775, 0.835
COVER_HAND_OFF, BELT_HAND_HOME = 0.855, 0.97
COVER_GRAB = 0.18                       # WeaponAnimator.CoverGrab
PUMP_BACK_START, PUMP_BACK, PUMP_FORWARD_START, PUMP_HOME = 0.26, 0.39, 0.44, 0.55      # seconds after a shot
PUMP_EJECT = 0.37
RELOAD_PUMP_AT, PUMP_SHELLS_END = 0.76, 0.58

CLASS_OF = {"WaspVK9": "Sidearm", "HaldenPDW4": "Smg", "CorvinAR7": "AssaultRifle",
            "Bastion12": "Shotgun", "TallowDMR": "Marksman", "MorrowM60R": "Lmg"}
TRIGGER_BONES = {"index_01_R": 0.45, "index_02_R": 1.0, "index_03_R": 0.7}


def smooth01(x):
    if x <= 0:
        return 0.0
    if x >= 1:
        return 1.0
    return x * x * (3 - 2 * x)


def ramp(t, a, b):
    return (1.0 if t >= b else 0.0) if b <= a else smooth01((t - a) / (b - a))


def window(t, a, b, c, d):
    return ramp(t, a, b) * (1 - ramp(t, c, d))


def spike(t, c, w):
    x = 1 - abs(t - c) / w
    return 0.0 if x <= 0 else x * x


def reload(t, parts, empty, pump=False, belt=False):
    p = dict(weapon=0.0, kick=0.0, hand_to_mag=0.0, hand_to_charge=0.0, hand_away=0.0, mag_slide=0.0,
             mag_away=0.0, mag_release=0.0, charge=0.0, bolt_open=0.0, bolt_catch=0.0, pump=0.0, cover=0.0, hand_to_cover=0.0)
    if t <= 0 or t >= 1:
        return p
    if pump and empty:
        p["weapon"] = ramp(t, 0.06, 0.24) * (1 - ramp(t, 0.54, 0.72))
        p["hand_away"] = window(t, 0, 0.16, 0.61, 0.745)
        p["pump"] = window(t, RELOAD_PUMP_AT - 0.012, RELOAD_PUMP_AT + 0.028, RELOAD_PUMP_AT + 0.046, RELOAD_PUMP_AT + 0.082)
        p["kick"] = spike(t, 0.27, 0.06) * -0.5 - 0.6 * window(t, 0.27, 0.35, 0.50, 0.58) + 0.6 * spike(t, RELOAD_PUMP_AT + 0.09, 0.05)
        return p
    if not parts:
        p["weapon"] = ramp(t, 0.06, 0.24) * (1 - ramp(t, 0.76, 0.94))
        p["hand_away"] = window(t, 0, 0.16, 0.84, 1)
        p["kick"] = spike(t, 0.30, 0.06) * -0.5 - 0.6 * window(t, 0.30, 0.38, 0.56, 0.64) + spike(t, 0.64, 0.06)
        return p
    if belt:
        p["weapon"] = ramp(t, 0, 0.12) * (1 - ramp(t, COVER_SHUT, BELT_HAND_HOME))
        p["hand_to_cover"] = (window(t, COVER_HAND_START, COVER_HAND_ON, COVER_UP, BELT_HAND_ON)
                              + window(t, BELT_SEATED, COVER_HAND_BACK, COVER_HAND_OFF, BELT_HAND_HOME))
        p["hand_to_mag"] = window(t, COVER_HAND_ON, COVER_UP, COVER_HAND_BACK, COVER_SHUT)
        p["cover"] = window(t, COVER_LIFT, COVER_UP, COVER_DROP, COVER_SHUT)
        p["mag_slide"] = ramp(t, BELT_OUT_START, BELT_OUT_END) * (1 - ramp(t, BELT_IN_START, BELT_SEATED))
        p["mag_away"] = window(t, BELT_AWAY_START, BELT_AWAY_OUT, BELT_AWAY_BACK, BELT_AWAY_END)
        p["kick"] = (spike(t, COVER_UP, 0.04) * -0.3 + spike(t, BELT_OUT_START + 0.02, 0.05) * -0.5
                     + spike(t, BELT_SEATED, 0.05) * 0.7 + spike(t, COVER_SHUT, 0.05) * 0.9)
        if empty:
            p["bolt_open"] = 1 - ramp(t, BELT_COCK_START, BELT_COCKED)
        return p
    p["weapon"] = ramp(t, 0, 0.14) * (1 - ramp(t, PARTS_LOWER_START, PARTS_LOWER_END))
    p["mag_release"] = window(t, MAG_RELEASE_AT, MAG_RELEASE_AT + 0.03, MAG_OUT_START + 0.04, MAG_OUT_START + 0.07)
    p["mag_slide"] = ramp(t, MAG_OUT_START, MAG_OUT_END) * (1 - ramp(t, MAG_IN_START, MAG_SEATED))
    p["mag_away"] = window(t, AWAY_START, AWAY_OUT, AWAY_BACK, AWAY_END)
    p["kick"] = spike(t, MAG_OUT_START + 0.02, 0.05) * -0.5 + spike(t, MAG_SEATED, 0.05)
    if empty:
        p["hand_to_mag"] = ramp(t, 0.02, 0.15) * (1 - ramp(t, CHARGE_HAND_ON, CHARGE_HAND_OFF))
        p["hand_to_charge"] = window(t, CHARGE_HAND_START, CHARGE_HAND_ON, CHARGE_HAND_OFF, CHARGE_HAND_HOME)
        p["charge"] = window(t, CHARGE_PULL_START, CHARGE_PULLED, CHARGE_RELEASE, CHARGE_HOME)
        p["bolt_catch"] = 1 - ramp(t, CHARGE_PULLED, CHARGE_RELEASE)
        p["bolt_open"] = max(1 - ramp(t, CHARGE_RELEASE, CHARGE_HOME), p["charge"])
        p["kick"] += spike(t, CHARGE_HOME, 0.04) * 0.6
    else:
        p["hand_to_mag"] = ramp(t, 0.02, 0.15) * (1 - ramp(t, PARTS_LOWER_END, CHARGE_HAND_HOME))
    return p


def inspect(t):
    if t <= 0 or t >= 1:
        return 0.0, 0.0
    turn = ramp(t, 0, 0.28) * (1 - ramp(t, 0.72, 1))
    wobble = math.sin(t * math.pi * 3) * window(t, 0.2, 0.35, 0.6, 0.75)
    return turn, wobble


def profile(cls):
    """WeaponAnimProfile.For(cls)."""
    p = dict(reload_offset=(-0.10, 0.10, 0.06), reload_euler=(-2, -14, -30), kick_euler=(-2.5, 0, 1.5),
             hand_away=(-0.06, -0.24, -0.10), mag_away=(-0.07, -0.20, -0.06), hand_arc=(-0.025, -0.05, 0),
             inspect_offset=(-0.08, 0.06, 0.03), inspect_euler=(-4, -25, -6), inspect_seconds=2.6,
             trigger_curl=9.0)
    if cls == "Sidearm":
        p.update(reload_offset=(-0.11, 0.12, 0.09), reload_euler=(-24, -11, -30), inspect_euler=(-4, 40, -8),
                 inspect_offset=(-0.06, 0.07, -0.04), inspect_seconds=2.2, trigger_curl=11.0)
    elif cls == "Smg":
        p.update(hand_away=(-0.03, -0.12, -0.07))
    elif cls == "Marksman":
        p.update(hand_away=(-0.03, -0.09, -0.12))
    elif cls == "Shotgun":
        p.update(hand_away=(-0.02, -0.07, -0.24), inspect_seconds=3.0)
    elif cls == "Lmg":
        p.update(reload_offset=(-0.08, 0.08, 0.10), hand_away=(-0.05, -0.06, -0.26), inspect_seconds=3.0)
    if os.environ.get("FP_ANIM_PROFILE"):                     # tuning: {"reload_euler": [..], ...}
        p.update(json.loads(os.environ["FP_ANIM_PROFILE"]))
    return {k: np.array(v, float) if isinstance(v, (tuple, list)) else v for k, v in p.items()}


def axis_angle(axis, deg):
    """Rotation matrix about axis by deg, by the numbers (UnityEngine.Quaternion.AngleAxis's matrix)."""
    a = np.asarray(axis, float)
    a = a / np.linalg.norm(a)
    t = math.radians(deg)
    k = np.array([[0, -a[2], a[1]], [a[2], 0, -a[0]], [-a[1], a[0], 0]])
    return np.eye(3) + math.sin(t) * k + (1 - math.cos(t)) * (k @ k)


def slerp(qa, qb, w):
    qa, qb = np.asarray(qa, float), np.asarray(qb, float)
    d = float(np.dot(qa, qb))
    if d < 0:
        qb, d = -qb, -d
    if d > 0.9995:
        q = qa + w * (qb - qa)
        return q / np.linalg.norm(q)
    th = math.acos(min(1.0, d))
    return (math.sin((1 - w) * th) * qa + math.sin(w * th) * qb) / math.sin(th)


class State:
    def __init__(self, kind, t, cls, parts):
        """kind: fire | reload | reload-empty | inspect; t: 0..1 of the reload or inspect, seconds after
        the shot for fire. parts: the weapon's rig.json parts (moving ones have "move")."""
        assert kind in ("fire", "reload", "reload-empty", "inspect"), kind
        self.kind, self.t, self.prof = kind, t, profile(cls)
        self.parts = {p["name"]: p for p in parts if p.get("move")}
        self.parts_reload = "magazine" in self.parts and ("bolt_carrier" in self.parts or "slide" in self.parts)
        pump_gun = "forend" in self.parts
        self.belt = "feed_cover" in self.parts and self.parts_reload
        self.r = (reload(t, self.parts_reload, kind == "reload-empty", pump_gun, self.belt) if kind.startswith("reload")
                  else reload(-1, False, False))
        # a pump gun's stroke after a shot (ViewModelTimeline.PumpStroke at the shotgun's own rate)
        self.pump = self.r["pump"]
        if pump_gun and kind == "fire":
            self.pump = window(t, PUMP_BACK_START, PUMP_BACK, PUMP_FORWARD_START, PUMP_HOME)
        self.turn, self.wobble = inspect(t) if kind == "inspect" else (0.0, 0.0)
        self.trigger = 1.0 if kind == "fire" and t <= TRIGGER_HOLD + TRIGGER_RELEASE else 0.0

    def offset(self):
        a, r = self.prof, self.r
        # The charging handle is pulled with the rifle back down near the hip: raised, the reaching
        # forearm would fill the view (WeaponAnimator.ChargeLower).
        w = r["weapon"] * (1 - CHARGE_LOWER * r["hand_to_charge"])
        pos = a["reload_offset"] * w + a["inspect_offset"] * self.turn
        eul = (a["reload_euler"] * w + a["kick_euler"] * r["kick"] + a["inspect_euler"] * self.turn
               + np.array([1.5 * self.wobble, 2 * self.wobble, 0.0]) + np.array([1.1, 0.5, -1.6]) * self.pump)
        return pos + np.array([0.0, -0.003, -0.009]) * self.pump, eul

    def forend_displacement(self):
        f = self.parts.get("forend")
        if f is None:
            return np.zeros(3)
        ax = np.array(f["axis"], float)
        return ax / np.linalg.norm(ax) * f["travel"] * self.pump

    def magazine_displacement(self):
        m = self.parts.get("magazine")
        if m is None:
            return np.zeros(3)
        ax = np.array(m["axis"], float)
        return ax / np.linalg.norm(ax) * m["travel"] * self.r["mag_slide"] + self.prof["mag_away"] * self.r["mag_away"]

    def charge_displacement(self):
        c = self.parts.get("charging_handle")
        if c is None:
            return np.zeros(3)
        ax = np.array(c["axis"], float)
        return ax / np.linalg.norm(ax) * c["travel"] * self.r["charge"]

    def cover_displacement(self):
        """The feed cover's free end, COVER_GRAB behind the hinge (WeaponAnimator.CoverDisplacement)."""
        c = self.parts.get("feed_cover")
        if c is None:
            return np.zeros(3)
        lid = np.array([0.0, 0.0, -COVER_GRAB])
        return axis_angle(c["axis"], c["travel"] * self.r["cover"]) @ lid - lid

    def part_amounts(self):
        """Amount (0..1 of travel) per moving part, as WeaponAnimator.ApplyParts sets them."""
        r = self.r
        reloading = self.kind.startswith("reload")
        bolt = 1.0 if self.kind == "fire" and self.t <= MAX_BOLT_CYCLE else (r["bolt_open"] if reloading else 0.0)
        # a pistol: the slide is the bolt, the barrel goes back with it until it unlocks
        barrel, slide = self.parts.get("barrel"), self.parts.get("slide")
        unlock = min(1.0, bolt * slide["travel"] / barrel["travel"]) if barrel and slide else 0.0
        return {"bolt_carrier": bolt, "slide": bolt, "barrel": unlock, "charging_handle": r["charge"], "trigger": self.trigger,
                "bolt_catch": r["bolt_catch"], "slide_stop": r["bolt_catch"], "mag_release": r["mag_release"],
                "dust_cover": 1.0 if self.kind != "inspect" else 0.0, "forend": self.pump, "bolt": self.pump, "elevator": self.pump,
                "feed_cover": r["cover"]}

    def part_transform(self, name):
        """(3x3 rotation, translation) of a part in model space: x -> R x + t."""
        p = self.parts[name]
        if name == "magazine":
            return np.eye(3), self.magazine_displacement()
        amount = self.part_amounts().get(name, 0.0)
        ax = np.array(p["axis"], float)
        if p["move"] == "rotate":
            R = axis_angle(ax, p["travel"] * amount)
            piv = np.array(p["pivot"], float)
            return R, piv - R @ piv
        return np.eye(3), ax / np.linalg.norm(ax) * p["travel"] * amount

    def hands(self, poses, bones, parents, heads, quat_matrix):
        """Per side, (D, P) dicts of the posed bones, as ViewModelHands.Apply poses them."""
        a, r = self.prof, self.r
        out = {}
        mag, charge = poses.get("reload_magazine_L"), poses.get("reload_charge_L")

        def follow(pz):
            f = pz.get("follows") if pz else None
            if f == "magazine":
                return self.magazine_displacement()
            if f == "charging_handle":
                return self.charge_displacement()
            if f == "feed_cover":
                return self.cover_displacement()
            return np.zeros(3)

        # Without moving parts the support hand goes to its magazine pose (follows nothing) while HandAway
        # is up; with none it drops away by the profile's hand_away offset.
        to_mag = r["hand_to_mag"] if self.parts_reload else r["hand_away"]
        for side, base in (("R", poses["grip_R"]), ("L", poses.get("support_L"))):
            if base is None:
                continue
            wb = to_mag if (side == "L" and mag) else 0.0
            wc = max(r["hand_to_charge"], r["hand_to_cover"]) if (side == "L" and charge) else 0.0
            fa = "forearm_" + side
            forearm = np.array(base["bones"][fa]["position"], float)
            if wb > 0:
                forearm = forearm + (np.array(mag["bones"][fa]["position"]) + follow(mag) - forearm) * wb
            if wc > 0:
                forearm = forearm + (np.array(charge["bones"][fa]["position"]) + follow(charge) - forearm) * wc
            if side == "L":
                forearm = forearm + a["hand_arc"] * (math.sin(wb * math.pi) * (1 - wc) + math.sin(wc * math.pi))
                if not mag:
                    forearm = forearm + a["hand_away"] * to_mag
                forearm = forearm + self.forend_displacement() * (1 - wb)
            curl = a["trigger_curl"] * self.trigger if side == "R" else 0.0
            blend, final, D, P = {}, {}, {}, {}
            for b in bones:
                if not b.endswith("_" + side):
                    continue
                q = np.array(base["bones"][b]["delta"], float)
                if wb > 0:
                    q = slerp(q, mag["bones"][b]["delta"], wb)
                if wc > 0:
                    q = slerp(q, charge["bones"][b]["delta"], wc)
                blend[b] = q
                d = quat_matrix(q)
                pa = parents[b]
                final[b] = final[pa] @ quat_matrix(blend[pa]).T @ d if pa else d
                if b in TRIGGER_BONES and curl:
                    final[b] = final[b] @ axis_angle([1, 0, 0], curl * TRIGGER_BONES[b])
                D[b] = final[b]
                P[b] = forearm if not pa else P[pa] + final[pa] @ (np.array(heads[b]) - np.array(heads[pa]))
            out[side] = (D, P)
        return out
