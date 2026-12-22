"""The six weapons: shots, magazine and bolt sounds, the dry trigger, casings (written out by make.py)."""
import numpy as np

import dsp
from dsp import at, band, blast, high, jet, low, part, sweep

# What a class sounds like. blast: seconds the overpressure lasts (calibre and barrel). crack, gas, body, punch:
# shares of the four parts. gas_s, body_s: how long they last. thump: Hz from and to. cycle: when the bolt or slide
# hits the back and the front (s) and how loud. wet: how much room. length: s.
SHOTS = {
    "Sidearm":  dict(blast=0.00042, crack=1.05, gas=0.80, body=1.50, punch=0.60, gas_s=0.0050, body_s=0.060, thump=(230, 88), thump_s=0.062, cycle=(0.021, 0.046), clack=0.16, metal=2650, wet=0.44, drive=3.0, length=0.62, bright=0.72),
    "Smg":      dict(blast=0.00038, crack=0.90, gas=0.74, body=1.15, punch=0.42, gas_s=0.0043, body_s=0.050, thump=(215, 92), thump_s=0.050, cycle=(0.019, 0.041), clack=0.18, metal=2100, wet=0.44, drive=2.9, length=0.52, bright=0.70),
    "Assault":  dict(blast=0.00058, crack=1.30, gas=1.40, body=0.65, punch=0.60, gas_s=0.0094, body_s=0.060, thump=(205, 72), thump_s=0.082, cycle=(0.026, 0.057), clack=0.12, metal=1750, wet=0.66, drive=3.6, length=0.74, bright=0.80),
    "Shotgun":  dict(blast=0.00115, crack=1.00, gas=0.97, body=1.10, punch=1.10, gas_s=0.0160, body_s=0.066, thump=(165, 50), thump_s=0.090, cycle=None, clack=0.0, metal=1300, wet=0.76, drive=4.2, length=1.00, bright=0.70),
    "Marksman": dict(blast=0.00080, crack=1.32, gas=1.45, body=1.10, punch=0.70, gas_s=0.0120, body_s=0.056, thump=(190, 60), thump_s=0.090, cycle=(0.031, 0.072), clack=0.16, metal=1500, wet=0.56, drive=4.0, length=0.95, bright=0.70),
    "Lmg":      dict(blast=0.00070, crack=1.20, gas=0.96, body=1.50, punch=0.72, gas_s=0.0126, body_s=0.047, thump=(185, 64), thump_s=0.078, cycle=(0.030, 0.064), clack=0.22, metal=1350, wet=0.57, drive=3.9, length=0.76, bright=0.62),
}

TUNE = dict(crack=0.9, gas=0.65, body=1.2, punch=1.3, gas_s=1.8, body_s=1.1, wet=2.05, t60=0.72, drive=2.3, clack=1.0, air=4.0, cut=42, thr=0.29, ratio=2.8)


def shot(cls, take, tune=None):
    p = dict(SHOTS[cls])
    q = dict(TUNE, **(tune or {}))
    r = dsp.rng("shot" + cls, take)
    vary = lambda v, s=0.07: v * (1 + r.normal(0, s))
    unit = lambda x: x / (np.abs(x).max() + 1e-12)
    n = p["length"]
    gas_s, body_s = vary(p["gas_s"] * q["gas_s"]), vary(p["body_s"] * q["body_s"])
    # The blast wave, torn by turbulence, and the gas behind it.
    wave = blast(vary(p["blast"]), 0.012, 0.9) + 0.55 * jet(r, 0.012, 0.00005, p["blast"] * 2.4, 1500, 15000)
    gas = jet(r, 0.3, 0.0002, gas_s, 700, 11000) + 0.35 * jet(r, 0.3, 0.0008, gas_s * 2.6, 1600, 8000)
    body = jet(r, 0.5, 0.0009, body_s, 230, 2200)
    f0, f1 = p["thump"]
    thump = sweep(vary(f0, 0.03), vary(f1, 0.03), 0.4, 0.016, p["thump_s"])
    x = at(n, [(0, unit(wave), p["crack"] * q["crack"]), (0.0002, unit(gas), p["gas"] * q["gas"]),
               (0.0006, unit(body), p["body"] * q["body"])])
    # Shock against the nearest hard things: hand, slide, the player's own body, the ceiling.
    for t, g in ((0.0019, 0.30), (0.0044, -0.22), (0.0081, 0.20)):
        x += at(n, [(vary(t, 0.12), unit(gas), g * vary(1, 0.2) * q["gas"])])
    x = dsp.saturate(x, p["drive"] * q["drive"])
    # The thump keeps out of the crack's saturation; its own gives a phone's speaker overtones to play.
    x = unit(x) + at(n, [(0.0008, dsp.saturate(thump, 1.8), p["punch"] * q["punch"])])
    # The room answers the blast, not the action.
    y = dsp.in_room(x, p["wet"] * q["wet"], t60=q["t60"], length=1.2)[:dsp.samples(n)]
    if p["cycle"]:
        back, home = p["cycle"]
        m = p["metal"]
        clack = at(n, [(vary(back, 0.05), part(r, 0.09, m * 0.6, 9000, 0.045), 0.7), (vary(home, 0.05), part(r, 0.12, m * 0.7, 11000, 0.060), 1.0)])
        clack = unit(high(clack, 700)) * p["clack"] * q["clack"]
        y += np.stack([clack * 0.92, clack], 1)[:len(y)]
    y = dsp.shelf(y, 5200, q["air"] * p["bright"])
    y = dsp.peak(y, 2100, 3.0 * p["bright"], 0.7)
    y = high(y, q["cut"])
    y = dsp.squash(unit(y), q["thr"], q["ratio"], 0.0012, 0.11)
    y = dsp.ceiling(unit(y) * 1.5, 0.89)
    if cls == "Shotgun":  # the pump, once the recoil is over
        y = pad(y, 0.86)
        for t, x in ((0.31, pump(r, 0)), (0.47, pump(r, 1))):
            i = dsp.samples(t)
            y[i:i + len(x)] += x[:len(y) - i] * 0.34
    return dsp.fade(dsp.trim(y, -56), 0, 0.06)


def pad(y, length):
    n = dsp.samples(length)
    return y[:n] if len(y) >= n else np.concatenate([y, np.zeros((n - len(y), 2))])


# ---------------------------------------------------------------- the action, handled

# How big the parts are: the magazine's own note (Hz), its weight 0..1, and the bolt's note.
PARTS = {"Sidearm": (620, 0.35, 1500), "Smg": (480, 0.45, 1250), "Assault": (400, 0.6, 1050), "Shotgun": (330, 0.7, 820), "Marksman": (340, 0.75, 860), "Lmg": (230, 1.0, 700)}
# Where the blow is in the clips that have a run-up (s); WeaponAudio starts them that much early.
SEAT_AT = 0.075


def scrape(r, length, lo, hi, rising):
    """Metal or plastic sliding along metal: uneven noise that swells towards one end."""
    n = dsp.samples(length)
    t = np.linspace(0, 1, n)
    rough = 0.55 + 0.45 * np.abs(low(r.standard_normal(n), 60)) / 0.06
    return band(r.standard_normal(n), lo, hi) * np.clip(rough, 0, 2.2) * (t if rising else 1 - t) ** 0.8 * np.sin(np.pi * np.clip(t, 0.02, 0.98)) ** 0.4


def knock(r, hz, weight, length=0.14):
    """A blow of two parts of a gun: the steel's clack and the dull body of the frame in the hand."""
    metal = part(r, length, hz * 0.9, 12000, 0.030 + 0.040 * weight, 30, 0.78, 0.0004, 0.8)
    frame = part(r, length, 170 + 120 * (1 - weight), 900, 0.045 + 0.045 * weight, 10, 0.75, 0.0012, 0.3)
    return metal * 0.8 + frame * (0.35 + 0.35 * weight)


def handled(x, wet=0.16):
    y = dsp.in_room(high(x, 90), wet, t60=0.3, length=0.45)
    return dsp.fade(dsp.trim(y, -52), 0, 0.02)


def mag_out(cls):
    hz, w, _ = PARTS[cls]
    r = dsp.rng("magout" + cls)
    x = at(0.42, [(0.000, knock(r, 2600, 0.05, 0.05), 0.30), (0.012, knock(r, hz * 2.1, w * 0.5, 0.08), 0.42),
                  (0.018, scrape(r, 0.10 + 0.05 * w, 1300, 7000, False), 0.32), (0.118 + 0.05 * w, knock(r, hz * 1.4, w * 0.4, 0.10), 0.30)])
    return handled(x)


def mag_in(cls):
    hz, w, _ = PARTS[cls]
    r = dsp.rng("magin" + cls)
    x = at(0.45, [(0.000, knock(r, hz * 1.9, 0.1, 0.05), 0.18), (0.004, scrape(r, SEAT_AT - 0.004, 1100, 6500, True), 0.34),
                  (SEAT_AT, knock(r, hz * 1.25, w, 0.16), 1.0), (SEAT_AT + 0.011, knock(r, 2300, 0.1, 0.05), 0.42), (SEAT_AT + 0.05, scrape(r, 0.05, 900, 4000, False), 0.05)])
    return handled(x)


def bolt_back(cls):
    _, w, hz = PARTS[cls]
    r = dsp.rng("boltback" + cls)
    run = 0.055 + 0.05 * w
    return handled(at(0.36, [(0, knock(r, hz * 1.8, 0.1, 0.05), 0.35), (0.004, scrape(r, run, 1500, 8000, True), 0.38), (run, knock(r, hz * 1.15, w * 0.7, 0.12), 0.75)]))


def bolt_home(cls):
    _, w, hz = PARTS[cls]
    r = dsp.rng("bolthome" + cls)
    run = 0.018 + 0.012 * w
    t = dsp.seconds(dsp.samples(0.2))
    spring = band(sum(np.sin(2 * np.pi * f * t * (1 + 0.02 * np.sin(2 * np.pi * 31 * t))) for f in (1720, 2630, 3910)), 1200, 6000) * np.exp(-t / 0.035)
    return handled(at(0.42, [(0, scrape(r, run + 0.01, 1800, 8500, True), 0.35), (0, spring, 0.035), (run, knock(r, hz, w, 0.18), 1.0), (run + 0.014, knock(r, hz * 1.7, w * 0.3, 0.08), 0.35)]))


def cover_open(_=None):
    """The machine gun's feed cover: its latch let go, the stamped lid swung up on its pin and brought up at its stop."""
    r = dsp.rng("coveropen")
    x = at(0.62, [(0.000, knock(r, 2100, 0.15, 0.06), 0.55), (0.020, knock(r, 1250, 0.3, 0.08), 0.35),
                  (0.045, scrape(r, 0.30, 700, 4200, True), 0.16), (0.385, knock(r, 640, 0.75, 0.18), 0.85), (0.402, knock(r, 1500, 0.2, 0.08), 0.3)])
    return handled(x)


def cover_shut(_=None):
    """The feed cover slapped down: a broad blow of sheet steel on the receiver, then the latch."""
    r = dsp.rng("covershut")
    x = at(0.5, [(0.000, scrape(r, 0.035, 700, 4500, True), 0.2), (0.035, knock(r, 520, 1.0, 0.22), 1.0), (0.041, knock(r, 980, 0.6, 0.14), 0.6),
                 (0.066, knock(r, 2400, 0.15, 0.06), 0.45)])
    return handled(x)


def pump(r, way):
    """The shotgun's fore-end: back with the shell coming out, forward with the bolt locking."""
    hz = 820
    x = at(0.26, [(0, knock(r, hz * 1.5, 0.2, 0.06), 0.4), (0.005, scrape(r, 0.075, 1000, 6000, True), 0.6), (0.078, knock(r, hz * (1.2 if way == 0 else 0.95), 0.8, 0.15), 1.0)]
           + ([(0.092, knock(r, hz * 1.9, 0.3, 0.07), 0.4)] if way else []))
    x = handled(x)
    return x / np.abs(x).max()


def shell_in(take):
    """A shell pushed into the shotgun's tube: the hull on the lifter, the spring, the click of the stop."""
    r = dsp.rng("shellin", take)
    x = at(0.3, [(0, knock(r, 520, 0.25, 0.08), 0.5), (0.006, scrape(r, 0.07, 700, 4500, True), 0.4), (0.075, knock(r, 760, 0.5, 0.1), 1.0), (0.088, knock(r, 2400, 0.05, 0.04), 0.3)])
    return handled(x)


def dry(cls):
    r = dsp.rng("dry" + cls)
    _, w, hz = PARTS[cls]
    return handled(at(0.16, [(0, knock(r, 3100, 0.02, 0.03), 0.25), (0.009, knock(r, hz * 2.2, 0.15, 0.07), 1.0)]), 0.1)


def casing(take, shell=False):
    """Spent brass (or a shotgun shell) on a hard floor: a few bounces that come closer together."""
    r = dsp.rng("casing" + str(shell), take)
    t, gap, g, parts = 0.0, r.uniform(0.11, 0.17), 1.0, []
    for _ in range(6 if not shell else 4):
        parts.append((t, part(r, 0.2, 2900, 14000, 0.13, 9, 0.95, 0.0002, 0.4, 0.4) if not shell else part(r, 0.12, 650, 7000, 0.045, 16, 0.7, 0.0006, 0.7), g))
        t += gap
        gap *= r.uniform(0.5, 0.7)
        g *= r.uniform(0.45, 0.65)
    return handled(at(0.85, parts), 0.22)
