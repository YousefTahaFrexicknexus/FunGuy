# FunGuy — Phase 9 V01: effective PC Volume and grading precedence

**Date:** 2026-11-12  
**Project:** `D:/Work/FunGuy` / `Test-Great-Look`  
**Scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`  
**Result:** **V01 complete** — audited real post-processing default and scene overrides, Windows/Editor profile selection, camera masks, runtime Volume stack and matched first-pad visual contribution. No grading/scene/RP settings modified, no player build, rebake, Unity restart or Git commit.

## Verified effective source precedence (most important finding)

1. **Pipeline-wide global settings**: `Assets/Settings/UniversalRenderPipelineGlobalSettings.asset` serializes a default Volume profile reference to `Assets/Toon Fantasy Nature/Post Processing/TFF_Day_1.asset`. **This is NOT the final effective baseline for the active PC render pipeline**, so its values must not be used to calculate the prototype's actual PC grade.
2. **Active PC URP asset baseline**: `Assets/Settings/PC_RPAsset.asset` has `m_VolumeProfile` pointing directly to **`Assets/Settings/SampleSceneProfile.asset`**. Verified by Unity's `SerializedObject.FindProperty("m_VolumeProfile")` identity equality to that exact asset and by its Bloom values: **intensity 0.35, threshold 0.025, scatter 0.5**. This PC asset baseline takes precedence over the general default when rendering with the current PC RP.
3. **Authored scene Volume**: the one active `Post-Processing Volume` GameObject is global, enabled, in Default layer (layer index 0), with **priority 0, weight 0.436, blendDistance 0, no collider**, and a saved-scene `sharedProfile` of `Mobile_PP_Profile`. In Play Mode the attached **`PostProcessingPlatformController.Awake()`** chooses **`PC_PP_Profile`** because the platform is Windows/Editor, replacing that Volume's sharedProfile for runtime (without writing into either profile asset). The script picks mobile on mobile, PC on console/Windows/OSX/Linux/Editor, and serialized default only as fallback.
4. **No local volumes** in this prototype at the time of V01 (native `FindObjectsByType<Volume>` count **1**), hence **no physical collider blends, local priorities or biome-specific Spring/Swamp/Fall grading trigger** are currently in effect. There is also no script in the source inventory updating Volume weights or creating biome Volumes. V02–V08 must establish transition triggers deliberately rather than assuming an existing local setup.

## Gameplay camera filtering and timing

Scene has three cameras:
- **`Camera`**: normal active gameplay camera after the running state starts. `UniversalAdditionalCameraData.renderPostProcessing=true`, `volumeLayerMask=1` (Default layer), `volumeTrigger=null` (effective camera transform), `renderType=Base`. It can see the global Volume.
- **`SlingShotCamera`**: enabled during the startup sequence, and disabled by the time the actual gameplay-camera-first-pad approach is staged. Also has `renderPostProcessing=true`, `volumeLayerMask=1`, `volumeTrigger=null`, `Base`.
- **`CharSelectCamera`**: inactive scene object, `renderPostProcessing=false`, `volumeLayerMask=1`. It is not the camera rendering this first-pad screenshot.

Editor scene initially saved with the mobile shared profile. Real Play Mode verified `PC_PP_Profile` was the selected `sharedProfile` during both introduction (SlingShotCamera enabled / Camera disabled) and the **physically staged real Frog first-pad approach** (Camera enabled / SlingShotCamera disabled), with unchanged Volume priority/weight.

## Raw source profile values versus actual VolumeManager stack

| Setting | PC RP baseline `SampleSceneProfile` | Runtime scene `PC_PP_Profile` raw | Effective stack at weight 0.436 |
|---|---:|---:|---:|
| Bloom intensity | 0.35 | 1.35 | **0.786** |
| Bloom threshold | 0.025 | 0.85 | **0.3847** |
| Bloom scatter | 0.5 | 1.0 | **0.718** |
| Colour lookup texture | `TFF_LUT_Day_1` | `TFF_LUT_Day_1` | `TFF_LUT_Day_1` |
| Colour lookup contribution | 1 | 1 | 1 |
| Vignette intensity | 0.385 | 0.385 | 0.385 |
| Chromatic aberration intensity | 0.1 | 0.1 | 0.1 |
| Tonemapping | None | None | None |
| Post exposure / saturation | 0 / 0 | 0 / 0 | 0 / 0 |
| Motion blur / film grain intensity | 0 / 0 | 0 / 0 | 0 / 0 |
| APV probe normal bias | 0.05 | 0.05 | 0.05 |

The Bloom values match exactly the standard linear interpolation of those two profile sources at weight **0.436**: `0.35+0.436*(1.35-0.35)=0.786`, `0.025+0.436*(0.85-0.025)=0.3847`, `0.5+0.436*(1-0.5)=0.718`. This was **verified by actual native VolumeManager.stack** samples, not inferred solely from serialized assets.

The PC profile contains **19** configured Volume components, but many nonzero `overrideState` flags correspond to neutral effects, not real visible post-processing. In particular `MotionBlur=0`, `FilmGrain=0`, `Tonemapping=None`, `Exposure=0`, `Saturation=0`. Active recognizable visual contributions are the day LUT, Bloom, vignette and chromatic aberration. `SampleSceneProfile` is not a neutral rendering baseline.

## Matched real first-pad camera evidence

Staged actual `MushroomRunnerPlayer` Rigidbody using existing real motor/pad code, froze before the first impact at approximately player **(3.800,3.768,812.644)** and Game camera **(4.300,9.031,804.475)**, with `PC_PP_Profile` active. Only while paused in Play Mode, temporarily changed **the single Volume's `weight` from 0.436 to 0**, captured a settled Game screenshot, and then restored **exactly 0.436**, captured again. Source PC RP and profile assets were not changed.

| Screen ROI (same Game camera) | Weight 0 versus 0.436 pixels changed ≥12 RGB | Baseline versus restored ≥12 |
|---|---:|---:|
| Whole frame | **26.285%** | 0.153% (small screenshot/HUD/edge temporal variation) |
| Sky | 20.904% | 0.476% |
| Middle course / first target | 13.827% | **0%** |
| Frog region | 5.172% | **0%** |

The whole-frame mean absolute colour difference was **5.548/255 RGB**. These are screenshot pixel-difference percentages, not percentages of brightness or GPU cost. The exact baseline was visually reproduced in the central playable region after weight restoration. `Weight=0` does **not** disable all post-processing or remove the underlying RP baseline: the VolumeManager stack at zero weight still had Bloom intensity **0.35**, threshold **0.025**, scatter **0.5**, plus the RP day LUT and vignette.

Accepted screenshots: `V01_SPRING_WEIGHT0436_BASELINE.png`, `V01_SPRING_WEIGHT0000_DEFAULT.png`, `V01_SPRING_WEIGHT0436_RESTORED.png`; overview `V01_weight_3way_montage.jpg`, metrics `V01_global_weight_AB_metrics.json`.

## Consequences for V02–V08

- **V01 is complete**: source hierarchy, effective values, runtime profile switch, camera masks, absence of local triggers and visual effect are verified.
- **V02** should use the *actual active Game-camera transform* as the initial sample reference and separately test a dedicated follow target during a real bounce near a temporary local grade boundary, without saving another tool-only toggle. Only choose the better reference after genuine stable stepping/jumping evidence.
- **V03** must decide whether to retain the inherited strong `SampleSceneProfile` day LUT, vignette and Bloom as baseline or make a **prototype-owned** neutral/beauty grade. Modifying `PC_PP_Profile` alone or assuming it overrides the defaults at full strength would be incorrect.
- **V04–V06** cannot be considered implemented; the one global Volume does not create any Spring/Swamp/Fall transitions.
- **V07** should assess actual later overlapping local Volumes/trigger influence, not invent overlap before local blends exist.
- **V08** must check the interplay of PC APV and grading without altering current source probe data or attributing a Volume change to GI itself.
- No GPU or Windows player timing captured by V01; unknown costs remain **UNAVAILABLE**.

## Artifact integrity

After restoring the authored Volume weight in Play, the scene was exited back to Edit Mode without saving runtime changes. Original source Scene/RP/Renderer/Quality and Frog material hashes are checked against `work/authored-course-phase9-20261112/V01_volume_precedence/protected_precheck.json`. The original user sun **Euler(77.647438,90,90)** and 16-step Spring volumetric shaft remain intact. No project/profile changes, bake, Windows build, restart or Git commit.

Evidence: `work/authored-course-phase9-20261112/V01_volume_precedence/` includes native editor census, PC/mobile/default profile settings, real intro and gameplay-camera VolumeManager stack snapshots, exact PC-RP `SampleSceneProfile` reference proof, three Game-view captures and pixel-difference metrics.