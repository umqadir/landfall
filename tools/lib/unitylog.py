#!/usr/bin/env python3
"""Summarise Unity editor logs for the tools/*.sh scripts.

  unitylog.py summary LOG   compiler errors (unique) if any, else the first real
                            error/exception with a few lines of context
  unitylog.py compile LOG   every unique compiler error + unique warning count;
                            exit 1 when there is at least one error
"""
import re
import sys

ERR_RE = re.compile(r"^(?P<loc>\S.*?\.cs\(\d+,\d+\)): error (?P<code>CS\d+): (?P<msg>.*)$")
ANSI_RE = re.compile(r"\x1b\[[0-9;]*m")
WARN_RE = re.compile(r"^\S.*?\.cs\(\d+,\d+\): warning CS\d+: .*$")

# Lines that mean something actually went wrong.
REAL_ERROR_RES = [re.compile(p) for p in (
    r"Scripts have compiler errors",
    r"Aborting batchmode due to",
    r"executeMethod (class|method) .* could not be found",
    r"another Unity instance is running",
    r"Multiple Unity instances cannot open the same project",
    r"No valid Unity Editor license",
    r"[Ff]ailed to (activate|acquire) .*licen[cs]e",
    r"^\s*(\w+\.)*\w*Exception(: |$)",
    r"^\s*\[?(Error|ERROR|Fatal|FATAL)\b",
    r"\berror CS\d+",
    r"^\s*Crash!!!",
    r"Received signal SIG",
    r"An error occurred while resolving packages",
    r"[Pp]ackage .* (cannot be found|has invalid dependencies)",
)]

# Lines that look like errors but are routine noise in batch mode.
NOISE_RES = [re.compile(p) for p in (
    r"^\[Licensing::",
    r"Curl error",
    r"LogAssemblyErrors",
    r"^Start importing",
    r"debugger-agent",
    r"^\s*(UnityEngine|UnityEditor|System)\.[\w.:<>`]+ ?\(",  # stack frame lines
    r"Error(s)? *: *0\b",
)]


def read(path):
    try:
        with open(path, "r", encoding="utf-8", errors="replace") as f:
            return [l.rstrip("\n").replace("\r", "") for l in f]
    except OSError as e:
        print(f"(cannot read log {path}: {e})")
        return []


def unique(seq):
    seen = set()
    out = []
    for x in seq:
        if x not in seen:
            seen.add(x)
            out.append(x)
    return out


def compiler_errors(lines):
    return unique(l.strip() for l in lines if ERR_RE.match(l.strip()))


def compiler_warnings(lines):
    return unique(l.strip() for l in lines if WARN_RE.match(l.strip()))


def first_real_error(lines):
    for i, l in enumerate(lines):
        if any(r.search(l) for r in NOISE_RES):
            continue
        if any(r.search(l) for r in REAL_ERROR_RES):
            return i
    return None


def clip(s, n=300):
    return s if len(s) <= n else s[:n] + " ..."


def summary(path, quiet_if_clean=False):
    lines = read(path)
    errs = compiler_errors(lines)
    if errs:
        print(f"compiler errors ({len(errs)}):")
        for e in errs:
            print("  " + clip(e, 500))
        return 1
    i = first_real_error(lines)
    if i is None:
        if not quiet_if_clean:
            print("no error line found in log; last lines:")
            for l in [l for l in lines if l.strip()][-8:]:
                print("  " + clip(ANSI_RE.sub("", l)))
        return 0
    print(f"first error (log line {i + 1}):")
    before = [j for j in range(max(0, i - 6), i) if lines[j].strip()][-2:]
    for j in before:
        print("  " + clip(ANSI_RE.sub("", lines[j])))
    for j in range(i, min(len(lines), i + 10)):
        if j > i and not lines[j].strip():
            break
        print(("> " if j == i else "  ") + clip(ANSI_RE.sub("", lines[j])))
    return 1


def compile_report(path):
    lines = read(path)
    errs = compiler_errors(lines)
    warns = compiler_warnings(lines)
    for e in errs:
        print(clip(e, 500))
    print(f"compiler errors: {len(errs)}, warnings: {len(warns)} (unique)")
    return 1 if errs else 0


def main(argv):
    if len(argv) != 3 or argv[1] not in ("summary", "compile"):
        print(__doc__.strip(), file=sys.stderr)
        return 2
    if argv[1] == "summary":
        summary(argv[2])
        return 0
    return compile_report(argv[2])


if __name__ == "__main__":
    sys.exit(main(sys.argv))
