# Landfall

Landfall is a Quest 3 VR app for practising celestial navigation with a sextant, a chronometer and a glass globe on the deck of a yacht in mid-ocean. The sky comes from a real ephemeris, and the corrections and sight reduction follow the Nautical Almanac's procedures.

Trailer (90 s): [landfall-trailer.mp4](https://github.com/umqadir/landfall/releases/download/trailer/landfall-trailer.mp4)

## Requirements

| Item | Version or note |
|---|---|
| Unity | 6000.3.29f1 with Android Build Support (SDK, NDK, OpenJDK) |
| Platform for `tools/` | macOS |
| Unity editor location for `tools/` | `/Applications/Unity/Hub/Editor/6000.3.29f1`; override with `LANDFALL_UNITY=<editor binary>` |
| .NET SDK | for `tools/test-core.sh` |
| Headset | Meta Quest 3 or 3S, developer mode |

## Run in the Unity Editor

1. Open this folder as a project in Unity 6000.3.29f1.
2. Open `Assets/Landfall/Scenes/Main.unity` and press Play.
3. The XR Interaction Simulator starts automatically and stands in for the headset and both controllers.

Simulator keys (XR Interaction Toolkit simulator bindings):

| Action | Keys |
|---|---|
| Switch between head, left controller, right controller | `Tab` (or `H`, `[`, `]`) |
| Look or aim with the selected device | hold right mouse button and move, or arrow keys |
| Move the selected device | `W` `A` `S` `D`; `Q` `E` for down and up |
| Grip (grab) | `G` |
| Trigger | `T` |
| Thumbstick | `I` `J` `K` `L` |
| Face buttons | `1`, `2` |
| Left controller while the right is selected | hold `Shift` |
| Reset the device pose | `R` |

### Debug start options

Set `LANDFALL_DEBUG` before launching the editor:

```bash
LANDFALL_DEBUG="beat=5" /Applications/Unity/Hub/Editor/6000.3.29f1/Unity.app/Contents/MacOS/Unity -projectPath .
```

| Key | Effect |
|---|---|
| `beat=1..8` | start at that beat |
| `utc=2026-11-23T20:05:00Z` | set the time |
| `lat=40`, `lon=-40` | set the position (longitude east-positive) |
| `sights=demo` | three worked star sights on the table |
| `sextant=eye` | start with the sextant at the eye |

## Run on a Quest 3 or 3S

1. Enable developer mode on the headset, connect it by USB and accept the debugging prompt in the headset.
2. Build and install:

```bash
tools/build-quest.sh
```

```bash
tools/install-quest.sh
```

| Command | Result |
|---|---|
| `tools/build-quest.sh [--dev]` | writes `Builds/Landfall.apk` and checks its manifest |
| `tools/install-quest.sh [-s <serial>] [apk]` | `adb install` and launch; `-s` selects a device when several are attached |
| `adb install -r Builds/Landfall.apk` | manual install; the app then appears under Unknown Sources |

Build settings: Android ARM64, IL2CPP, Vulkan, single-pass instanced, 4x MSAA, 90 Hz, fixed foveation 0.5, Quest 3 and 3S only, app id `io.qqlab.landfall`, minSdk 32, targetSdk 34.

## Controls

The player stands still; all objects are within reach. The object needed next glows, and after 20 s idle a ghost controller shows the gesture once.

| Object | Interaction |
|---|---|
| Stars and planets | point a controller at one, or look at it for a second: name shown, spot lit on the globe |
| Sky | point above the horizon, hold grip and drag: the sky turns about the pole and the clock moves with it |
| Chronometer | grip and turn the knurled wheel to move time; the lever restarts it; the small knob sets the chronometer error |
| Globe | grip and roll to move the position (current position always on top); touch a dot to light its star |
| Sextant | grip to pick up; raise to the eye for the scope; thumbstick up/down moves the arm, left/right turns the micrometer; face buttons change shades; trigger marks the sight |
| Sight slips | one slip per marked sight with its working; touch and hold a line to show the cause of that correction; touch the limb mark to switch upper and lower limb |
| Plotting sheet | lines of position and the fix; grip and pull to pan and zoom |
| Brass selector and bell | turn the selector to revisit a beat; in beat 8, strike the bell to commit the fix and show its error |

Beats:

1. Stars have addresses
2. The sky turns
3. Move yourself
4. Measure Polaris
5. Fix with three stars
6. Time is longitude
7. The noon Sun
8. Lost (random position and date, fix scored in nautical miles)

## Tests

```bash
tools/test-core.sh
```

```bash
tools/test-editmode.sh
```

```bash
tools/test-playmode.sh
```

| Command | Scope |
|---|---|
| `tools/test-core.sh` | navigation core (`Assets/Landfall/Core`) under `dotnet test`; 5705 cases, of which 408 report inconclusive |
| `tools/test-editmode.sh [filter]` | Unity EditMode tests, batch mode |
| `tools/test-playmode.sh [filter]` | Unity PlayMode tests, batch mode, including end-to-end sights taken from scope pixels |

### Test references

Fixtures are in `Assets/Landfall/Core.Tests/Fixtures/`.

| Source | Fixture | Rows | Tests |
|---|---|---|---|
| Nautical Almanac 2019, page A2 dip table | `almanac_dip.tsv` | 97 | `CorrectionsTests` |
| Nautical Almanac 2019, page A2 Sun table | `almanac_sun.tsv` | 108 | `CorrectionsTests` |
| Nautical Almanac 2019, page A2 stars and planets table | `almanac_stars_planets.tsv` | 58 | `CorrectionsTests` |
| Nautical Almanac 2019, page A3 (0–10°) | `almanac_a3.tsv` | 109 | `CorrectionsTests` |
| Nautical Almanac 2019, page A4 (temperature and pressure) | `almanac_a4.tsv` | 414 | `CorrectionsTests` |
| Nautical Almanac 2019, Moon tables pp. xxxiv–xxxv | `almanac_moon.tsv` | 1008 | `CorrectionsTests`, `PipelineTests` |
| Nautical Almanac 2019, Polaris tables pp. 274–276 | `almanac_polaris_tables.tsv` | 1527 | `PolarisTests` |
| Nautical Almanac 2019, sight reduction worked examples pp. 259, 278–283 | `almanac_procedure_examples.tsv` | 255 | `CorrectionsTests`, `PipelineTests`, `PositionFixTests`, `SightReductionTests` |
| Bowditch (NGA Pub. 9), 2002 and 2024, worked sights | `bowditch_sights.tsv` | 3430 | `CorrectionsTests`, `PipelineTests`, `PolarisTests`, `SightReductionTests` |
| Bowditch, Nautical Almanac excerpts | `bowditch_almanac_excerpts.tsv` | 1243 | `DailyPageTests`, `DailyPageStarsTests`, `MeridianPassageTests`, `PolarisTests`, `StarPlaceTests` |
| NGA Pub. 229, main tables | `pub229_table.tsv` | 374 | `Pub229Tests` |
| NGA Pub. 229, worked examples | `pub229_examples.tsv` | 192 | `Pub229Tests` |
| USNO celestial navigation data service | `usno_celnav.tsv` | 1147 | `AlmanacBodyTests`, `CorrectionsTests`, `SightReductionTests`, `SkyTests`, `StarPlaceTests` |
| USNO celestial navigation data service, GHA Aries | `usno_gha_aries.tsv` | 6 | `AlmanacAriesTests` |
| USNO celestial navigation data service, star names | `usno_star_names.tsv` | 59 | `StarPlaceTests` |
| JPL Horizons, geocentric | `horizons_geocentric.tsv` | 361 | `AlmanacBodyTests`, `SkyTests` |
| JPL Horizons, topocentric | `horizons_topocentric.tsv` | 97 | `SkyTests` |
| Crumey 2014; Patat et al. 2006; USNO Circular 171; Bowditch 2024 | `visibility_anchors.tsv` | 18 | `VisibilityTests` |

Tolerances: correction and sight-reduction math 0.1′ (table rounding included); ephemeris quantities and full sight pipelines 1.0′.

### Measured accuracy

Navigation core, worst case over all test cases (2026-11-24):

| Quantity | Reference | Worst error |
|---|---|---|
| SHA and Dec, 57 navigational stars and Polaris | USNO | 0.17″ |
| GHA Aries | USNO | 0.002′ |
| GHA and Dec, planets | USNO | 0.25″ |
| GHA, Moon | USNO, 2001–2040 | 4.8″ |
| Hc, Moon | USNO | 0.053′ |
| Hc and Zn | Pub. 229 reductions in Bowditch | 0.093′, 0.048° |
| Hourly GHA and Dec | daily pages in Bowditch excerpts | exact or one printed unit (0.1′) |
| Polaris a0, a1, a2 and azimuth | 2019 Almanac Polaris tables | 0.06′ |
| Least-squares fix | Almanac worked example | one unit of the last printed digit |

Cases reported as inconclusive, with residuals (408 cases):

| Cases | Residual |
|---|---|
| Almanac altitude-correction tables below 26° (page A2) | up to 0.14′ |
| Almanac 0–10° table (page A3) | up to 0.15′ |
| Moon table totals | up to 0.26′ |
| Temperature and pressure table below 10° altitude (page A4) | up to 3.7′ at the horizon |
| One Bowditch worked fix (printed answer read from a plot) | 1.1′ |

Renderer against the navigation core: rendered star altitudes within 0.0035′.

End-to-end sights in PlayMode, read from the rendered scope image and reduced by the in-game navigator:

| Sight | Reading error | Position error |
|---|---|---|
| Three stars, nautical twilight, DR 28.9 nm off | within 0.02′ each | fix 0.003 nm |
| Sun lower limb at meridian passage, shade on | +0.04′ | latitude 0.04 nm |
| Moon lower limb | +0.01′ | line of position 0.024 nm |
| Moon upper limb, near full | under 0.01′ | line of position 0.084 nm |

Not measured: on-headset frame rate, legibility, haptics and comfort.

## Other tools

Each prints its options with `--help`.

| Command | Purpose |
|---|---|
| `tools/compile.sh` | import and compile; fails on any compiler error |
| `tools/typecheck.sh [assembly ...]` | type-check with Unity's csc without launching the editor |
| `tools/shot.sh [options] [key=value ...]` | screenshots from the player's head into `artifacts/shots/`; `--stereo` for both eyes |
| `tools/check-shaders.sh` | static single-pass-instanced check of the shaders |
| `tools/unity.sh -- <editor args>` | batch-mode editor launch with a log summary |
| `tools/art/build.sh [name ...]` | rebuild the instrument models from their Blender scripts (`BLENDER=<binary>`) |
| `tools/data/0_run_all.sh` | fetch and bake the Natural Earth coastlines and land mask |
| `tools/trailer.sh [shot ...]` | capture trailer footage into `artifacts/trailer/` |

## Data and licences

| Component | Used for | Location | Licence |
|---|---|---|---|
| Astronomy Engine (C#), Don Cross | ephemeris | `Assets/Landfall/Core/Vendor/AstronomyEngine/` | MIT (`LICENSE.txt`) |
| Hipparcos catalogue (ESA 1997, VizieR I/239) | navigational star astrometry in `NavStars.cs` | `reference/raw/stars/` | VizieR terms (`reference/raw/stars/vizier_licences.html`) |
| Hipparcos new reduction (van Leeuwen 2007, VizieR I/311) | comparison only | `reference/raw/stars/hip2_navstars.tsv` | VizieR terms |
| Pulkovo radial velocities (Gontcharov 2006, VizieR III/252) | radial velocities in `NavStars.cs` | `reference/raw/stars/pulkovo_rv_navstars.tsv` | VizieR terms |
| SIMBAD identifiers via CDS Sesame | star identification | `reference/raw/stars/sesame/` | VizieR and CDS terms |
| Yale Bright Star Catalogue, 5th revised ed. (Hoffleit and Warren 1991, VizieR V/50) | stars other than the navigational set | `Assets/Landfall/Data/bright_stars.txt`, `reference/raw/stars/bsc5/` | no stated copyright; VizieR terms (`Assets/Landfall/Data/bright_stars_LICENCE.txt`) |
| ERFA (selected routines) | reference for star-place code | `reference/raw/stars/erfa/` | BSD 3-clause (file headers) |
| Natural Earth v5.1.2 | globe coastlines and land mask | `Assets/Landfall/Data/Desk/Resources/Desk/` | public domain (`NaturalEarth_SOURCE.txt`) |
| Liberation Sans | in-game text | `Assets/TextMesh Pro/Fonts/` | SIL Open Font License (`LiberationSans - OFL.txt`) |
| TextMesh Pro essential resources | text rendering | `Assets/TextMesh Pro/` | Unity Companion License |
| XR Interaction Toolkit 3.5.1 and XR Hands 1.8.1 samples | simulator, controller models | `Assets/Samples/` | Unity Companion License |
| The Nautical Almanac 2019 | table values and worked-example values in test fixtures | `Assets/Landfall/Core.Tests/Fixtures/almanac_*.tsv` | values only |
| Bowditch, The American Practical Navigator (NGA Pub. 9), 2002 and 2024 | test values | `reference/raw/bowditch/`, fixtures | US government work |
| NGA Pub. 229 | test values | `reference/raw/pub229/`, fixtures | US government work |
| USNO celestial navigation data service; USNO Circular 171 | test values | `reference/raw/usno_celnav/`, `reference/raw/usno_celnav_aries/`, `reference/raw/visibility/` | US government work |
| JPL Horizons | test values | `reference/raw/horizons/`, fixtures | US government work |
| Wikipedia, List of stars for navigation | star-number cross-check | `reference/raw/usno_celnav/navstar_list_wikipedia.wikitext` | CC BY-SA 4.0 |
| Crumey 2014 (MNRAS 442, 2600); Patat, Ugolnikov and Postylyakov 2006 (A&A 455, 385) | visibility model constants | `Assets/Landfall/Core.Tests/Fixtures/visibility_anchors.tsv` | values and short quotations only |

Instrument models (`tools/art/*.py`), sounds (`InstrumentSynth`), shaders and materials are generated by code in this repository.

`reference/SOURCES.tsv` lists every reference source with URL, page, retrieval date and SHA-256. Captures whose `raw_path` is under `reference/pdf/`, `reference/raw/almanac/` or `reference/raw/refraction/`, and the Crumey and Patat excerpts under `reference/raw/visibility/`, are not included in the repository.
