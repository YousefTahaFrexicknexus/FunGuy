# FunGuy — Phase 9 V03: retained global beauty grade

**Date:** 2026-11-13  
**Project/branch:** `D:/Work/FunGuy` / `Test-Great-Look`  
**Scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`  
**Result: V03 PASS — establish the existing PC look as the intentional global beauty baseline.** The user will comment on later artistic changes. **No shared post-processing profile, RP, QualitySettings, sun, APV or scene grade was edited in V03.**

## Selected baseline

The previous V01 audit found that the active PC render pipeline `Assets/Settings/PC_RPAsset.asset` uses `Assets/Settings/SampleSceneProfile.asset` as the default Volume Profile; this, not the unrelated GlobalSettings TFF_Day_1 reference alone, is the correct underlying baseline. At runtime `PostProcessingPlatformController.Awake` selects `Assets/Toon Fantasy Nature/Post Processing/Used profiles/PC_PP_Profile.asset` for Windows/Editor and applies it to the **one global scene Volume**, with **priority 0 / weight 0.436**.

Fresh 2026-11-13 **native VolumeManager stack** inspection during Play Mode, with the completed A15 58-cell APV loaded and V02 gameplay camera's persisted follow-target Volume Trigger, confirmed:

| Component | Effective value |
|---|---:|
| Bloom intensity | **0.786** |
| Bloom threshold | **0.3847** |
| Bloom scatter | **0.718** |
| Day LUT | `TFF_LUT_Day_1`, contribution **1.0** |
| Vignette intensity | **0.385** |
| Chromatic aberration intensity | **0.100** |
| Tonemapping | **None** |
| ColorAdjustments exposure, saturation, contrast | **0, 0, 0** |
| Color filter | **(1,1,1,1)** |

This is an intentionally colourful **beauty** baseline, not a mathematically neutral raw-image baseline. Weight=0 on the global scene Volume is **not** a pure neutral preview because the RP default retains its own Bloom/day LUT/vignette. Preserve the existing selected beauty grade and create separate local biome-specific grade profiles/Volumes in V04–V06, rather than modifying shared `PC_PP_Profile` or `PC_RPAsset` for this prototype.

## Actual Game-camera composition evidence

The previous V01 matched real first-pad Game-camera image `work/authored-course-phase9-20261112/V01_volume_precedence/V01_SPRING_WEIGHT0436_BASELINE.png` already demonstrated a readable frog, landing pads, forest, water corridor, legible momentum HUD and preserved bright shaft. V01's on/off 0 vs .436 study was measured at the same camera (whole-frame pixels changed≥12 RGB: 26.285%; central first-target ROI: 13.827%; frog ROI: 5.172%). These are **historic matched images** from before the final A15 rebake, not claims of current pixel-identical A/B.

After V02 and A15, captured a **new native ScreenCapture GameView screenshot** using the actual player Rigidbody/motor falling toward the existing Spring pad, with the source PC RP, complete 58-cell APV loaded, and active normal Game Camera:

- Accepted current screenshot: `work/authored-course-phase9-20261113/V03_global_beauty_approach.png` (552,046 B; SHA256 `b1874cb4188e007805dee536f18bf9ea...`).
- Physical game stage recorded: player `(3.800,3.628,812.677)`, normal camera `(4.300,8.871,804.521)`, follow target `(3.800,3.978,812.677)`; body velocity `(0,-12.709,2.957)`.
- Visual inspection: the player and immediate landing pad remain clear; next target pads and banks are readable against dark teal water; sunshaft/canopy brightness does not completely erase the central landing corridor. Existing palette remains vivid without introducing extra global color/exposure offsets.

The initial `SpringMain` dev-start warmup exceeded a conservative 12-second recorder guard and generated **no image**; a follow-up manually staged fall also stalled when the movement input component was disabled. The accepted screenshot was then captured **after restoring the normal input component with neutral inputs**, allowing the real motor to advance. Logs document those attempts separately. Do not treat the timed-out/failed attempts as accepted images, screenshot FPS as a measured GPU time, or these camera samples as an uninterrupted human run.

## Safety and next steps

Native Unity Console returned **0 errors** after testing. Exited Play Mode: original authored prototype scene **clean** in Edit Mode, timeScale **1**, source PC RP active, V02 CameraFollowTarget trigger preserved, one saved global scene Volume (Edit Mode saves the Mobile profile but switches to PC at runtime as expected), **no temporary V02/V03 test objects or local Volume**. PC asset and PC profile files were not changed.

**V03 COMPLETE.** The global image is deliberately selected as the beauty base, not because a stronger grade was automatically applied. User may request cosmetic changes later.

**Next V04:** create a **prototype-owned Spring local Volume/profile** over the global beauty, anchored to player-follow-target progress and biome boundaries. Begin with subtle spring-specific adjustments, not extra global Bloom, and verify gradual blending through jump and maximum-speed traversal. Keep local Volume height generous to avoid jumping-induced pumping and do not touch APV baked source data.
