#!/usr/bin/env -S uv run --script
# /// script
# requires-python = ">=3.11"
# dependencies = ["numpy", "scipy", "soundfile", "pillow"]
# ///
"""Trailer edit v2b: a 90.000 s cut built from the edit decision list below, the in-engine frames, the score
and the game's own sound effects.

Run: uv run --script tools/trailer/03_edit.py

Reads artifacts/trailer/shots.json, shots/<name>/%05d.jpg, audio/score.{wav,json}, sfx/*.wav.
Writes artifacts/trailer/cut/landfall-trailer-v2b.mp4 (1080p60, ~12 Mbit/s), -v2b-small.mp4 (under 28 MB),
-v2b-sheet.png (one frame per two seconds), -v2b-hits.png (a frame at each hit), and prints loudness, true
peak, duration, black and frozen stretches. Graded segments are cached in cut/work/ by their parameters, so
editing the list re-renders only the rows that changed.

The edit decision list: one row per shot, in timeline order; the first shot starts at 1.5 s (after black)
and each row runs for its duration, so the rows must add up to 88.5 s.
  in     first source frame (0-based), or "-" with an anchor
  dur    seconds on the timeline (whole frames at 60 fps)
  grade  a key of GRADES
  trans  how the shot comes in: "cut", "dis<seconds>" (a dissolve centred on the cut) or "fade<seconds>"
         (from black; first row only)
  anchor "<event>[#n]@<time>": slide the shot so the n-th (1-based) event of that name lands on that time
Sound effects follow automatically from each shot's events in shots.json (SFX below).
"""
import hashlib
import json
import re
import subprocess
import sys
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

import numpy as np
import soundfile as sf
from PIL import Image, ImageDraw, ImageFont
from scipy import signal
from scipy.ndimage import maximum_filter1d, minimum_filter1d, uniform_filter1d

EDL = """
# shot               in    dur   grade     trans    anchor
open-night           90   10.0   night     fade2.0
ins-three-names      30    2.8   twilight  dis1.0            # Altair, Vega, Deneb named; out just after Deneb
point-stars-globe   380    4.7   deck      cut               # same pointing seen at the globe: Altair lights
sky-grab            100    8.0   twilight  dis1.0            # from the grip; out before the sky coasts to a stop
ins-wheel-sky         0    3.5   twilight  cut               # three spins of the chronometer wheel, the sky wheels
globe-roll          130    4.0   deck      dis1.0
ins-globe-hand        0    4.0   twilight  cut
# 38.5-72.0: on the pulse, one beat per second
ins-reach-sextant     -    2.0   twilight  cut      grab-object@38.5
sextant-pickup      240    1.0   twilight  cut               # its lines of sight leave it
scope                 -    2.0   twilight  cut      seat@42.5
ins-micrometer       39    2.0   twilight  cut               # the drum turns, a detent a minute
scope-eyepiece      180    2.0   eyepiece  cut               # Vega drops into the field
ghost-circle        100    2.0   deck      cut
scope               400    2.0   twilight  cut
ins-micrometer      150    1.0   twilight  cut
ghost-circle        240    2.0   deck      cut
scope-eyepiece        -    3.0   eyepiece  cut      mark@56.5
ins-trigger-mark     95    1.0   twilight  cut               # the sextant comes down, the slip on the table
ghost-circle          -    2.0   deck      cut      mark@60.0
ins-slip-touch       40    2.0   twilight  cut               # the tip touches the dip line
fix-slips             -    2.0   chart     cut      mark@62.5   # Capella's slip lands on the cut
ins-cue              18    1.0   deck      cut
scope                20    1.0   twilight  cut
fix-globe             -    3.0   deck      cut      mark#2@68.5
fix                 175    4.0   chart     cut               # last stroke lands at frame 325 = 72.0
ins-shades           40    2.0   day       cut               # four shade clicks, the glare resolves
sun-noon            250    2.3   day       cut               # the limb comes down to the horizon
ins-bell              -    2.2   deck      cut      bell@79.0
lost-bell           192    1.5   deck      cut               # the same strike, wide: the error and the globe
closing-wide        285    8.5   dusk      dis1.5
"""

# Per-shot grades, applied in 16-bit RGB after the downscale. Curves keep 0 at 0 (black stays black).
GRADES = {
    # full night: lift the low mids hard so sky and sea separate, stars brighten as points
    "night": dict(curve="0/0 0.02/0.018 0.045/0.062 0.09/0.145 0.2/0.30 0.45/0.60 1/1", sat=1.15),
    # dark deck and third-person shots at dusk
    "deck": dict(curve="0/0 0.03/0.026 0.1/0.135 0.25/0.33 0.5/0.6 0.8/0.86 1/1", sat=1.12,
                 balance="bs=0.02:rh=0.02"),
    # twilight sky and sea: a gentle S, richer colour, warm highlights over cool shadows
    "twilight": dict(curve="0/0 0.1/0.085 0.25/0.24 0.5/0.53 0.8/0.84 1/1", sat=1.25,
                     balance="bs=0.03:rh=0.03:bh=-0.02"),
    # through the eyepiece: a flat field, stretched so the horizon line and the star read
    "eyepiece": dict(curve="0/0 0.3/0.24 0.42/0.40 0.47/0.49 0.6/0.65 1/1", sat=1.0,
                     balance="rh=0.02:bh=-0.02"),
    # the plotting sheet and slips: contrast around the paper so the lines read
    "chart": dict(curve="0/0 0.05/0.04 0.25/0.22 0.37/0.40 0.5/0.58 1/1", sat=1.15),
    # noon: tame the white-out, keep a little colour
    "day": dict(curve="0/0 0.25/0.21 0.5/0.47 0.8/0.78 0.95/0.89 1/0.92", sat=1.1, balance="rm=0.01:bm=-0.01"),
    # the closing wide: twilight colour, a slightly deeper low end
    "dusk": dict(curve="0/0 0.04/0.035 0.12/0.15 0.3/0.36 0.6/0.68 1/1", sat=1.2,
                 balance="bs=0.03:rh=0.03"),
}

# event -> (sound file, gain dB on the file, which is normalised to -1 dBFS peak); pitch/level spread as the game
SFX = {
    "tick": ("chronometer-tick", -23.0),
    "detent": ("micrometer-detent", -19.0),
    "wheel-click": ("chronometer-wheel-click", -19.0),
    "seat": ("eyepiece-seat", -13.0),
    "lever": ("chronometer-lever", -17.0),
    "grab-object": ("grab", -15.0),
    "release-object": ("release-to-cradle", -16.0),
    "shade": ("shade-flip", -14.0),
    "mark": ("mark-tone", -11.0),
    "bell": ("mark-tone", -11.0 + 20 * np.log10(1.5)),   # the game strikes the bell with the mark tone at 1.5x
}
SPREAD = {"detent": 0.04, "wheel-click": 0.04, "tick": 0.006}
UNDUCKED = {"mark", "bell"}          # hit sounds stay on top of the score
TICKS_BEFORE = 38.5                  # the chronometer's ticks until the score's pulse takes over
WATER_DB = -33.0                     # water bed RMS before the master gain
TARGET_LUFS, CEILING_DBTP = -14.0, -1.5

FPS, W, H, LEAD, TOTAL = 60, 1920, 1080, 1.5, 90.0
ROOT = Path(__file__).resolve().parents[2]
TR = ROOT / "artifacts" / "trailer"
OUT = TR / "cut"
WORK = OUT / "work"
NAME = "landfall-trailer-v2b"
FONT = "/System/Library/Fonts/Supplemental/Didot.ttc"


def run(cmd, **kw):
    r = subprocess.run(cmd, capture_output=True, text=True, **kw)
    if r.returncode != 0:
        sys.exit(f"FAIL {' '.join(map(str, cmd))[:300]}\n{r.stderr[-3000:]}")
    return r


# ---------------------------------------------------------------- the list

def parse_edl(shots):
    rows, t = [], LEAD
    for line in EDL.strip().splitlines():
        line = re.split(r"\s+# ", line.strip())[0]
        if not line or line.startswith("#"):
            continue
        f = line.split()
        shot, inp, dur, grade, trans = f[:5]
        anchor = f[5] if len(f) > 5 else None
        meta = shots[shot]
        n = int(round(float(dur) * FPS))
        if anchor:
            m = re.fullmatch(r"([\w-]+)(?:#(\d+))?@([\d.]+)", anchor)
            name, nth, at = m.group(1), int(m.group(2) or 1), float(m.group(3))
            frames = [e["frame"] for e in meta["events"] if e["event"] == name]
            first = frames[nth - 1] - int(round((at - t) * FPS))
        else:
            first = int(inp)
        d = 0.0
        if trans.startswith("dis"):
            d = float(trans[3:])
        rows.append(dict(shot=shot, first=first, n=n, start=t, grade=grade, trans=trans, dis=d, anchor=anchor))
        t = round(t + n / FPS, 6)
    if abs(t - TOTAL) > 1e-6:
        sys.exit(f"FAIL the list runs to {t:.3f} s, not {TOTAL}")
    for i, r in enumerate(rows):   # handles: half of each dissolve comes from either side of the cut
        r["head"] = int(round(r["dis"] * FPS / 2))
        r["tail"] = int(round(rows[i + 1]["dis"] * FPS / 2)) if i + 1 < len(rows) else 0
    for r in rows:
        lo, hi = r["first"] - r["head"], r["first"] + r["n"] + r["tail"]
        if lo < 0 or hi > shots[r["shot"]]["frames"]:
            sys.exit(f"FAIL {r['shot']} needs frames {lo}-{hi - 1}, has 0-{shots[r['shot']]['frames'] - 1}")
    return rows


# ---------------------------------------------------------------- picture

def grade_filter(name):
    g = GRADES[name]
    s, (lr, lg, lb) = g["sat"], (0.2126, 0.7152, 0.0722)
    mix = ":".join(f"{a}{b}={(lv * (1 - s) + (s if a == b else 0)):.5f}"
                   for a in "rgb" for b, lv in zip("rgb", (lr, lg, lb)))
    f = [f"curves=all='{g['curve']}'", f"colorchannelmixer={mix}"]
    if g.get("balance"):
        f.append(f"colorbalance={g['balance']}:pl=1")
    return ",".join(f)


ENC10 = ["-c:v", "libx264", "-preset", "veryfast", "-crf", "4", "-pix_fmt", "yuv444p10le",
         "-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709", "-color_range", "tv"]


def render_segment(r):
    lo, n = r["first"] - r["head"], r["n"] + r["head"] + r["tail"]
    src = TR / "shots" / r["shot"]
    key = json.dumps([r["shot"], lo, n, GRADES[r["grade"]], (src / f"{lo:05d}.jpg").stat().st_mtime], sort_keys=True)
    out = WORK / f"seg-{r['shot']}-{lo}-{n}-{hashlib.sha1(key.encode()).hexdigest()[:8]}.mkv"
    if not out.exists():
        vf = (f"scale={W}:{H}:flags=lanczos+accurate_rnd+full_chroma_int:in_range=pc:in_color_matrix=bt601,"
              f"format=gbrp16le,{grade_filter(r['grade'])},"
              f"scale=out_color_matrix=bt709:out_range=tv:flags=accurate_rnd,format=yuv444p10le")
        tmp = out.with_suffix(".tmp.mkv")
        run(["ffmpeg", "-y", "-v", "error", "-framerate", str(FPS), "-start_number", str(lo),
             "-i", str(src / "%05d.jpg"), "-frames:v", str(n), "-vf", vf, *ENC10, "-threads", "4", str(tmp)])
        tmp.rename(out)
    return out


def text_png(path, text, size, tracking, y, index=0, alpha=255):
    """White letter-spaced text, drawn at 2x and reduced, centred at height y on a clear 1920x1080 frame."""
    k = 2
    font = ImageFont.truetype(FONT, size * k, index=index)
    widths = [font.getlength(c) for c in text]
    total = sum(widths) + tracking * size * k * (len(text) - 1)
    img = Image.new("RGBA", (W * k, H * k), (255, 255, 255, 0))
    d = ImageDraw.Draw(img)
    x = (W * k - total) / 2
    for c, w in zip(text, widths):
        d.text((x, y * k), c, font=font, fill=(255, 255, 255, alpha), anchor="ls")
        x += w + tracking * size * k
    img.resize((W, H), Image.LANCZOS).save(path)


def composite(rows, segs):
    title, sub = WORK / "title.png", WORK / "subtitle.png"
    text_png(title, "LANDFALL", 78, 0.62, 262)
    text_png(sub, "Celestial navigation for Meta Quest 3", 29, 0.16, 322)
    inputs, fc = [], []
    for s in segs:
        inputs += ["-i", str(s)]
    inputs += ["-loop", "1", "-framerate", str(FPS), "-t", str(TOTAL), "-i", str(title),
               "-loop", "1", "-framerate", str(FPS), "-t", str(TOTAL), "-i", str(sub)]
    runs, cur = [], []
    for i, r in enumerate(rows):
        if r["dis"] and cur:
            runs.append(cur)
            cur = []
        cur.append(i)
    runs.append(cur)
    for k, idx in enumerate(runs):
        ins = "".join(f"[{i}:v]" for i in idx)
        join = f"concat=n={len(idx)}:v=1:a=0," if len(idx) > 1 else ""
        fc.append(f"{ins}{join}settb=1/{FPS},setpts=N[r{k}]")
    length = sum(rows[i]["n"] + rows[i]["head"] + rows[i]["tail"] for i in runs[0]) / FPS
    last = "r0"
    for k in range(1, len(runs)):
        d = rows[runs[k][0]]["dis"]
        fc.append(f"[{last}][r{k}]xfade=transition=fade:duration={d}:offset={length - d:.6f}[x{k}]")
        length += sum(rows[i]["n"] + rows[i]["head"] + rows[i]["tail"] for i in runs[k]) / FPS - d
        last = f"x{k}"
    fade_in = float(rows[0]["trans"][4:]) if rows[0]["trans"].startswith("fade") else 0.0
    nt, ns = len(segs), len(segs) + 1
    fc.append(f"[{last}]tpad=start_duration={LEAD}:color=black,format=yuv444p,"
              f"vignette=angle=0.42:eval=init,noise=c0s=4:c0f=t,format=yuv444p[g]")
    fc.append(f"[{nt}:v]format=rgba,fade=t=in:st=84.0:d=1.6:alpha=1[t]")
    fc.append(f"[{ns}:v]format=rgba,fade=t=in:st=85.5:d=1.4:alpha=1[s]")
    fc.append(f"[g][t]overlay=eval=init:format=yuv444[gt];[gt][s]overlay=eval=init:format=yuv444,"
              f"fade=t=in:st={LEAD}:d={fade_in},fade=t=out:st=88.5:d=1.5,"
              f"trim=end_frame={int(TOTAL * FPS)},format=yuv420p[v]")
    out = WORK / f"{NAME}-picture.mkv"
    run(["ffmpeg", "-y", "-v", "error", *inputs, "-filter_complex", ";".join(fc), "-map", "[v]",
         "-c:v", "libx264", "-preset", "veryfast", "-crf", "4", "-pix_fmt", "yuv420p",
         "-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709", "-color_range", "tv", str(out)])
    return out


# ---------------------------------------------------------------- sound

def read_mono(name):
    x, sr = sf.read(TR / "sfx" / f"{name}.wav", dtype="float64", always_2d=True)
    assert sr == 48000
    return x.mean(axis=1)


def env_db(x, sr, win=0.4):
    """RMS envelope of a stereo signal in dB, one value per sample."""
    p = uniform_filter1d((x ** 2).mean(axis=1), int(win * sr))
    return 10 * np.log10(p + 1e-12)


def sfx_events(rows, shots):
    """(time, event, row) for every sounding event while its shot is on screen."""
    out = []
    for r in rows:
        lo = r["first"] - r["head"]
        hi = r["first"] + r["n"] + r["tail"]
        for e in shots[r["shot"]]["events"]:
            ev = e["event"]
            if ev not in SFX or not lo <= e["frame"] < hi:
                continue
            t = r["start"] + (e["frame"] - r["first"]) / FPS
            if ev == "tick" and t >= TICKS_BEFORE:
                continue
            out.append((round(t, 6), ev, r["shot"]))
    out.sort()
    kept, last_tick = [], -9.0
    for t, ev, shot in out:      # one tick per second across dissolves and cuts
        if ev == "tick":
            if t - last_tick < 0.6:
                continue
            last_tick = t
        kept.append((t, ev, shot))
    return kept


def true_peak(x, sr):
    return np.abs(signal.resample_poly(x, 4, 1, axis=0)).max()


def lufs(path):
    r = run(["ffmpeg", "-nostats", "-i", str(path), "-af", "ebur128=peak=true", "-f", "null", "-"])
    s = r.stderr[r.stderr.rfind("Summary:"):]
    i = float(re.search(r"I:\s+(-?[\d.]+) LUFS", s).group(1))
    tp = float(re.search(r"Peak:\s+(-?[\d.inf]+) dBFS", s).group(1))
    return i, tp


def limit(x, sr, ceiling_db):
    """Look-ahead limiter on the 4x-oversampled peak: 2 ms look-ahead, 120 ms release."""
    c = 10 ** (ceiling_db / 20)
    up = np.abs(signal.resample_poly(x, 4, 1, axis=0)).max(axis=1)
    pk = up.reshape(-1, 4).max(axis=1)[: len(x)]
    g = np.minimum(1.0, c / np.maximum(pk, 1e-9))
    la = int(0.002 * sr)
    g = minimum_filter1d(g, 2 * la + 1)
    rel = np.exp(-1 / (0.12 * sr))
    out = np.empty_like(g)
    cur = 1.0
    for i, v in enumerate(g):    # instant attack (the look-ahead already leads), exponential release
        cur = v if v < cur else v + (cur - v) * rel
        out[i] = cur
    out = uniform_filter1d(out, la)   # smooth the attack corner
    out = np.minimum(out, g)
    return x * out[:, None]


def mix(rows, shots, score_json):
    score, sr = sf.read(TR / "audio" / "score.wav", dtype="float64", always_2d=True)
    n = len(score)
    rng = np.random.default_rng(20261209)
    score_env = env_db(score, sr)
    # ducking: effects and water step down as the score gets loud, up to 5 dB
    duck = 10 ** (-np.clip((score_env + 26.0) * 0.5, 0, 5.0) / 20)

    water = read_mono("water-bed-loop")
    L = len(water)
    bed = np.zeros((n, 2))
    reps = int(np.ceil(n / L)) + 2
    for k, (pl, pr) in enumerate(((0.85, 0.35), (0.35, 0.85), (0.6, 0.6))):   # port, starboard, astern
        loop = np.tile(water, reps)[k * L // 3: k * L // 3 + n]
        bed[:, 0] += loop * pl
        bed[:, 1] += loop * pr
    bed *= 10 ** (WATER_DB / 20) / np.sqrt((bed ** 2).mean())
    t = np.arange(n) / sr
    bed *= np.clip((t - 0.5) / 2.5, 0, 1)[:, None] * np.clip((TOTAL - t) / 2.0, 0, 1)[:, None]
    bed *= duck[:, None]

    fx = np.zeros((n, 2))
    hits = np.zeros((n, 2))
    events = sfx_events(rows, shots)
    cache = {}
    for t0, ev, shot in events:
        name, gdb = SFX[ev]
        if name not in cache:
            cache[name] = read_mono(name)
        x = cache[name]
        sp = SPREAD.get(ev, 0.02)
        p = 1 + rng.uniform(-sp, sp)
        x = np.interp(np.arange(0, len(x) - 1, p), np.arange(len(x)), x)
        g = 10 ** (gdb / 20) * (1 + rng.uniform(-0.08, 0.08))
        if ev == "mark" and shot == "ghost-circle":
            g *= 10 ** (-4 / 20)    # the same sight seen on the globe: a quieter echo of 56.5
        i0 = int(round(t0 * sr))
        seg = x[: max(0, min(len(x), n - i0))] * g
        dst = hits if ev in UNDUCKED else fx
        dst[i0:i0 + len(seg)] += seg[:, None] * 0.7071 * np.array([1.0, 1.0])
    fx *= duck[:, None]
    out = score + bed + fx + hits

    tmp = WORK / f"{NAME}-mix-pre.wav"
    for _ in range(3):       # gain to target, limit the true peak, repeat while limiting costs loudness
        sf.write(tmp, out, sr, subtype="FLOAT")
        i, _tp = lufs(tmp)
        out = limit(out * 10 ** ((TARGET_LUFS - i) / 20), sr, CEILING_DBTP)
    out[-1:] = 0
    path = WORK / f"{NAME}-mix.wav"
    sf.write(path, out, sr, subtype="PCM_24")
    return path, events


# ---------------------------------------------------------------- encode and check

def encode(picture, audio, out, kbps, akbps, maxrate):
    common = ["-i", str(picture), "-i", str(audio), "-map", "0:v", "-map", "1:a",
              "-c:v", "libx264", "-preset", "slow", "-tune", "film", "-profile:v", "high", "-level:v", "4.2",
              "-pix_fmt", "yuv420p", "-b:v", f"{kbps}k", "-maxrate", f"{maxrate}k", "-bufsize", f"{2 * maxrate}k",
              "-g", "120", "-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709",
              "-color_range", "tv", "-passlogfile", str(WORK / f"x264-{out.stem}")]
    run(["ffmpeg", "-y", "-v", "error", *common, "-pass", "1", "-an", "-f", "null", "-"])
    run(["ffmpeg", "-y", "-v", "error", *common, "-pass", "2", "-c:a", "aac", "-b:a", f"{akbps}k",
         "-ar", "48000", "-t", str(TOTAL), "-movflags", "+faststart", str(out)])


def sheet(video, rows):
    tmp = WORK / "sheet"
    tmp.mkdir(exist_ok=True)
    for p in tmp.glob("*.png"):
        p.unlink()
    times = [1.0 + 2 * k for k in range(45)]
    sel = "+".join(f"eq(n\\,{int(round(t * FPS))})" for t in times)
    run(["ffmpeg", "-y", "-v", "error", "-i", str(video), "-vf", f"select='{sel}',scale=384:216",
         "-fps_mode", "passthrough", str(tmp / "%02d.png")])
    cols, w, h = 9, 384, 216
    img = Image.new("RGB", (cols * w, 5 * h))
    for k, t in enumerate(times):
        im = Image.open(tmp / f"{k + 1:02d}.png")
        shot = [r["shot"] for r in rows if r["start"] <= t][-1] if t >= LEAD else "black"
        ImageDraw.Draw(im).text((4, 4), f"{t:.0f}s {shot}", fill=(255, 220, 0))
        img.paste(im, ((k % cols) * w, (k // cols) * h))
    img.save(OUT / f"{NAME}-sheet.png")

    hits = [(38.5, "grab, pulse"), (42.5, "seat"), (56.5, "star on horizon, marked"), (60.0, "circle locks"),
            (62.5, "Capella slip"), (68.5, "Fomalhaut marked"), (72.0, "the fix"), (79.0, "bell struck"),
            (87.5, "title")]
    sel = "+".join(f"eq(n\\,{int(round(t * FPS))})" for t, _ in hits)
    run(["ffmpeg", "-y", "-v", "error", "-i", str(video), "-vf", f"select='{sel}',scale=960:540",
         "-fps_mode", "passthrough", str(tmp / "hit%02d.png")])
    img = Image.new("RGB", (3 * 960, 3 * 540))
    for k, (t, what) in enumerate(hits):
        im = Image.open(tmp / f"hit{k + 1:02d}.png")
        ImageDraw.Draw(im).text((6, 6), f"{t:.1f}s {what}", fill=(255, 220, 0))
        img.paste(im, ((k % 3) * 960, (k // 3) * 540))
    img.save(OUT / f"{NAME}-hits.png")


def check(video):
    pr = run(["ffprobe", "-v", "error", "-show_entries", "format=duration,size,bit_rate:stream=codec_name,profile,"
              "width,height,avg_frame_rate,nb_frames,duration,bit_rate,pix_fmt", "-of", "json", str(video)])
    info = json.loads(pr.stdout)
    i, tp = lufs(video)
    det = run(["ffmpeg", "-nostats", "-i", str(video), "-an", "-vf", "blackdetect=d=0.05:pix_th=0.10",
               "-f", "null", "-"]).stderr
    black = re.findall(r"black_start:([\d.]+) black_end:([\d.]+)", det)
    f = info["format"]
    print(f"{video.name}: {float(f['duration']):.3f} s, {int(f['size']) / 1e6:.1f} MB, "
          f"{int(f['bit_rate']) / 1e6:.2f} Mbit/s total")
    for s in info["streams"]:
        print("  ", {k: v for k, v in s.items() if k != "index"})
    print(f"   loudness {i:.1f} LUFS integrated, true peak {tp:.1f} dBTP")
    print(f"   black: {black}")


def held_frames(rows, segs):
    """Held picture, found on the graded segments before grain (grain alone would hide it): stretches of 0.5 s
    or more where frames differ by less than -60 dB, in timeline seconds and only where the shot is on screen."""
    out = []
    for r, s in zip(rows, segs):
        det = run(["ffmpeg", "-nostats", "-i", str(s), "-vf", "freezedetect=n=-60dB:d=0.5", "-f", "null", "-"]).stderr
        t0 = r["start"] - r["head"] / FPS
        lo, hi = r["start"] - r["head"] / FPS / 2, r["start"] + (r["n"] + r["tail"] / 2) / FPS
        marks = [float(x) for x in re.findall(r"freeze_(?:start|end): ([\d.]+)", det)]
        if len(marks) % 2:
            marks.append((r["n"] + r["head"] + r["tail"]) / FPS)
        for a, b in zip(marks[::2], marks[1::2]):
            a, b = max(t0 + a, lo), min(t0 + b, hi)
            if b - a >= 0.5:
                out.append((round(a, 2), round(b, 2), r["shot"]))
    return out


def main():
    WORK.mkdir(parents=True, exist_ok=True)
    shots = {s["name"]: s for s in json.loads((TR / "shots.json").read_text())["shots"]}
    score_json = json.loads((TR / "audio" / "score.json").read_text())
    rows = parse_edl(shots)
    for r in rows:
        a = f"  {r['anchor']}" if r["anchor"] else ""
        print(f"{r['start']:6.2f}  {r['shot']:18s} {r['first']:4d}-{r['first'] + r['n'] - 1:4d}  "
              f"{r['n'] / FPS:4.1f} s  {r['grade']:9s} {r['trans']}{a}")
    with ThreadPoolExecutor(4) as ex:
        segs = list(ex.map(render_segment, rows))
    picture = composite(rows, segs)
    audio, events = mix(rows, shots, score_json)
    counts = {}
    for _, ev, _ in events:
        counts[ev] = counts.get(ev, 0) + 1
    print("effects laid:", counts, "| marks/bell at", [t for t, ev, _ in events if ev in ("mark", "bell")])
    main_out, small = OUT / f"{NAME}.mp4", OUT / f"{NAME}-small.mp4"
    encode(picture, audio, main_out, 11700, 256, 18000)
    encode(picture, audio, small, int((26.5e6 * 8 / TOTAL - 128e3) / 1e3), 128, 4000)
    sheet(main_out, rows)
    for v in (main_out, small):
        check(v)
    print("held frames (0.5 s or more):", held_frames(rows, segs))


if __name__ == "__main__":
    main()
