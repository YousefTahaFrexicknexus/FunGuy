# FunGuy — Phase 5 all-loaded residency baseline and decision

**Date:** November 12, 2026.  
**Scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`  
**Platform:** Unity Editor hosted Play Mode on Windows, **NOT** a standalone Windows player or reliable VRAM profile.

## Decision: keep all 15 authored environment sections loaded

Retain the existing fixed, linked environment prefab instances in a **single scene**. Do not implement additive sector loading unless a controlled Windows-player comparison demonstrates meaningful memory/startup savings, no camera-visible gaps and no hitching. This is a deliberately reversible **architecture default**, not proof that additive loading is slower.

Keep-loaded preserves all 15 prefab collider/renderer roots and avoids additive activation complexity while the generated gameplay grid continues its own existing finite streaming. Scene visibility/draw/LOD optimization is a separate task: keeping objects resident **does not mean always rendering all triangles**.

### Quantitative reconsideration gates (engineering targets, not measurements)

Reconsider additive sectors only if, on an explicitly approved representative Windows standalone test at 1920×1080, all of these are achievable:

1. At least **512 MiB** of repeatably measured peak player resident-memory savings, **or at least 25%** of the environment-attributable resident memory, without causing memory to climb across a repeated approach/reset sequence.
2. Cold startup reduced by at least **1.0 s**, **or** measured initial keep-loaded startup is an actual user-visible problem (over **3.0 s** of environment-attributable load time). If neither memory nor startup threshold is exceeded, do not add sectors.
3. No newly introduced per-handoff main-thread stall above **8 ms** in a paired profile, no hitch/popping while high-speed airborne with at least the previously measured mid/far camera visibility, no uncovered renderer/collider/probe gap, and a reliable full reset.

These thresholds are **proposed decision gates** requiring player-side evidence, not existing measured performance or a new graphics quality change.

## What was actually captured

- Pre-play Unity Editor snapshot: `work/authored-course-phase5-20261112/L01_editmode_baseline.csv`.
- Two separate fully warmed Editor Play Mode sessions (15 seconds each), with **two ordinary gameplay resets per session**, respectively 114 and 113 sampled time/memory rows: `L01_playmode_run1_memory_frames.csv`, `L01_playmode_run2_memory_frames.csv`.
- `L01_editor_memory_summary.json` contains all numeric ranges and reset synchronization times.
- `L01_playmode_object_categories.csv` enumerates Editor-hosted loaded object classes.

| Editor-only measurement | First Play session | Second Play session |
|---|---:|---:|
| Unity tracked allocated, first → last | 1489.84 → 1491.60 MiB | 1486.14 → 1487.02 MiB |
| Unity tracked reserved, first → last | 1971.15 → 1971.15 MiB | 1971.15 → 1971.15 MiB |
| Sampled median frame delta | 14.36 ms | 14.19 ms |
| Sampled P95 frame delta | 15.76 ms | 15.53 ms |
| Largest Editor observed delta | 1292.64 ms* | 25.41 ms |
| Synchronous gameplay reset actions | 4.85, 3.22 ms | 4.48, 2.80 ms |
| Authored roots / new environment spawns | 15 / 0 | 15 / 0 |
| Active generated grid slices | 48 | 48 |

*The first run's 1292.64ms Editor callback/frame interval is **unattributed** and likely confounded by tool/Editor focus or synchronization. It is **not** evidence of a 1.3s game loading hitch, and these are not valid standalone player FPS/GPU-busy timings.

### Sampled Editor object categories

| Category | Loaded objects | Approximate tracked runtime object memory |
|---|---:|---:|
| Texture2D | 1591 | 270.62 MiB |
| RenderTexture | 66 | 116.66 MiB |
| Mesh | 114 | 27.97 MiB |
| Material | 934 | 1.93 MiB |
| AudioClip | 13 | 8.29 MiB |

These objects include editor-resident/cached resources and Game/Scene view render targets. They are **not** a complete standalone texture/video-memory budget, and summing all these values is not a valid standalone memory total.

### Important gaps (L01 still open)

Neither session was a cold start of the **Unity Editor process** or an approved standalone Windows player. Sampling began **after** the startup warmup was ready, so true cold load time, player RAM/VRAM, GPU busy timings, one-time shader compilation spikes and actual in-game startup stalls remain unmeasured. Process WorkingSet counters returned zero in the Unity bridge and are excluded as unreliable.

**L02 completed**: keep-loaded selected under Phase 5 default because available evidence does not justify adding sectors. **L03–L05 not applicable**: no additive sectors chosen. **L06 remains pending** for specific selected-mode loading/restart visibility performance QA, distinct from already recorded Phase 3 targeted reset probes.

No new additive scene assets, sector manager, memory snapshot (.snap), graphics quality changes, Windows player builds or commits were created. Editor was left in Edit Mode after measurements.
