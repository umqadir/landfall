#!/usr/bin/env bash
# Fetch Natural Earth (pinned v5.1.2, SHA-256 verified) and bake the desk coastline assets.
#
#   tools/data/0_run_all.sh
#
# Steps: 01 fetch into artifacts/data-cache/ and write NaturalEarth_SOURCE.txt; 02 bake
# Coast{110,50,10}m.bytes; 03 bake LandMask50m.bytes. Outputs go to
# Assets/Landfall/Data/Desk/Resources/Desk/, debug plots to artifacts/data-debug/.
# Python runs through uv with inline dependencies; PYTHONSAFEPATH keeps the script and current
# directories off sys.path so nothing beside the downloads can be imported.
set -euo pipefail
case "${1:-}" in -h|--help) sed -n '2,10p' "$0" | sed 's/^# \{0,1\}//'; exit 0 ;; esac
cd "$(dirname "${BASH_SOURCE[0]}")/../.."
export PYTHONSAFEPATH=1
uv run --script tools/data/01_fetch_natural_earth.py
uv run --script tools/data/02_bake_coastlines.py
uv run --script tools/data/03_bake_land_mask.py
