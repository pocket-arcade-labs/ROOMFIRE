"""The front end's sounds and the room's stings: docs/design/ui-cue-sheet.json, in open fifths on D (the motif is D, A, E).

Nothing glows or shimmers: small struck parts with a short life, a little of the room behind the longer ones.
"""
import math

import numpy as np

import dsp
from dsp import at, band, high, jet, part, sweep

D5, A5, E6 = 587.33, 880.0, 1318.51
PENTATONIC = (1.0, 9 / 8, 5 / 4, 3 / 2, 5 / 3, 2.0)


def unit(x):
    return x / (np.abs(x).max() + 1e-12)


def note(hz, length, decay, hard=0.35):
    """A small steel bar, damped: a clear pitch behind a hard start, so it taps and does not beep."""
    n = dsp.samples(length)
    t = dsp.seconds(n)
    r = dsp.rng("note", int(hz))
    out = np.zeros(n)
    for k, g, d in ((1, 1.0, 1.0), (2.0, 0.20, 0.6), (2.76, 0.55 * hard, 0.45), (5.4, 0.42 * hard, 0.25), (8.93, 0.25 * hard, 0.15)):
        if hz * k < 16000:
            out += g * np.sin(2 * math.pi * hz * k * t + 0.4 * k) * np.exp(-t / (decay * d))
    knock = part(r, length, max(500, hz * 0.8), 9000, 0.020, 18, 0.85, 0.0004, 0.9)
    return unit(unit(out * (1 - np.exp(-t / 0.0005))) + knock * (0.25 + 0.75 * hard))


def tick(name, lo, hi, t60=0.018, body=1000, amount=0.3, length=0.05):
    r = dsp.rng(name)
    t = dsp.seconds(dsp.samples(length))
    return unit(part(r, length, lo, hi, t60, 18, 0.95, 0.0004, 1.0) + amount * np.sin(2 * math.pi * body * t) * np.exp(-t / 0.0028))


def dry(x, end=0.008):
    return dsp.fade(dsp.trim(high(x, 120), -50), 0.0002, end)


def air(x, wet=0.35, t60=0.5):
    return dsp.fade(dsp.trim(dsp.in_room(high(x, 90), wet, t60=t60, length=0.9), -52), 0.0002, 0.08)


def motif(octave=0.5, gap=0.105, last=0.45, tones=(D5, A5, E6)):
    """D, A, E on steel: the sound of the brand."""
    return at(gap * (len(tones) - 1) + last + 0.2, [(gap * i, note(hz * octave, last + 0.2, 0.10 + 0.05 * i), 0.8 + 0.1 * i) for i, hz in enumerate(tones)])


def sting(chord, bass, length=2.0, rise=False):
    """A room sting: a low hit, the chord let ring."""
    r = dsp.rng("sting" + str(bass))
    parts = [(0, sweep(bass * 2.2, bass, 0.9, 0.02, 0.22), 0.9), (0, unit(jet(r, 0.4, 0.0006, 0.03, 200, 5000)), 0.5), (0.0005, part(r, 0.6, 300, 7000, 0.22, 30, 0.78, 0.0008, 0.5), 0.25)]
    for i, hz in enumerate(chord):
        parts.append((0.02 + (0.09 * i if rise else 0.012 * i), note(hz, length - 0.3, 0.55, 0.5), 0.5))
        parts.append((0.02 + (0.09 * i if rise else 0.012 * i), note(hz * 1.004, length - 0.3, 0.5, 0.2), 0.3))
    y = dsp.in_room(dsp.saturate(unit(at(length, parts)), 1.6), 0.5, t60=0.8, length=1.0)[:dsp.samples(length)]
    return dsp.fade(y, 0, 0.5)


def sheet():
    r = dsp.rng("sheet")
    n = dsp.samples(0.13)
    e = np.sin(np.linspace(0, math.pi, n)) ** 1.5 * np.linspace(0.5, 1, n)
    return dsp.fade(band(r.standard_normal(n), 700, 4200) * e, 0.01, 0.02)


def go():
    """GO: the countdown's last."""
    r = dsp.rng("go")
    x = at(0.9, [(0, note(D5, 0.7, 0.28, 0.6), 0.8), (0, note(A5, 0.7, 0.24, 0.6), 0.6), (0, note(D5 / 2, 0.7, 0.3, 0.3), 0.7), (0, sweep(160, 62, 0.5, 0.02, 0.09), 0.6), (0, unit(jet(r, 0.3, 0.0004, 0.018, 400, 8000)), 0.5)])
    return air(dsp.saturate(unit(x), 1.8), 0.4)


def respawn():
    n = 0.4
    t = dsp.seconds(dsp.samples(n))
    r = dsp.rng("respawn")
    rise = band(r.standard_normal(len(t)), 400, 6000) * (t / n) ** 2.2
    return air(at(0.75, [(0, unit(rise), 0.45), (n - 0.02, note(D5, 0.3, 0.11), 0.7), (n - 0.02, note(A5, 0.3, 0.10), 0.6)]), 0.35)


def cues():
    """File name (the cue's id with _ for .): what it is, and its level in dB as the cue sheet has it."""
    low2 = lambda a, b, gap: at(0.32, [(0, note(a, 0.15, 0.035, 0.7), 1.0), (gap, note(b, 0.2, 0.05, 0.7), 1.0)])
    out = {
        "ui_press": (dry(tick("press", 1900, 6000)), -24),
        "ui_press_primary": (dry(tick("primary", 1300, 5200, 0.024, 720, 0.6)), -22),
        "ui_select": (dry(note(D5 * 2, 0.07, 0.014, 0.8)), -24),
        "ui_toggle_on": (dry(at(0.09, [(0, tick("ton", 1700, 6000, 0.012), 0.5), (0.022, note(A5 * 2, 0.06, 0.012, 0.8), 1.0)])), -24),
        "ui_toggle_off": (dry(at(0.09, [(0, tick("toff", 1700, 6000, 0.012), 0.5), (0.022, note(D5 * 2, 0.06, 0.012, 0.8), 1.0)])), -24),
        "ui_back": (dry(at(0.1, [(0, note(A5 * 1.5, 0.05, 0.012, 0.8), 0.8), (0.026, note(A5, 0.07, 0.016, 0.8), 1.0)])), -24),
        "ui_sheet": (sheet(), -30),
        "ui_sheet_close": (sheet()[::-1].copy(), -30),
        "ui_reject": (dry(low2(233.08, 220.0, 0.075), 0.02), -20),
        "ui_error": (dry(low2(261.63, 174.61, 0.095), 0.02), -20),
        "ui_confirm": (air(at(0.4, [(0, note(D5, 0.2, 0.045), 0.8), (0.07, note(A5, 0.3, 0.075), 1.0)]), 0.2, 0.3), -22),
        "launch_reveal": (dsp.fade(air(at(1.1, [(0.02 + 0.10 * i, note(hz / 2, 0.8, 0.30, 0.1), 0.6 + 0.1 * i) for i, hz in enumerate((D5, A5, E6))]), 0.6, 0.8), 0.05, 0.3), -24),
        "qr_found": (dry(at(0.12, [(0, tick("qr", 2400, 9000, 0.02, 1760, 0.8), 0.8), (0.03, note(A5 * 2, 0.08, 0.018, 0.8), 1.0)])), -20),
        "origin_locked": (air(motif(0.5, 0.105, 0.3), 0.3), -14),
        "lobby_join": (air(at(0.45, [(0, note(A5 / 2, 0.2, 0.05), 0.8), (0.09, note(D5, 0.3, 0.08), 1.0)]), 0.25), -20),
        "lobby_leave": (air(at(0.45, [(0, note(D5, 0.2, 0.05), 0.8), (0.09, note(A5 / 2, 0.3, 0.08), 1.0)]), 0.25), -20),
        "lobby_synced": (air(motif(0.5, 0.09, 0.22, (D5, A5)), 0.25), -20),
        "match_countdown": (air(at(0.2, [(0, note(D5, 0.18, 0.045, 0.9), 1.0), (0, tick("count", 900, 5000, 0.03, 293.7, 0.8, 0.1), 0.6)]), 0.2, 0.3), -12),
        "match_countdown_go": (go(), -9),
        # The news of a match: up a fifth for whom it is good, down a fifth and lower for the others. Both sound in one room at once.
        "news_good": (air(at(0.7, [(0, note(D5, 0.3, 0.07, 0.6), 0.9), (0.09, note(A5, 0.5, 0.14, 0.5), 1.0), (0.09, note(D5, 0.5, 0.12, 0.3), 0.5)]), 0.3, 0.4), -12),
        "news_bad": (air(at(0.8, [(0, note(A5 / 2, 0.3, 0.08, 0.6), 0.9), (0.12, note(D5 / 2, 0.6, 0.18, 0.6), 1.0), (0.12, sweep(150, 73.42, 0.3, 0.02, 0.09), 0.5)]), 0.3, 0.4), -12),
        "result_banner_win": (sting((D5 / 2, A5 / 2, D5, 739.99, A5), 73.42, 2.0, True), -10),
        "result_banner_lose": (sting((D5 / 2, 349.23, A5 / 2, D5), 55.0, 2.0), -10),
        "result_banner_draw": (sting((D5 / 2, 392.0, A5 / 2, D5), 73.42, 2.0), -10),
        "xp_count": (dry(tick("xp", 3000, 9000, 0.008, 2000, 0.2, 0.03)), -26),
        "level_up": (air(motif(1.0, 0.10, 0.55), 0.4, 0.7), -14),
        "mvp": (air(motif(0.5, 0.12, 0.7) + 0.6 * motif(0.25, 0.12, 0.7), 0.5, 0.8), -10),
        "rec_start": (dry(at(0.14, [(0, tick("rec", 1500, 7000, 0.02), 1.0), (0.062, tick("rec2", 1700, 7500, 0.02), 0.9)])), -18),
        "respawn": (respawn(), -14),
    }
    out["toast_warn"] = (out["ui_reject"][0], -26)
    out["recap_ready"] = (out["ui_confirm"][0], -24)
    return out
