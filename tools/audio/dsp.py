"""Building blocks for ROOMFIRE's sounds: blasts, rung metal, rooms and level control (numpy + scipy).

Everything is made from physics-shaped parts and a seeded generator: no recordings, so no licences, and the
same files every time. All signals are float arrays at RATE; stereo is (n, 2).
"""
import math

import numpy as np
from scipy.signal import butter, fftconvolve, lfilter, sosfilt

RATE = 48000


def seconds(n):
    return np.arange(n) / RATE


def samples(t):
    return int(round(t * RATE))


def rng(name, take=0):
    """The generator of one sound: its name and take decide it, not the order the sounds are made in."""
    h = 2166136261
    for b in f"{name}#{take}".encode():
        h = ((h ^ b) * 16777619) & 0xFFFFFFFF
    return np.random.default_rng(h)


# ---------------------------------------------------------------- filters

def low(x, hz, order=2):
    return sosfilt(butter(order, min(hz, RATE * 0.49), "low", fs=RATE, output="sos"), x, axis=0)


def high(x, hz, order=2):
    return sosfilt(butter(order, hz, "high", fs=RATE, output="sos"), x, axis=0)


def band(x, lo, hi, order=2):
    return high(low(x, hi, order), lo, order)


def peak(x, hz, db, q=1.0):
    """A bell EQ (RBJ cookbook)."""
    a, w = 10 ** (db / 40), 2 * math.pi * hz / RATE
    s = math.sin(w) / (2 * q)
    b = np.array([1 + s * a, -2 * math.cos(w), 1 - s * a])
    d = np.array([1 + s / a, -2 * math.cos(w), 1 - s / a])
    return lfilter(b / d[0], d / d[0], x, axis=0)


def shelf(x, hz, db):
    """A high shelf: everything over hz by db."""
    a, w = 10 ** (db / 40), 2 * math.pi * hz / RATE
    c, s = math.cos(w), math.sin(w) / 2 * math.sqrt(2)
    r = 2 * math.sqrt(a) * s
    b = np.array([a * ((a + 1) + (a - 1) * c + r), -2 * a * ((a - 1) + (a + 1) * c), a * ((a + 1) + (a - 1) * c - r)])
    d = np.array([(a + 1) - (a - 1) * c + r, 2 * ((a - 1) - (a + 1) * c), (a + 1) - (a - 1) * c - r])
    return lfilter(b / d[0], d / d[0], x, axis=0)


def swept_low(x, start, end, tau):
    """A one-pole low pass whose corner falls from start to end Hz: air and walls eat the top first."""
    t = seconds(len(x))
    k = 1 - np.exp(-2 * math.pi * (end + (start - end) * np.exp(-t / tau)) / RATE)
    y = np.empty_like(x)
    s = 0.0
    for i in range(len(x)):
        s += k[i] * (x[i] - s)
        y[i] = s
    return y


# ---------------------------------------------------------------- sources

def at(length, parts):
    """Lays parts (start seconds, signal, gain) on a line of `length` seconds."""
    out = np.zeros(samples(length))
    for start, x, gain in parts:
        i = samples(start)
        n = min(len(x), len(out) - i)
        if n > 0:
            out[i:i + n] += x[:n] * gain
    return out


def blast(positive, length=0.02, ringing=1.0):
    """The Friedlander wave of a muzzle blast: a jump, then a fall through zero after `positive` seconds."""
    t = seconds(samples(length)) / positive
    return (1 - t) * np.exp(-ringing * t)


def nwave(width):
    """The N of a passing shock, as a wall gives it back."""
    n = max(4, samples(width))
    return np.linspace(1, -1, n) * np.hanning(n + 2)[1:-1] ** 0.25


def jet(r, length, attack, decay, lo, hi):
    """Gas or air rushing out: noise in a band with a fast rise and an exponential fall."""
    n = samples(length)
    t = seconds(n)
    return band(r.standard_normal(n), lo, hi) * (1 - np.exp(-t / attack)) * np.exp(-t / decay)


def crackle(r, length, rate, decay, lo, hi):
    """Grit: single grains at random moments that thin out."""
    n = samples(length)
    t = seconds(n)
    hits = (r.random(n) < rate / RATE * np.exp(-t / decay)) * r.standard_normal(n)
    return band(hits, lo, hi)


def rung(r, length, modes, strike=0.0004, noise=0.5):
    """Struck metal, wood or plastic. modes: (Hz, seconds to fall 60 dB, gain); the blow itself is a short noise."""
    n = samples(length)
    t = seconds(n)
    out = np.zeros(n)
    for hz, t60, gain in modes:
        hz *= 1 + r.normal(0, 0.012)
        out += gain * (1 + r.normal(0, 0.12)) * np.sin(2 * math.pi * hz * t + r.uniform(0, 2 * math.pi)) * np.exp(-6.91 * t / t60)
    out *= 1 - np.exp(-t / (strike * 0.35))
    hit = r.standard_normal(n) * np.exp(-t / strike)
    return out + high(hit, 900) * noise * max((abs(g) for _, _, g in modes), default=1.0)


def part(r, length, lo, hi, t60, count=26, tilt=0.7, strike=0.0005, noise=0.6, damp=0.5):
    """A blow on a real part: many modes at uneven notes between lo and hi Hz, so it clacks and does not sing.

    tilt: the gain left per octave up; damp: how much sooner the high ones die; strike: how long the blow lasts.
    """
    n = samples(length)
    t = seconds(n)
    f = np.exp(r.uniform(math.log(lo), math.log(hi), count))
    g = r.rayleigh(0.8, count) * tilt ** np.log2(f / lo)
    out = np.zeros(n)
    for hz, gain in zip(f, g):
        out += gain * np.sin(2 * math.pi * hz * t + r.uniform(0, 2 * math.pi)) * np.exp(-6.91 * t / (t60 * (lo / hz) ** damp * r.uniform(0.6, 1.3)))
    out *= 1 - np.exp(-t / (strike * 0.35))
    hit = band(r.standard_normal(n), lo * 1.5, min(hi * 1.6, 17000), 1) * np.exp(-t / (strike * 3))
    return out / (np.abs(out).max() + 1e-12) + hit / (np.abs(hit).max() + 1e-12) * noise


def sweep(f0, f1, length, tau, decay):
    """A falling thump: the pressure of the blast as a chest or a phone's body gives it."""
    t = seconds(samples(length))
    f = f1 + (f0 - f1) * np.exp(-t / tau)
    return np.sin(2 * math.pi * np.cumsum(f) / RATE) * np.exp(-t / decay)


# ---------------------------------------------------------------- the room

_ROOMS = {}


def room(size=(4.6, 3.7, 2.6), source=(2.2, 1.6, 1.45), ear=(2.0, 1.4, 1.6), t60=0.42, bright=0.62, length=0.7, seed=1):
    """Stereo impulse response of a furnished room without its direct sound: image sources, then a diffuse tail."""
    key = (size, source, ear, t60, bright, length, seed)
    if key in _ROOMS:
        return _ROOMS[key]
    r = np.random.default_rng(seed)
    n = samples(length)
    out = np.zeros((n, 2))
    size, source, ear = map(np.array, (size, source, ear))
    direct = max(np.linalg.norm(source - ear), 0.35)
    early = np.zeros((n, 2))
    for i in range(-3, 4):
        for j in range(-3, 4):
            for k in range(-3, 4):
                bounces = abs(i) + abs(j) + abs(k)
                if bounces == 0 or bounces > 4:
                    continue
                at_ = np.array([(q * s + (p if q % 2 == 0 else s - p)) for q, s, p in zip((i, j, k), size, source)])
                for side in (0, 1):
                    d = np.linalg.norm(at_ - ear - np.array([(-0.09, 0.09)[side], 0, 0]))
                    s = samples((d - direct) / 343.0)
                    if s < n:
                        early[s, side] += direct / d * bright ** bounces * r.uniform(0.75, 1.1)
    # Furniture softens each bounce.
    early = low(early, 6500, 1)
    t = seconds(n)
    tail = r.standard_normal((n, 2))
    tail = low(high(tail, 140, 1), 5200, 1)
    tail *= (np.exp(-6.91 * t / t60) * (1 - np.exp(-t / 0.012)))[:, None]
    # The tail takes over at the level the images reach.
    ref = np.sqrt(np.mean(early[samples(0.015):samples(0.04)] ** 2))
    tail *= ref / (np.sqrt(np.mean(tail[samples(0.015):samples(0.04)] ** 2)) + 1e-12)
    out = early + tail
    _ROOMS[key] = out
    return out


def in_room(x, wet, **how):
    """Mono x in the room: itself in the middle and the room around it."""
    ir = room(**how)
    w = np.stack([fftconvolve(x, ir[:, c]) for c in (0, 1)], 1)
    w[:len(x)] *= wet
    w[len(x):] *= wet
    w[:len(x), 0] += x
    w[:len(x), 1] += x
    return w


# ---------------------------------------------------------------- level

def saturate(x, drive):
    """Tape and air: loud peaks turn into harmonics, which a phone's speaker can play."""
    return np.tanh(x * drive) / math.tanh(drive)


def squash(x, threshold, ratio, attack, release, knee_link=True):
    """A compressor. Stereo is linked."""
    s = np.abs(x).max(1) if x.ndim == 2 else np.abs(x)
    a, b = math.exp(-1 / (attack * RATE)), math.exp(-1 / (release * RATE))
    e, env = 0.0, np.empty(len(s))
    for i, v in enumerate(s):
        e = v + (e - v) * (a if v > e else b)
        env[i] = e
    over = np.maximum(env / threshold, 1.0)
    g = over ** (1 / ratio - 1)
    return x * (g[:, None] if x.ndim == 2 else g)


def ceiling(x, top=0.89):
    """A look-ahead limiter: 1 ms ahead, 60 ms back."""
    ahead = samples(0.001)
    s = np.abs(x).max(1) if x.ndim == 2 else np.abs(x)
    need = np.minimum(1.0, top / np.maximum(s, 1e-9))
    hold = np.array([need[i:i + ahead].min() for i in range(len(need))])
    back = math.exp(-1 / (0.06 * RATE))
    g, out = 1.0, np.empty(len(hold))
    for i, v in enumerate(hold):
        g = v if v < g else v + (g - v) * back
        out[i] = g
    return x * (out[:, None] if x.ndim == 2 else out)


def fade(x, inn=0.0, out=0.01):
    x = np.array(x, float)
    a, b = samples(inn), samples(out)
    ramp = (lambda n: np.sin(np.linspace(0, math.pi / 2, n)) ** 2)
    if a:
        x[:a] *= ramp(a)[:, None] if x.ndim == 2 else ramp(a)
    if b:
        x[-b:] *= ramp(b)[::-1][:, None] if x.ndim == 2 else ramp(b)[::-1]
    return x


def trim(x, floor_db=-62):
    """Cuts the end where nothing is heard any more."""
    s = np.abs(x).max(1) if x.ndim == 2 else np.abs(x)
    k = np.nonzero(s > s.max() * 10 ** (floor_db / 20))[0]
    return x[:min(len(x), k[-1] + samples(0.02))] if len(k) else x


def level(x, peak_db):
    return x * (10 ** (peak_db / 20) / (np.abs(x).max() + 1e-12))


def loudness(x):
    """The loudest 50 ms, in dB, weighted roughly as a phone and an ear do (300 Hz to 8 kHz)."""
    m = x.mean(1) if x.ndim == 2 else x
    y = band(np.concatenate([m, np.zeros(samples(0.05))]), 300, 8000, 1) ** 2
    w = samples(0.05)
    c = np.cumsum(np.concatenate([[0.0], y]))
    return 10 * math.log10((c[w:] - c[:-w]).max() / w + 1e-12)
