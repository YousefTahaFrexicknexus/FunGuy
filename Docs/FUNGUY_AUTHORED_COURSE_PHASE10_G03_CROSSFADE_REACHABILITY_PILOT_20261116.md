# FunGuy — Phase 10 G03 real gameplay-camera LOD, crossfade, and shadow-continuity investigation

**Date:** 2026-11-16  
**Branch:** `Test-Great-Look`  
**Unity:** 6000.3.9f1 Windows Editor, DirectX12, URP Forward+ and active GPU Resident Drawer  
**Scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`  
**Result:** **G03 PARTIAL, NOT COMPLETE.** Two new real player-and-Cinemachine movement trials, full 722-group LOD transition/shadow inventory, an approximate projection-based transition candidate census, and a small fully-reverted animated CrossFade Play pilot. **No LOD or scene change accepted** because gameplay traces differed between baseline and variant and GPU-pass timing or frame-continuous visual acceptance is missing.

## Preparation / safeguards

Read `Docs/FUNGUY_AUTHORED_COURSE_IMPLEMENTATION_PLAN.md`, the 2026-11-15 G02/G03/G07 diagnosis, and `Docs/FUNGUY_AUTHORED_COURSE_GEOMETRY_CAMERA_SAFETY_RULES.md`. Controlled native Unity MCP `127.0.0.1:8090` on the existing branch and isolated test scene. The fixed authored environment had 15 children, Scene Manager clean/18 roots, APV baking set untouched, original PC RP asset with GRD InstancedDrawing and `QualitySettings.lodBias=2.5`. All original hash/dirty-state checks passed.

Pretest hashes:
- Scene `fa29c91f85e5266ea2d555aefe519fed4fb35122f0d91ea982ce061ca136e3b0`
- APV Baking Set `fed338dbf1ef4a991773aea4c48db3ad4d7bf2dcd23d31696c9b9652bb621ac3`
- PC RP asset `62acd88bf1c0f39768c477d0b77bbd46b6a4a15ce023226c57669d68b49c2ffb`
- QualitySettings `cd82d2830f2e39c73ebc0fbf50386eeff04fdb6ba330150ae2fa43f985ad5443`

Trials kept the existing normal real `RunnerMovementMotor`, `MushroomLauncher` trigger collisions/bounces, `RunnerInputSource.CurrentFrame`, `MomentumSystem` and enabled `CinemachineBrain`; they temporarily supplied a **synthetic guided normal forward/steering frame** through the normal player path, selected max momentum via the existing debug method, and set a one-time initial forward velocity of 25 units/s. No invulnerability, forced bounce, landing teleport, generated collision helper, camera-only animation, geometry replacement, or source modification. Callbacks bounded and restored normal input + `Time.timeScale` and `Application.runInBackground` afterwards. **This is automated synthetic steering, not a user-controlled speed-certification run.**

## A. Actual gameplay-camera movement / image sequences

| Trial | Start point | Time | Furthest player Z | Peak sampled forward Z-speed | Real mushroom bounces | Native Editor samples | Gameplay frames requested | Outcome |
|---|---|---:|---:|---:|---:|---:|---:|---|
| BeforeFall baseline, no LOD change | Z1105 | 10.50s | **1235.68** | **25.00** | **2** | **90** | **18** | Timed completion, no runtime errors |
| BeforeLateSwamp baseline | Z1745 | 1.67s | **1777.66** | **22.63** | **0** | **14** | **3** | Natural missed-landing/run reset, no runtime errors |
| BeforeFall animated fade pilot | Z1105 | 10.84s | **1302.82** | **33.15** | **4** | **83** | **18** | Timed completion, no runtime errors; 10 temporary Aspen switches restored |

BeforeFall baseline actual Game Camera traveled **Z1097→1227.46** while its dynamically controlled vertical FOV varied **70.00°→89.39°→70.00°**; 90 samples recorded 434–511 Editor draw calls, 200–240 SetPass, and 682,994–786,416 submitted triangles as scene/camera/gameplay changed naturally. **APV loaded and authored environment root 15 for all 90 snapshots.** The recorded 18 GameView images at 766×511 were visually reviewed in `G03_BeforeFall_GuidedContact.jpg`, showing recognizable Fall mushroom course, canopy and lighting; these 0.6-second still-frame intervals cannot exclude individual-frame LOD pop, subtle shadow/light reflection discontinuity or out-of-frame contribution.

BeforeLateSwamp baseline reset after only 1.67 seconds (zero bounces) — an automated route/landing limitation, **not** proof of missing scenery, shader error or renderer culling. Preserve its short trace as boundary coverage; do not claim max-speed Late Swamp acceptance.

Evidence:
- `work/authored-course-phase10-g03-real-camera-lod-20261116/G03_BeforeFall_GuidedCamera.csv`
- `work/authored-course-phase10-g03-real-camera-lod-20261116/G03_BeforeLateSwamp_GuidedCamera.csv`
- `G03_BeforeFall_realFrame_00.png` through `17.png`, three short BeforeLateSwamp frames, contact sheet `G03_BeforeFall_GuidedContact.jpg` and `G03_BeforeFall_ImageSequence_Metrics.json`. Unregistered consecutive-image differences include expected camera movement and cannot isolate a particular LOD's popping.

## B. All 722 authored LODGroups: actual serialized configuration inventory

Inspected each active `LODGroup` under `AuthoredEnvironment`, including its `fadeMode`, `animateCrossFading`, `GetLODs()`, `LOD.fadeTransitionWidth`, `LOD.renderers`, and shadow-casting mode:

| Setting | Actual counts |
|---|---:|
| Active groups / `fadeMode=CrossFade` | **722 / 722** |
| 2-level groups, animated fading OFF | **380** |
| 3-level groups, animated fading OFF | **206** |
| 4-level groups, animated fading ON | **136** |
| Animated fading **OFF** | **586** |
| Animated fading **ON** | **136** |
| Nonzero `fadeTransitionWidth` across **1,922** LOD entries | **0** |
| First LOD has at least one shadow-casting renderer | **574** |
| Final LOD has no shadow caster | **524** |
| First LOD casts but final LOD does not | **376** |

**Meaning:** Merely choosing `fadeMode=CrossFade` does not show every group actively blends at its transitions. In these groups, `animateCrossFading=false` plus zero fade widths identifies **586 possible abrupt transition candidates**. It is a **configuration risk, not proof that popping is currently visible**; large `LODGroup.size`, Transform scale and quality LOD bias can prevent actual LOD changes along the route. Stock Toon Fantasy Nature shaders used by vegetation do include `LOD_FADE_CROSSFADE` variants and `LODFadeCrossFade(input.positionCS)` in multiple passes, so crossfading can be explored in the existing shader infrastructure, subject to scene-specific compatibility and measurements.

The **376 first-caster→no-final-caster changes** may be intentional far-distance shadow optimization. They must be judged against the *actual* 120-unit directional shadow distance, sunlight/cascades, camera trajectory and quality levels. No additional shadow-caster geometry change was accepted.

## C. Approximate projected LOD reachability against the real camera trace

Took 90 saved Game Camera XYZ and dynamic FOV values from trial A. For each active authored LODGroup, estimated screen-relative height using group local `size`, max transform lossy scale, perspective distance and project-wide `lodBias=2.5`. Applied a **coarse X/FOV corridor filter with 30-unit margin** and camera-forward Z<=200, then compared estimated ratios to each LOD's transition thresholds.

| Diagnostic | Estimate |
|---|---:|
| Active LODGroups | 722 |
| Groups entering coarse world-space camera corridor | **122** |
| Groups with at least one **estimated** LOD-stage transition along sampled camera poses | **38** |
| Of those, groups with animated fading disabled | **36** |
| Groups estimated near at least one transition threshold | **48** |
| Groups with first caster but no final caster within modeled 120-unit distance in that corridor | **42** |

Evidence: `G03_BeforeFall_ProjectedLOD_ReachabilityCandidates.csv`.

**Limitations are material:** The estimate is **not Unity's actual renderer/GPU-selected LOD**, does not account for exact camera pitch/occlusion/LOD shader feature and shadow-map rendering, and does not establish observed pops or missing shadows. It highlights the subset to inspect next, without changing any thresholds, `LODGroup.size`, native mesh geometry, LOD levels, quality bias or shaders.

## D. Fully reversible Aspen animated CrossFade pilot

A more focused Play-only trial selected **10** authored `TFF_Aspen_Tree_03B` LODGroups with world reference centers around Z1290–1390 and X within ±40. The initial selection target was 12, but **only 10 matched the exact criteria**; evidence filenames were corrected to say `10Aspen`. All selected objects had `fadeMode=CrossFade` but `animateCrossFading=false`. Temporarily changed **only** `animateCrossFading=true` for those 10 scene instances during Play; kept original mesh renderer sets, thresholds, materials, colliders, shadow modes, scene hierarchy and quality settings.

Repeated the guided BeforeFall input test with the same deterministic generated grid seed and initial momentum/velocity. The original input source and **all 10** `animateCrossFading=false` values were restored automatically before leaving Play. No error; scene not dirty; no serialized LOD or prefab edits.

| Observable | No change (original run) | 10-Aspen temporary pilot | Causal interpretation |
|---|---:|---:|---|
| Duration | 10.50s | 10.84s | Similar wall time |
| Furthest player Z | 1235.68 | 1302.82 | **Different actual route** |
| Natural bounces | 2 | 4 | **Different physics/gameplay state** |
| Peak forward speed | 25.00 | 33.15 | **Different movement speed** |
| Mean Editor draw calls across sampled run | 467.0 | 554.4 | **NOT matched-camera GPU/speed comparison** |
| Mean Editor SetPass | 215.9 | 253.9 | **NOT an isolated CrossFade cost estimate** |
| Mean submitted triangles | 738,101 | 782,442 | **NOT isolated geometry change** |

Coarse matching by Game Camera Z ±0.8 and FOV ±1° yielded 19 candidate sample pairs with mean +43.79 draws and +23.58 SetPass in the pilot, **but** camera X/Y, player state, game-object visibility, animation phases, lighting and actual per-frame draw workloads were **not** matched. Therefore **do not attribute these deltas to the fade toggle** or claim that the pilot fixed popping. The 18 pilot screenshots (`G03_AnimatedFade10_Frame00.png`–`17.png`) and `G03_10Aspen_AnimatedFade_Contact.jpg` show broadly coherent forest/course composition but remain time-separated, non-identical trajectory images.

Evidence:
- `G03_10Aspen_SelectedObjects.csv`
- `G03_BeforeFall_10AspenAnimatedFade_Pilot.csv`
- `G03_BeforeFall_10Aspen_CrossFade_Pilot_Stats.json`
- `G03_10Aspen_AnimatedFade_Contact.jpg` and full-resolution frames.

**Decision: NOT ACCEPTED.** No scene or asset setting is promoted; keeping the original is appropriate until a controlled, exact-camera repeat of fade OFF/ON/RESTORED demonstrates smoother transitions **and** bounded render submission/GPU shadow-pass cost. Animating all 586 unblended groups indiscriminately risks additional overlapping LOD submissions.

## Final integrity / resume

Exited Play Mode, restored `RunnerInputSource.enabled=true`, empty synthetic frame, `Time.timeScale=1`, background behavior, original Cinemachine brain enabled, active `Assets/Settings/PC_RPAsset.asset` with GPU Resident Drawer `InstancedDrawing`, quality `lodBias=2.5`, all 10 tested Aspen fade settings false. Native Unity Scene Manager: **clean Edit Mode, 18 roots, protected environment 15 children, 0 Editor Console errors or warnings** at end of the trial.

Previously accepted grass and scene-specific coin shadow optimizations persist unchanged. No APV rebake, shared shader edit, prefab or scene modifications, Android build, or Git commit.

**G03 next acceptance gate:** an exact, matched camera-path/spatial transition A/B/A (or frame-continuous camera recording) on the identified subset to isolate visual fade behavior, including shadow-map/reflective-water views; genuine player-controlled near-maximum-speed route through every biome and intended-device performance/G08 pass timing. **G03 remains [ ].** If a safe visual/performance improvement is ultimately proven, apply it to **the authored test scene**, not just a temporary offscreen draft, after a reversible pilot and screenshot verification.
