# FunGuy — Phase 6: D04 moving-camera sunlight and D05 canopy-gap investigation

**Date:** 2026-11-12  
**Unity project:** `D:/Work/FunGuy`  
**Status:** D04 **PARTIAL** (three real physics camera states, lighting trial demonstrated; no actual volumetric shaft route yet), D05 **PARTIAL** (canopy inventory and one rejected render-only gap experiment). **No release/prefab source or quality setting changed; no Windows player build.**

## D04 — actual gameplay camera, normal PC post-processing

The previous six-angle comparison at a single paused Spring camera (`D04_sun_angles_montage.png`) identified **X40°, Y0°** as a promising diagonal sun direction. This pass re-evaluated that angle against the **original X90°, Y0°** source sun during actual motor physics states with **normal, unneutralized PC_PP_Profile**, including existing bloom.

- Original sun: live `RenderSettings.sun` from `Assets/_Game/Prefab/Environment/Other.prefab`; warm amber RGB(1,.799,.429), intensity 2, soft shadows strength .35, original X90 Y0.
- Candidate sun: **temporary runtime instance** of isolated `Spring_TrialLightingRig_DISABLED.prefab`, X40 Y0; the original was disabled only in Play Mode while rendering the comparison image. Both sun configs used identical effective original PC post-processing.
- Actual authored pad: Spring segment 5 lily pad at world approximately **X3.80, Z815.47**. Prototype original fixed colliders and the real runner motor used; no teleport during approach→first bounce→apex.
- The **landing-contact shot is a separately replayed physical approach** at the same source pad, which raised another real PlayerBounced and OnMushroomLanding event. It is *not* claimed as one uninterrupted multi-pad run, nor an authored-final course test.
- Game View screenshots are **765×499**, not 1920×1080 Windows-player captures; HUD FPS labels during frozen captures are not performance data.

| Physical-camera state | Captured evidence | Position/event truth | Central crop luma, original → X40* |
|---|---|---|---|
| Descending approach | `D04_live_approach_PC_original.png` and `D04_live_approach_PC_X40Y0.png` | Real motor X3.800, Y3.747, Z812.649; velocity Y−12.316; camera (4.300,8.991,804.485), paused immediately before contact | **85.13 → 97.89** |
| First bounce apex | `D04_live_apex_PC_original.png` and `D04_live_apex_PC_X40Y0.png` | **One actual PlayerBounced event**, then vertical velocity crossed positive→negative; real motor at X3.8, Y1.650, Z816.684; camera (4.281,5.820,807.831) | **77.58 → 90.44** |
| Genuine pad-contact replay | `D04_live_landing_PC_original.png` and `D04_live_landing_PC_X40Y0.png` | Separate real motor approach repeat; **one PlayerBounced and one OnMushroomLanding** event, no failure; contact at X3.8, Y1.082, Z814.247; camera (4.282,5.490,805.928) | **85.32 → 100.39** |

*Same fixed central-lane screenshot ROI within each state; luma is an image measurement, not an artistic quality or GI metric. Side-by-side inspection shows brighter lily-pad faces and right-bank light/shadow separation while the next pads remain visible. This is sufficient to **retain X40 Y0 as an experimental candidate**, not to install it as final lighting.*

Evidence:
- **Six-image montage:** `work/authored-course-phase6-20261112/captures/D04_live_approach_apex_landing_PC_montage.png`
- Pixel comparison and exact file hashes: `work/authored-course-phase6-20261112/D04_live_three_stage_PC_analysis.json`
- Physics milestones: `D04_live_approach_status.txt`, `D04_live_apex_status.txt`, `D04_live_landing_status.txt` and real bounce trace in the same work directory

## Reproducible, disabled candidate

Created **only under prototype-owned experiment assets**:

`Assets/_Game/LightingExperiments/AuthoredCourse/Spring_TrialLightingRig_X40Y0_CANDIDATE_DISABLED.prefab`

This is a **new, separate GUID** copy of the independent D01 trial rig with its sun saved at **X40 Y0**. The root, Light, and post-processing Volume are all **disabled**; its Volume still points to the independent `PC_PP_SpringTrial` and has weight 0. It is **not instantiated** in the playable course. It is for repeated lighting/canopy experiments and **is not an approved final sun setting**.

## D05 — source canopy inventory and negative experiment

Read-only inventory in `work/authored-course-phase6-20261112/D05_spring_canopy_renderer_candidates.csv` found:

- **253** Spring segment 4–6 renderer candidates intersecting Z760–940, X±18 sight corridor with any bound above Y3.8.
- **132** of those have a non-Off shadow-casting mode and **245** have bounds centers above Y4.
- Some large bounds contain multiple source LODs. Do not interpret those counts as actual active draw calls, visible leaves, or physical shaft-blocking coverage.

Tested disabling **only the two mesh LOD renderers** from original scene-linked `TFF_Aspen_Tree_03D (1)` in Spring segment 5 (crown bounds center approx X21.40, Y73.43, Z809.16), with the Sun at the experimental X40/Y0 and **normal PC post-processing**, at a fixed Spring camera around Z809.3. No colliders were touched (tree has zero collider components under that group), no scene or source prefab was saved.

Evidence: `work/authored-course-phase6-20261112/captures/D05_X40_canopy_before.png`, `D05_X40_canopy_single_tree_gap.png`, `D05_single_tree_gap_AB.png` and `D05_gap_trial_analysis.json`.

**Result: rejected as an ineffective gap.** The trial changed only **0.16%** of screenshot pixels by more than 12 levels in any RGB channel; central image luma **107.433 → 107.446**. Disabling this *high* canopy tree contributes essentially no meaningful landing-view change from the tested camera. The original renderer.enabled states were restored **2/2** before exiting Play Mode; no gap was saved.

**D05 next work:** Select canopy elements/shadow casters that actually intersect the **moving gameplay camera sightline and landing pad illumination** (using viewport/depth projection, not just huge world-space bounds). Then test a *real, locally constrained* Spring gap with the same X40 candidate and capture approach/apex/landing before choosing any source-safe prototype instance overrides. Avoid hiding whole nearby trees merely to make brighter screenshots; preserve recognizable silhouette, collider continuity and the user's accepted course gameplay.

## Verification and remaining blockers

- Completed D04 3-state snapshots and D05 negative test with the normal source `PC_PP_Profile` and original source sunlight restored on exit. `Time.timeScale=1`, `Application.runInBackground=false`, no temporary rig/Volume active; scene clean in Edit Mode with 15 authored environment roots.
- Hash-verified **8 protected original production scene/prefab/profile/material files unchanged** from the pre-D01 checkpoint. The ninth checkpoint item is the **plan document**, which changes intentionally as tasks are recorded. Only pre-existing intentionally guarded `BlockSpawner.cs` appears in tracked Git diff.
- **D04 is not fully checked off** because the actual diagonal warm **volumetric shaft route** cannot be verified without the planned canopy shaping and shaft implementation (Phase 7). Direct-light/shadow/pad readability from three states is verified, but no final lighting design approved.
- **D05 is not checked off** because its first gap candidate was visually ineffective; no saved canopy arrangement or moving-camera dark/light rhythm exists yet.
- Phase 5 L01 cold/player RAM+GPU remains blocked without a separately approved build, and L06 still lacks verified traditional probe coverage. Do not mistake editor images for Windows-player performance.

**Next executable work:** D05 shadow-caster projection and better canopy opening candidate to unlock D04 light-path finish and later Phase7 shafts. No Windows player build, quality adjustment, new light bake or commit requested/performed.
