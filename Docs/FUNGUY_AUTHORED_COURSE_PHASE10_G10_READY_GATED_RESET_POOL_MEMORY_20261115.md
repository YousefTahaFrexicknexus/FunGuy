# FunGuy — Phase 10 G10 ready-gated real loss/restart, pooling, and memory audit

**Date:** 2026-11-15  
**Branch:** `Test-Great-Look`  
**Unity:** 6.3 / 6000.3.9f1, Windows Editor, DX12, URP Forward+  
**Saved test scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`  
**Result:** **Strong PASS for repeated real death/restart + correct pool inactive state + no growing runtime instance count in this bounded sample. G10 whole-task acceptance remains OPEN** pending complete moving visibility/animation/particle and offscreen-logic verification; this is **not** Android leak or GPU-time certification.

## Preconditions and safeguards

Read `Docs/FUNGUY_AUTHORED_COURSE_IMPLEMENTATION_PLAN.md`, `Docs/FUNGUY_AUTHORED_COURSE_PHASE10_G03_G05_G10_GUIDED_PLAY_AND_LIGHTS_20261115.md`, and source `AuthoredCourseDevStarts`, `GridCourseStreamer`, `MushroomRunnerPlayer`. Existing project state `Test-Great-Look` with user changes preserved; active clean prototype, 18 roots; `AuthoredEnvironment` protected 15 children. APV 72-cell spring baking set already loaded in Play; GPU Resident Drawer already active in unchanged PC RP asset.

Tests used **unmodified existing gameplay flow**: Editor-only `AuthoredCourseDevStarts.RequestStart` on real Spring/Fall/LateSwamp points, standard `GameplayReset`, normal no-input player/physics falling and actual `MushroomRunnerEvents.RunReset` returning to hammock. No synthetic death event, invulnerability, collision bypass, movement injection, or project script/prefab edits. Every stage was sampled after `dev.IsReady=true` and its *natural* reset was confirmed by `LastStatus=` Gameplay reset. All data are actual Play-mode snapshots. A bounded callback with a safety timeout captured metrics and wrote CSV. On completion callbacks detached, time scale/background behavior restored and Unity Play exited.

## Seven successive alternating-biome natural reset cycles

Sequence: **Spring → Fall → Late Swamp → Spring → Fall → Late Swamp → Spring**, each with `READY` followed by **normal loss/reset back to hammock**. All 7 completed, 7 readiness samples and 7 natural reset samples, 53 intermediate running samples, one final snapshot; 75 rows, ~33.82 seconds of Editor wall time.

Source `work/authored-course-phase10-g10-reset-20261115/G10_ReadyGated_NaturalDeath_Restart_Cycles.csv`.

| Criterion | Result |
|---|---|
| Natural death/reset per stage | **7/7 completed** |
| Root authored environment segments | **15 / 15 on all 75 rows** |
| Streamed active grid slices | **48 / 48 on all rows** |
| APV | **Data loaded on all rows** |
| Scene dirty | **False on all rows** |
| Active pooled GameObjects | **0 on all rows** |
| Null pooled objects | **0 on all rows** |
| Actual stack enumeration vs `PooledInstanceCount` | **Equal on all 75 rows** |
| Runtime errors/exceptions | **0** |
| Cumulative created prefabs | **98 at first Spring READY; 99 after Fall; then constant 99 through final Spring** |
| Total destroyed instances | **0** |
| Cumulative pool hits/stores | Increased as expected (final 2403/2494) |

At stable READY snapshots, each biome returned to reproducible pooled and active mushroom counts: Spring pool ~50–51, Fall 52, Late Swamp 82; reset hammock had pool ~89–91. These counts vary with profile content and do not mean missing instances. Source `GridCourseStreamer.RecycleInstance` calls `SetActive(false)` on pooled instances; live enumeration verified none of the actual pooled objects remained active. No null pool keys/items were encountered. Runtime object creation of **one additional instance** during first biome transition was expected from encountering an additional prefab type; it stopped growing thereafter. This short test alone does not prove no leak on a long continuous run.

## Six more same-biome natural resets and matching-state memory

A further genuine Spring fall to hammock established the **pretest matching hammock state**, followed by six more Spring starts/normal falls and a final matching hammock GC snapshot. Source `work/authored-course-phase10-g10-reset-20261115/G10_SameBiome_SixRealResets.csv`; 6/6 READY and 6/6 NATURAL_RESET, 19 rows, ~36.07 seconds. All six:
- Kept `TotalInstancesCreated=99`, `CachedInstanceCount=99`, `TotalInstancesDestroyed=0`.
- Returned to **91 pooled objects** at hammock.
- Kept APV loaded, authored root15, grid48, scene not dirty.

**Matching hammock AFTER explicit `GC.GetTotalMemory(true)`** (Editor only):

| Measure | Before six cycles | After six cycles | Difference |
|---|---:|---:|---:|
| Managed memory (GC, bytes) | 1,167,314,944 | 1,148,678,144 | **−17.77 MiB** |
| Profiler total allocated bytes | 1,900,695,721 | 1,901,751,672 | **+1.01 MiB** |
| Profiler total reserved bytes | 2,438,336,512 | 2,438,336,512 | **0 MiB** |
| Pooled runtime instances | 91 | 91 | 0 |
| Cached/created runtime instances | 99 | 99 | 0 |

No monotonic instance accumulation or reserved-memory growth appeared in the six-cycle matched test. This still **does not establish memory-leak freedom**: Editor allocations are shared with the Editor/renderer, can respond to GC/asset caches, and are not Android RAM/VRAM metrics. The earlier uncollected 7-cycle dataset had transient managed-memory growth; explicit GC and state matching are why it is not evidence of a leak.

## Animation/skinned bounds and visual reset check

At SpringMain Z815 in paused Play, walked the 18 active scene roots for `Animator` and `SkinnedMeshRenderer`: **0 active of 2 total Animators**, **2 active of 20 total skinned meshes**; neither active skinned renderer used `updateWhenOffscreen`; both had valid, nonzero world bounds. The active skinned renderers were `Cube` and `Plane` under `_Runtime`. This is an **inventory**, not proof of animation-culling correctness for every particle or shader-animated vegetation element. One broad all-particle query timed out and was not used as evidence.

After seven alternate-biome resets and another normal Spring reset, captured real Spring Game Camera Z807 views:
- `G10_Spring_Ready_A.png` (stable first Spring, player Z815).
- `G10_Spring_Ready_B_Verified.png` (after a subsequent ordinary reset and ready-gated start, verified player Z815 / camera Z807 / `Time.timeScale=0`).
- `G10_Spring_Ready_B2_Verified.png` (same paused restarted state).
- An earlier camera capture raced with an additional natural reset and showed the hammock, not Spring. It was renamed **`G10_INVALID_HAMMOCK_ResetRaced.png`** and **excluded** from comparison.

A→B raw full-image RGB differences at ≥12/255 were **34.8521%**, mean absolute RGB 9.776, blur-radius12 low-frequency mean RGB delta 4.1973. Contact sheet shows the general Spring terrain/tree/mushroom composition returns, with substantial variations in animated leaves/glowing/particle effects; **cause is not isolated**. B→B2 *same frozen state* differs by only **0.0005%** pixels ≥12/255, mean absolute RGB ~0.0008. Do not equate the A→B difference to a broken reset, and do not claim zero popping without frame-continuous movement/video.

Evidence:
- `work/authored-course-phase10-g10-reset-20261115/G10_RepeatSpring_View_Contact.jpg`
- `work/authored-course-phase10-g10-reset-20261115/G10_Spring_ResetTemporalControl.json`
- Full screenshots plus repeatable `compare_ready_views.py`, `compare_ready_temporal_control.py`.

## Final outcome and next gates

**G10 subgates:** Ready-gated repeat natural death/restart, pooling inactive correctness, stable created-instance count and matching-state Editor memory **PASS for this test scope**. **G10 remains [ ]** until offscreen script/particle update behavior and animation bounds/visible popping/clipping are tested during representative moving gameplay across biome boundaries, preferably with an extended memory profiler capture on intended target hardware.

**G03 remains open:** the earlier 22.3s Spring-to-Fall synthetic guided run still missed later landings; maximum 60 world-units/s gameplay was not sustained. G07 remains completed for native PC Editor batching benefit, G05 completed for local-light overlap/shadowless fill. G08 remains open for GPU time/device validation.

**End state:** Original test scene in clean Edit Mode, 18 roots, protected 15 authored segments, Console 0 errors/warnings. Saved grass and scene-specific coin shadow optimizations, 72-cell APV, grading, original PC render pipeline and quality settings remain unchanged; no build, no commit, no new persistent LOD/shader/prefab/scene changes. Temporary Play-only callbacks and objects ended; native debug disabled, camera brain enabled.
