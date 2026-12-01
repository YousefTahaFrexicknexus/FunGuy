# FunGuy — Phase 5 L06: keep-loaded high-speed boundary checks

**Date:** 2026-11-12. **Project:** `D:/Work/FunGuy`. **Scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`.

## Actual validation (Unity Editor Play Mode, no Windows build)

Chosen mode is a **single loaded scene** containing 15 linked fixed environment prefab roots. The normal `GridCourseStreamer` still generates its gameplay slices separately. No additive sector loader is enabled; the test below checks residency, collider/render-object continuity and reset at four seams without repeating the user-accepted full-course playthrough.

Evidence: `work/authored-course-phase5-20261112/L06_high_speed_keep_loaded.csv`, `L06_high_speed_status.txt`, `L06_edit_preflight.csbody.txt`.

| Development test | Starting Z | Farthest sampled Z | Samples | Root identities | Enabled environment colliders / renderers | Environment instantiations |
|---|---:|---:|---:|---|---|---:|
| Before Spring | 465 | 483.95 | 11 | All same 15 | 334 / 2601 | 0 |
| Before Fall | 1105 | 1123.58 | 11 | All same 15 | 334 / 2601 | 0 |
| Before Late Swamp | 1745 | 1763.29 | 11 | All same 15 | 334 / 2601 | 0 |
| Near Finale | 2284 | 2304.86 | 11 | All same 15 | 334 / 2601 | 0 |

Tests injected initial Rigidbody forward velocity **30 units/s** after each safe Editor-only dev start, then gave normal forward input for about 1.2 seconds. **Measured positions, not assumed speed**, are reported above. One natural gameplay reset occurred per start request (4 observed), with no RunFailed event during the sample. All test samples retained the same scene instance IDs; 15 environment objects stayed resident; 0 new environment instantiations. Reset returned the grid to 48 active slices and the original hammock configuration.

## Important coverage limitations

**L06 remains PARTIAL**: Structural absence of additive scene activation guarantees no sector-loading-specific pop or missing sector collider *by construction*. However the test did not capture high-speed *rendered video*, full-course no-popping proof, valid GPU startup stalls or a per-boundary APV/probe interpolation sample. The prototype currently reports **0 LightProbeGroup components under the authored environment and no loaded `LightmapSettings.lightProbes` positions (null)**. Existing production traditional probes should not be assumed baked/present in this prototype. Probe setup must be explicitly considered in Phase 8 APV trials and any later lighting validation. **Do not claim probe coverage passed.**

The production source prefab, finite/Infinite gameplay scenes, URP quality settings, original material assets and saved authored prototype were not modified by this test. Temporary `runInBackground` was restored to false. On exit Unity was in clean Edit Mode.

**Phase5 decision unchanged:** Keep all 15 authored environment sections resident. L01 remains pending for cold start and standalone RAM/VRAM (no approved player build), and L06 for final rendered/probe continuity verification. No sector manager is necessary unless separately approved player profiling warrants it.
