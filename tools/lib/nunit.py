#!/usr/bin/env python3
"""Summarise an NUnit3 result XML written by Unity's -runTests.

  nunit.py RESULTS.xml
Exit 0 all passed, 1 failures, 4 zero tests ran, 5 unreadable XML.
"""
import os
import sys
import xml.etree.ElementTree as ET

STACK_LINES = 8


def text(el, tag):
    sub = el.find(tag)
    return (sub.text or "").strip() if sub is not None else ""


def main(path):
    try:
        run = ET.parse(path).getroot()
    except (OSError, ET.ParseError) as e:
        print(f"cannot read test results {path}: {e}")
        return 5
    a = run.attrib
    total = int(a.get("total", 0))
    failed = int(a.get("failed", 0))
    print(f"tests: total {total}, passed {a.get('passed', 0)}, failed {failed}, "
          f"skipped {a.get('skipped', 0)}, inconclusive {a.get('inconclusive', 0)}, "
          f"duration {float(a.get('duration', 0)):.2f}s")
    if total == 0:
        return 4

    reported = 0
    for el in run.iter():
        if el.tag not in ("test-case", "test-suite") or el.get("result") != "Failed":
            continue
        # Suites only when they failed themselves (setup/teardown), not because a child did.
        if el.tag == "test-suite" and el.get("site") in (None, "Child"):
            continue
        reported += 1
        label = el.get("label")
        site = el.get("site")
        kind = "/".join(x for x in (label, site if el.tag == "test-suite" else None) if x)
        print(f"FAILED {el.get('fullname') or el.get('name')}" + (f" [{kind}]" if kind else ""))
        failure = el.find("failure")
        if failure is not None:
            msg = text(failure, "message")
            for line in msg.splitlines()[:12]:
                print("    " + line.rstrip())
            stack = [l.rstrip() for l in text(failure, "stack-trace").splitlines() if l.strip()]
            root = os.environ.get("LANDFALL_PROJECT", "").rstrip("/")
            for line in stack[:STACK_LINES]:
                print("      " + (line.strip().replace(root + "/", "") if root else line.strip()))
            if len(stack) > STACK_LINES:
                print(f"      ... ({len(stack) - STACK_LINES} more stack lines)")
        out = text(el, "output")
        if out:
            for line in out.splitlines()[:5]:
                print("    output: " + line.rstrip())
    return 1 if failed or reported else 0


if __name__ == "__main__":
    if len(sys.argv) != 2:
        print(__doc__.strip(), file=sys.stderr)
        sys.exit(2)
    sys.exit(main(sys.argv[1]))
