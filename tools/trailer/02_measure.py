#!/usr/bin/env -S uv run --script
# /// script
# requires-python = ">=3.11"
# dependencies = ["numpy", "scipy", "soundfile", "matplotlib"]
# ///
"""Measure the trailer score written by 01_score.py; plot its spectrogram and loudness over time.

Run: uv run --script tools/trailer/02_measure.py

Checks: 48 kHz stereo, exactly 90.000 s; true peak <= -1 dBTP and integrated loudness -16 +/- 0.5 LUFS
(both from ffmpeg ebur128 and from this script); DC offset; left/right correlation, widest at the fix;
air above 8 kHz present but never harsh, nothing above 12.5 kHz; clicks (brief bursts above 18 kHz in 5 ms
frames, anywhere); silent first and last samples; hit onsets within 30 ms; the 3 dB pad dip before 72.0;
stems summing to the mix. Small-speaker translation: a copy high-passed at 200 Hz (4th order) must be
within 6 LU of the mix, follow its short-term loudness curve (r >= 0.9), show every bell hit as a >= 1 LU
momentary jump and the soft pulse entry as present above 200 Hz, show the ship's bell pocket, and show every section change the mix shows (same direction, at least half the change in
slope). Writes spectrogram.png and loudness.png next to the mix, adds a "measured" block to score.json,
exits 1 on any failure.
"""
import json
import re
import subprocess
import sys
from pathlib import Path

import matplotlib

matplotlib.use("Agg")
import matplotlib.pyplot as plt
import numpy as np
import soundfile as sf
from scipy import signal
from scipy.ndimage import maximum_filter1d, median_filter

DIR = Path(__file__).resolve().parents[2] / "artifacts" / "trailer" / "audio"


def db(x):
    return 20 * np.log10(np.maximum(x, 1e-12))


def k_weighted(x, sr):
    assert sr == 48_000
    x = signal.lfilter([1.53512485958697, -2.69169618940638, 1.19839281085285],
                       [1.0, -1.69065929318241, 0.73248077421585], x, axis=-1)
    return signal.lfilter([1.0, -2.0, 1.0], [1.0, -1.99004745483398, 0.99007225036621], x, axis=-1)


def loudness_series(x, sr, window, hop=0.1):
    """BS.1770 loudness of a sliding window (0.4 s momentary, 3 s short-term), centred times."""
    p = np.sum(k_weighted(x, sr) ** 2, axis=0)
    c = np.concatenate([[0.0], np.cumsum(p)])
    w, h = int(window * sr), int(hop * sr)
    s = np.arange(0, len(p) - w + 1, h)
    z = (c[s + w] - c[s]) / w
    return (s + w / 2) / sr, z, -0.691 + 10 * np.log10(np.maximum(z, 1e-20))


def integrated(x, sr):
    _, z, l = loudness_series(x, sr, 0.4)
    z = z[l > -70]
    z = z[z > np.mean(z) / 10]
    return -0.691 + 10 * np.log10(np.mean(z))


HP200 = signal.butter(4, 200, "highpass", fs=48_000, output="sos")


def integrated_block(x, sr):
    """Loudness of one block (no gating)."""
    return -0.691 + 10 * np.log10(np.sum(np.mean(k_weighted(x, sr) ** 2, axis=1)))


def ffmpeg_ebur128(path):
    r = subprocess.run(["ffmpeg", "-hide_banner", "-nostats", "-i", str(path), "-af",
                        "ebur128=peak=true:framelog=quiet", "-f", "null", "-"],
                       capture_output=True, text=True, check=True)
    summary = r.stderr[r.stderr.rfind("Summary:"):]
    get = lambda pat: float(re.search(pat, summary, re.S).group(1))
    return {"integrated_lufs": get(r"I:\s+(-?[\d.]+) LUFS"), "lra_lu": get(r"LRA:\s+(-?[\d.]+) LU"),
            "true_peak_dbtp": get(r"True peak:\s+Peak:\s+(-?[\d.]+) dBFS")}


def main():
    score = json.loads((DIR / "score.json").read_text())
    x, sr = sf.read(DIR / "score.wav", always_2d=True)
    x = x.T
    n = x.shape[1]
    t = np.arange(n) / sr
    fails = []
    check = lambda ok, what: ok or fails.append(what)

    check(sr == 48_000 and x.shape[0] == 2 and n == 90 * sr, "format: 48 kHz stereo, 4 320 000 frames")
    ff = ffmpeg_ebur128(DIR / "score.wav")
    tp_own = db(np.abs(signal.resample_poly(x, 4, 1, axis=-1)).max())
    lufs_own = integrated(x, sr)
    check(max(ff["true_peak_dbtp"], tp_own) <= -1.0, "true peak <= -1 dBTP")
    check(abs(ff["integrated_lufs"] + 16) <= 0.5, "integrated loudness -16 +/- 0.5 LUFS")

    dc = x.mean(axis=1)
    check(np.all(np.abs(dc) < 1e-5), "DC offset < 1e-5")
    corr = float(np.corrcoef(x[0], x[1])[0, 1])
    check(0.2 < corr < 0.98, "left/right correlated but not identical")
    sec_corr = {}
    for s in score["sections"]:
        sl = slice(int(s["start"] * sr), int(s["end"] * sr))
        sec_corr[f'{s["start"]}-{s["end"]}'] = round(float(np.corrcoef(x[0, sl], x[1, sl])[0, 1]), 3)

    # spectrum: air above 8 kHz is wanted, harshness is not. Shares of energy per band, overall and in the
    # worst 0.17 s frame; the 8-12 kHz air must be there through the shimmer and bells (45-78 s).
    f, ft, S = signal.spectrogram(x.mean(axis=0), sr, window="hann", nperseg=8192, noverlap=8192 - 2048)
    share = lambda lo, hi, cols=slice(None): 10 * np.log10(S[(f >= lo) & (f < hi)][:, cols].sum() / S[:, cols].sum())
    frame_tot = S.sum(axis=0)
    loud = frame_tot > frame_tot.max() * 1e-6
    above8_worst = 10 * np.log10((S[f >= 8000].sum(axis=0)[loud] / frame_tot[loud]).max())
    bands = {"below_200": share(0, 200), "200_4k": share(200, 4000), "4k_8k": share(4000, 8000),
             "8k_12k": share(8000, 12000), "8k_12k_during_45_78s": share(8000, 12000, (ft >= 45) & (ft <= 78)),
             "above_12.5k": share(12500, sr)}
    check(above8_worst < -20 and share(8000, sr) < -25, "nothing harsh: above 8 kHz < -20 dB in every frame")
    check(bands["8k_12k_during_45_78s"] > -60, "air: 8-12 kHz present under the shimmer and bells")
    check(bands["above_12.5k"] < -60, "nothing above the 12 kHz partial cap")

    # clicks: a discontinuity is broadband and brief. No partial is above 12 kHz, so above 18 kHz there is
    # only filter leakage; a click is a 5 ms frame there that is audible-ish (> -120 dBFS) and stands
    # 6 dB over the median of the half second around it. Checked everywhere, worst reported at boundaries.
    hp = signal.sosfilt(signal.butter(24, 18000, "highpass", fs=sr, output="sos"), x, axis=-1)
    fr = int(0.005 * sr)
    hf = db(np.sqrt((hp[:, : n // fr * fr] ** 2).reshape(2, -1, fr).mean(axis=2)).max(axis=0))
    spike = hf - median_filter(hf, 101, mode="nearest")
    clicks = (hf > -120) & (spike > 6)
    times = sorted({s["start"] for s in score["sections"]} | {h["time"] for h in score["hits"]}
                   | {score["duck"]["full_from"], score["duck"]["full_to"]} - {0.0})
    worst_jump = max(spike[max(0, int(b / 0.005) - 10): int(b / 0.005) + 10][
                         hf[max(0, int(b / 0.005) - 10): int(b / 0.005) + 10] > -120].max(initial=-np.inf)
                     for b in times)
    check(not clicks.any(), "no clicks: no 5 ms burst above 18 kHz (> -120 dBFS, > 6 dB over its surroundings)")
    check(np.abs(x[:, 0]).max() < 1e-6 and np.abs(x[:, -1]).max() < 1e-6, "first and last samples silent")
    head, tail = db(np.sqrt(np.mean(x[:, : sr // 2] ** 2))), db(np.sqrt(np.mean(x[:, -sr // 4:] ** 2)))

    # hit onsets: half-way point between the level just before the hit and the peak just after
    onsets = {}
    for h in score["hits"]:
        if h["time"] == 84.0:
            continue
        s, _ = sf.read(DIR / score["stems"][h["stem"]], always_2d=True)
        e = maximum_filter1d(np.abs(s).max(axis=1), int(0.002 * sr))
        i = int(round(h["time"] * sr))
        base, peak = np.median(e[i - int(0.3 * sr): i - int(0.05 * sr)]), e[i: i + int(0.3 * sr)].max()
        lo = i - int(0.3 * sr)
        k = lo + int(np.argmax(e[lo: i + int(0.3 * sr)] > base + 0.5 * (peak - base)))
        onsets[str(h["time"])] = round((k / sr - h["time"]) * 1000, 1)
    check(all(abs(v) <= 30 for v in onsets.values()), "hit onsets within 30 ms")

    stems = sum(sf.read(DIR / p, always_2d=True)[0].T for p in score["stems"].values())
    stem_err = float(np.abs(stems - x).max())
    check(stem_err < 1e-5, "stems sum to the mix")

    tm, _, lm = loudness_series(x, sr, 0.4)
    ts, _, ls = loudness_series(x, sr, 3.0)
    st = lambda a, b: float(ls[(ts >= a) & (ts <= b)].max())
    peaks = {"fix_72_76": round(st(72, 76), 1), "final_84_88.5": round(st(84, 88.5), 1),
             "build_61_72": round(st(61, 70.5), 1), "night_1.5_19": round(st(1.5, 19), 1)}
    check(peaks["fix_72_76"] > peaks["final_84_88.5"] + 3, "72.0 at least 3 LU louder than the 84.0 chord")
    check(peaks["fix_72_76"] > peaks["build_61_72"] + 1.5, "72.0 at least 1.5 LU louder than the build")

    # the arrival at 72.0: pads dip about 3 dB in the half second before; stereo widest at the fix
    pads = sf.read(DIR / score["stems"]["pads"], always_2d=True)[0].T
    rms = lambda a, b: np.sqrt(np.mean(pads[:, int(a * sr): int(b * sr)] ** 2))
    pad_dip = float(db(rms(71.75, 71.95) / rms(71.0, 71.35)))
    check(-4.5 < pad_dip < -2.0, "pads dip about 3 dB before 72.0")
    cw = np.arange(2.0, 88.5, 0.5)
    rc = np.array([np.corrcoef(x[0, int(c * sr - sr): int(c * sr + sr)], x[1, int(c * sr - sr): int(c * sr + sr)])[0, 1]
                   for c in cw])
    widest = float(cw[np.argmin(rc)])
    check(72.0 <= widest <= 76.0, "widest stereo (lowest 2 s L/R correlation) at the fix")

    # small-speaker translation: 200 Hz high-passed copy
    xh = signal.sosfilt(HP200, x, axis=-1)
    lufs_hp = integrated(xh, sr)
    check(lufs_own - lufs_hp <= 6.0, "200 Hz high-passed copy within 6 LU of the mix")
    tmh, _, lmh = loudness_series(xh, sr, 0.4)
    tsh, _, lsh = loudness_series(xh, sr, 3.0)
    keep = (ts > 3) & (ts < 88)
    curve_r = float(np.corrcoef(ls[keep], lsh[keep])[0, 1])
    check(curve_r >= 0.9, "high-passed loudness curve follows the mix (r >= 0.9)")
    sharp = [h["time"] for h in score["hits"] if h["time"] != 84.0]
    bells = [h["time"] for h in score["hits"] if h["stem"] == "hits"]
    hit_jump = {}
    for h in sharp:
        after = lmh[(tmh >= h + 0.2) & (tmh <= h + 0.6)].max()
        before = np.median(lmh[(tmh >= h - 1.0) & (tmh <= h - 0.25)])
        hit_jump[str(h)] = round(float(after - before), 1)
    check(all(hit_jump[str(h)] >= 1.0 for h in bells), "every bell hit a >= 1 LU momentary jump in the high-passed copy")
    # the pulse is felt more than heard by design, so its entry is no loudness jump in either curve; on
    # small speakers it must still be present: its first beat, high-passed, against the rest high-passed
    ps = sf.read(DIR / score["stems"]["pulse"], always_2d=True)[0].T
    seg = lambda y: y[:, int(38.5 * sr): int(38.9 * sr)]
    pulse_rel = float(integrated_block(seg(signal.sosfilt(HP200, ps, axis=-1)), sr)
                      - integrated_block(seg(signal.sosfilt(HP200, x - ps, axis=-1)), sr))
    check(pulse_rel > -12, "pulse entry present above 200 Hz (first beat within 12 LU of the rest)")

    def slope_change(tt, ll, b, w=2.5):
        pre, post = (tt >= b - w) & (tt <= b), (tt >= b) & (tt <= b + w)
        return np.polyfit(tt[post], ll[post], 1)[0] - np.polyfit(tt[pre], ll[pre], 1)[0]

    changes = sorted(({s["start"] for s in score["sections"]} | {84.0}) - {0.0} - set(sharp))
    section_change = {}
    for b in changes:
        if b + 2.5 <= ts[-1]:
            full, hpc = slope_change(ts, ls, b), slope_change(tsh, lsh, b)
        else:  # the short-term curve ends 1.5 s before the file does: use momentary, shorter windows
            full, hpc = slope_change(tm, lm, b, 1.2), slope_change(tmh, lmh, b, 1.2)
        if abs(full) < 0.2:
            verdict = "no change in the mix either"
        else:
            verdict = "visible" if np.sign(hpc) == np.sign(full) and abs(hpc) >= 0.5 * abs(full) else "LOST"
        section_change[str(b)] = {"mix_lu_per_s": round(float(full), 2), "hp200_lu_per_s": round(float(hpc), 2),
                                  "verdict": verdict}
    check(all(v["verdict"] != "LOST" for v in section_change.values()),
          "every section change in the mix also visible in the high-passed copy")
    # the pocket for the ship's bell: momentary level inside it against just before and just after
    pocket = {}
    for name, tt, ll in (("mix", tm, lm), ("hp200", tmh, lmh)):
        mean = lambda a, b: 10 * np.log10(np.mean(10 ** (ll[(tt >= a) & (tt <= b)] / 10)))
        inside = mean(79.0, 80.3)
        pocket[name] = {"drop_lu": round(float(inside - mean(77.9, 78.5)), 1),
                        "recovery_lu": round(float(mean(81.2, 81.8) - inside), 1)}
    check(pocket["hp200"]["drop_lu"] <= -3 and pocket["hp200"]["recovery_lu"] >= 2
          and pocket["hp200"]["recovery_lu"] >= 0.5 * pocket["mix"]["recovery_lu"],
          "ship's bell pocket visible in the high-passed copy")

    measured = {"true_peak_dbtp_ffmpeg": ff["true_peak_dbtp"], "true_peak_dbtp_4x": round(tp_own, 2),
                "sample_peak_dbfs": round(db(np.abs(x).max()), 2),
                "integrated_lufs_ffmpeg": ff["integrated_lufs"], "integrated_lufs_own": round(lufs_own, 2),
                "loudness_range_lu": ff["lra_lu"], "max_short_term_lufs": peaks,
                "dc_offset": [float(f"{v:.2e}") for v in dc], "lr_correlation": round(corr, 3),
                "lr_correlation_by_section": sec_corr,
                "energy_share_db": {k: round(float(v), 1) for k, v in bands.items()},
                "energy_above_8k_db_worst_frame": round(above8_worst, 1),
                "hf_above_18k_max_5ms_dbfs": round(float(hf.max()), 1), "click_frames": int(clicks.sum()),
                "hf_above_18k_worst_spike_at_boundary_db": round(float(worst_jump), 1),
                "pad_dip_before_72_db": round(pad_dip, 1), "widest_stereo_at_s": widest,
                "min_2s_lr_correlation": round(float(rc.min()), 3),
                "hp200": {"integrated_lufs": round(lufs_hp, 2), "below_mix_lu": round(lufs_own - lufs_hp, 2),
                          "short_term_curve_r": round(curve_r, 3), "hit_jump_lu": hit_jump,
                          "pulse_entry_rel_lu": round(pulse_rel, 1), "section_changes": section_change,
                          "bell_pocket": pocket},
                "rms_first_0.5s_dbfs": round(head, 1), "rms_last_0.25s_dbfs": round(tail, 1),
                "hit_onset_error_ms": onsets, "stems_minus_mix_max_abs": float(f"{stem_err:.1e}"),
                "stem_peaks_dbfs": {k: round(db(np.abs(sf.read(DIR / p)[0]).max()), 1) for k, p in score["stems"].items()},
                "failures": fails}
    score["measured"] = measured
    (DIR / "score.json").write_text(json.dumps(score, indent=2) + "\n")
    print(json.dumps(measured, indent=2))

    bounds = [s["start"] for s in score["sections"]][1:]
    hits = [h["time"] for h in score["hits"]]

    def marks(ax, label=True):
        for b in bounds:
            ax.axvline(b, color="0.35", lw=0.6, ls="--")
        for h in hits:
            ax.axvline(h, color="tab:red", lw=0.9, alpha=0.8)
        ax.axvspan(score["duck"]["full_from"], score["duck"]["full_to"], color="tab:orange", alpha=0.12)

    fig, ax = plt.subplots(figsize=(16, 7), dpi=120)
    m = ax.pcolormesh(ft, np.maximum(f, 1), 10 * np.log10(S + 1e-20), shading="auto", cmap="magma",
                      vmin=10 * np.log10(S.max()) - 100, vmax=10 * np.log10(S.max()))
    ax.set_yscale("log")
    ax.set_ylim(20, sr / 2)
    ax.axhline(8000, color="white", lw=0.8, ls=":")
    ax.text(0.5, 8600, "8 kHz", color="white", fontsize=8)
    marks(ax)
    for s in score["sections"]:
        ax.text((s["start"] + s["end"]) / 2, 21000, s["description"].split(":")[0].split(";")[0], color="white",
                fontsize=7, rotation=90, ha="center", va="top")
    ax.set_xlim(0, 90)
    ax.set_xlabel("time (s); dashed: section boundaries, red: hits, orange: duck for the ship's bell")
    ax.set_ylabel("frequency (Hz)")
    ax.set_title("Landfall trailer score: spectrogram (mid channel, dB)")
    fig.colorbar(m, ax=ax, pad=0.01)
    fig.tight_layout()
    fig.savefig(DIR / "spectrogram.png")
    plt.close(fig)

    fig, ax = plt.subplots(figsize=(16, 5), dpi=120)
    ax.plot(tm, lm, lw=0.6, color="0.6", label="momentary (0.4 s)")
    ax.plot(ts, ls, lw=1.6, color="tab:blue", label="short-term (3 s)")
    ax.plot(tmh, lmh, lw=0.5, color="tab:green", alpha=0.45)
    ax.plot(tsh, lsh, lw=1.4, color="tab:green",
            label=f"short-term, high-passed at 200 Hz (small-speaker stand-in), integrated {lufs_hp:.1f} LUFS")
    ax.axhline(ff["integrated_lufs"], color="black", lw=0.8, ls=":",
               label=f'integrated {ff["integrated_lufs"]:.1f} LUFS, true peak {ff["true_peak_dbtp"]:.1f} dBTP')
    marks(ax)
    ax.set_xlim(0, 90)
    ax.set_ylim(-60, -5)
    ax.set_xlabel("time (s); dashed: section boundaries, red: hits, orange: duck for the ship's bell")
    ax.set_ylabel("loudness (LUFS)")
    ax.set_title("Landfall trailer score: loudness over time")
    ax.legend(loc="upper left")
    fig.tight_layout()
    fig.savefig(DIR / "loudness.png")
    plt.close(fig)

    print("FAIL: " + "; ".join(fails) if fails else "PASS")
    sys.exit(1 if fails else 0)


if __name__ == "__main__":
    main()
