#!/usr/bin/env python3
"""Writes every sound of the game: python3 tools/audio/make.py [name ...] (numpy and scipy).

    Assets/Roomfire/Resources/Audio/<name>.wav      effects, by the names GameSounds asks for; several takes are <name>_1, _2 ...
    Assets/Roomfire/Resources/Music/Recap.wav       the recap's music

The mix is here and not in the game's code: each file is written at its own level under the guns, so a clip
plays at volume 1. Without names everything is written; the same code writes the same samples.
"""
import os
import sys
import wave

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import dsp  # noqa: E402
import music  # noqa: E402
import ui  # noqa: E402
import weapons  # noqa: E402
import world  # noqa: E402

ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "Assets", "Roomfire", "Resources")
# Our table's names, the game's (Roomfire.Core.WeaponClass), the takes that came out best, and dB against the rifle.
GUNS = {"Sidearm": ("Sidearm", (9, 7, 6, 1), -1.5), "Smg": ("Smg", (3, 16, 10, 7), -2.0), "Assault": ("AssaultRifle", (14, 13, 12, 11), 0.0),
        "Shotgun": ("Shotgun", (2, 15, 6, 5), 1.0), "Marksman": ("Marksman", (14, 9, 15, 10), 1.0), "Lmg": ("Lmg", (15, 16, 14, 13), 0.0)}
KINDS = ("Skitter", "Warden", "Breacher")
GUN = -10.0     # loudness of the rifle (dsp.loudness); everything else hangs under it
TOP = 0.94      # no sample over this


def cue_level(db):
    """The cue sheet's dB as a distance under the guns: a press (-24) is 18 under, a room sting (-10) is 10."""
    return -10 + (db + 10) * 8 / 14


def sounds():
    """name: (how to make it, dB under the rifle)."""
    out = {}

    def takes(name, make, count, db):
        for i in range(1, count + 1):
            out[f"{name}_{i}"] = ((lambda i=i: make(i)), db)

    for cls, (name, best, db) in GUNS.items():
        for i, take in enumerate(best, 1):
            out[f"shot_{name}_{i}"] = ((lambda cls=cls, take=take: weapons.shot(cls, take)), db)
        for part, make, level in (("magout", weapons.mag_out, -17), ("magin", weapons.mag_in, -12), ("boltback", weapons.bolt_back, -15), ("bolthome", weapons.bolt_home, -11), ("dry", weapons.dry, -15)):
            out[f"{part}_{name}"] = ((lambda make=make, cls=cls: make(cls)), level)
    takes("shellin", weapons.shell_in, 3, -14)
    out["coveropen"] = (weapons.cover_open, -15)
    out["covershut"] = (weapons.cover_shut, -10)
    out["pump"] = (lambda: dsp.at(0.5, [(0, weapons.pump(dsp.rng("pump"), 0).mean(1), 1), (0.17, weapons.pump(dsp.rng("pump"), 1).mean(1), 1)]), -9)
    takes("casing", weapons.casing, 4, -27)
    takes("shell", lambda i: weapons.casing(i, True), 2, -25)

    takes("plaster", world.plaster, 3, -8)
    takes("hard", world.hard, 3, -9)
    takes("metal", world.metal, 4, -8)
    takes("weak", lambda i: world.metal(i, True), 2, -7)
    takes("armour", world.armour, 3, -6)
    takes("armourbreak", world.armour_break, 2, -2)
    takes("ceramic", world.ceramic, 3, -17)
    takes("scrapheavy", lambda i: world.scrap(i, True), 3, -12)
    takes("scraplight", lambda i: world.scrap(i, False), 3, -17)
    takes("burst", world.burst, 3, 0)
    for kind in KINDS:
        out["wake_" + kind] = ((lambda kind=kind: world.wake(kind)), -9)
        out["loop_" + kind] = ((lambda kind=kind: world.loop(kind)), -16)
    takes("step_Skitter", lambda i: world.step("Skitter", i), 4, -20)
    takes("step_Breacher", lambda i: world.step("Breacher", i), 4, -7)
    takes("tread", world.tread, 5, -25)
    takes("wardenshot", world.warden_shot, 2, -5)
    out["bite"] = (world.bite, -6)
    out["windup"] = (world.windup, -8)
    out["ram"] = (world.ram, -3)
    out["powerdown"] = (world.power_down, -12)
    out["breakout"] = (world.breakout, -4)
    out["sentrydrop"] = (world.sentry_drop, -6)
    out["chargebeep"] = (world.charge_beep, -11)
    out["chargeblast"] = (world.charge_blast, 2)
    takes("hurt", world.hurt, 3, -4)
    out["death"] = (world.death, -3)

    menu = ui.cues()
    for name, (y, db) in menu.items():
        out[name] = ((lambda y=y: y), cue_level(db))
    return out


def write(path, y):
    y = np.asarray(y, float)
    if y.ndim == 1:
        y = y[:, None]
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with wave.open(path, "wb") as f:
        f.setnchannels(y.shape[1])
        f.setsampwidth(2)
        f.setframerate(dsp.RATE)
        f.writeframes(np.round(np.clip(y, -1, 1) * 32767).astype("<i2").tobytes())


def main(names):
    table = sounds()
    unknown = [n for n in names if n not in table and n != "Recap"]
    if unknown:
        sys.exit("no such sound: " + ", ".join(unknown))
    seconds = size = 0
    for name, (make, db) in table.items():
        if names and name not in names:
            continue
        y = np.asarray(make(), float)
        want = GUN + db
        y = y * 10 ** ((want - dsp.loudness(y)) / 20)
        over = np.abs(y).max() / TOP
        if over > 1:  # the blow itself is rounded off rather than the whole sound turned down
            y = dsp.ceiling(y, TOP) if not name.startswith("loop_") else y / over
        path = os.path.join(ROOT, "Audio", name + ".wav")
        write(path, y)
        seconds += len(y) / dsp.RATE
        size += os.path.getsize(path)
        print(f"{name:24s} {len(y) / dsp.RATE:5.2f} s  {'stereo' if y.ndim == 2 else 'mono  '}  loud {dsp.loudness(y):6.1f} (want {want:6.1f})  peak {np.abs(y).max():.2f}" + (f"  held {20 * np.log10(over):4.1f} dB" if over > 1 else ""))
    if not names or "Recap" in names:
        y = music.track()
        path = os.path.join(ROOT, "Music", "Recap.wav")
        write(path, y)
        size += os.path.getsize(path)
        print(f"{'Recap':24s} {len(y) / dsp.RATE:5.2f} s  loud {dsp.loudness(y):6.1f}")
    print(f"{seconds:.0f} s of effects, {size / 1e6:.1f} MB written")


if __name__ == "__main__":
    main(sys.argv[1:])
