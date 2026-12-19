#!/usr/bin/env bash
# Capture trailer footage in play mode from the running game, then make review copies.
#
#   tools/trailer.sh [--draft] [shot|view ...]     default: every take
#   tools/trailer.sh --review [view ...]            only rebuild the review files
#   tools/trailer.sh --sfx                          export the synthesised sounds as 48 kHz WAV
#
# Frames: artifacts/trailer/shots/<view>/%05d.jpg (60 fps, 2560x1440; --draft: 1280x720, every 4th frame).
# Events per view: artifacts/trailer/meta/<view>.json, merged into artifacts/trailer/shots.json.
# Review: artifacts/trailer/review/<view>.png (12 evenly spaced frames) and <view>.mp4 (small preview).
# Sounds: artifacts/trailer/sfx/*.wav.
# Env: LANDFALL_PROJECT (see tools/unity.sh)
set -u
SELF_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd -P)"
ROOT="${LANDFALL_PROJECT:-$SELF_DIR/..}"
ROOT="$(cd "$ROOT" 2>/dev/null && pwd -P)" || { echo "trailer.sh: FAIL project dir not found"; exit 2; }
export LANDFALL_PROJECT="$ROOT"
OUT="$ROOT/artifacts/trailer"

DRAFT=0 REVIEW_ONLY=0 SFX=0
NAMES=()
for a in "$@"; do
  case "$a" in
    -h|--help) sed -n '2,12p' "$0" | sed 's/^# \{0,1\}//'; exit 0 ;;
    --draft) DRAFT=1 ;;
    --review) REVIEW_ONLY=1 ;;
    --sfx) SFX=1 ;;
    -*) echo "trailer.sh: FAIL unknown option $a"; exit 2 ;;
    *) NAMES+=("$a") ;;
  esac
done

if [ "$SFX" = 1 ]; then
  "$SELF_DIR/unity.sh" --name trailer-sfx --timeout 600 -- -executeMethod Landfall.Editor.Trailer.TrailerSfx.Export -quit
  exit $?
fi

RC=0
if [ "$REVIEW_ONLY" = 0 ]; then
  LIST="all"
  [ ${#NAMES[@]} -gt 0 ] && LIST="$(IFS=,; echo "${NAMES[*]}")"
  ARGS=(-executeMethod Landfall.Editor.Trailer.TrailerHarness.Run -trailerShots "$LIST")
  [ "$DRAFT" = 1 ] && ARGS+=(-trailerDraft)
  "$SELF_DIR/unity.sh" --name trailer --timeout 21600 -- "${ARGS[@]}"
  RC=$?
fi

# Review copies for the views just written (or all of them).
mkdir -p "$OUT/review"
VIEWS=()
if [ ${#NAMES[@]} -gt 0 ] && [ "$REVIEW_ONLY" = 1 ]; then VIEWS=("${NAMES[@]}")
else for d in "$OUT"/shots/*/; do [ -d "$d" ] && VIEWS+=("$(basename "$d")"); done; fi
for v in "${VIEWS[@]}"; do
  dir="$OUT/shots/$v"
  n=$(ls "$dir" 2>/dev/null | grep -c '\.jpg$')
  [ "$n" -gt 0 ] || continue
  # 12 evenly spaced frames, 4 x 3, each 640 wide.
  files=($(ls "$dir" | grep '\.jpg$' | sort))
  pick=()
  for i in $(seq 0 11); do pick+=("$dir/${files[$(( i * (n - 1) / 11 ))]}"); done
  inputs=(); for p in "${pick[@]}"; do inputs+=(-i "$p"); done
  filter=""; for i in $(seq 0 11); do filter+="[$i:v]scale=640:-2[s$i];"; done
  filter+="$(for i in $(seq 0 11); do printf '[s%d]' "$i"; done)xstack=inputs=12:layout=0_0|w0_0|w0+w1_0|w0+w1+w2_0|0_h0|w0_h0|w0+w1_h0|w0+w1+w2_h0|0_h0+h4|w0_h0+h4|w0+w1_h0+h4|w0+w1+w2_h0+h4[out]"
  ffmpeg -loglevel error -y "${inputs[@]}" -filter_complex "$filter" -map '[out]' "$OUT/review/$v.png" || RC=1
  rate=60; [ "$(ls "$dir" | head -2 | tail -1)" != "00001.jpg" ] && rate=15
  ffmpeg -loglevel error -y -framerate "$rate" -pattern_type glob -i "$dir/*.jpg" -vf "scale=960:-2,format=yuv420p" \
    -c:v libx264 -preset veryfast -crf 26 -movflags +faststart "$OUT/review/$v.mp4" || RC=1
  echo "trailer.sh: $v: $n frames, review/$v.png, review/$v.mp4"
done
exit $RC
