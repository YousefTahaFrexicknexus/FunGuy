# FunGuy — Phase 7 S07–S09: low-sample moving QA, LOD/bloom inspection, water boundary

**Date:** 2026-11-12 · **Branch:** `Test-Great-Look` · **Scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`

**Decision:** S07 **PARTIAL** (visual evidence obtained, paired trustworthy GPU milliseconds blocked without an approved Windows player test); S08 **PARTIAL** (sampled foreground/bloom and a forced Aspen LOD stress test, but no natural LOD handoff identified); S09 **PASS** (actual water shader/geometry limitations documented and bounded Spring fallback accepted). **No persistent scene, material, shader or pipeline change.**

## S07 — Medium/16 versus Low/8

Both trials were performed in Play Mode using the existing `SpringMain` developer start, a real nonkinematic Rigidbody descent and actual `PlayerBounced` event. The player was forced to the same landing approach and then continued under real physics, with a per-renderer `MaterialPropertyBlock` selecting `_Steps=8` or `_Steps=16`; the serialized prototype material always remained `_Steps=16`. Each trial captured three images using `ScreenCapture.CaptureScreenshot` while physics and camera were moving, rather than static authoring poses.

- **8-sample physical run:** 1 bounce, 0 failures, frozen at apex player `(3.800,1.644,816.937)`, camera `(4.297,5.862,808.194)`; trace `S07_8_moving_trace.csv`.
- **16-sample physical run:** 1 bounce, 0 failures, frozen at apex player `(3.800,1.639,817.030)`, camera `(4.299,5.865,808.278)`; trace `S07_16_moving_trace.csv`.
- These are two separately replayed runs with close but not exact poses/timing. The moving frame montages are qualitative only; **do not compute same-pixel 8/16 differences from different moving frames**.

Next, the same paused physical camera on the 16-sample run was captured at 8 versus 16 via temporary renderer overrides, including a 16/16 repeat. A scripted Game-camera rail, with frozen physics and Cinemachine temporarily disabled, captured matched 8/16 views at Z814/821/825/827. These matched screenshots are **not** moving-player gameplay.

| Matched camera | 8/16 pixels differing ≥12 RGB channels | Whole-frame mean absolute RGB difference |
|---|---:|---:|
| First-pad physical approach | **0.753%** | 0.212 |
| Real physical bounce apex, same paused camera | **1.346%** | 0.422 |
| Scripted rail Z814 | **6.678%** | 1.304 |
| Scripted rail Z821 (largest occupancy) | **9.724%** | 1.915 |
| Scripted rail Z825 | **1.252%** | 0.871 |
| Scripted rail Z827 | **0.415%** | 0.737 |

16/16 repeat differences were 0.016% full frame at approach and 0.169% at apex, both 0% in the central scene ROI, so sample-count changes exceed ordinary frozen-frame noise. Eight samples did **not** show obviously unacceptable large-scale banding in the six moving screenshots; differences are clearest inside the volume. **Keep 16 samples** for visual quality until the missing paired **valid PC-player GPU frame timings** decide whether 8 is worthwhile. Editor FPS and ordinary Play Mode frame-rate display are not a substitute for measured GPU milliseconds. S07 stays unchecked because no new Windows player build is authorized.

Evidence folder: `work/authored-course-phase7-20261112/S07_samples_20261112/` — `S07_8v16_moving_montage.jpg`, `S07_8v16_rail_montage.jpg`, `S07_sample_metrics.json`, source PNGs, `S07_8_moving_trace.csv`, `S07_16_moving_trace.csv`, apex status files, `preservation.json`.

## S08 — bloom, foreground, local Aspen LODs

Actual runtime observations: **23** enabled Spring-nearby LOD groups; `RenderSettings.fog=false` (there is no built-in runtime fog to test); runtime `PC_PP_Profile` has Bloom active, intensity **1.35**. A runtime-only clone of the Volume profile was safely tested at intensity 0 and restored to 1.35; the source profile was not touched. Same-camera ON/OFF Bloom changed **44.532%** of frame pixels (≥12 RGB); central sun-lane brightness changed from mean RGB 82.28 without Bloom to 93.34 with Bloom. It contributes to the warm Sun reveal, but the sampled lane, pad, and UI remained readable. Source profile unchanged.

One Spring Aspen `TFF_Aspen_Tree_03C (1)` at world `(14.14,1.30,830.87)`, 2 LOD levels, was forced only in Play Mode from Auto to LOD0 and LOD1. At scripted camera Z821, forced LOD1 versus LOD0 changed **31.868%** of the frame with the raymarched shaft ON, **23.309%** with the shaft OFF: both canopy geometry and the volumetric shadow response can differ if a lower-detail representation is used. This is a deliberate stress case, **not** evidence that normal gameplay makes the transition there. Original Auto LOD was restored.

A five-second automatic-LOD moving camera sweep Z782→831 recorded **331 trace rows** and **seven rendered screenshots**, without visible foreground-trunk light-through in the inspected samples. `Renderer.isVisible` showed both LOD renderers visible in Editor (potential Scene View contamination), so it cannot identify the actual Game camera LOD state. To determine whether the sample range crossed a natural LOD threshold, matched `AUTO`, forced `LOD0`, and forced `LOD1` captures were compared at Z782/795/806/821. In the right-tree ROI, `AUTO` exactly matched forced `LOD0` at all four positions, while differing from forced LOD1 by 2.415%/5.416%/16.224%/35.978% pixels ≥12 channels. **No natural change of this particular Aspen from LOD0 to LOD1 was demonstrated** in the tested range; therefore no no-shimmer-at-handoff acceptance may be claimed yet.

Foreground opaque clipping had separately passed S04. Keep S08 **open** for an actual automatic LOD transition captured during motion (other candidate tree or adjusted camera path), then verify against sunshaft shimmer/hard light leaks. No tree source or screen settings were modified.

Evidence: `work/authored-course-phase7-20261112/S08_lod_bloom/` — `S08_lod_contact_sheet.jpg`, `S08_lod_metrics.json`, `S08_bloom_metrics.json`, `S08_moving_7frames.jpg`, `S08_moving_camera_trace.csv`, `S08_auto_lod_classifier_metrics.json`, source screenshots.

## S09 — transparent water boundary and safe fallback

The actual prototype Spring water renderer is `WaterBlock`, using prototype-owned material `TFF_Water_SpringTrial` and source shader `Toon/TFF_ToonWater`. Source shader pass is `Queue=Transparent` (actual material queue **3000**), `Blend SrcAlpha OneMinusSrcAlpha`, **`ZWrite Off`**, `ZTest LEqual`, and samples background scene depth itself. The raymarched volume is queue **2990**, `ZWrite Off`, `ZTest Always` and uses `SampleSceneDepth` to stop rays at **opaque** surfaces; it cannot use the water layer as a guaranteed depth occluder. **No claim of correct transparent-depth occlusion.**

World geometry explains why the first Spring trial does not visibly pierce the water: the renderer's water bounds top is **Y≈−0.80**, while the shaft's rotated world AABB lower edge is **Y≈−0.82**. They overlap vertically by roughly **0.02 m** at most before envelope fade, although these are coarse bounds, not per-triangle water samples.

At the same paused camera Z821, captured four combinations: Water ON/OFF × shaft ON/OFF (water component disabled **only in Play Mode**, then immediately restored). With water rendered, the shaft ON/OFF changed **8.828%** of pixels in a central-water ROI by ≥12 RGB; with water renderer hidden, **31.567%** changed in that same ROI. This demonstrates an acceptable composite appearance in this tested angle, **not** proof that water contributed depth. No bright, distinct ray-box cut across the water surface was visible in the images. All water and raymarch states were restored.

**Chosen water fallback policy:** Retain the current Spring low boundary and edge fade, which almost completely avoid extending the actual ray volume below the water plane. For **future** water-overlapping biomes do not simply enlarge the volume downward; first place a prototype-owned volume whose lower edge remains above the local water surface (with a small safe margin), or add a dedicated water-aware masking/depth implementation after a separate controlled test. Do not modify the source ToonWater shader or claim transparency correctness based on opaque depth alone. S09 completion check passes because the limitation, visual test and fallback are recorded.

Evidence: `work/authored-course-phase7-20261112/S09_water_boundary/` — `S09_water_AB_sheet.jpg`, four source PNGs, `S09_water_metrics.json`.

## Preservation and next actions

All A/B changes were Play Mode only: shaft material property block cleared; original 16-sample material unchanged; temporary LOD overrides returned to Auto; WaterBlock renderer enabled; original bloom intensity1.35 restored on the runtime-only Volume profile; Cinemachine brain reenabled; original sun Euler `(77.647438,90,90)`. Scene reported `isDirty=false` and Editor exited Play Mode. Pre-session scene, shaft material and shader backups/hashes live in `S07_samples_20261112/preservation.json`.

**Remaining:** S07 still needs valid paired PC-player GPU timings, S08 still needs a natural automatic LOD handoff, S10 overlap/on-off GPU cost and S11/S12 deployment decisions await performance verification. **No build, restart or commit performed.**