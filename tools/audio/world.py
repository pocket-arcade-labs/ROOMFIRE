"""What shots do and what the drones do: holes, armour, wreckage, steps, voices, the wall they break out of."""
import math

import numpy as np

import dsp
from dsp import at, band, blast, crackle, high, jet, low, part, sweep


def unit(x):
    return x / (np.abs(x).max() + 1e-12)


def placed(x, wet=0.3, t60=0.4, end=0.03, floor=-54):
    """A mono thing at a place in the room (the game turns it by where it is): dry, with a little room, one channel."""
    ir = dsp.room(t60=t60)[:, 0] * wet
    y = np.convolve(x, ir)[:len(x) + dsp.samples(t60 * 0.6)] if len(x) < 4000 else dsp.fftconvolve(x, ir)[:len(x) + dsp.samples(t60 * 0.6)]
    y[:len(x)] += x
    return dsp.fade(dsp.trim(high(y, 60), floor), 0, end)


def boom(r, length, crack, gas_s, lo, hi, drive=3.0, thump=None, extra=(), wet=0.45, t60=0.5, end=0.06):
    """A blast or a heavy blow: noise first, as in weapons.shot; the thump only under it, since phones do not play it."""
    x = at(length, [(0, unit(blast(crack, 0.03) + 0.6 * jet(r, 0.03, 0.00006, crack * 2.5, 1200, 13000)), 0.9), (0.0003, unit(jet(r, length, 0.0005, gas_s, lo, hi)), 1.2), (0.0006, unit(jet(r, length, 0.002, gas_s * 2.6, lo, hi * 0.45)), 0.45)])
    x = unit(dsp.saturate(x, drive))
    more = list(extra) + ([(0.0008, dsp.saturate(sweep(*thump), 1.8), 0.5)] if thump else [])
    return placed(x + at(length, more), wet, t60, end)


# ---------------------------------------------------------------- where shots land

def plaster(take):
    """A round goes through plasterboard: a dull slap, the crack of the skin, crumbs running down."""
    r = dsp.rng("plaster", take)
    x = at(0.7, [(0, unit(jet(r, 0.05, 0.00008, 0.0026, 900, 9000)), 0.9), (0.0004, part(r, 0.2, 190, 2400, 0.085, 18, 0.72, 0.0012, 0.4), 0.55),
                 (0.0008, unit(jet(r, 0.16, 0.0005, 0.017, 350, 4200)), 0.75), (0.03, unit(crackle(r, 0.55, 900, 0.13, 1400, 9000)), 0.16)])
    return placed(dsp.saturate(x, 2.2), 0.4)


def hard(take):
    """Wood, stone, a cupboard: a sharp knock and splinters."""
    r = dsp.rng("hard", take)
    x = at(0.5, [(0, unit(jet(r, 0.04, 0.00005, 0.0020, 1600, 13000)), 1.0), (0.0002, part(r, 0.2, 330, 5200, 0.075, 24, 0.74, 0.0005, 0.7), 0.8), (0.0006, unit(jet(r, 0.1, 0.0004, 0.009, 700, 7000)), 0.45),
                 (0.012, unit(crackle(r, 0.4, 700, 0.09, 2200, 11000)), 0.2)])
    return placed(dsp.saturate(x, 2.2), 0.4)


def metal(take, weak=False):
    """A round on a drone's armour: the plate rings, the round goes to pieces."""
    r = dsp.rng("metal" + str(weak), take)
    b = r.uniform(620, 860) * (1.6 if weak else 1)
    x = at(0.75, [(0, unit(jet(r, 0.03, 0.00004, 0.0016, 2000, 15000)), 1.0), (0.0001, part(r, 0.6, b, 9500, 0.42 if not weak else 0.2, 34, 0.84, 0.0003, 0.8), 0.75), (0.0003, unit(jet(r, 0.08, 0.0003, 0.007, 500, 6000)), 0.5)])
    if weak:  # it goes through: glass and a short in the wires
        x = x * 0.8 + at(0.75, [(0.004, unit(crackle(r, 0.25, 2600, 0.05, 3000, 14000)), 0.5), (0.006, buzz(r, 0.16, 118, 0.05), 0.5)])
    elif take % 2 == 0:  # some skip off
        x += at(0.75, [(0.004, whine(r, 0.5, r.uniform(3600, 4600), r.uniform(1700, 2300)), 0.10)])
    return placed(dsp.saturate(x, 1.9), 0.4)


def whine(r, length, f0, f1):
    """A spinning fragment flying off."""
    t = dsp.seconds(dsp.samples(length))
    f = f1 + (f0 - f1) * np.exp(-t / (length * 0.4))
    wob = 1 + 0.35 * np.sin(2 * math.pi * r.uniform(38, 55) * t)
    return np.sin(2 * math.pi * np.cumsum(f) / dsp.RATE) * wob * np.exp(-t / (length * 0.28)) * (1 - np.exp(-t / 0.006))


def buzz(r, length, hz, decay):
    """An electric short: a torn mains hum."""
    t = dsp.seconds(dsp.samples(length))
    gate = (low(r.standard_normal(len(t)), 90) > 0).astype(float)
    return unit(band(np.sign(np.sin(2 * math.pi * hz * t)) + 0.6 * r.standard_normal(len(t)), 500, 9000)) * low(gate, 900) * np.exp(-t / decay)


def armour(take):
    """A friend is hit: the ceramic plate they wear in the game cracks. Hard, dry, nothing of flesh in it."""
    r = dsp.rng("armour", take)
    x = at(0.55, [(0, unit(jet(r, 0.03, 0.00005, 0.0022, 1200, 12000)), 1.0), (0.0002, part(r, 0.3, 850, 8500, 0.080, 28, 0.82, 0.0004, 0.8), 0.75), (0.0005, part(r, 0.2, 210, 1100, 0.07, 10, 0.7, 0.0012, 0.3), 0.6), (0.0005, unit(jet(r, 0.12, 0.0004, 0.012, 450, 5200)), 0.6)]
           + [(r.uniform(0.012, 0.10), part(r, 0.12, r.uniform(1400, 2600), 10000, 0.045, 12, 0.8, 0.0003, 0.7), r.uniform(0.06, 0.16)) for _ in range(6)])
    return placed(dsp.saturate(x, 2.4), 0.35)


def armour_break(take):
    """They go down: the plate bursts and its pieces let go."""
    r = dsp.rng("armourbreak", take)
    more = [(0, part(r, 0.5, 620, 9000, 0.20, 36, 0.84, 0.0005, 0.8), 0.45), (0.004, unit(crackle(r, 0.6, 1600, 0.12, 1500, 10000)), 0.30)]
    more += [(0.03 + 0.55 * r.random() ** 1.4, part(r, 0.18, r.uniform(1100, 2600), 10000, 0.06, 14, 0.8, 0.0004, 0.8), r.uniform(0.06, 0.20)) for _ in range(14)]
    return boom(r, 1.0, 0.0009, 0.034, 260, 5200, 3.0, (180, 62, 0.4, 0.02, 0.06), more, 0.45)


def ceramic(take):
    """A piece of plate meets the floor."""
    r = dsp.rng("ceramic", take)
    b, t, gap, g, parts = r.uniform(1100, 1700), 0.0, r.uniform(0.07, 0.12), 1.0, []
    for _ in range(5):
        parts.append((t, part(r, 0.15, b, 9500, 0.055, 20, 0.82, 0.0004, 0.8) + part(r, 0.15, 260, 900, 0.035, 6, 0.7, 0.001, 0.2) * 0.4, g))
        t, gap, g = t + gap, gap * 0.62, g * 0.5
    return placed(at(0.5, parts), 0.3)


def scrap(take, heavy):
    """A drone's part meets the floor."""
    r = dsp.rng("scrap" + str(heavy), take)
    t, gap, g, parts = 0.0, r.uniform(0.12, 0.17) if heavy else r.uniform(0.07, 0.11), 1.0, []
    for _ in range(4):
        parts.append((t, part(r, 0.5, 240 if heavy else 700, 7500, 0.34 if heavy else 0.15, 36, 0.80, 0.0006, 0.7) + part(r, 0.5, 130, 600, 0.10, 8, 0.7, 0.002, 0.3) * (0.7 if heavy else 0.3), g))
        t, gap, g = t + gap, gap * 0.55, g * 0.42
    return placed(dsp.saturate(at(0.9 if heavy else 0.55, parts), 1.6), 0.4)


# ---------------------------------------------------------------- the drones

def motor(length, hz, partials, r=None, wobble=0.0, rate=7.0):
    """A gearmotor: partials of the shaft's speed (Hz, or an array for one that changes)."""
    n = dsp.samples(length)
    t = dsp.seconds(n)
    f = np.broadcast_to(np.asarray(hz, float), (n,)) * (1 + wobble * np.sin(2 * math.pi * rate * t))
    ph = 2 * math.pi * np.cumsum(f) / dsp.RATE
    return sum(a * np.sin(k * ph + 0.7 * i) for i, (k, a) in enumerate(partials))


GEAR = ((1, 0.5), (2, 0.35), (3, 0.6), (5, 0.25), (8, 0.35), (13, 0.22), (21, 0.12), (24, 0.10))


def curve(length, points):
    """A line through (part of the length, value) points."""
    t = np.linspace(0, 1, dsp.samples(length))
    return np.interp(t, [p for p, _ in points], [v for _, v in points])


def run_up(r, length, hz, points, grit, lo, hi, gain):
    """Motors changing speed (points: part of the length, share of hz), loudness by gain; gears and air as well as notes."""
    f = hz * curve(length, points)
    tone = motor(length, f, GEAR, wobble=0.012, rate=9)
    air = r.standard_normal(len(tone)) * (0.5 + 0.5 * np.abs(motor(length, f * 0.5, ((1, 1.0),))))
    return unit(band(unit(tone) + grit * unit(band(air, lo * 2, hi)), lo, hi)) * curve(length, gain)


def wake(kind):
    """It starts up: relays, then the motors run up."""
    r = dsp.rng("wake" + kind)
    base, length, w = {"Skitter": (190, 0.42, 0.1), "Warden": (96, 0.62, 0.4), "Breacher": (52, 0.95, 1.0)}[kind]
    run = run_up(r, length, base, [(0, 0.4), (0.55, 1.35), (0.8, 1.2), (1, 1.2)], 1.6, base * 1.5, 7000, [(0, 0), (0.08, 0.5), (0.6, 1), (1, 0)])
    x = at(length + 0.2, [(0, part(r, 0.1, 1400 - 700 * w, 9000, 0.045), 0.9), (0.06, part(r, 0.1, 1100 - 500 * w, 9000, 0.05), 0.7), (0.02, run, 0.6), (length * 0.86, part(r, 0.25, 500 - 260 * w, 7000, 0.08 + 0.1 * w), 1.0)])
    return placed(dsp.saturate(x, 2.0), 0.3)


def loop(kind):
    """It moves: two seconds that join end to end (whole periods of the shaft; the noise is made in a circle)."""
    r = dsp.rng("loop" + kind)
    base, wob, lo, hi, grit = {"Skitter": (164, 0.05, 700, 6500, 0.30), "Warden": (82, 0.025, 260, 4200, 0.24), "Breacher": (41, 0.02, 120, 2600, 0.30)}[kind]
    length = 2.0
    n = dsp.samples(length)
    t = dsp.seconds(n)
    # The wobble's own period divides the loop, so the phase comes back to where it was.
    ph = 2 * math.pi * base * t - base * wob / 3.0 * (np.cos(2 * math.pi * 3 * t) - 1)
    tone = sum(a * np.sin(k * ph + 0.9 * i) for i, (k, a) in enumerate(GEAR))
    f = np.fft.rfftfreq(n, 1 / dsp.RATE)
    shape = 1 / (1 + (lo / np.maximum(f, 1)) ** 4) / (1 + (f / hi) ** 4)
    noise = np.fft.irfft(np.fft.rfft(r.standard_normal(n)) * shape, n)
    tone = np.fft.irfft(np.fft.rfft(tone) / (1 + (lo * 0.7 / np.maximum(f, 1)) ** 2) / (1 + (f / hi) ** 2), n)
    beat = 1 + 0.22 * np.sin(2 * math.pi * 5 * t) + 0.1 * np.sin(2 * math.pi * 11 * t + 1)
    return unit(tone) * 0.7 * beat + unit(noise) * grit * beat


def step(kind, take):
    """A foot on the floor."""
    r = dsp.rng("step" + kind, take)
    if kind == "Skitter":
        return placed(at(0.1, [(0, part(r, 0.08, 1500, 11000, 0.022, 16, 0.8, 0.0003, 0.9), 1.0)]), 0.2)
    w = kind == "Breacher"
    x = at(0.55 if w else 0.32, [(0, part(r, 0.4, 130 if w else 260, 5200, 0.16 if w else 0.075, 32, 0.74, 0.0010, 0.6), 1.0), (0.0005, unit(jet(r, 0.2, 0.001, 0.030 if w else 0.013, 180, 2600)), 0.8 if w else 0.55), (0, sweep(130 if w else 200, 60 if w else 95, 0.3, 0.015, 0.045 if w else 0.02), 0.45),
                                 (0.03, unit(jet(r, 0.22 if w else 0.1, 0.01, 0.05 if w else 0.02, 1500, 7000)), 0.14 if w else 0.07), (0.004, unit(crackle(r, 0.2, 500, 0.05, 1500, 8000)), 0.10)])
    return placed(dsp.saturate(x, 2.0), 0.35)


def tread(take):
    """The player's own foot, where the game walks them: a soft sole on boards, the heel and then the ball of the foot."""
    r = dsp.rng("tread", take)
    late = r.uniform(0.048, 0.062)
    x = at(0.3, [(0, sweep(170, 92, 0.12, 0.010, 0.022), 0.55), (0, unit(jet(r, 0.1, 0.0010, 0.011, 220, 1500)), 0.75), (0.0004, part(r, 0.2, 240, 1900, 0.030, 14, 0.66, 0.0016, 0.35), 0.40),
                 (late, unit(jet(r, 0.12, 0.0035, 0.018, 420, 3400)), 0.30), (late, part(r, 0.12, 310, 1500, 0.018, 10, 0.6, 0.0020, 0.3), 0.16)])
    return placed(dsp.saturate(x, 1.4), 0.28, 0.3)


def warden_shot(take):
    """Its launcher: gas, a hot bolt that sizzles off."""
    r = dsp.rng("wardenshot", take)
    fly = band(r.standard_normal(dsp.samples(0.32)), 900, 6200) * curve(0.32, [(0, 1), (0.25, 0.4), (1, 0)])
    return boom(r, 0.5, 0.0006, 0.022, 380, 6500, 3.0, (420, 130, 0.3, 0.03, 0.035), [(0.004, whine(r, 0.4, 2300, 900), 0.10), (0.006, unit(fly), 0.22)], 0.5, 0.5)


def bite():
    r = dsp.rng("bite")
    x = at(0.4, [(0, run_up(r, 0.09, 420, [(0, 1), (1, 2.2)], 1.2, 600, 8000, [(0, 0.3), (1, 1)]), 0.35), (0.085, part(r, 0.2, 900, 11000, 0.08, 30, 0.84, 0.0003, 0.9), 1.0), (0.086, unit(jet(r, 0.1, 0.0002, 0.010, 400, 6000)), 0.8), (0.092, buzz(r, 0.2, 100, 0.06), 0.6)])
    return placed(dsp.saturate(x, 2.4), 0.3)


def windup():
    """The Breacher draws its ram back (0.8 s): a pump climbing and a ratchet."""
    r = dsp.rng("windup")
    n = 0.82
    run = run_up(r, n, 58, [(0, 1), (1, 2.7)], 2.2, 140, 6000, [(0, 0.15), (0.2, 0.6), (0.95, 1), (1, 0)])
    x = at(n, [(0, run, 0.7), (0, unit(jet(r, n, 0.35, 5.0, 900, 5200) * curve(n, [(0, 0), (0.9, 1), (1, 0)])), 0.25)] + [(0.10 + 0.088 * i, part(r, 0.1, 420 + 20 * i, 9000, 0.05, 28, 0.8, 0.0005, 0.8), 0.55 + 0.05 * i) for i in range(8)])
    return placed(dsp.saturate(x, 2.0), 0.3)


def ram():
    r = dsp.rng("ram")
    whoosh = unit(jet(r, 0.10, 0.02, 0.05, 400, 5000)) * 0.4
    hit = boom(r, 0.9, 0.0016, 0.040, 180, 4600, 3.2, (150, 52, 0.5, 0.02, 0.08), [(0.0005, part(r, 0.8, 150, 6500, 0.55, 44, 0.80, 0.0008, 0.6), 0.75), (0.03, unit(crackle(r, 0.5, 900, 0.12, 900, 7000)), 0.2)], 0.5)
    return dsp.fade(at(1.1, [(0, whoosh, 1), (0.035, hit, 1)]), 0, 0.1)


def burst(take):
    """A drone goes up: the blast, torn steel, what is left of its motors."""
    r = dsp.rng("burst", take)
    down = run_up(r, 0.6, 210, [(0, 1), (1, 0.18)], 1.0, 200, 5000, [(0, 1), (1, 0)])
    more = [(0.002, part(r, 0.8, 260, 8000, 0.45, 40, 0.82, 0.0008, 0.6), 0.30), (0.05, unit(crackle(r, 0.9, 1300, 0.22, 1200, 10000)), 0.24), (0.06, down, 0.12), (0.03, unit(jet(r, 1.2, 0.03, 0.20, 110, 1500)), 0.25)]
    more += [(0.12 + 0.7 * r.random(), part(r, 0.3, r.uniform(500, 1500), 9000, 0.13, 20, 0.82, 0.0004, 0.7), r.uniform(0.04, 0.13)) for _ in range(9)]
    return boom(r, 1.4, 0.0022, 0.075, 150, 4800, 3.6, (150, 45, 0.6, 0.03, 0.11), more, 0.75, 0.6, 0.08)


def power_down():
    """The match is over and it falls where it stands."""
    r = dsp.rng("powerdown")
    n = 0.9
    run = run_up(r, n, 150, [(0, 1), (0.5, 0.5), (1, 0.12)], 1.4, 90, 5200, [(0, 0.9), (0.6, 0.6), (1, 0)])
    return placed(at(n + 0.1, [(0, run, 0.8), (n - 0.02, part(r, 0.1, 480, 8000, 0.05), 0.5)]), 0.25)


BREAK_AT = 0.72  # WallBreach opens its hole in 0.75 s


def breakout():
    """A drone breaks out of the wall: cracks run through it while the hole opens, then it gives way and dust comes down."""
    r = dsp.rng("breakout")
    n = BREAK_AT
    growl = unit(band(r.standard_normal(dsp.samples(n)), 60, 420)) * curve(n, [(0, 0.05), (0.3, 0.3), (0.9, 1), (1, 0.6)])
    before = at(n, [(0, growl, 0.30)] + [(n * (i / 15.0) ** 0.75, part(r, 0.16, r.uniform(260, 700), 7000, 0.045, 18, 0.76, 0.0006, 0.9), 0.10 + 0.022 * i) for i in range(15)])
    more = [(0.03, unit(crackle(r, 1.3, 1500, 0.38, 600, 8000)), 0.42), (0.1, unit(jet(r, 1.3, 0.08, 0.35, 1800, 8000)), 0.08)]
    more += [(0.05 + 0.9 * r.random() ** 1.5, part(r, 0.2, r.uniform(180, 420), 5000, 0.06, 18, 0.72, 0.0012, 0.6), r.uniform(0.10, 0.34)) for _ in range(20)]
    after = boom(r, 1.4, 0.0018, 0.085, 130, 3800, 3.0, (130, 46, 0.6, 0.04, 0.10), more, 0.55, 0.5, 0.1)
    return dsp.fade(at(2.0, [(0, placed(dsp.saturate(before, 1.6), 0.3), 1), (n, after, 1)]), 0, 0.15)


# ---------------------------------------------------------------- what stands in the room in a match

def sentry_drop():
    """A turret lands on its legs: its weight, the legs' play, then a latch, its motors and a bolt (SentryView: awake 0.2 s after it lands)."""
    r = dsp.rng("sentrydrop")
    servo = run_up(r, 0.30, 260, [(0, 0.5), (0.5, 1.5), (1, 1.1)], 1.2, 420, 7500, [(0, 0), (0.12, 1), (0.8, 0.8), (1, 0)])
    x = at(1.1, [(0, unit(jet(r, 0.22, 0.0006, 0.024, 170, 3200)), 1.0), (0, sweep(150, 56, 0.4, 0.02, 0.06), 0.55), (0.0004, part(r, 0.7, 210, 6800, 0.30, 40, 0.80, 0.0009, 0.6), 0.85),
                 (0.055, part(r, 0.3, 380, 7600, 0.12, 26, 0.80, 0.0006, 0.7), 0.34), (0.088, part(r, 0.2, 520, 8200, 0.08, 20, 0.80, 0.0005, 0.7), 0.20),
                 (0.02, unit(jet(r, 0.3, 0.02, 0.07, 1400, 7000)), 0.12), (0.17, part(r, 0.1, 1100, 9500, 0.05, 18, 0.8, 0.0004, 0.8), 0.42), (0.19, servo, 0.30),
                 (0.50, part(r, 0.12, 760, 9500, 0.05, 22, 0.80, 0.0004, 0.8), 0.55), (0.565, part(r, 0.16, 430, 8600, 0.08, 26, 0.80, 0.0005, 0.7), 0.75)])
    return placed(dsp.saturate(x, 2.0), 0.35)


def charge_beep():
    """The charge counts: a piezo disc driven by a square wave, 60 ms, its own case round it."""
    n = dsp.samples(0.062)
    t = dsp.seconds(n)
    x = band(np.sign(np.sin(2 * math.pi * 2140 * t)), 1500, 12000) * (1 - np.exp(-t / 0.0006)) * np.minimum(1, (0.062 - t) / 0.003)
    return placed(at(0.08, [(0, unit(x), 1)]), 0.30, 0.30)


def charge_blast():
    """The charge goes off in a room: the biggest thing in the game. The case, the room answering, everything that fell coming down."""
    r = dsp.rng("chargeblast")
    more = [(0.012, unit(jet(r, 1.7, 0.02, 0.34, 70, 1300)), 0.55), (0.035, unit(crackle(r, 1.6, 1700, 0.42, 700, 9000)), 0.30), (0.02, unit(jet(r, 1.0, 0.01, 0.16, 1500, 9000)), 0.16)]
    more += [(0.16 + 1.2 * r.random() ** 1.3, part(r, 0.3, r.uniform(180, 900), 7500, 0.12, 22, 0.78, 0.0008, 0.7), r.uniform(0.05, 0.20)) for _ in range(22)]
    x = boom(r, 2.0, 0.0034, 0.13, 90, 4200, 4.2, (125, 34, 1.0, 0.05, 0.20), more, 0.9, 0.7, 0.12)
    return dsp.fade(x[:dsp.samples(2.3)], 0, 0.5)


# ---------------------------------------------------------------- the player

def hurt(take):
    """You are hit: a blow on your own plate, heard from inside."""
    r = dsp.rng("hurt", take)
    x = at(0.42, [(0, unit(jet(r, 0.06, 0.0002, 0.010, 250, 4200)), 1.0), (0.0004, unit(jet(r, 0.2, 0.0006, 0.028, 150, 1400)), 0.9), (0.001, part(r, 0.25, 330, 5200, 0.085, 24, 0.72, 0.0008, 0.5), 0.5), (0, sweep(170, 70, 0.35, 0.02, 0.045), 0.45)])
    return dsp.fade(dsp.trim(dsp.in_room(dsp.saturate(x, 2.6), 0.3), -50), 0, 0.04)


def death():
    """You go down: a low blow and the world closing."""
    r = dsp.rng("death")
    x = at(1.0, [(0, unit(jet(r, 0.3, 0.0005, 0.030, 180, 3000)), 1.0), (0.001, unit(jet(r, 0.9, 0.004, 0.12, 110, 900)), 0.8), (0.002, part(r, 0.5, 210, 3000, 0.2, 24, 0.7, 0.0012, 0.4), 0.35), (0, sweep(120, 42, 0.9, 0.05, 0.16), 0.7)])
    return dsp.fade(dsp.in_room(dsp.saturate(x, 2.6), 0.4)[:dsp.samples(1.1)], 0, 0.3)
