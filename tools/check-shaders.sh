#!/usr/bin/env bash
# Static check that hand-written shaders are ready for single-pass instanced / multiview stereo.
# No Unity, no lock.
#
#   tools/check-shaders.sh [dir]      default dir: Assets/Landfall under the project root
#
# Checks every .shader and .hlsl under dir (Shader Graph files are not .shader and are ignored).
# For each HLSLPROGRAM/CGPROGRAM pass of a .shader (preceding HLSLINCLUDE/CGINCLUDE blocks and
# project-local #include files count as part of the pass):
#   - the vertex input struct has UNITY_VERTEX_INPUT_INSTANCE_ID
#   - the vertex output struct has UNITY_VERTEX_OUTPUT_STEREO
#   - the vertex function calls UNITY_SETUP_INSTANCE_ID( and UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(
#   - a fragment function that needs the eye index (unity_StereoEyeIndex, _CameraOpaqueTexture,
#     _CameraDepthTexture, SAMPLE_TEXTURE2D_X, SampleSceneDepth/Color, UNITY_SETUP_INSTANCE_ID,
#     instanced properties, or a screen-space texture declared in the pass) calls
#     UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(
# A standalone .hlsl is checked the same way for the structs it defines (input: has a POSITION
# member; output: has an SV_POSITION member), functions that take the input and return the output,
# and functions with an SV_Target result. Vertex/fragment functions or structs that come from
# package includes are noted and not checked. Comments and #if 0 blocks are ignored.
# Opt a file out with a comment line:  // stereo-check: skip <reason>
#
# Offenders print as   <path>: pass "<name or #index>": missing <MACRO> (<where>)
# Exit: 0 no offenders (also when there are no shaders), 1 offenders, 2 usage.
# Env: LANDFALL_PROJECT (see tools/unity.sh)
set -u
SELF_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd -P)"
case "${1:-}" in -h|--help) sed -n '2,29p' "$0" | sed 's/^# \{0,1\}//'; exit 0 ;; esac
ROOT="${LANDFALL_PROJECT:-$SELF_DIR/..}"
ROOT="$(cd "$ROOT" 2>/dev/null && pwd -P)" || { echo "check-shaders: FAIL project dir not found"; exit 2; }
[ $# -le 1 ] || { echo "check-shaders: usage: tools/check-shaders.sh [dir]"; exit 2; }
DIR="${1:-$ROOT/Assets/Landfall}"
[ -d "$DIR" ] || { echo "check-shaders: FAIL not a directory: $DIR"; exit 2; }
DIR="$(cd "$DIR" && pwd -P)"

exec python3 - "$ROOT" "$DIR" <<'PY'
import os
import re
import sys

ROOT, DIR = sys.argv[1], sys.argv[2]

INPUT_ID = "UNITY_VERTEX_INPUT_INSTANCE_ID"
OUTPUT_STEREO = "UNITY_VERTEX_OUTPUT_STEREO"
SETUP_ID = "UNITY_SETUP_INSTANCE_ID("
INIT_STEREO = "UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO("
EYE_INDEX = "UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX("

# Fragment bodies that read per-eye data.
EYE_TRIGGERS = re.compile(
    r"\b(unity_StereoEyeIndex|_CameraOpaqueTexture|_CameraDepthTexture|_CameraNormalsTexture"
    r"|SAMPLE_TEXTURE2D_X\w*|LOAD_TEXTURE2D_X\w*|UNITY_SAMPLE_SCREENSPACE_TEXTURE|SampleSceneDepth"
    r"|SampleSceneColor|SampleSceneNormals|UNITY_SETUP_INSTANCE_ID|UNITY_ACCESS_INSTANCED_PROP"
    r"|UNITY_ACCESS_DOTS_INSTANCED_PROP)\b")
# Pass-level declarations of screen-space / XR textures.
EYE_DECLS = re.compile(r"\b(UNITY_DECLARE_SCREENSPACE_TEXTURE|TEXTURE2D_X\w*|TEXTURE2D_ARRAY_X)\s*\(")
BUILTIN_TYPE = re.compile(r"^(void|bool|int|uint|float|half|fixed|double|min16float|min10float|min16int|min16uint)(\d(x\d)?)?$")
SKIP_RE = re.compile(r"^[ \t]*//[ \t]*stereo-check:[ \t]*skip\b[ \t]*(.*?)[ \t]*$", re.M)
INCLUDE_RE = re.compile(r'^[ \t]*#[ \t]*include(?:_with_pragmas)?[ \t]+"([^"]+)"', re.M)


def rel(path):
    for base in (ROOT, os.path.dirname(DIR)):
        if path.startswith(base + os.sep):
            return os.path.relpath(path, base)
    return path


def strip_comments(text):
    """Blanks // and /* */ comments (keeps newlines and string literals), then drops #if 0 blocks."""
    out, i, n = [], 0, len(text)
    while i < n:
        c = text[i]
        if c == '"':
            j = i + 1
            while j < n and text[j] not in '"\n':
                j += 2 if text[j] == "\\" else 1
            out.append(text[i:j + 1])
            i = j + 1
        elif text.startswith("//", i):
            j = text.find("\n", i)
            i = n if j < 0 else j
        elif text.startswith("/*", i):
            j = text.find("*/", i + 2)
            j = n if j < 0 else j + 2
            out.append("\n" * text.count("\n", i, j))
            i = j
        else:
            out.append(c)
            i += 1
    lines, kept, dead = "".join(out).split("\n"), [], 0
    for line in lines:
        d = line.strip()
        if dead:
            if re.match(r"#\s*if", d):
                dead += 1
            elif re.match(r"#\s*endif", d):
                dead -= 1
            elif dead == 1 and re.match(r"#\s*(else|elif)\b", d):
                dead = 0
            kept.append("")
        elif re.match(r"#\s*if\s+0\s*$", d):
            dead = 1
            kept.append("")
        else:
            kept.append(line)
    return "\n".join(kept)


_cache = {}


def source(path):
    if path not in _cache:
        with open(path, encoding="utf-8", errors="replace") as f:
            raw = f.read()
        _cache[path] = (raw, strip_comments(raw))
    return _cache[path]


def local_includes(text, from_file, seen):
    """[(path, stripped text)] for project-local files #included by text, recursively (packages and built-ins excluded)."""
    found = []
    for inc in INCLUDE_RE.findall(text):
        if inc.startswith("Packages/"):
            continue
        cand = os.path.join(ROOT, inc) if inc.startswith("Assets/") else os.path.join(os.path.dirname(from_file), inc)
        cand = os.path.realpath(cand)
        if cand in seen or not os.path.isfile(cand):
            continue
        seen.add(cand)
        body = source(cand)[1]
        found.append((cand, body))
        found += local_includes(body, cand, seen)
    return found


def block_end(text, open_brace):
    depth = 0
    for k in range(open_brace, len(text)):
        if text[k] == "{":
            depth += 1
        elif text[k] == "}":
            depth -= 1
            if depth == 0:
                return k
    return len(text) - 1


def find_struct(segments, name):
    for path, text in segments:
        m = re.search(r"\bstruct\s+" + re.escape(name) + r"\s*\{", text)
        if m:
            return path, text[m.end() - 1:block_end(text, m.end() - 1) + 1]
    return None


FUNC_RE = r"\b(\w+)\s+{name}\s*\(([^()]*(?:\([^()]*\)[^()]*)*)\)\s*(?::\s*(\w+)\s*)?\{{"


def find_function(segments, name):
    for path, text in segments:
        m = re.search(FUNC_RE.format(name=re.escape(name)), text)
        if m:
            return path, m.group(1), m.group(2), text[m.end() - 1:block_end(text, m.end() - 1) + 1]
    return None


def parse_params(params):
    """[(qualifiers, type)] for a parameter list."""
    out = []
    for p in params.split(","):
        p = p.split(":")[0].strip()
        if not p:
            continue
        toks = p.split()
        quals = {t for t in toks if t in ("in", "out", "inout", "uniform", "const")}
        rest = [t for t in toks if t not in quals]
        if len(rest) >= 2:
            out.append((quals, rest[-2]))
    return out


def io_types(ret, params):
    ps = parse_params(params)
    inp = next((t for q, t in ps if "out" not in q), None)
    outp = ret if ret != "void" else next((t for q, t in ps if "out" in q), None)
    return inp, outp


class Report:
    def __init__(self):
        self.offenders, self.notes, self.reported = [], [], set()

    def missing(self, path, pas, macro, where, key=None):
        self.offenders.append(f'{rel(path)}: pass "{pas}": missing {macro.rstrip("(")} ({where})')
        if key:
            self.reported.add(key)


def where_in(def_path, owner):
    return "" if def_path == owner else f" in {rel(def_path)}"


def check_struct(rep, owner, pas, segments, type_name, macro, role, func):
    if type_name is None or BUILTIN_TYPE.match(type_name):
        rep.missing(owner, pas, macro, f"{role} of {func} is not a struct")
        return
    found = find_struct(segments, type_name)
    if not found:
        rep.notes.append(f'{rel(owner)}: pass "{pas}": struct {type_name} ({role} of {func}) is not in project sources; not checked')
        return
    def_path, body = found
    if macro not in body:
        rep.missing(owner, pas, macro, f"struct {type_name}{where_in(def_path, owner)}, {role} of {func}",
                    key=(def_path, "struct", type_name, macro))


def check_vertex(rep, owner, pas, segments, def_path, name, body):
    for macro in (SETUP_ID, INIT_STEREO):
        if macro not in body:
            rep.missing(owner, pas, macro, f"vertex function {name}{where_in(def_path, owner)}",
                        key=(def_path, "func", name, macro))


def check_fragment(rep, owner, pas, def_path, name, body, declared):
    m = EYE_TRIGGERS.search(body)
    reason = m.group(1) if m else (f"pass declares {declared}" if declared else None)
    if reason and EYE_INDEX not in body:
        what = f"uses {reason}" if m else reason
        rep.missing(owner, pas, EYE_INDEX, f"fragment function {name}{where_in(def_path, owner)} {what}",
                    key=(def_path, "func", name, EYE_INDEX))


def check_pass(rep, path, pas, segments):
    text = "\n".join(t for _, t in segments)
    vert = re.search(r"#\s*pragma\s+vertex\s+(\w+)", text)
    frag = re.search(r"#\s*pragma\s+fragment\s+(\w+)", text)
    if not vert:
        rep.notes.append(f'{rel(path)}: pass "{pas}": no #pragma vertex; not checked')
        return False
    v = find_function(segments, vert.group(1))
    if not v:
        rep.notes.append(f'{rel(path)}: pass "{pas}": vertex function {vert.group(1)} is not in project sources; not checked')
    else:
        def_path, ret, params, body = v
        inp, outp = io_types(ret, params)
        check_struct(rep, path, pas, segments, inp, INPUT_ID, "vertex input", vert.group(1))
        check_struct(rep, path, pas, segments, outp, OUTPUT_STEREO, "vertex output", vert.group(1))
        check_vertex(rep, path, pas, segments, def_path, vert.group(1), body)
    if frag:
        f = find_function(segments, frag.group(1))
        if not f:
            rep.notes.append(f'{rel(path)}: pass "{pas}": fragment function {frag.group(1)} is not in project sources; not checked')
        else:
            decl = EYE_DECLS.search(text)
            check_fragment(rep, path, pas, f[0], frag.group(1), f[3], decl.group(1) if decl else None)
    return True


PROGRAM_RE = re.compile(r"\b(HLSLPROGRAM|CGPROGRAM)\b(.*?)\b(?:ENDHLSL|ENDCG)\b", re.S)
INCLUDE_BLOCK_RE = re.compile(r"\b(HLSLINCLUDE|CGINCLUDE)\b(.*?)\b(?:ENDHLSL|ENDCG)\b", re.S)


def check_shader_file(rep, path, text):
    """Returns the number of passes checked."""
    include_blocks = [(m.start(), m.group(1), m.group(2)) for m in INCLUDE_BLOCK_RE.finditer(text)]
    checked, prev_end = 0, 0
    for index, m in enumerate(PROGRAM_RE.finditer(text)):
        head = text[prev_end:m.start()]
        prev_end = m.end()
        pass_open = list(re.finditer(r"\bPass\s*\{", head))
        pass_head = head[pass_open[-1].end():] if pass_open else ""
        name = re.search(r'\bName\s+"([^"]*)"', pass_head)
        mode = re.search(r'"LightMode"\s*=\s*"([^"]*)"', pass_head)
        pas = name.group(1) if name else mode.group(1) if mode else f"#{index}"
        lang = "HLSL" if m.group(1) == "HLSLPROGRAM" else "CG"
        includes = [b for pos, kind, b in include_blocks if pos < m.start() and kind.startswith(lang)]
        own = "\n".join(includes + [m.group(2)])
        segments = [(path, own)] + local_includes(own, path, {os.path.realpath(path)})
        checked += check_pass(rep, path, pas, segments)
    return checked


STRUCT_RE = re.compile(r"\bstruct\s+(\w+)\s*\{")


def check_hlsl_file(rep, path, text):
    """Standalone checks for a .hlsl. Defects already reported through a pass are not repeated."""
    segments = [(path, text)] + local_includes(text, path, {os.path.realpath(path)})
    inputs, outputs = set(), set()
    for m in STRUCT_RE.finditer(text):
        body = text[m.end() - 1:block_end(text, m.end() - 1) + 1]
        if re.search(r":\s*SV_POSITION\b", body, re.I):
            outputs.add(m.group(1))
        elif re.search(r":\s*POSITION\b", body, re.I):
            inputs.add(m.group(1))
    all_inputs = set(inputs)
    all_outputs = set(outputs)
    for _, t in segments[1:]:
        for m in STRUCT_RE.finditer(t):
            body = t[m.end() - 1:block_end(t, m.end() - 1) + 1]
            if re.search(r":\s*SV_POSITION\b", body, re.I):
                all_outputs.add(m.group(1))
            elif re.search(r":\s*POSITION\b", body, re.I):
                all_inputs.add(m.group(1))

    before = len(rep.offenders)

    def missing(macro, where, key):
        if key not in rep.reported:
            rep.missing(path, "(standalone)", macro, where, key)

    for name in sorted(inputs):
        if INPUT_ID not in find_struct(segments, name)[1]:
            missing(INPUT_ID, f"struct {name}, vertex input", (path, "struct", name, INPUT_ID))
    for name in sorted(outputs):
        if OUTPUT_STEREO not in find_struct(segments, name)[1]:
            missing(OUTPUT_STEREO, f"struct {name}, vertex output", (path, "struct", name, OUTPUT_STEREO))
    for m in re.finditer(FUNC_RE.format(name=r"(\w+)"), text):
        ret, name, params, semantic = m.group(1), m.group(2), m.group(3), m.group(4)
        body = text[m.end() - 1:block_end(text, m.end() - 1) + 1]
        inp, outp = io_types(ret, params)
        if inp in all_inputs and outp in all_outputs:
            for macro in (SETUP_ID, INIT_STEREO):
                if macro not in body:
                    missing(macro, f"vertex function {name}", (path, "func", name, macro))
        if semantic and semantic.upper() == "SV_TARGET":
            t = EYE_TRIGGERS.search(body)
            if t and EYE_INDEX not in body:
                missing(EYE_INDEX, f"fragment function {name} uses {t.group(1)}", (path, "func", name, EYE_INDEX))
    return len(rep.offenders) - before


def main():
    files = []
    for dirpath, dirnames, filenames in os.walk(DIR):
        dirnames[:] = sorted(d for d in dirnames if not d.startswith(".") and not d.endswith("~"))
        files += [os.path.join(dirpath, f) for f in sorted(filenames) if f.endswith((".shader", ".hlsl"))]
    # .shader files first so standalone .hlsl checks can skip defects already reported through a pass.
    files.sort(key=lambda p: (not p.endswith(".shader"), p))

    rep, skipped, passes, checked = Report(), [], 0, 0
    bad_files = set()
    for path in files:
        raw, text = source(path)
        skip = SKIP_RE.search(raw)
        if skip:
            if not skip.group(1):
                rep.offenders.append(f"{rel(path)}: stereo-check skip comment needs a reason (// stereo-check: skip <reason>)")
                bad_files.add(path)
            skipped.append(f"{rel(path)}: {skip.group(1) or '(no reason)'}")
            continue
        checked += 1
        before = len(rep.offenders)
        if path.endswith(".shader"):
            passes += check_shader_file(rep, path, text)
        else:
            check_hlsl_file(rep, path, text)
        if len(rep.offenders) > before:
            bad_files.add(path)

    for line in rep.offenders:
        print(line)
    for line in rep.notes:
        print(f"check-shaders: note {line}")
    for line in skipped:
        print(f"check-shaders: skipped (opt-out) {line}")
    where = rel(DIR)
    counts = f"{checked} shader{'s' if checked != 1 else ''} checked ({passes} .shader pass{'es' if passes != 1 else ''}), {len(skipped)} skipped"
    if rep.offenders:
        print(f"check-shaders: FAIL {len(rep.offenders)} offender(s) in {len(bad_files)} file(s); {counts}; {where}")
        return 1
    print(f"check-shaders: OK {counts}; {where}")
    return 0


sys.exit(main())
PY
