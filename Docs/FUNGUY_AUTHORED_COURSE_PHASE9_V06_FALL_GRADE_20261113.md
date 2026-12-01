# FunGuy — Phase 9 V06: Fall local grade complete

**Date:** 2026-11-13
**Project/branch:** D:/Work/FunGuy / Test-Great-Look
**Scene:** Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity
**Status:** **V06 PASS — isolated Fall grading, native transitions and real high-speed landing silhouette verified.** User may request artistic refinements later. V07 cross-biome interaction/integration remains open.

## Assets, hierarchy and look

The course manifest places Fall in authored segments 7–9, **Z1120–1600**. Saved one child of the existing AuthoredCourse_BiomeGrades group:

- **Fall_LocalGrade_Z1120_1600** (one GameObject, Transform, BoxCollider trigger and local Unity Volume, Default layer).
- World center **(0,12,1360)**; box size **(200,220,480)**; bounds X **−100..100**, Y **−98..122**, Z **1120..1600**. This generous height avoids grade pumping during normal jumps.
- Volume **priority 9**, **weight 1**, **55 m blend**: between V04 Spring priority10 and V05 Swamp priority8.
- New standalone, prototype-owned asset: **Assets/_Game/LightingExperiments/AuthoredCourse/Profiles/V06_Fall_LocalGrade.asset**, correctly persisted with **three real sub-assets** on first save, confirmed through native scene reload.

| Component | Overridden values | Intended effect |
|---|---|---|
| ColorAdjustments | postExposure **+0.015**, contrast **+3**, saturation **−2** | Maintain recognizable Fall depth and clear silhouettes |
| WhiteBalance | temperature **+5**, tint **+1** | A modest warmer bias |
| SplitToning | shadows **(0.512,0.472,0.488)**, highlights **(0.552,0.514,0.458)**, balance **+4** | Subtle plum-brown shadows and warm copper highlights |

**No Bloom, Tonemapping, LUT or Vignette override** was introduced; the established effective global Bloom **0.786** remains constant. The phrase 'copper backlight' here describes the *post-processing coloration of highlights*, **not** a newly created directional backlight, light shaft or geometry. A physical directional/rim-light effect would need its own separately tested lighting work.

## Native Unity grading QA

After saving, the original scene was reopened in Edit Mode: serialized Volume, bounds, asset, three components and the V02 camera-follow target resolved correctly. Play Mode samples used actual **VolumeManager.Update** at the Camera volume layer mask and A15 loaded APV.

**360 native samples** = X (−25/0/25) × Y (−5/4/16/40) × 30 Z controls near Spring/Fall and Fall/short-Spring-island boundaries. **All APV loaded**, maximum same-Z color/white-balance/split-tone/Bloom difference across X and Y = **0** at five-decimal recording precision.

| World Z | Effective exposure | Temperature | Saturation | Note |
|---|---:|---:|---:|---|
| 1065 | +0.04 | +3 | +5 | Spring full before Fall blend |
| 1085 | +0.04 | +3 | +5 | Fall split-tone is starting under Spring's higher-priority color |
| 1120 | +0.04 | +3 | +5 | Spring color retains priority; Fall split-tone fully applied |
| 1135 | +0.03814 | +3.14876 | +4.47934 | Cross-fade to Fall |
| 1155 | +0.02988 | +3.80992 | +2.16529 | Cross-fade continues |
| 1175–1600 | **+0.015** | **+5** | **−2** | Fall full |
| 1625 | +0.01190 | +3.96694 | −1.58678 | Fall fades toward global |
| 1655 | 0 | 0 | 0 | Short Spring island currently uses global beauty |
| 1730 | −0.03161 | −2.10744 | −2.10744 | Approaching late Swamp |

**Important existing work for V07:** The short Spring islands **Z1600–1760 and Z2240–2400** do not yet have a matching V04 Spring local Volume. After Fall fades by Z1655, the course uses the selected global beauty until late Swamp begins blending at Z1705. The current transition is technically smooth, but V07 should evaluate whether repeat Spring islands need their own Spring grade to maintain consistent biome art direction.

**1,005 additional native samples** modelled 60 m/s traversal at 1.2 m per 0.02 s, with Y = 0/16/45:

| Boundary | Maximum exposure change per 0.02 s | Max white-balance temperature change | Max split-tone shadow-green change |
|---|---:|---:|---:|
| Spring → Fall | **0.00107** | **0.08537** | **0.00121** |
| Fall → short Spring/global beauty | **0.00064** | **0.21344** | **0.00119** |
| Short Spring/global beauty → Swamp | **0.00193** | **0.21502** | **0.00121** |

All sampled heights produced identical grade parameters, with no abrupt jumps. These are **native VolumeStack values at synthetic speed positions**, **not** an uninterrupted 60 m/s real motor run.

## Actual high-speed Rigidbody test and landmark silhouette

Reused the original Fall landing pad from the earlier C04 camera assessment at **(2.970,0,1450.720)**. In the original authored prototype Play Mode, launched using the real hammock, then staged the existing player motor 22 m before this pad at **(2.970,5.500,1428.720)** with Tier-4 momentum, initial Z velocity 55 and real forward input. No geometry was moved or built, and no test object remained in the scene.

**Results:** **156 real active Game-camera/motor frames**, maximum observed forward speed **46.471 m/s** after the movement cap, FOV maximum **90°**, **1 genuine PlayerBounced event** and **0 RunFailed events**. Player traversed Z1440.195 to Z1611.159, while the Fall exposure changed by at most **0.0001 per recorded frame**. Every one of the **8 pre-pad recorded camera frames** had the upcoming pad center in the viewport, at positive depth; APV was loaded on every frame.

In a second physical staged run frozen near the pad, the *settled* Game Camera was at **(3.444,7.727,1430.120)**, player **(2.962,3.453,1440.118)**, and the next target center at normalized viewport **(0.5019,0.4782)** at FOV **90°**. Its projected collider bounds were **103.71×46.04 pixels at 1280×720**, well above the existing **24×12** repeated-target screen-space criterion. The GameView also retained distinguishable orange side banks, red mushroom silhouettes, a readable center landing target and forward route.

## Matched frozen real Game-camera A/B

With the real player and settled Game Camera frozen, captured three actual GameView ScreenCapture PNGs at local Fall Volume weight **1 → 0 → restored 1**. All **923×511**:

| Comparison | Mean absolute RGB /255 | Pixels changed ≥4 RGB | Pixels changed ≥12 RGB |
|---|---:|---:|---:|
| Fall ON vs OFF | **2.6485** | **65.750%** | **0.409%** |
| Original ON vs restored | **0.1283** | **0.254%** | **0.234%** |

The copper/brown tint is *deliberately subtle*: it affects many pixels slightly, rather than strongly recoloring a small part of the scene. Restoring the local weight almost exactly reproduced the original. Camera registration needed care: the first instant of freeze logged an old camera transform near Z−8.4 while Cinemachine was still catching up, so **that early position is rejected**. After waiting for native GameView renders, the verified settled camera was at **Z1430.120**, showed the actual Fall environment and target, and the accepted three images are compared at that settled frame.

Evidence: work/authored-course-phase9-20261113/V06_fall_grade/

- Raw native spatial data: V06_native_stack_qa.csv
- Synthetic high-speed native data: V06_native_60mps_transitions.csv
- Actual player motion, pad viewport, one bounce, FOV and grade: V06_real_FallPad_Tier4_run.csv and status
- Camera/pad bounds: V06_frozen_target_projection.txt
- Accepted three images: V06_FallPad_GameView_ON.png, V06_FallPad_GameView_OFF.png, V06_FallPad_GameView_RESTORED.png
- Contact sheet: V06_Fall_Grade_On_Off_Restored.jpg
- Reproducible analysis: analyze_v06.py and V06_QA_metrics.json

## Safety, cleanup and handoff

Original scene backup before V06: work/authored-course-phase9-20261113/V06_fall_grade/before_v06_scene.unity, SHA256 **f2ca02674f9a3e9bd320df9cf8bd5bb2678dedd1ab6b3e705fb774c927fd42c8**. Final original scene SHA256 **7b43b7e3db623b7ea3957891a7a224c6bd9d48ab5a46ea89e8e15338e972476d**. Exact 84-line V06_scene_diff.txt added **only four Unity native objects (Fall GameObject/Transform/BoxCollider/Volume)** plus the parent's child entry; **zero removed or changed prior scene fields and no font/UI changes**. V06 profile SHA256 **b26659ca58eedaa194e43e80dbdfe140b5f7ad8bbc683c3b47c805dca4f97d62**, with three persistent VolumeComponent sub-assets.

The previously accepted Spring and Swamp profile SHA256s, shared PC_PP_Profile, PC_RPAsset and QualitySettings all remain unchanged. Original A15 APV cells remained loaded in Play, no bake was invoked. No source prefab, shader, geometry, sun, water material, player script, production gameplay scene or project-wide settings were edited.

Final Unity Editor status verified: **clean original authored scene, Edit Mode, Time.timeScale1**, one global plus four local Volumes (one Spring, two Swamp, one Fall), all weights1 and unchanged priorities, V02 normal Camera trigger still points to CameraFollowTarget, **0** remaining temporary V06 GameObjects, APV not baking and Unity Console **0 errors**. No build or Git commit.

**V06 COMPLETE. Next V07:** consolidate overlapping local Volume priority/weights, test the short repeated Spring islands' grade continuity and refine the long-distance developer-start/real crossing validation. V08 then covers full APV/color grading integration, device memory and build/performance follow-up as separately scoped.
