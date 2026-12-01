# FunGuy — Phase 10 G01 controlled Spring render-isolation and visual A/B

**Date:** 2026-11-13  
**Project / branch:** `D:/Work/FunGuy` / `Test-Great-Look`  
**Scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`  
**Status:** **G01 renderer-group submission isolation and visual A/B PASS**; **G01 remains OPEN** for real GPU/per-pass cost, valid quantitative overdraw and moving/multiple-biome acceptance. No permanent gameplay, material, pipeline, post-processing, scene, APV, or Git changes.

## Setup and protections

Continued from `Docs/FUNGUY_AUTHORED_COURSE_PHASE10_G01_LIVE_MCP_FRAMEDEBUGGER_20261113.md`. Used the already-installed **MCP for Unity, HTTP Local `127.0.0.1:8090`**, with its FunGuy editor instance. The unrelated operator bridge on 3847 was not required.

The exact authored prototype was clean in Edit Mode before the test. Entered Play, used existing Editor-only `AuthoredCourseDevStarts.RequestStart(SpringMain)` to stage the **real Frog/Cinemachine gameplay Camera** at player **Z815**, camera approximately **(0.5, 20.3, 807.0)**. Verified `ProbeReferenceVolume.instance.DataHasBeenLoaded()=true`. Froze gameplay simulation using **Play-only `Time.timeScale=0`**, and set **Play-only `Application.runInBackground=true`** because the unfocused editor did not advance frame count otherwise. With this change, `Time.frameCount` advanced while the Game camera remained stationary.

All tested renderers belong only to the isolated prototype Play scene. Used **`Renderer.enabled=false`** temporarily for individual groups, or temporarily changed only `shadowCastingMode` for the shadow experiment. Stored affected instance IDs (and original shadow enum values) in transient Editor `SessionState` and restored each group **before** starting the next. Neither GameObjects nor materials, meshes, baking parameters or prefab assets were saved. Every group restoration was confirmed, with the regular Spring GameView `UnityEditor.UnityStats` baseline returning to **612 draw calls / 250 SetPass / 867,116 submitted triangles / 610 batches**, except occasional natural ±1 draw/SetPass and ±2 triangle fluctuation. The camera position remained unchanged. `Scene.isDirty=false` throughout.

**Important validity:** Each row below is a **single stable-state PC Editor UnityStats snapshot** after changing a whole group and allowing additional rendered frames to pass, **not a 48-frame median, GPU milliseconds, GPU fragment operations, or an Android/player benchmark**. Conservative frustum-bounds candidates may include nonvisible LOD alternatives; subgroup deltas can overlap and **must not be summed**. A group being costly to submit does not automatically mean its fragment shader is costly.

## Live grouped rendering statistics — Spring Z815

| Reversible A/B group disabled | Renderers changed | Draw calls (normal 612) | Reduction | SetPass (normal 250) | Submitted triangles (normal 867,116) |
|---|---:|---:|---:|---:|---:|
| Grass renderers | 580 (80 frustum-bounds candidates) | 523 | **−89** | 241 (−9) | 857,758 (−9,358) |
| Entire mixed tree renderers (wood **and** leaves) | 910 (168 candidate) | 428 | **−184** | 214 (−36) | 267,498 (−599,618) |
| Water + lotus/lily name groups | 233 (14 candidate) | 574 | **−38** | 231 (−19) | 860,388 (−6,728) |
| Water-shader-only | 11 (2 candidate) | 610 | −2 | 248 (−2) | 867,092 (−24) |
| Nonwater-shader lotus/lily/water-named | 222 (12 candidate) | 576 | **−36** | 233 (−17) | 860,412 (−6,704) |
| Near authored nonwater, camera-forward 0–60 m | 68 frustum-bounds candidates | 507 | **−105** | 218 (−32) | 662,024 (−205,092) |
| Mid authored nonwater, camera-forward 60–120 m | 71 candidates | 556 | **−56** | 244 (−6) | 683,161 (−183,955) |
| Far authored nonwater, camera-forward beyond 120 m | 121 candidates | 549 | **−63** | 238 (−12) | 594,019 (−273,097) |
| **Grass shadow casting only**, grass still drawn | 364 original grass shadow-casters | 562 | **−50** | 246 (−4) | 861,916 (−5,200) |
| Whole `_Runtime` renderer hierarchy | 137 (103 candidates at test time) | 427 | **−185** | 149 (−101) | 739,722 (−127,394) |
| **`GeneratedMushrooms`** runtime renderers | 128 (97 candidates) | 437 | **−175** | 156 (−94) | 761,850 (−105,266) |
| `MushroomRunnerPlayer` renderers | 9 (6 candidates) | 602 | −10 | 243 (−7) | 844,988 (−22,128) |

The actual `_Runtime` hierarchy comprised **GeneratedMushrooms 128** and **MushroomRunnerPlayer 9** renderers at the time of subgroup testing. Its total is not an independent causal sum; scene render order and subtle unscaled particles can change a counter by ±1. Full raw table with batches and counts: `work/authored-course-static-gi-rebake-20261113/G01_Spring_Z815_Controlled_AB_RenderStats_20261113.csv`.

**High-value cost attribution:**
- **Generated mushrooms** are a high submission/SetPass source: removing 128 runtime renderer components produced **175 fewer draw calls** and **94 fewer SetPass** in this stable camera. They are gameplay-critical. **Do not remove or hide them permanently.** Inspect their material combinations, shared material instances, multi-pass outlines, instancing and batching before optimizing.
- **Mixed tree renderer** removal costs 184 draw calls but destroys both the visible trunks and canopy; it is NOT evidence that leaves alone cost 184. Distinct wood/leaf material slot separation is necessary for a proper foliage-only shader A/B. Source tree materials/prefabs left intact.
- Authored near, mid and far groups all contribute draw submissions; long-range simplification should be tested without disrupting shadow silhouettes, camera transitions or authored composition.
- **Grass shadows** alone cost 50 Editor draw calls in this sample while preserving grass geometry, making shadow simplification a worthwhile **G06 pilot**, **not** a recommended global permanent switch without moving and cross-biome GPU/visual validation.

## Real camera image A/B (766×511 RGB)

Used MCP `manage_camera.screenshot` targeting the **real gameplay Camera**, with identical frozen camera, sun, APV, grading and all original environment assets. These camera-rendered screenshots intentionally exclude screen-space overlay UI.

Paired against `G01_Spring_Z815_BASELINE.png`; pixel difference is counted when **any RGB channel differs by >=12/255**:

| Temporary variant | Image pixels changed >=12 | Mean absolute RGB difference (/255) |
|---|---:|---:|
| Grass renderer OFF | **41.8036%** | 28.5605 |
| Whole mixed tree renderer OFF (trunks+leaves) | **90.9633%** | 55.1900 |
| Lotus/lily OFF | **1.2115%** | 0.7486 |
| Generated mushrooms OFF | **2.4242%** | 1.0160 |
| **Grass shadow casting OFF, grass visible** | **0.2021%** | 0.0774 |
| **Everything restored** versus original baseline | **0.0000%** | **0.0000** |

**Interpretation:** The grass and tree removal tests cause extreme visual loss; render deletion is not an acceptable optimization. Generated mushroom rendering has a much larger draw/SetPass cost than its percentage of screenshot pixels in this pose, suggesting investigation of shader passes, LODs and draw merging. Grass **shadow-only** simplification is visually unobtrusive in this one frame; the overall visual effect may differ at other camera heights, locations, sun angles and in motion. The exact restored-baseline image identity provides strong evidence that no test renderer remained disabled.

Screenshot folder: `work/authored-course-static-gi-rebake-20261113/G01_AB_Visual/`, including individual variants, `G01_Spring_Z815_AB_Visual_Contact.jpg`, reproducible `analyze_ab.py`, and `G01_AB_Visual_pixel_metrics.json`.

## Actual render-pass/transparent-overdraw diagnostics

The previous live four-camera **native Frame Debugger** captures remain authoritative for render-graph event categories, particularly Spring Z815 with 257 named events, 147 opaque, 35 main shadows, 18 depth/normals and 9 transparent. Those are **event counts, not GPU pass timings or a 1:1 draw-call decomposition**.

New current-view material queue inspection shows **grass (`Toon/TFF_CustomGrass`), mixed trunk/vegetation shaders (`Toon/TFF_CustomToonOutline`, `Toon/TFF_CustomToonVegetation`) all use queue 2000 / RenderType Opaque**, despite possible foliage alpha clipping. Sampled `Toon/TFF_ToonWater` uses queue 3000 / Transparent. In one coarse frustum-bounds census of `AuthoredEnvironment`, the sampled material slots included 190 outline, 167 vegetation, 80 custom grass, 2 water and 1 particle-unlit transparent slot. These are **slot candidates**, not fragment overdraw counts.

Tested the **native Unity Scene View `DrawCameraMode.Overdraw`**, aligned its camera position with the gameplay Camera and saved `G01_Spring_Z815_SCENEVIEW_OVERDRAW.png`. The capture included **AI Navigation/Scene View editor overlays** and therefore is **not accepted as a reliable quantitative game-camera overdraw heatmap, pixel-shader invocations or transparent fragment benchmark**. The original Scene View Shaded mode, pivot, rotation, size and perspective were restored from temporary SessionState immediately afterward; backup key erased.

**GPU timing caveat:** MCP FrameTimingManager/Profiler readings during Editor play/transition were inconsistent, including a zero value and one implausibly small `gpu_frame_time_ms=0.064512`; neither was accepted as meaningful GPU timing. No validated device/standalone GPU timer, hardware VRAM sample or frame-time A/B was obtained. This remains an explicit G01/G08/H06 gate.

## Final safety verification

- Every renderer test restored its saved GameObject instance IDs; all 364 original grass shadow-casting modes were restored. Temporary SessionState backups for renderer IDs, shadow modes and Scene View were confirmed **empty**.
- Play-only `Time.timeScale=1` and `Application.runInBackground=false` restored.
- Native `manage_profiler.profiler_stop` and `manage_editor.stop` succeeded. Original authored scene Edit Mode, `isDirty=false`, 18 scene roots, **zero console errors/warnings**.
- The accepted optimized APV was loaded during Spring Play. Scene file **SHA-256 unchanged: `7da9f6c5fc61674107dc0f013d477635afaa654532a74783d1147d8cb8b23096`**; BakingSet SHA-256 unchanged: **`fed338dbf1ef4a991773aea4c48db3ad4d7bf2dcd23d31696c9b9652bb621ac3`**, matching the completed Static GI rebake report.
- No new APV bake, production RP/Quality/postprocessing/profile change, source material/shader/prefab or original streamed scene edits. No Windows/Android build or Git commit.

## Next G01/G02/G06 work

1. **G01 remains unchecked** for reliable per-pass GPU profiling and actual foliage/transparent overdraw under the real game camera. The native Editor Frame Debugger and controlled PC Editor submission/visual attribution are now completed.
2. **Candidate 1 for further technical study:** Inspect GeneratedMushrooms' shaders/material slots, instancing/LOD grouping and outline pass structure. Target draw/SetPass reductions with identical appearance; do not remove the gameplay mushrooms.
3. **Candidate 2:** G06 controlled **grass-shadow-only** simplification across four biomes and moving Frog, paired with valid GPU times and shadow quality. No global shadow change yet.
4. **Candidate 3:** G02/G03 mixed tree material/submesh analysis to simplify **distant foliage only**, preserve nearby trunk silhouette and shadows, and test real LOD transitions at speed. No unverified prefab/mesh/source edits.
5. Continue PC Editor-first methodology; **player builds require explicit separate approval** under the existing plan.

**Decision:** Accept this session's stable Spring Editor submission/visual A/B evidence; reject unsupported GPU-overdraw claims. Preserve current artistic lighting, GI, postprocessing and content.