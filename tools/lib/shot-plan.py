#!/usr/bin/env python3
"""Helper for tools/shot.sh.

  shot-plan.py plan <root> <plan.json> [shot.sh args...]   parse/validate, write the plan for ShotHarness
  shot-plan.py report <plan.json> <editor exit code> <secs>  print PNG paths, problems and a summary line
"""
import argparse
import json
import os
import re
import shlex
import sys
from datetime import datetime

DEFAULTS = {
    "name": "shot",
    "utc": None,
    "lat": None,
    "lon": None,
    "yaw": 0.0,
    "pitch": 0.0,
    "fov": 96.0,
    "res": "1920x1080",
    "eye_height": 1.6,
    "frames": 30,
    "controllers": "on",
}
TYPED_KEYS = {"utc", "lat", "lon"}
# DebugHooks.Apply splits on these.
SEPARATORS = re.compile(r"[;,\s]")


class UsageError(Exception):
    pass


class Parser(argparse.ArgumentParser):
    def error(self, message):
        raise UsageError(message)


def make_parser(with_globals):
    p = Parser(prog="shot.sh", add_help=False, allow_abbrev=False, argument_default=argparse.SUPPRESS)
    p.add_argument("--name")
    p.add_argument("--utc")
    p.add_argument("--lat", type=float)
    p.add_argument("--lon", type=float)
    p.add_argument("--yaw", type=float)
    p.add_argument("--pitch", type=float)
    p.add_argument("--fov", type=float)
    p.add_argument("--res")
    p.add_argument("--eye-height", dest="eye_height", type=float)
    p.add_argument("--frames", type=int)
    p.add_argument("--controllers", choices=["on", "off"])
    if with_globals:
        p.add_argument("--batch")
        p.add_argument("--stereo", action="store_true")
    p.add_argument("keyvals", nargs="*")
    return p


def parse_keyvals(items):
    out = {}
    for item in items:
        if "=" not in item or item.startswith("="):
            raise UsageError(f"'{item}' is not key=value")
        k, v = item.split("=", 1)
        if k.lower() in TYPED_KEYS:
            raise UsageError(f"use --{k.lower()} instead of {item}")
        if SEPARATORS.search(k) or SEPARATORS.search(v) or not v:
            raise UsageError(f"'{item}': key and value must be non-empty and contain no ';', ',' or whitespace")
        out[k] = v
    return out


def build_shot(opts, keyvals, root):
    s = dict(DEFAULTS)
    s.update(opts)
    name = s["name"]
    if not re.fullmatch(r"[A-Za-z0-9._-]+", name):
        raise UsageError(f"--name '{name}' may only use letters, digits, . _ -")
    m = re.fullmatch(r"(\d+)x(\d+)", s["res"])
    if not m or not (16 <= int(m[1]) <= 8192 and 16 <= int(m[2]) <= 8192):
        raise UsageError(f"--res '{s['res']}' must be WxH, each 16..8192")
    if not 1 <= s["fov"] <= 179:
        raise UsageError("--fov must be 1..179 (vertical degrees)")
    if s["frames"] < 1:
        raise UsageError("--frames must be >= 1")
    hooks = []
    if s["utc"] is not None:
        try:
            datetime.fromisoformat(s["utc"].replace("Z", "+00:00"))
        except ValueError:
            raise UsageError(f"--utc '{s['utc']}' is not ISO 8601, e.g. 2026-06-21T03:15:00Z")
        if SEPARATORS.search(s["utc"]):
            raise UsageError("--utc must not contain spaces or commas; use the T form")
        hooks.append(f"utc={s['utc']}")
    if s["lat"] is not None:
        if not -90 <= s["lat"] <= 90:
            raise UsageError("--lat must be -90..90")
        hooks.append(f"lat={s['lat']!r}")
    if s["lon"] is not None:
        hooks.append(f"lon={s['lon']!r}")
    hooks += [f"{k}={v}" for k, v in keyvals.items()]
    return {
        "name": name,
        "path": os.path.join(root, "artifacts", "shots", name + ".png"),
        "yaw": s["yaw"],
        "pitch": s["pitch"],
        "fov": s["fov"],
        "eyeHeight": s["eye_height"],
        "width": int(m[1]),
        "height": int(m[2]),
        "frames": s["frames"],
        "hooks": ";".join(hooks),
        "controllers": s["controllers"] == "on",
    }


def plan(root, plan_path, argv):
    gopts = vars(make_parser(True).parse_intermixed_args(argv))
    gkv = parse_keyvals(gopts.pop("keyvals", []))
    batch = gopts.pop("batch", None)
    stereo = gopts.pop("stereo", False)
    shots = []
    if batch is None:
        shots.append(build_shot(gopts, gkv, root))
    else:
        stem = os.path.splitext(os.path.basename(batch))[0]
        try:
            lines = open(batch, encoding="utf-8").read().splitlines()
        except OSError as e:
            raise UsageError(f"--batch: {e}")
        gopts.pop("name", None)
        for n, line in enumerate(lines, 1):
            if not line.strip() or line.lstrip().startswith("#"):
                continue
            try:
                lopts = vars(make_parser(False).parse_intermixed_args(shlex.split(line)))
                kv = dict(gkv)
                kv.update(parse_keyvals(lopts.pop("keyvals", [])))
                opts = dict(gopts)
                opts.setdefault("name", f"{stem}-{n}")
                opts.update(lopts)
                shots.append(build_shot(opts, kv, root))
            except UsageError as e:
                raise UsageError(f"{batch}:{n}: {e}")
        if not shots:
            raise UsageError(f"{batch}: no shots")
    names = [s["name"] for s in shots]
    dupes = sorted({n for n in names if names.count(n) > 1})
    if dupes:
        raise UsageError("duplicate --name: " + ", ".join(dupes))
    for s in shots:
        if os.path.exists(s["path"]):
            os.remove(s["path"])
    result = os.path.abspath(os.path.splitext(plan_path)[0] + ".result.tsv")
    if os.path.exists(result):
        os.remove(result)
    with open(plan_path, "w", encoding="utf-8") as f:
        json.dump({"shots": shots, "resultPath": result, "stereo": stereo}, f, indent=1)
    groups = 1 + sum(1 for a, b in zip(shots, shots[1:]) if a["hooks"] != b["hooks"])
    print(f"{len(shots)} {groups}")


def report(plan_path, rc, secs):
    with open(plan_path, encoding="utf-8") as f:
        p = json.load(f)
    rows = []
    if os.path.exists(p["resultPath"]):
        with open(p["resultPath"], encoding="utf-8") as f:
            rows = [line.rstrip("\n").split("\t") for line in f if line.strip()]
    failed_groups = {r[1] for r in rows if r[0] == "ERROR"}
    done = any(r[0] == "DONE" for r in rows)
    shot_rows = {r[2]: r for r in rows if r[0] == "SHOT"}
    hooks = {r[2]: r[3] if len(r) > 3 else "" for r in rows if r[0] == "HOOKS"}

    for r in rows:
        if r[0] in ("ERROR", "WARN"):
            print(f"shot.sh: play-mode {r[0].lower()}: {r[2]}")
        elif r[0] == "EDIT":
            print(f"shot.sh: edit-mode message (not a failure): {r[2]}")

    passed = 0
    for s in p["shots"]:
        r = shot_rows.get(s["name"])
        ok = (r is not None and r[3] == "PASS" and r[1] not in failed_groups
              and os.path.isfile(s["path"]) and os.path.getsize(s["path"]) > 0)
        passed += ok
        detail = r[5] if r is not None and len(r) > 5 else "no capture"
        if r is not None and r[1] in failed_groups:
            detail += " (error logged during its play session)"
        if r is not None and not os.path.isfile(s["path"]):
            detail += " (PNG missing)"
        print(f"{'PASS' if ok else 'FAIL'} {s['path']}  {detail}")
        print(f"     DebugHooks.All during play: {{{hooks.get(s['name'], '?')}}}")

    total = len(p["shots"])
    ok = passed == total and done and rc == 0
    why = ""
    if not done:
        why = f" (harness did not finish; editor exit {rc})"
    elif rc != 0 and passed == total:
        why = f" (editor exit {rc})"
    print(f"shot.sh: {'PASS' if ok else 'FAIL'} {passed}/{total} shots in {secs}s{why}")
    return 0 if ok else 1


def main():
    if len(sys.argv) >= 4 and sys.argv[1] == "plan":
        try:
            plan(sys.argv[2], sys.argv[3], sys.argv[4:])
        except UsageError as e:
            print(f"shot.sh: FAIL usage: {e}", file=sys.stderr)
            return 2
        return 0
    if len(sys.argv) == 5 and sys.argv[1] == "report":
        return report(sys.argv[2], int(sys.argv[3]), sys.argv[4])
    print(__doc__, file=sys.stderr)
    return 2


if __name__ == "__main__":
    sys.exit(main())
