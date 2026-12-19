#!/usr/bin/env python3
"""Verify a Landfall Quest APK. Prints PASS/FAIL per check with the evidence line; exit 1 if any check fails.

    python3 tools/lib/verify_apk.py <apk> [--log <unity build log>]

Uses aapt2 and apkanalyzer from the Unity-bundled Android SDK (located by path from the project's
editor version, not PATH) and `unzip -l`. With --log, also reports what the build log says about the
graphics APIs, splash screen, OpenXR stereo mode and features, and build warnings that matter.
"""
import os
import re
import subprocess
import sys
import xml.etree.ElementTree as ET
import zipfile

ROOT = os.path.realpath(os.path.join(os.path.dirname(__file__), "..", ".."))
A = "{http://schemas.android.com/apk/res/android}"
PACKAGE = "io.qqlab.landfall"
MIN_SDK, TARGET_SDK = "32", "34"

failures = []


def report(ok, name, evidence):
    print(f"  {'PASS' if ok else 'FAIL'}  {name}: {evidence}")
    if not ok:
        failures.append(name)


def info(name, evidence):
    print(f"  INFO  {name}: {evidence}")


def version_key(name):
    return [int(p) if p.isdigit() else p for p in re.split(r"[.\-]", name)]


def android_player():
    ver = "6000.3.29f1"
    pv = os.path.join(ROOT, "ProjectSettings", "ProjectVersion.txt")
    if os.path.exists(pv):
        m = re.search(r"^m_EditorVersion:\s*(\S+)", open(pv).read(), re.M)
        if m:
            ver = m.group(1)
    return f"/Applications/Unity/Hub/Editor/{ver}/PlaybackEngines/AndroidPlayer"


def newest(parent, rel):
    dirs = sorted((d for d in os.listdir(parent) if os.path.exists(os.path.join(parent, d, rel))), key=version_key)
    if not dirs:
        sys.exit(f"verify_apk: no {rel} under {parent}")
    return os.path.join(parent, dirs[-1], rel)


def run(cmd, env=None):
    p = subprocess.run(cmd, capture_output=True, text=True, env=env)
    if p.returncode != 0:
        sys.exit(f"verify_apk: {' '.join(cmd)} failed ({p.returncode}): {p.stderr.strip()[:500]}")
    return p.stdout


def main(argv):
    if not argv or argv[0] in ("-h", "--help"):
        print(__doc__.strip())
        return 0 if argv else 2
    apk = os.path.abspath(argv[0])
    log = argv[argv.index("--log") + 1] if "--log" in argv else None
    if not os.path.isfile(apk):
        print(f"verify_apk: FAIL no APK at {apk}")
        return 1

    player = android_player()
    sdk = os.path.join(player, "SDK")
    aapt2 = newest(os.path.join(sdk, "build-tools"), "aapt2")
    apkanalyzer = newest(os.path.join(sdk, "cmdline-tools"), os.path.join("bin", "apkanalyzer"))
    env = dict(os.environ, JAVA_HOME=os.path.join(player, "OpenJDK"))
    print(f"verify_apk: {apk}")
    print(f"verify_apk: tools {aapt2}, {apkanalyzer}")

    listing = run(["unzip", "-l", apk])
    entries = [l.split()[-1] for l in listing.splitlines() if re.match(r"\s*\d+\s+\S+\s+\S+\s+\S", l)]
    badging = run([aapt2, "dump", "badging", apk])
    manifest = ET.fromstring(run([apkanalyzer, "manifest", "print", apk], env=env))
    app = manifest.find("application")

    # Native libraries: arm64-v8a only.
    abis = sorted({e.split("/")[1] for e in entries if e.startswith("lib/") and e.count("/") >= 2})
    so_count = sum(1 for e in entries if e.startswith("lib/") and e.endswith(".so"))
    report(abis == ["arm64-v8a"], "native ABIs arm64-v8a only", f"lib/ ABIs {abis}, {so_count} .so files")

    pkg = re.search(r"package: name='([^']*)'", badging)
    report(pkg and pkg.group(1) == PACKAGE, "package id", pkg.group(0) if pkg else "no package line in badging")

    mins = re.search(r"minSdkVersion:'(\d+)'", badging)
    tgts = re.search(r"targetSdkVersion:'(\d+)'", badging)
    report(bool(mins and tgts and mins.group(1) == MIN_SDK and tgts.group(1) == TARGET_SDK), "minSdk 32 / targetSdk 34",
           f"{mins.group(0) if mins else 'minSdkVersion missing'} {tgts.group(0) if tgts else 'targetSdkVersion missing'}")

    features = manifest.findall("uses-feature")
    def feat_str(f):
        return "uses-feature " + " ".join(f"{k.replace(A, 'android:')}={v}" for k, v in f.attrib.items())
    vulkan = [f for f in features if (f.get(A + "name") or "").startswith("android.hardware.vulkan")]
    gles = [f for f in features if f.get(A + "glEsVersion")]
    gles_required = [f for f in gles if f.get(A + "required", "true") != "false"]
    evidence = "; ".join(feat_str(f) for f in vulkan) or "no android.hardware.vulkan.* uses-feature"
    evidence += "; glEsVersion: " + ("; ".join(feat_str(f) for f in gles) if gles else "absent")
    report(bool(vulkan) and not gles_required, "Vulkan required, no OpenGL ES requirement", evidence)

    loader = [e for e in entries if e.startswith("lib/") and os.path.basename(e) == "libopenxr_loader.so"]
    report(bool(loader), "OpenXR loader", ", ".join(loader) or "libopenxr_loader.so not in lib/")

    launch = []
    for act in app.findall("activity") + app.findall("activity-alias"):
        for f in act.findall("intent-filter"):
            actions = {a.get(A + "name") for a in f.findall("action")}
            cats = {c.get(A + "name") for c in f.findall("category")}
            if "android.intent.action.MAIN" in actions and "android.intent.category.LAUNCHER" in cats:
                launch.append((act.get(A + "name"), sorted(cats)))
    vr_cats = {"com.oculus.intent.category.VR", "org.khronos.openxr.intent.category.IMMERSIVE_HMD"}
    ok = len(launch) == 1 and bool(vr_cats & set(launch[0][1]))
    report(ok, "launch activity VR intent category",
           "; ".join(f"{n} categories {c}" for n, c in launch) or "no MAIN/LAUNCHER activity")

    devices = [m.get(A + "value") for m in app.findall("meta-data") if m.get(A + "name") == "com.oculus.supportedDevices"]
    tokens = devices[0].split("|") if devices else []
    report(bool({"quest3", "eureka"} & set(tokens)) and set(tokens) <= {"quest3", "eureka", "quest3s"},
           "supportedDevices is Quest 3 (quest3 or its codename eureka) and Quest 3S only",
           f"com.oculus.supportedDevices={devices[0]}" if devices else "meta-data com.oculus.supportedDevices missing")

    head = [f for f in features if f.get(A + "name") == "android.hardware.vr.headtracking"]
    report(bool(head), "head tracking feature", "; ".join(feat_str(f) for f in head) or "android.hardware.vr.headtracking missing")

    hand = [f for f in features if f.get(A + "name") == "oculus.software.handtracking"]
    report(bool(hand) and all(f.get(A + "required") == "false" for f in hand), "hand tracking feature optional",
           "; ".join(feat_str(f) for f in hand) or "oculus.software.handtracking missing")
    perms = [p.get(A + "name") for p in manifest.findall("uses-permission")]
    report("com.oculus.permission.HAND_TRACKING" in perms, "hand tracking permission",
           f"uses-permission {'com.oculus.permission.HAND_TRACKING' if 'com.oculus.permission.HAND_TRACKING' in perms else 'HAND_TRACKING missing'} (all: {', '.join(perms)})")

    eye = [f for f in features if f.get(A + "name") == "oculus.software.eye_tracking"]
    eye_required = [f for f in eye if f.get(A + "required", "true") != "false"]
    report(not eye_required, "eye tracking not required",
           "; ".join(feat_str(f) for f in eye) or "no oculus.software.eye_tracking uses-feature")
    report("com.oculus.permission.EYE_TRACKING" not in perms, "no eye tracking permission",
           "uses-permission com.oculus.permission.EYE_TRACKING present" if "com.oculus.permission.EYE_TRACKING" in perms
           else "com.oculus.permission.EYE_TRACKING absent")

    mock = [e for e in entries if (e.startswith("lib/") or e.startswith("assets/")) and re.search(r"[Mm]ock.*[Hh][Mm][Dd]", e)]
    report(not mock, "no Mock HMD plugin", ", ".join(mock) or "no lib/ or assets/ entry matches *[Mm]ock*[Hh][Mm][Dd]*")

    with zipfile.ZipFile(apk) as z:
        names = set(z.namelist())
        boot = z.read("assets/bin/Data/boot.config").decode("utf-8", "replace") if "assets/bin/Data/boot.config" in names else ""
        assemblies = z.read("assets/bin/Data/ScriptingAssemblies.json").decode("utf-8", "replace") \
            if "assets/bin/Data/ScriptingAssemblies.json" in names else ""
        meta_name = "assets/bin/Data/Managed/Metadata/global-metadata.dat"
        metadata = z.read(meta_name) if meta_name in names else b""
    info("boot.config", " ".join(l for l in boot.splitlines() if l.strip()) or "absent")
    needed = [b"Bootstrap", b"ConfigureDisplays", b"TryRequestDisplayRefreshRate"]
    missing = [n.decode() for n in needed if n not in metadata]
    report("Landfall.App.dll" in assemblies and not missing, "IL2CPP compiled Bootstrap incl. Android-only refresh-rate call",
           f"ScriptingAssemblies.json {'lists' if 'Landfall.App.dll' in assemblies else 'lacks'} Landfall.App.dll; "
           f"global-metadata.dat ({len(metadata)} bytes) "
           + (f"has {', '.join(n.decode() for n in needed)}" if not missing else f"missing {', '.join(missing)}"))

    if log and os.path.isfile(log):
        text = open(log, encoding="utf-8", errors="replace").read()
        def logline(pattern):
            m = re.search(pattern, text, re.M)
            return m.group(0).strip() if m else None
        for name, pattern in [
            ("graphics APIs (build log)", r"^\[QuestBuild\] assert .*graphics APIs.*$"),
            ("splash screen (build log)", r"^\[QuestBuild\] splash shown in built player: .*$"),
            ("stereo rendering mode (build log)", r"^\[QuestBuild\] assert .*single-pass instanced.*$"),
        ]:
            line = logline(pattern)
            ok = bool(line) and (" ok " in line or line.endswith("False"))
            report(ok, name, line or "line not found in log")
        feats = logline(r"^\[QuestBuild\] OpenXR Android features enabled: .*$") or ""
        report("FoveatedRenderingFeature" in feats, "foveation feature in build (build log)", feats or "line not found in log")
        cs_errors = sorted(set(re.findall(r"^.*error CS\d+.*$", text, re.M)))
        report(not cs_errors, "no C# compile errors (build log)", "; ".join(cs_errors[:5]) or "none")
        patterns = r"will not be included in the build|[Mm]issing [Rr]eference|referenced script .* is missing|" \
                   r"Shader error|shader.*(?:error|failed)|[Ss]tripping.*error|^\[QuestBuild\] build warning.*$"
        warnings = sorted(set(l.strip() for l in text.splitlines() if re.search(patterns, l)))
        info("build warnings that matter", f"{len(warnings)}" + ("" if not warnings else ":"))
        for w in warnings[:40]:
            print(f"        {w[:300]}")

    print(f"verify_apk: {'FAIL ' + str(len(failures)) + ' check(s): ' + ', '.join(failures) if failures else 'all checks PASS'}")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
