# FunGuy — Phase 9 V08: APV and biome grading integration

**Date:** 2026-11-13
**Project:** D:/Work/FunGuy, branch Test-Great-Look
**Scene:** Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity
**Verdict:** **V08 TECHNICAL PASS** for the sampled probe/grade/real Frog movement criteria. Green-bounce art approval and one overly bright pale mushroom top remain OPEN. No source settings or scene assets were edited.

## Existing A15 APV and dynamic Frog setup

- Actual PC RP has APV enabled; runtime DataHasBeenLoaded()=true and isInitialized=true. The A15 Baking Set contains **58 cell descriptions**, with configured **2 m** probe spacing and full playable Z0–2400 coverage.
- Five actual APV data binaries total **63,539,152 bytes (60.596 MiB)**. Unity GetVideoMemoryCost() reported **103,445,208 bytes (~98.65 MiB)**: only a GPU resource cost **estimate**, not measured discrete GPU VRAM or Android memory.
- Visible Frog SkinnedMeshRenderers Cube and Plane were both active, nonstatic, LightProbeUsage.BlendProbes and bound to existing **FunGuy/APVTrial/ToonOutlineAPVBlend18Trial**, with compiled PROBE_VOLUMES_L1/L2 keyword support. This prototype shader conservatively blends **18% APV / 82% fallback SH** in its APV indirect-light branch. Earlier A07 Spring moving Lotus receiver acceptance is unchanged.
- Original PC render pipeline, baked APV assets, source materials, animation and user sun were never changed during V08.

## Controlled true-camera APV ON / OFF / RESTORED

At two boundaries, staged the **real dynamic Frog and Cinemachine Game Camera**, attached a temporary **neutral URP Lit, BlendProbes, noncolliding, shadowless control sphere** beside the player, froze the physical camera, then used native **RenderPipeline.SubmitRenderRequest** with repeated warmups. For APV OFF, switched only to an **unsaved in-memory PC RP clone** with m_LightProbeSystem=0; then restored the original PC RP and checked APV data reloaded. Same actual camera position and scene for all three images at each boundary. All temporary objects and pipeline clones were destroyed.

| Controlled screenshot metric (923×511) | Spring→Fall Z1123.153 | Swamp→Spring Z2243.197 |
|---|---:|---:|
| Actual Game Camera | (0.621, 8.573, 1114.955) | (0.340, 9.538, 2235.127) |
| APV ON vs OFF whole-image mean absolute RGB (/255) | **0.4134** | **2.2510** |
| ON vs OFF pixels changing ≥12 in any RGB channel | **0.6091%** | **6.1575%** |
| Neutral Lit sphere ROI mean RGB change | **34.325** | **47.396** |
| Frog-green pixel mask approximate mean RGB change | **4.2979** | **10.0766** |
| Original ON vs RESTORED mean RGB difference | **0.0026** | **0.0000** |

The Frog mask is defined by a reproducible visible-green-pixel threshold within a fixed Frog ROI; it is not exact mesh segmentation. The standard Lit sphere shows a much stronger probe contribution than the intentionally conservative Toon Frog, while both respond to real APV. Restoring the original PC RP reproduced the original GameView almost exactly. Original status logs record real player/camera coordinates and confirm ON data-loaded, OFF data-unloaded, RESTORED data-loaded and no dirty scene.

Images: work/authored-course-phase9-20261113/V08_apv_grade/V08_FallEntry_APV_ON.png / OFF.png / RESTORED.png and V08_SwampSpring_APV_ON.png / OFF.png / RESTORED.png. Generated contact sheets: V08_FallEntry_APV_Triptych.jpg, V08_SwampSpring_APV_Triptych.jpg.

**Art caveat:** A pale mushroom top near Z2243 becomes almost white under APV ON, versus a less bright yellow with APV OFF. Frog and path remain readable, but the highlight deserves **selective renderer-level inspection in art polish**. Do not mask it by rebaking the whole course or globally lowering the Spring/Swamp grade before identifying the affected renderer. A05/D09 artist-desired stronger green bounced light is also **not accepted solely because these technical checks passed**.

## Three V08 actual physical boundary crossings

Reused the ordinary hammock/RunFlow start, dynamic Frog motor, Tier4 debug momentum, forward input, actual Game Camera and local VolumeManager sample trigger. No optional BeforeLateSwamp dev-start required. Each run started around 22 m before its section boundary at Y28 and advanced past the boundary. An actual GameView screenshot was captured for each crossing.

| Section boundary | Real recorded frames | Player Z range | Max observed forward speed | Run failures |
|---|---:|---|---:|---:|
| Swamp→Spring at Z480 | **50** | 458.0–500.1698 | **55.0 m/s** | 0 |
| Spring→Fall at Z1120 | **58** | 1099.064–1140.384 | **44.736 m/s** | 0 |
| Fall→short Spring at Z1600 | **72** | 1578.303–1620.434 | **49.297 m/s** | 0 |
| **V08 subtotal** | **180** | Three independent tests | FOV reached 90° | **0** |

APV was **loaded on all 180 live motor records**. Native effective VolumeStack exposure, saturation, temperature, Bloom and tone were recorded at the existing player CameraFollowTarget. In the first Z480 stage the largest recorded exposure delta (0.0104) spanned a startup **11.28 m Z gap** between two delayed measurement frames, not a single normal frame of smooth travel. After the first 0.1 s the largest exposure difference was **0.0003 per recorded frame**, and temperature 0.0171. The other crossings stayed within **0.0002** (Z1120) and **0.0006** (Z1600) recorded exposure delta; no abrupt grade inversion or camera direction flip was seen.

Saved native CSV and status: V08_three_boundaries_real_motor.csv and V08_three_boundaries_real_motor_status.txt. Screenshots: V08_SwampToSpring_Z480_GameView.png, V08_SpringToFall_Z1120_GameView.png, V08_FallToShortSpring_Z1600_GameView.png, plus V08_Three_Real_Motor_Transitions.jpg.

The **remaining two biome borders were already physically crossed during V07**: Z1760 in 74 real frames (one later normal fall failure after the boundary) and Z2240 in 238 real frames (zero failures). Combined V07+V08 provides real moving-Frog observations at all five internal biome transitions; they were **separately staged segments**, not one uninterrupted run across the entire course.

## Independent APV irradiance seam data

Re-analyzed the existing A15 native shader EvaluateAdaptiveProbeVolume readback at work/authored-course-phase8-20261113/A15_seam_QA/probe_seam_samples.csv. At **15 authored-section boundaries**, with samples at Z±3 m, all **30/30 samples had APV loaded and nonzero RGB**; maximum paired difference **18/255 in any channel**. These are previously recorded APV-only shader irradiance samples at fixed X0/Y3, not new V08 screenshots or objective proof of subjective bounced-light colour.

The A15 irradiance continuity, V07 complete-course 6,342 native VolumeManager samples (all APV loaded and grade height-invariant), V08 matched APV ON/OFF real Frog/neutral-positive controls, and five V07/V08 live boundary crosses together satisfy V08's **sampled technical lighting/grade continuity gate**. They do **not** imply all mobile lighting aesthetics or GPU budgets have been approved.

## Safe final state and what remains

The original authored prototype scene SHA256 **3a2dbf8e615279b9b03e1379757be78bf73210f391f54234faf691e78bc890f2**, PC RP **62acd88b...**, QualitySettings **cd82d283...**, A15 BakingSet **f2a38609...** and the V04/V05/V06 grade profiles **0dabaa1c... / 891e9379... / b26659ca...** were independently checked **unchanged** before and after these tests. All 5 APV data binary files retain their prior total **63,539,152 bytes**.

Native final Unity check: **clean authored scene in Edit Mode**, Time.timeScale=1, source PC RP selected for both Quality and Graphics, original Frog CameraFollowTarget grading trigger, **1 global + 6 local Volumes**, **zero** temporary APV-QA objects, APV bake not running, and **0 Console errors/warnings**. No rebake, production shader/material/prefab change, build, Editor restart or Git commit.

Raw evidence, reproducible Python analysis and JSON metrics:
work/authored-course-phase9-20261113/V08_apv_grade/analyze_v08.py
work/authored-course-phase9-20261113/V08_apv_grade/V08_QA_metrics.json

**V08 TECHNICAL COMPLETE.** Outstanding separate concerns: D09 green indirect bounce/overall art opinion, bright mushroom top near Z2243, intermittent Editor-only BeforeLateSwamp dev-start coroutine (V07), and genuine PC/mobile GPU/VRAM measurements. **Next scheduled plan work: Phase 10 G01** (representative triangles/materials/draw calls/shadow casters/transparent-overdraw inventory, with real Profiler/Frame Debugger traces before any player build).
