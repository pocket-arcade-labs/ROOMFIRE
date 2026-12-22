"""The recap's music: our own track, 110 beats a minute, in D minor. Drums, a growling bass and the sounds of our guns.

21 bars (45.8 s): two bars of rhythm alone, the drop, a break with the motif (D, A, E), the drop again with more on top.
The recap cuts on its beats (RecapPlanner); the first downbeat is at 0.
"""
import math

import numpy as np

import dsp
import weapons
from dsp import RATE, band, high, low, part

BPM = 110.0
BEAT = 60.0 / BPM
BARS = 21
HZ = lambda semitones: 36.708 * 2 ** (semitones / 12)  # from D1


def unit(x):
    return x / (np.abs(x).max() + 1e-12)


def saw(hz, n, detune=0.0, phase=0.0):
    """Additive, so nothing folds back."""
    t = np.arange(n) / RATE
    out = np.zeros(n)
    f = hz * 2 ** (detune / 1200)
    for k in range(1, int(min(60, 9000 / f)) + 1):
        out += np.sin(2 * math.pi * f * k * t + phase * k) / k
    return out


def kick():
    r = dsp.rng("kick")
    t = dsp.seconds(dsp.samples(0.42))
    body = np.sin(2 * math.pi * np.cumsum(52 + 160 * np.exp(-t / 0.020) + 300 * np.exp(-t / 0.004)) / RATE) * np.exp(-t / 0.095)
    click = band(r.standard_normal(len(t)), 1500, 9000) * np.exp(-t / 0.003)
    return unit(dsp.saturate(body * 1.0 + 0.45 * unit(click), 2.6)) * (1 - np.exp(-(0.42 - t) / 0.03))


def snare(take):
    r = dsp.rng("snare", take)
    t = dsp.seconds(dsp.samples(0.38))
    n = r.standard_normal(len(t))
    x = unit(band(n, 900, 9500)) * np.exp(-t / 0.055) + 0.55 * np.sin(2 * math.pi * (185 + 60 * np.exp(-t / 0.01)) * t) * np.exp(-t / 0.05)
    for d in (0.009, 0.019):  # hands
        k = dsp.samples(d)
        x[k:] += 0.35 * (unit(band(n, 1200, 7000)) * np.exp(-t / 0.018))[:len(t) - k]
    return unit(dsp.saturate(x, 2.2))


def hat(take, length):
    r = dsp.rng("hat", take)
    t = dsp.seconds(dsp.samples(length * 5))
    return unit(high(r.standard_normal(len(t)), 7500)) * np.exp(-t / length)


def growl(semitones, length, wah, take):
    """The bass: three saws against each other, driven, through a moving vowel; a clean sine underneath."""
    n = dsp.samples(length)
    t = np.arange(n) / RATE
    hz = HZ(semitones)
    x = sum(saw(hz * 2, n, d, 0.7 * i + take) for i, d in enumerate((-11, 0, 13))) / 3 + 0.5 * saw(hz, n, 4, 1.3)
    x = dsp.saturate(unit(x), 3.2)
    f = np.fft.rfftfreq(512, 1 / RATE)
    # Short frames, each with its own two formants: the mouth of the growl opens and closes.
    hop, win = 128, np.hanning(512)
    pad = np.concatenate([np.zeros(512), x, np.zeros(1024)])
    out, norm = np.zeros(len(pad)), np.zeros(len(pad))
    for s in range(0, len(pad) - 512, hop):
        m = 0.5 - 0.5 * math.cos(2 * math.pi * wah * max(0.0, (s - 512) / RATE))
        a, b = 260 + 760 * m, 900 + 1900 * m
        g = 0.16 + 1.0 / (1 + ((f - a) / 190) ** 2) + 0.75 / (1 + ((f - b) / 330) ** 2) + 0.12 * (f < 5200)
        out[s:s + 512] += np.fft.irfft(np.fft.rfft(pad[s:s + 512] * win) * g, 512) * win
        norm[s:s + 512] += win ** 2
    y = high(unit(out[512:512 + n] / np.maximum(norm[512:512 + n], 1e-3)), 140)
    y = unit(y) * 0.80 + 0.30 * np.sin(2 * math.pi * hz * 2 * t) + 0.10 * np.sin(2 * math.pi * hz * t)
    e = np.minimum(1, t / 0.004) * np.minimum(1, (length - t) / 0.03)
    return y * e


def pluck(hz, length, take):
    n = dsp.samples(length)
    t = np.arange(n) / RATE
    x = sum(saw(hz, n, d, i * 1.1 + take) for i, d in enumerate((-7, 6)))
    x = dsp.swept_low(unit(x), 5200, 500, 0.06)
    return unit(x) * np.exp(-t / (length * 0.32)) * np.minimum(1, t / 0.002)


def lay(line, t, x, gain, pan=0.0):
    i = int(round(t * RATE))
    n = min(len(x), len(line) - i)
    if n <= 0 or i < 0:
        return
    if x.ndim == 1:
        x = np.stack([x * math.cos((pan + 1) * math.pi / 4), x * math.sin((pan + 1) * math.pi / 4)], 1) * math.sqrt(2)
    line[i:i + n] += x[:n] * gain


def stems():
    total = BARS * 4 * BEAT
    n = int(round(total * RATE))
    kick_line, drums, bass, top, wet = (np.zeros((n, 2)) for _ in range(5))
    k, sn, hats = kick(), [snare(i) for i in range(3)], [hat(i, 0.018) for i in range(4)]
    openhat = hat(9, 0.075)
    guns = {"in": weapons.mag_in("Assault"), "back": weapons.bolt_back("Assault"), "home": weapons.bolt_home("Assault"), "pistol": weapons.bolt_home("Sidearm")}
    guns = {g: v / np.abs(v).max() for g, v in guns.items()}
    anvil = [unit(part(dsp.rng("anvil", i), 0.7, 330, 8000, 0.6, 40, 0.84, 0.0006, 0.5)) for i in range(2)]
    # Two bars of bass: (sixteenth, length in sixteenths, semitones from D1, wah per second)
    riff = [(0, 3, 0, 3.6), (4, 1, 0, 8), (6, 2, 3, 7.3), (10, 3, 0, 4.9), (14, 2, -2, 7.3), (16, 3, 0, 3.6), (20, 1, 0, 8), (22, 2, 5, 7.3), (26, 2, 3, 7.3), (28, 2, 1, 7.3), (30, 2, -2, 14.7)]
    six = BEAT / 4
    ducks = []
    for bar in range(BARS):
        t0 = bar * 4 * BEAT
        intro, drop, rest, big = bar < 2, 2 <= bar < 10, 10 <= bar < 12, bar >= 12
        last = bar in (9, 19)
        # Drums: kick on one and before three, snare on two and four (half as many in the break).
        kicks = (0, 6, 10) if not rest else (0,)
        if bar == BARS - 1:
            kicks = (0,)
        for s in kicks:
            lay(kick_line, t0 + s * six, k, 0.95)
            ducks.append(t0 + s * six)
        if bar != BARS - 1:
            for s in ((4, 12) if not rest else (12,)):
                lay(drums, t0 + s * six, sn[(bar + s) % 3], 0.62)
                lay(wet, t0 + s * six, sn[(bar + s) % 3], 0.16)
        if bar == BARS - 1:
            lay(top, t0, anvil[0], 0.4)
            lay(wet, t0, anvil[0], 0.5)
            lay(bass, t0, growl(0, 4 * BEAT * 0.9, 0.6, bar), 0.5)
            continue
        for s in range(16):
            if rest and s % 4:
                continue
            swing = 0.012 if s % 2 else 0.0
            lay(drums, t0 + s * six + swing, hats[(s * 7 + bar) % 4], (0.20 if s % 4 == 2 else 0.11) * (1.0 if not intro else 0.8), 0.25 if s % 2 else -0.2)
        if big or drop:
            lay(drums, t0 + 14 * six, openhat, 0.16, 0.3)
        # Our guns keep time: a magazine goes home, a bolt closes.
        lay(top, t0 + 7 * six, guns["back"], 0.30)
        lay(top, t0 + 8 * six, guns["home"], 0.36)
        if bar % 2:
            lay(top, t0 + 15 * six - 0.075, guns["in"], 0.38)
        if bar % 4 == 0 and bar:
            lay(top, t0, anvil[bar // 4 % 2], 0.24)
            lay(wet, t0, anvil[bar // 4 % 2], 0.30)
        if last:  # the fill
            for i, s in enumerate((8, 10, 12, 13, 14, 15)):
                lay(drums, t0 + s * six, sn[i % 3], 0.28 + 0.06 * i)
        # Bass
        if drop or big:
            for s, length, note, wah in riff:
                if s // 16 != bar % 2 or (last and s % 16 >= 8):
                    continue
                shift = 0 if (bar // 4) % 2 == 0 else -4 if s < 16 else -2
                lay(bass, t0 + (s % 16) * six, growl(note + shift, length * six * 0.94, wah, bar % 4), 0.60)
        elif rest:
            lay(bass, t0, growl(-4 if bar % 2 == 0 else -2, 4 * BEAT * 0.96, 0.5, bar), 0.26)
        # The motif over it: D, A, E, and an answer.
        if rest or big or (drop and bar % 4 == 3):
            line = ((0, 24), (3, 31), (6, 38), (11, 36), (14, 31)) if bar % 2 == 0 else ((0, 34), (3, 31), (6, 29), (10, 24))
            for s, note in line:
                x = pluck(HZ(note), 0.42, s)
                lay(top, t0 + s * six, x, 0.15 if big else 0.18, -0.25 if s % 2 else 0.25)
                lay(wet, t0 + s * six, x, 0.16)
                lay(top, t0 + (s + 3) * six, x, 0.05, 0.6)
        # Air sucked in before each drop.
        if bar in (1, 11):
            r = dsp.rng("riser", bar)
            m = int(4 * BEAT * RATE)
            e = np.linspace(0, 1, m) ** 2.5
            noise = r.standard_normal((m, 2))
            lay(top, t0, np.stack([band(noise[:, c], 900, 9000) for c in (0, 1)], 1) * e[:, None], 0.10)
    # Everything but the drums makes way for the kick.
    t = np.arange(n) / RATE
    gate = np.ones(n)
    for d in ducks:
        i = int(d * RATE)
        m = min(n - i, int(0.30 * RATE))
        gate[i:i + m] = np.minimum(gate[i:i + m], 1 - 0.72 * np.exp(-(t[:m]) / 0.085))
    return kick_line, drums, bass, top, wet, gate


def mix(stems, kick_g=0.34, drums_g=0.85, bass_g=1.4, top_g=4.0, hall_g=1.6):
    kicks, drums, bass, top, wet, gate = stems
    n = len(gate)
    ir = dsp.room(size=(14.0, 9.0, 5.0), source=(6, 4, 2), ear=(7.5, 5, 1.7), t60=1.6, bright=0.75, length=1.9, seed=7)
    ir = ir / np.sqrt((ir ** 2).sum())
    hall = np.stack([dsp.fftconvolve(wet[:, c], ir[:, c])[:n] for c in (0, 1)], 1)
    x = kicks * kick_g + drums * drums_g + dsp.saturate(bass * 0.8, 1.3) * bass_g * gate[:, None] + top * top_g * gate[:, None] + high(hall, 220) * hall_g * (0.4 + 0.6 * gate[:, None])
    x = high(x, 34)
    x = dsp.peak(x, 1800, 2.0, 0.7)
    x = dsp.shelf(x, 6500, 1.5)
    x = dsp.squash(x / np.abs(x).max(), 0.30, 2.2, 0.008, 0.12)
    x = dsp.ceiling(x / np.abs(x).max() * 1.7, 0.86)
    return dsp.fade(x, 0, 1.2)


def track():
    return mix(stems())
