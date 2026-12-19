#!/usr/bin/env -S uv run --script
# /// script
# requires-python = ">=3.11"
# dependencies = ["numpy", "scipy", "soundfile"]
# ///
"""Trailer score: a 90.000 s, 48 kHz stereo score synthesised from code.

Run: uv run --script tools/trailer/01_score.py   (then 02_measure.py)

Writes artifacts/trailer/audio/score.wav, stem_{bed,pads,pulse,shimmer,hits}.wav (the stems sum to the
mix) and score.json (sections, hit times, duck). Everything is in D (D4 = 293.66 Hz), just intonation,
consonant stacks only: root, fifth, octave, ninth; F (minor third) sparingly; F sharp only from the fix
at 72.0. The harmony sits in 200 Hz-4 kHz so it survives small speakers; the sub is kept but quiet.
No partial above 12 kHz; bells and shimmer roll off gently above 9 kHz. Fixed seed, so every run is
identical.
"""
import json
from pathlib import Path

import numpy as np
import soundfile as sf
from scipy import signal
from scipy.interpolate import PchipInterpolator
from scipy.ndimage import minimum_filter1d, uniform_filter1d

SR = 48_000
DUR = 90.0
N = int(round(SR * DUR))
T = np.arange(N) / SR
OUT = Path(__file__).resolve().parents[2] / "artifacts" / "trailer" / "audio"
RNG = np.random.default_rng(1772)
TARGET_LUFS = -16.0
CEILING_DBTP = -1.3
MAX_PARTIAL_HZ = 12000.0
AIR_HZ = 9000.0  # bells and shimmer: partials rolled off gently above this (2-pole), none above 12 kHz


def air(f):
    return 1.0 / np.sqrt(1.0 + (f / AIR_HZ) ** 4)

D = 293.66


def hz(ratio, octave=0):
    return D * ratio * 2.0**octave


ROOT, NINTH, MIN3, MAJ3, FIFTH = 1.0, 9 / 8, 6 / 5, 5 / 4, 3 / 2
D1, D2, A2 = hz(ROOT, -3), hz(ROOT, -2), hz(FIFTH, -2)
D3, A3 = hz(ROOT, -1), hz(FIFTH, -1)
D4, E4, F4, FS4, A4 = hz(ROOT), hz(NINTH), hz(MIN3), hz(MAJ3), hz(FIFTH)
D5, E5, FS5, A5 = hz(ROOT, 1), hz(NINTH, 1), hz(MAJ3, 1), hz(FIFTH, 1)
D6, E6, A6, D7, E7 = hz(ROOT, 2), hz(NINTH, 2), hz(FIFTH, 2), hz(ROOT, 3), hz(NINTH, 3)


# ---- shapes ---------------------------------------------------------------------------------------------

def smooth(t, t0, t1):
    """Raised-cosine step from 0 at t0 to 1 at t1."""
    x = np.clip((t - t0) / (t1 - t0), 0.0, 1.0)
    return 0.5 - 0.5 * np.cos(np.pi * x)


def curve(points):
    """Smooth monotone (PCHIP) curve through (time, value) points, held flat outside them."""
    x, y = np.asarray(points, dtype=float).T
    f = PchipInterpolator(x, y)
    return lambda t: f(np.clip(t, x[0], x[-1]))


def pan_gains(p):
    a = (p + 1.0) * np.pi / 4.0
    return np.cos(a), np.sin(a)


def place(buf, x, i0, pan=0.0, delays=(0, 0)):
    """Add mono x starting at sample i0, equal-power panned, with a per-channel delay in samples."""
    for ch, g in enumerate(pan_gains(pan)):
        s = i0 + delays[ch]
        e = min(N, s + len(x))
        if e > s:
            buf[ch, s:e] += g * x[: e - s]


# ---- sources --------------------------------------------------------------------------------------------

def osc(f, i0, i1, cutoff, tilt=1.0):
    """Band-limited additive oscillator: harmonic k at k**-tilt (tilt 1 = saw), random harmonic phases
    (lower crest factor than a true saw), through a 2-pole low-pass |H| = 1/sqrt(1+(f/fc)^4) whose
    cutoff may move per sample. No partial above MAX_PARTIAL_HZ."""
    t = T[i0:i1]
    fc = np.broadcast_to(np.asarray(cutoff, dtype=float), t.shape)
    inv_fc4 = fc**-4.0
    fc_max = float(fc.max())
    x = np.zeros_like(t)
    for k in range(1, int(MAX_PARTIAL_HZ // f) + 1):
        if k**-tilt / np.sqrt(1 + (k * f / fc_max) ** 4) < 2e-3:
            break
        g = k**-tilt / np.sqrt(1.0 + (k * f) ** 4 * inv_fc4)
        x += g * np.sin(2 * np.pi * k * f * t + RNG.uniform(0, 2 * np.pi))
    return x


def voice(buf, f, on, atk, off, rel, level, cutoff, group, cents, pans, tilt=1.0, lfo_depth=0.15,
          max_delay=0.0006):
    """One sustained note: detuned copies of osc() spread across the stereo field, each with a small
    (< 0.6 ms) left/right delay difference; raised-cosine attack and release; slow amplitude LFO."""
    i0, i1 = int(on * SR), min(N, int(off * SR) + 1)
    t = T[i0:i1]
    env = level * smooth(t, on, on + atk) * (1.0 - smooth(t, off - rel, off)) * group(t)
    env *= 1.0 + lfo_depth * np.sin(2 * np.pi * RNG.uniform(0.03, 0.08) * t + RNG.uniform(0, 2 * np.pi))
    fc = cutoff(t)
    for c, p in zip(cents, pans):
        d = int(RNG.uniform(0, max_delay) * SR)
        delays = (d, 0) if RNG.random() < 0.5 else (0, d)
        x = osc(f * 2 ** (c / 1200), i0, i1, fc, tilt) * env / np.sqrt(len(cents))
        place(buf, x, i0, p, delays)


def thump(buf, t0, level, bright, tau=0.22, accent=0.0):
    """Soft low thump: D2 + D1 sines and a little low-passed noise; 8 ms raised-cosine attack, exp decay.
    A short D4 partial and a muffled 250-1000 Hz knock (a hull, heard through wood) carry it on small
    speakers; `bright` adds a D3 partial and more knock (a firmer, more present thump); `accent` adds a
    longer D4 + D5 ring for an entry that must read on small speakers."""
    i0 = int(round(t0 * SR))
    n = min(N - i0, int(max(1.6, 8 * tau) * SR))
    t = np.arange(n) / SR
    atk = smooth(t, 0, 0.008) * (1 - smooth(t, t[-1] - 0.3, t[-1]))  # tail faded, not cut
    body = np.sin(2 * np.pi * D2 * t) + 0.55 * np.sin(2 * np.pi * D1 * t) * np.exp(-t / (1.3 * tau))
    body += bright * np.sin(2 * np.pi * D3 * t) * np.exp(-t / (0.5 * tau))
    body += (0.2 + 0.4 * bright) * np.sin(2 * np.pi * D4 * t) * np.exp(-t / (0.35 * tau))
    body += accent * (np.sin(2 * np.pi * D4 * t) + 0.35 * np.sin(2 * np.pi * D5 * t)) * np.exp(-t * (1 / 0.3 - 1 / tau))
    noise = RNG.standard_normal(n)
    knock = signal.sosfilt(THUMP_LP, noise) * np.exp(-t / 0.045) * 2.5
    knock += (1.2 + 2.0 * bright) * signal.sosfilt(THUMP_BP, noise) * np.exp(-t / 0.03)
    place(buf, level * atk * (body * np.exp(-t / tau) + knock), i0)


THUMP_LP = signal.butter(4, 180, "lowpass", fs=SR, output="sos")
THUMP_BP = np.vstack([signal.butter(4, [250, 1000], "bandpass", fs=SR, output="sos"),
                      signal.butter(4, 2000, "lowpass", fs=SR, output="sos")])


def bell(buf, t0, f0, level, third=MIN3, decay=1.0, pan=0.0):
    """Bell from a ship's/church bell partial family (hum, prime, third, fifth, nominal, ...): each partial
    a slowly beating pair of sines, beating differently left and right; 6 ms attack; higher partials die
    sooner. Faint short upper partials give the strike its air, rolled off by air() and capped at 12 kHz."""
    partials = [(0.5, 0.5, 10.0), (1.0, 1.0, 7.5), (1.5, 0.28, 4.5), (2.0, 0.45, 4.0),
                (2.76, 0.06, 1.6), (3.0, 0.15, 2.6), (4.0, 0.07, 1.8), (5.4, 0.025, 0.9),
                (6.0, 0.03, 1.2), (6.8, 0.018, 0.7), (8.0, 0.016, 0.8), (9.2, 0.012, 0.5),
                (11.7, 0.009, 0.4), (15.2, 0.006, 0.3), (19.8, 0.004, 0.22)]
    if third:
        partials.append((third, 0.3, 5.0))
    i0 = int(round(t0 * SR))
    n = min(N - i0, int(14 * SR))
    t = np.arange(n) / SR
    atk = smooth(t, 0, 0.006) * (1 - smooth(t, t[-1] - 1.0, t[-1]))  # tail faded, not cut
    out = np.zeros((2, n))
    for r, a, t60 in partials:
        f = f0 * r
        if f > MAX_PARTIAL_HZ:
            continue
        env = atk * a * air(f) * np.exp(-6.9078 * t / (t60 * decay))
        beat = 0.2 + 0.1 * r
        ph = RNG.uniform(0, 2 * np.pi, 3)
        out[0] += env * 0.5 * (np.sin(2 * np.pi * (f + beat) * t) + np.sin(2 * np.pi * (f - beat) * t + ph[0]))
        out[1] += env * 0.5 * (np.sin(2 * np.pi * (f + beat) * t + ph[1]) + np.sin(2 * np.pi * (f - beat) * t + ph[2]))
    gl, gr = pan_gains(pan)
    buf[0, i0:i0 + n] += level * gl * out[0]
    buf[1, i0:i0 + n] += level * gr * out[1]


def grain(buf, t0, f, dur, level, pan):
    """Shimmer grain: Hann-windowed tone (harmonics 1-4 at 1, 0.3, 0.12, 0.06, rolled off by air(),
    none above 12 kHz), each harmonic a pair of sines 0.8 Hz apart whose phase differs left/right."""
    i0 = int(t0 * SR)
    n = min(N - i0, int(dur * SR))
    if n <= 0:
        return
    t = np.arange(n) / SR
    w = 0.5 - 0.5 * np.cos(2 * np.pi * t / dur)
    gl, gr = pan_gains(pan)
    for k, a in ((1, 1.0), (2, 0.3), (3, 0.12), (4, 0.06)):
        fk = k * f
        if fk > MAX_PARTIAL_HZ:
            break
        ph = RNG.uniform(0, 2 * np.pi, 2)
        g = level * a * air(fk) * w * 0.5
        s = np.sin(2 * np.pi * (fk + 0.4) * t + ph[0])
        buf[0, i0:i0 + n] += gl * g * (s + np.sin(2 * np.pi * (fk - 0.4) * t + ph[1]))
        buf[1, i0:i0 + n] += gr * g * (s + np.sin(2 * np.pi * (fk - 0.4) * t - ph[1]))


# ---- reverb ---------------------------------------------------------------------------------------------

def make_ir(seconds=7.0):
    """Stereo synthetic hall: noise 70 % shared and 30 % independent per channel (wet L/R correlation
    about 0.7), split in three bands with their own exponential decay (T60 6.5 / 5.0 / 2.2 s), low-passed
    at 11 kHz, 25 ms pre-delay, soft 30 ms onset, unit energy per channel."""
    n = int(seconds * SR)
    t = np.arange(n) / SR
    bands = [(signal.butter(4, 450, "lowpass", fs=SR, output="sos"), 6.5),
             (signal.butter(4, [450, 2500], "bandpass", fs=SR, output="sos"), 5.0),
             (signal.butter(4, [2500, 11000], "bandpass", fs=SR, output="sos"), 2.2)]
    lp = signal.butter(4, 11000, "lowpass", fs=SR, output="sos")
    ir = np.zeros((2, n))
    shared = RNG.standard_normal(n)
    for ch in range(2):
        noise = np.sqrt(0.7) * shared + np.sqrt(0.3) * RNG.standard_normal(n)
        x = sum(signal.sosfilt(sos, noise) * np.exp(-6.9078 * t / t60) for sos, t60 in bands)
        x = signal.sosfilt(lp, x)
        pre = int(0.025 * SR)
        x = np.concatenate([np.zeros(pre), x[: n - pre]]) * smooth(t, pre / SR, pre / SR + 0.03)
        ir[ch] = x / np.sqrt(np.sum(x**2))
    return ir


IR = make_ir()


def finish(dry, send):
    """Dry plus convolved reverb (left into the left IR, right into the right IR), DC removed."""
    wet = np.stack([signal.fftconvolve(dry[ch], IR[ch])[:N] for ch in range(2)])
    return signal.sosfiltfilt(HP, dry + send * wet, axis=-1)


HP = signal.butter(2, 20, "highpass", fs=SR, output="sos")


# ---- the score ------------------------------------------------------------------------------------------

def make_bed():
    buf = np.zeros((2, N))
    level = curve([(0, 0), (1.5, 0.07), (6, 0.42), (19, 0.46), (30, 0.58), (38.5, 0.62), (45, 0.62),
                   (56.5, 0.56), (61, 0.56), (71.8, 0.76), (72.4, 1.0), (75, 0.85), (77.5, 0.58),
                   (81.5, 0.5), (84, 0.52), (87, 0.6), (90, 0.6)])
    # low-pass open enough that the root's 3rd-8th harmonics (220-600 Hz) carry it on small speakers
    fc_base = curve([(0, 520), (19, 580), (38.5, 650), (56.5, 600), (61, 640), (72, 1100), (75, 800),
                     (81.5, 620), (90, 580)])
    cutoff = lambda t: fc_base(t) * (1 + 0.15 * np.sin(2 * np.pi * 0.023 * t))
    # one oscillator per note: detuned unisons this low beat in slow, deep notches. D4 doubles the root
    # quietly two octaves up, softer-edged (tilt 1.6).
    for f, lvl, p, tilt in ((D2, 0.85, 0.0, 1.0), (A2, 0.45, -0.15, 1.0), (D3, 0.45, 0.15, 1.0),
                            (D4, 0.16, 0.0, 1.6)):
        voice(buf, f, 0.0, 0.01, DUR + 1, 0.01, lvl, cutoff, level, (0,), (p,), tilt=tilt, lfo_depth=0.12,
              max_delay=0)
    sub = 0.2 * level(T) * np.sin(2 * np.pi * D1 * T)
    place(buf, sub, 0)
    return finish(buf, 0.25)


def make_pads():
    buf = np.zeros((2, N))
    # before 72.0 the build voices darken and dip 3 dB over 71.4-71.9; the fix chord has its own, brightest
    # low-pass from its first sample
    fc_base = curve([(0, 1000), (19, 1100), (38.5, 1350), (45, 1250), (48, 950), (56.5, 850), (61, 1050),
                     (71.4, 2400), (71.9, 1700), (77.5, 1500), (84, 1400), (87, 1700), (90, 1500)])
    fc_fix = curve([(72, 3400), (73.5, 3800), (77.5, 2000), (84, 1500), (90, 1500)])
    lfo = lambda t: 1 + 0.12 * np.sin(2 * np.pi * 0.04 * t + 1.0)
    cutoff, fix_cutoff = (lambda t: fc_base(t) * lfo(t)), (lambda t: fc_fix(t) * lfo(t))
    dip = [(71.4, 1.0), (71.9, 0.5), (72.5, 0.5)]  # dry -6 dB; with the reverb tail about -3 dB heard
    ga = curve([(0, 0.65), (19, 0.7), (26, 0.85), (38.5, 0.9), (45, 0.9), (48, 0.6), (56.5, 0.6), (61, 0.7)] + dip)
    gb = curve([(0, 0.8), (19, 0.8), (38.5, 0.9), (45, 0.9), (61, 0.6)] + dip)
    gfix = curve([(72, 1.35), (73.2, 1.5), (75, 1.0), (77.5, 0.6), (81.5, 0.5), (90, 0.5)])
    gfin = curve([(0, 1), (90, 1)])
    four = ((-8, -2.5, 3, 8.5), (-0.55, -0.15, 0.2, 0.6))
    five = ((-11, -5, 0, 5.5, 11), (-0.75, -0.4, 0, 0.4, 0.75))
    X = 72.35  # build voices release over 72.00-72.35 as the fix chord arrives
    # (freq, on, attack, off, release, level, group, spread)
    notes = [
        # pad A, the one slow pad of the night sky; thins to A3 alone through the scope (45-56.5)
        (D3, 2.0, 10, 49.0, 4.5, 0.75, ga, four), (A3, 2.0, 10, X, 0.35, 0.6, ga, four),
        (E4, 4.0, 10, 48.0, 3.5, 0.38, ga, four),
        (D3, 57.0, 6, X, 0.35, 0.7, ga, four), (E4, 58.5, 6, X, 0.35, 0.35, ga, four),
        (D4, 61.0, 5, X, 0.35, 0.4, ga, four),
        # pad B, enters at 19.0 with a slow line of crossfades (no glides)
        (D4, 19.0, 5, 47.0, 4.0, 0.35, gb, four), (A4, 19.0, 4, 30.0, 4.5, 0.42, gb, four),
        (D5, 25.5, 5.5, 36.0, 4.5, 0.36, gb, four), (E5, 31.5, 5.5, 42.5, 4.5, 0.32, gb, four),
        (A4, 38.0, 5, 47.5, 3.5, 0.38, gb, four),
        # the build 61-72: voices added upward, F (minor third) only in the last six seconds
        (A4, 61.0, 5, X, 0.35, 0.42, gb, four), (D5, 62.5, 5, X, 0.35, 0.34, gb, four),
        (E5, 64.5, 5, X, 0.35, 0.30, gb, four), (F4, 66.0, 4, X, 0.35, 0.24, gb, four),
        (A5, 67.5, 4, X, 0.35, 0.18, gb, four),
        # the fix at 72.0: D with fifth and ninth, F raised to F sharp, wide and bright
        (D3, 72.0, 0.15, 79.0, 5, 0.70, gfix, five), (A3, 72.0, 0.15, 79.0, 5, 0.60, gfix, five),
        (D4, 72.0, 0.15, 80.0, 6, 0.55, gfix, five), (E4, 72.0, 0.15, 85.5, 7, 0.42, gfix, five),
        (FS4, 72.0, 0.15, 85.0, 7, 0.36, gfix, five), (A4, 72.0, 0.15, 86.0, 6, 0.45, gfix, five),
        (D5, 72.0, 0.15, 86.0, 6, 0.36, gfix, five), (E5, 72.0, 0.15, 86.0, 6, 0.26, gfix, five),
        (FS5, 72.0, 0.15, 83.0, 6, 0.15, gfix, five), (A5, 72.0, 0.15, 85.0, 6, 0.16, gfix, five),
        (D6, 72.0, 0.15, 80.0, 6, 0.09, gfix, five),
        # the closing wide shot opens on the final chord's fifth, D4-A4, from 81.5; the rest of the chord
        # swells from 84.0 under the title, gentler than the fix
        (D4, 81.5, 1.5, DUR + 1, 1, 0.30, gfin, four), (A4, 81.5, 1.5, DUR + 1, 1, 0.22, gfin, four),
        (D3, 84.0, 3, DUR + 1, 1, 0.55, gfin, four), (A3, 84.0, 3, DUR + 1, 1, 0.45, gfin, four),
        (E4, 84.0, 3, DUR + 1, 1, 0.28, gfin, four), (FS4, 84.0, 3, DUR + 1, 1, 0.18, gfin, four),
        (D5, 84.0, 3, DUR + 1, 1, 0.18, gfin, four),
    ]
    for f, on, atk, off, rel, lvl, g, (cents, pans) in notes:
        voice(buf, f, on, atk, off, rel, lvl, fix_cutoff if g is gfix else cutoff, g, cents, pans)
    # width: side gain grows through the build, narrows in the dip, opens to its widest at the fix
    width = curve([(0, 0.8), (61, 0.8), (71.4, 0.95), (71.9, 0.8), (72.0, 0.8), (72.3, 1.25), (74.5, 1.2),
                   (78, 1.0), (90, 1.0)])(T)
    mid, side = (buf[0] + buf[1]) / 2, (buf[0] - buf[1]) / 2 * width
    return finish(np.stack([mid + side, mid - side]), 0.6)


PULSE_START, PULSE_END = 38.5, 71.5


def make_pulse():
    buf = np.zeros((2, N))
    level = curve([(38.5, 0.55), (45, 0.65), (56.5, 0.65), (61, 0.7), (71.5, 1.0)])
    bright = curve([(38.5, 0.1), (61, 0.15), (71.5, 0.45)])
    for k in range(int(PULSE_END - PULSE_START) + 1):
        tb = PULSE_START + k
        thump(buf, tb, level(tb), bright(tb), accent=1.0 if k == 0 else 0.0)  # the entry, still soft
        thump(buf, tb + 0.30, 0.35 * level(tb), 0.5 * bright(tb), tau=0.16)
    return finish(buf, 0.2)


def make_shimmer():
    """High twinkling grains from 45.0, denser and reaching higher into the fix, gone by 78."""
    buf = np.zeros((2, N))
    pool = [A5, D6, E6, A6, D7, E7]
    reach = curve([(45, 2.2), (56.5, 3.2), (61, 3.2), (70, 5.99)])
    level = curve([(45, 0), (47, 0.25), (56.5, 0.6), (58, 0.45), (61, 0.45), (72, 1.0), (74, 0.6),
                   (77.5, 0.12), (78.5, 0)])
    rate = curve([(45, 1.2), (56.5, 3.0), (61, 2.0), (72, 7.0), (75, 3.0), (78, 0.5)])
    t = 45.0
    while True:
        t += RNG.exponential(1 / float(rate(t)))
        if t > 77.0:
            break
        f = pool[RNG.integers(0, int(reach(t)) + 1)]
        grain(buf, t, f, RNG.uniform(1.6, 3.2), float(level(t)) * RNG.uniform(0.4, 1.0) * np.sqrt(D6 / f),
              RNG.uniform(-0.7, 0.7))
    return finish(buf, 0.8)


HITS = [(56.5, "the sight is marked: soft bell on D5, long tail"),
        (60.0, "sympathetic bell on A5, smaller"),
        (72.0, "the fix: low bell on D3 (major third partial) with D5 above and a deep thump, after a 3 dB pad dip over 71.4-71.9")]


def make_hits():
    buf = np.zeros((2, N))
    bell(buf, 56.5, D5, 1.0)
    bell(buf, 60.0, A5, 0.5, third=None, decay=0.6, pan=0.15)
    bell(buf, 72.0, D3, 0.85, third=MAJ3, decay=1.2)
    bell(buf, 72.0, D5, 0.3, third=MAJ3)
    thump(buf, 72.0, 1.1, 0.3, tau=0.55)
    return finish(buf, 0.6)


# ---- mix ------------------------------------------------------------------------------------------------

def k_weighted(x):
    x = signal.lfilter([1.53512485958697, -2.69169618940638, 1.19839281085285],
                       [1.0, -1.69065929318241, 0.73248077421585], x, axis=-1)
    return signal.lfilter([1.0, -2.0, 1.0], [1.0, -1.99004745483398, 0.99007225036621], x, axis=-1)


def integrated_lufs(x):
    """ITU-R BS.1770-4 integrated loudness (400 ms blocks, 75 % overlap, -70 LUFS and -10 LU gates)."""
    p = np.sum(k_weighted(x) ** 2, axis=0)
    c = np.concatenate([[0.0], np.cumsum(p)])
    blk, hop = int(0.4 * SR), int(0.1 * SR)
    s = np.arange(0, len(p) - blk + 1, hop)
    z = (c[s + blk] - c[s]) / blk
    z = z[z > 10 ** ((-70 + 0.691) / 10)]
    z = z[z > np.mean(z) * 10 ** (-1.0)]
    return -0.691 + 10 * np.log10(np.mean(z))


def tp_envelope(x):
    """Per-sample true-peak magnitude: max over both channels of the 4x oversampled signal."""
    up = np.abs(signal.resample_poly(x, 4, 1, axis=-1)).max(axis=0)
    return up[: 4 * N].reshape(N, 4).max(axis=1)


def master_curve():
    fade_out = 1.0 - smooth(T, 88.5, 90.0)
    guard = smooth(T, 0.0, 0.05)
    duck = 1.0 - 0.5 * (smooth(T, 78.6, 78.8) - smooth(T, 80.5, 81.2))  # -6.02 dB, full over 78.8-80.5
    return fade_out * guard * duck


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    stems = {"bed": 0.30 * make_bed(), "pads": 0.40 * make_pads(), "pulse": 0.55 * make_pulse(),
             "shimmer": 0.12 * make_shimmer(), "hits": 0.30 * make_hits()}
    m = master_curve()
    mix = sum(stems.values()) * m
    # loudness to target; if the true peak would pass the ceiling, a smooth gain-reduction curve (the same
    # on every stem, so stems still sum to the mix) takes it down: +/-80 ms min-hold, then a same-width
    # average, which cannot rise above the required gain.
    gain, lim = 1.0, np.ones(N)
    for _ in range(8):
        gain *= 10 ** ((TARGET_LUFS - integrated_lufs(mix * gain * lim)) / 20)
        tp = tp_envelope(mix * gain * lim)
        ceiling = 10 ** (CEILING_DBTP / 20)
        if tp.max() <= ceiling:
            break
        req = np.minimum(1.0, ceiling / np.maximum(tp, 1e-12))
        w = int(0.08 * SR)
        lim *= uniform_filter1d(minimum_filter1d(req, 2 * w + 1), 2 * w + 1)
    total = m * gain * lim
    print(f"master gain {20 * np.log10(gain):+.2f} dB, max gain reduction {-20 * np.log10(lim.min()):.2f} dB "
          f"(below 0.5 dB on {np.mean(lim > 10 ** (-0.5 / 20)) * 100:.1f} % of samples)")
    for name in stems:
        stems[name] = stems[name] * total
    mix = sum(stems.values())
    print(f"integrated {integrated_lufs(mix):.2f} LUFS, true peak {20 * np.log10(tp_envelope(mix).max()):.2f} dBTP")

    sections = [(0.0, 1.5, "silence; the bed fades in"),
                (1.5, 19.0, "night sky, stars named: bed and one slow pad"),
                (19.0, 38.5, "the sky turned: swell begins, second pad voice"),
                (38.5, 45.0, "sextant lifted: pulse enters at 60 bpm"),
                (45.0, 56.5, "through the scope: pads thinned, pulse, rising shimmer"),
                (56.5, 61.0, "sight marked: bell at 56.5, sympathetic bell at 60.0"),
                (61.0, 72.0, "three sights: the build"),
                (72.0, 73.0, "the fix: climax chord D-A-E-F#"),
                (73.0, 77.5, "daylight Sun sight: the glow decays"),
                (77.5, 81.5, "pocket for the ship's bell at 79.0 (music -6 dB over 78.8-80.5)"),
                (81.5, 88.5, "closing wide shot: D4-A4 enters; title and final chord swell at 84.0"),
                (88.5, 90.0, "fade to silence")]
    print("section RMS dBFS (mean of L/R): " + " ".join(f"{n:>8}" for n in stems))
    for a, b, _ in sections:
        sl = slice(int(a * SR), int(b * SR))
        row = [10 * np.log10(np.mean(s[:, sl] ** 2) + 1e-20) for s in stems.values()]
        print(f"  {a:5.1f}-{b:5.1f} " + " ".join(f"{v:8.1f}" for v in row))

    sf.write(OUT / "score.wav", mix.T, SR, subtype="PCM_24")
    for name, s in stems.items():
        sf.write(OUT / f"stem_{name}.wav", s.T, SR, subtype="PCM_24")
    score = {
        "file": "score.wav", "sample_rate": SR, "channels": 2, "frames": N, "duration_s": DUR,
        "format": "PCM 24-bit WAV",
        "key": "D minor / Dorian, centre D4 = 293.66 Hz, just intonation; F sharp only from 72.0",
        "sections": [{"start": a, "end": b, "description": d} for a, b, d in sections],
        "hits": [{"time": 38.5, "stem": "pulse", "description": "first pulse beat (60 bpm)"}]
                + [{"time": t, "stem": "hits", "description": d} for t, d in HITS]
                + [{"time": 84.0, "stem": "pads", "description": "final chord begins a 3 s swell"}],
        "pulse": {"stem": "pulse", "bpm": 60, "first_beat": PULSE_START, "last_beat": PULSE_END,
                  "beats": [PULSE_START + k for k in range(int(PULSE_END - PULSE_START) + 1)],
                  "note": "each beat is a soft low thump with a quieter second thump 0.30 s after"},
        "duck": {"gain_db": -6.02, "full_from": 78.8, "full_to": 80.5, "ramp_down_from": 78.6,
                 "ramp_up_until": 81.2, "reason": "ship's bell sound effect at 79.0"},
        "fade_out": {"start": 88.5, "end": 90.0},
        "stems": {n: f"stem_{n}.wav" for n in stems},
        "stems_sum_to_mix": True,
        "target": {"integrated_lufs": TARGET_LUFS, "true_peak_ceiling_dbtp": CEILING_DBTP},
    }
    (OUT / "score.json").write_text(json.dumps(score, indent=2) + "\n")
    print(f"wrote {OUT}")


if __name__ == "__main__":
    main()
