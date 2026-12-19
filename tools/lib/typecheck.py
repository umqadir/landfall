#!/usr/bin/env python3
"""Type-check Landfall.* assemblies with Unity's bundled Roslyn, without launching Unity.

Reads Library/LandfallTypecheck/export.json (written by Landfall.Editor.Tooling.TypecheckExport),
re-globs *.cs under each assembly folder, compiles the requested assemblies' Landfall dependencies
from source first (dependency order, into a per-invocation temp dir), then the requested ones.
Called by tools/typecheck.sh; see that script for usage.
"""
import hashlib
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import time

EXPORT_REL = "Library/LandfallTypecheck/export.json"
ERR_RE = re.compile(r"\berror CS\d+")
WARN_RE = re.compile(r"\bwarning CS\d+")
# One compiler server per user, shared by every caller. Roslyn guards its server with a .NET named
# mutex derived from the pipe name; without the Global\ prefix that mutex is scoped to the Unix
# session id, so callers in different sessions (each shell) missed the running server and
# started another one. Global\ puts it in /tmp/.dotnet/shm/global. -keepalive:60 ends it after 60 s idle.
SERVER_PIPE = f"-shared:Global\\landfall-typecheck-{os.getuid()}"


def say(msg):
    print(f"typecheck.sh: {msg}", flush=True)


def skip_dir(name):
    return name.startswith(".") or name.endswith("~")


def define_block(path):
    """Same algorithm as TypecheckExport.DefineBlock (C#)."""
    out, indent = [], -1
    with open(path, "r", encoding="utf-8", errors="replace") as f:
        for raw in f.read().split("\n"):
            line = raw.rstrip("\r")
            ind = len(line) - len(line.lstrip(" "))
            if indent < 0:
                if line.lstrip(" ").startswith("scriptingDefineSymbols:"):
                    indent = ind
                    out.append(line + "\n")
            elif ind > indent and line.strip():
                out.append(line + "\n")
            else:
                break
    return "".join(out)


def sha1_bytes(b):
    return hashlib.sha1(b).hexdigest()


def current_inputs(root):
    """Same list as TypecheckExport.HashInputs (C#)."""
    inputs = {}
    for dirpath, dirnames, filenames in os.walk(os.path.join(root, "Assets")):
        dirnames[:] = [d for d in dirnames if not skip_dir(d)]
        for fn in filenames:
            if fn.endswith(".asmdef") or fn.endswith(".asmref") or fn == "csc.rsp":
                if skip_dir(fn):
                    continue
                p = os.path.join(dirpath, fn)
                rel = os.path.relpath(p, root).replace(os.sep, "/")
                with open(p, "rb") as f:
                    inputs[rel] = sha1_bytes(f.read())
    for rel in ("Packages/manifest.json", "Packages/packages-lock.json"):
        p = os.path.join(root, rel)
        if os.path.isfile(p):
            with open(p, "rb") as f:
                inputs[rel] = sha1_bytes(f.read())
    ps = os.path.join(root, "ProjectSettings/ProjectSettings.asset")
    if os.path.isfile(ps):
        inputs["ProjectSettings/ProjectSettings.asset#scriptingDefineSymbols"] = sha1_bytes(define_block(ps).encode("utf-8"))
    return inputs


def stale_reasons(root, export):
    old = {h["path"]: h["sha1"] for h in export.get("inputs", [])}
    new = current_inputs(root)
    reasons = []
    for p in sorted(set(old) | set(new)):
        if p not in new:
            reasons.append(f"removed {p}")
        elif p not in old:
            reasons.append(f"added {p}")
        elif old[p] != new[p]:
            reasons.append(f"changed {p}")
    return reasons


def glob_sources(root, asm):
    dirs = [asm["rootDir"]] + list(asm.get("extraRootDirs") or [])
    files = []
    for rel_dir in dirs:
        base = os.path.join(root, rel_dir)
        for dirpath, dirnames, filenames in os.walk(base):
            keep = []
            for d in dirnames:
                if skip_dir(d):
                    continue
                sub = os.path.join(dirpath, d)
                try:
                    owns = any(n.endswith(".asmdef") or n.endswith(".asmref") for n in os.listdir(sub))
                except OSError:
                    owns = False
                if not owns:
                    keep.append(d)
            dirnames[:] = sorted(keep)
            for fn in sorted(filenames):
                if fn.endswith(".cs") and not skip_dir(fn):
                    files.append(os.path.relpath(os.path.join(dirpath, fn), root).replace(os.sep, "/"))
    return files


def dependency_order(by_name, targets):
    order, state = [], {}

    def visit(n, chain):
        if state.get(n) == 2:
            return
        if state.get(n) == 1:
            raise SystemExit(f"typecheck.sh: FAIL reference cycle: {' -> '.join(chain + [n])}")
        state[n] = 1
        for d in by_name[n].get("landfallReferences") or []:
            if d in by_name:
                visit(d, chain + [n])
        state[n] = 2
        order.append(n)

    for t in targets:
        visit(t, [])
    return order


def find_compiler(export):
    contents = f"/Applications/Unity/Hub/Editor/{export['unityVersion']}/Unity.app/Contents"
    override = os.environ.get("LANDFALL_UNITY")
    if override:
        contents = os.path.normpath(os.path.join(os.path.dirname(override), ".."))
    dotnet = os.path.join(contents, "Resources/Scripting/NetCoreRuntime/dotnet")
    csc = os.path.join(contents, "Resources/Scripting/DotNetSdkRoslyn/csc.dll")
    if not (os.path.isfile(dotnet) and os.path.isfile(csc)):
        raise SystemExit(f"typecheck.sh: FAIL Unity's bundled compiler not found under {contents}")
    return dotnet, csc


def q(s):
    return '"' + s.replace('"', '\\"') + '"'


def compile_one(root, asm, sources, dep_dlls, tmp, dotnet, csc):
    out = os.path.join(tmp, asm["name"] + ".dll")
    args = ["-nologo", "-target:library", f"-out:{q(out)}", "-debug-",
            f"-langversion:{asm.get('langVersion') or '9.0'}", "-utf8output", "-preferreduilang:en-US", "-RuntimeMetadataVersion:v4.0.30319"]
    if asm.get("allowUnsafe"):
        args.append("-unsafe")
    args += asm.get("additionalArgs") or []
    args += [f"-define:{d}" for d in asm.get("defines") or []]
    args += [f"-r:{q(r)}" for r in (asm.get("references") or []) + dep_dlls]
    args += [q(s) for s in sources]
    rsp = os.path.join(tmp, asm["name"] + ".rsp")
    with open(rsp, "w", encoding="utf-8") as f:
        f.write("\n".join(args) + "\n")
    env = dict(os.environ, DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1")
    p = subprocess.run([dotnet, csc, "-noconfig", SERVER_PIPE, "-keepalive:60", "@" + rsp], cwd=root, capture_output=True, text=True, env=env)
    lines = [l.rstrip() for l in (p.stdout + p.stderr).splitlines() if l.strip()]
    errors = list(dict.fromkeys(l for l in lines if ERR_RE.search(l)))
    warnings = list(dict.fromkeys(l for l in lines if WARN_RE.search(l)))
    if p.returncode != 0 and not errors:
        errors = lines[-15:] or [f"csc exited {p.returncode} with no output"]
    return out, errors, warnings


def main(argv):
    root = os.path.realpath(os.environ["LANDFALL_PROJECT"])
    path = os.path.join(root, EXPORT_REL)
    if not os.path.isfile(path):
        say(f"FAIL no typecheck export at {EXPORT_REL}; run tools/compile.sh to create it")
        return 3
    with open(path, encoding="utf-8") as f:
        export = json.load(f)
    reasons = stale_reasons(root, export)
    if reasons:
        shown = "; ".join(reasons[:5]) + (f"; +{len(reasons) - 5} more" if len(reasons) > 5 else "")
        say(f"FAIL export is stale ({shown}); run tools/compile.sh to refresh")
        return 3

    by_name = {a["name"]: a for a in export["assemblies"]}
    targets = argv or sorted(by_name)
    unknown = [t for t in targets if t not in by_name]
    if unknown:
        say(f"FAIL unknown assembly {', '.join(unknown)}; known: {', '.join(sorted(by_name)) or '(none)'}")
        return 2
    order = dependency_order(by_name, targets)
    dotnet, csc = find_compiler(export)

    t0 = time.time()
    tmp = tempfile.mkdtemp(prefix="landfall-typecheck-")
    built, failed, total_warn = {}, [], 0
    try:
        for name in order:
            asm = by_name[name]
            deps = asm.get("landfallReferences") or []
            broken = [d for d in deps if d in failed]
            if broken:
                failed.append(name)
                say(f"{name}: not checked, dependency failed: {', '.join(broken)}")
                continue
            sources = glob_sources(root, asm)
            if not sources:
                say(f"{name}: no .cs files under {asm['rootDir']}; skipped")
                continue
            t1 = time.time()
            out, errors, warnings = compile_one(root, asm, sources, [built[d] for d in deps if d in built], tmp, dotnet, csc)
            total_warn += len(warnings)
            role = "" if name in targets else " (dependency)"
            if errors:
                failed.append(name)
                for e in errors:
                    print(e)
                say(f"{name}{role}: {len(errors)} error(s), {len(warnings)} warning(s), {len(sources)} files, {time.time() - t1:.1f}s")
            else:
                built[name] = out
                say(f"{name}{role}: ok, {len(warnings)} warning(s), {len(sources)} files, {time.time() - t1:.1f}s")
    finally:
        shutil.rmtree(tmp, ignore_errors=True)

    secs = time.time() - t0
    if failed:
        say(f"FAIL {', '.join(failed)} ({secs:.1f}s)")
        return 1
    say(f"OK {len(built)} assembl{'y' if len(built) == 1 else 'ies'} ({secs:.1f}s)")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
