# FunGuy — Phase 9 V05: both Swamp local grades complete

**Date:** 2026-11-13
**Project / branch:** D:/Work/FunGuy / Test-Great-Look
**Scene:** Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity
**Status:** **V05 PASS** for saved local grading, native boundary sampling and real gameplay-camera readability in both Swamp regions. User will comment on artistic refinements later. V07 combined-boundary/physical-traversal integration is still OPEN.

## Saved Swamp assets and geometry

The course manifest defines the initial Swamp **Z0–480** and late Swamp **Z1760–2240**. Two new prototype-only GameObjects are children of the existing AuthoredCourse_BiomeGrades hierarchy. Each has a BoxCollider trigger, a local Volume on Default layer, **priority 8**, **weight 1**, **55 m blend** and world dimensions X ±100, Y −98..122.

| Object | World center | Box size / Z bounds |
|---|---|---|
| Swamp_LocalGrade_Z0000_0480 | (0,12,240) | (200,220,480), Z0–480 |
| Swamp_LocalGrade_Z1760_2240 | (0,12,2000) | (200,220,480), Z1760–2240 |

They share the **new independent, prototype-owned** asset Assets/_Game/LightingExperiments/AuthoredCourse/Profiles/V05_Swamp_LocalGrade.asset, with four correctly serialized persistent sub-assets:

| Override | Settings |
|---|---|
| ColorAdjustments | exposure **−0.045**, contrast **+2.5**, saturation **−3** |
| WhiteBalance | temperature **−3**, tint **−1** |
| SplitToning | shadows **(0.455,0.515,0.525)** cool teal, highlights **(0.530,0.514,0.483)** warm, balance **−8** |
| Bloom | intensity **0.72**, threshold **0.46**, slightly restraining broad water glints versus effective global **0.786 / 0.3847** |

This is camera grading, not new water highlight geometry or shader-based reflections. Source water materials, light and baked APV are unchanged. The normal Game Camera still samples local Volumes at the V02 player CameraFollowTarget. Existing V04 Spring is unchanged (priority10, weight1, independent profile).

## Native grading continuity

In live Play Mode with the 58-cell A15 APV loaded, native VolumeManager.Update sampled **504 positions**, varying X across −25/0/+25, Y across −5/5/16/40, and 42 Z points covering both Swamps, edges and the Spring boundary. For 13 sampled post-processing parameters, **maximum discrepancy across different X/Y at the same Z was zero**. All observations reported APV loaded.

- Z0–480 and Z1760–2240 interiors: exposure **−0.045**, temperature **−3**, saturation **−3**, Bloom **0.72 / 0.46**.
- Spring transition: Swamp remains fully weighted at Z425; Spring gains influence across Z425–480. By Z480, Spring priority10 controls its shared exposure/temperature fields (**+0.04/+3**), while Swamp's separately overridden Bloom/SplitToning taper toward global values across Z480–535. The effective stack changes continuously.
- Late Swamp fades in over Z1705–1760 and out over Z2240–2295.
- The initial course edge also blends smoothly; outside all local regions the global PC beauty remains unchanged.

An additional **1,212 native VolumeManager samples** simulated traversal at **60 m/s**, using **0.02 s / 1.2 m** position increments and three heights per sample:

| Boundary | Max exposure change per 0.02 s | Max temperature change | Max Bloom intensity change |
|---|---:|---:|---:|
| Opening Swamp → Spring | 0.00363 | 0.2561 | 0.0028 |
| Late Swamp entry | 0.00193 | 0.1285 | 0.0028 |
| Late Swamp exit | 0.00191 | 0.1276 | 0.0028 |
| Opening course edge | 0.00191 | 0.1276 | 0.0028 |

The samples are smooth and height-invariant. **This is not a 60 m/s Rigidbody run**, and the full three-biome overlap QA still belongs to V07.

## Real Game-camera appearance and three-way A/B

**Late Swamp:** The existing Editor-only LateSwampMain dev start placed the running player near Z1955.659, where the real Rigidbody descended from Y6.4 to Y4.106. The Game Camera was at (0.500,9.328,1947.506), the follow target at (0,4.456,1955.659). Actual APV data was loaded. A nearby right landing pad, distant pads, water banks and warm shores remained visible against dark teal water and mist.

**Opening Swamp:** After real hammock reset/launch, the existing Rigidbody fell near Z235.774. The player was (0.253,4.166,235.774), Game Camera (0.725,9.418,227.585), follow target (0.253,4.516,235.774); APV loaded. Large lily pads, pink blossoms, central route and water edges remained readable.

Each time, a true GameView ScreenCapture at the same frozen physical camera was taken with the relevant local Volume **ON → OFF → RESTORED ON**. All PNGs are **923×511**. Volume weights were restored to **1**.

| Same-camera pixel comparison | Opening Swamp | Late Swamp |
|---|---:|---:|
| ON vs OFF mean absolute RGB (/255) | 6.1867 | 4.8872 |
| ON vs OFF pixels changing ≥12 RGB | **34.060%** | **16.781%** |
| ON vs RESTORED pixels changing ≥12 RGB | **0.571%** | **0.154%** |
| ON central-region grayscale average (/255) | 112.746 | 68.375 |

Results establish a visually meaningful and reproducible local grade at these camera positions, not user art approval, GPU cost or physically measured water glints. Captures: V05_EarlySwamp_GameView_ON/OFF/RESTORED.png and V05_LateSwamp_GameView_ON/OFF/RESTORED.png, plus two V05_*_Swamp_Grade_AB.jpg contact sheets.

## Distant movement recorder limitation

An optional request to AuthoredCourseDevStarts.RequestStart(BeforeLateSwamp) at Z1745 **did not reach a ready state**. The first 19-second recorder and a subsequent 90-second post-warmup recorder collected **zero usable ready-state frames**: the dev-start controller continued reporting Preparing BeforeLateSwamp, with GridReadyEndZ around 1292.5. Unity Console reported **zero warnings/errors**. This is **not a passed physical boundary crossing**. The two physically staged in-biome Game-camera captures, native sampling and saved grading profile remain valid. **V07 should investigate this streamed-grid/dev-start preparation if an uninterrupted distant cross-biome traversal is required**.

## Safety, reproducibility and completion

Pre-V05 scene SHA256: **52aa30ac4cc40f7118700ab3fa87f48b337d61291122ea210c7a31d7e837e513**; backup at work/authored-course-phase9-20261113/V05_swamp_grade/before_v05_scene.unity. Final scene SHA256: **f2ca02674f9a3e9bd320df9cf8bd5bb2678dedd1ab6b3e705fb774c927fd42c8**. The exact diff at V05_scene_diff.txt adds only **two GameObjects, two Transforms, two BoxColliders and two Volume components** plus the parent-child references; no existing scene fields changed, including unrelated UI font sizes.

The new profile has 4 real sub-assets and SHA256 **891e9379c3f010469318279a459089473af0656d353d00cd666d7ad495135b70**. Existing V04 profile **0dabaa1c...**, PC RP **62acd88b...**, QualitySettings **cd82d283...**, and shared PC_PP_Profile **47ca6879...** remained unchanged. Native full evidence: native_volume_stack_qa.csv, V05_60mps_native_transition.csv, visual PNGs/contact sheets, the dev-start timeout records, analyze_v05.py and V05_QA_metrics.json.

**Final Unity state:** clean authored scene in Edit Mode; timeScale1; original PC RP; normal Camera still uses the V02 follow target; **1 global + 3 local Volumes**, both Swamp weights1 and Spring weight1; no temporary V05 objects; APV not baking; **0** Console errors. No Windows/Android build, Git commit, shared profile or source material modifications.

**V05 complete. Next V06:** add a prototype-owned Fall-specific local grade at **Z1120–1600** with warmer amber highlights and subdued fall foliage. **V07** will consolidate actual Spring/Fall/Swamp transitions, priorities, and the optional stalled distant developer-start investigation. V08 is final APV/grade integration and memory review.
