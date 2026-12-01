# FunGuy — Phase 9 V02: gameplay grading follows the player target

**Date:** 2026-11-13
**Project:** `D:/Work/FunGuy` / `Test-Great-Look`
**Scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`
**Result:** **V02 PASS** — sampled native Unity Volume blending through a real Rigidbody airborne run and verified the chosen follow-target trigger survives native scene save, reload and Play Mode. **V03** (beauty/global baseline) and **V04–V08** (actual biome-local grading) remain open.

## Problem and comparison

Before this task, the normal gameplay Camera had `UniversalAdditionalCameraData.volumeTrigger=null`, so URP sampled local Volumes at the actual, smoothed **camera position**. Cinemachine followed the existing `MushroomRunnerPlayer.CameraFollowTarget`, located **0.35 m above the player origin** with matching player X/Z. The camera is typically about 8–10 m behind it. Local biome grades should follow player progress without waiting for that camera lag.

Created a **temporary Play Mode only** `__V02_TEST_VolumeBoundary` and a runtime-only VolumeProfile to make the difference quantifiable:

- Local BoxCollider trigger spans roughly `X ±90 m, Y ±95 m, Z480–680 m`; `blendDistance=20 m`; `priority=30`; `weight=1`.
- Test profile overrides only `ColorAdjustments.postExposure` to **+1.6**, chosen solely as a detectable diagnostic. It is **not** saved into any scene or production profile.
- At an identical world-space height, native `VolumeManager.Update(VolumeStack, Transform, LayerMask)` began blending at Z460 and reached full weight at Z480; isolated control at Z465 gave exposure **0.700**, Z475 gave **1.500**, and Z480 gave **1.600**.
- Captured **two independent native VolumeManager stacks each frame**, one at the existing normal Camera transform and one at `CameraFollowTarget`; the source camera was never teleported, and the follow target wasn't moved for the measurements.

## Real movement test

Using the existing Editor-only `AuthoredCourseDevStarts.RequestStart(BeforeSpring)`, launched a real Rigidbody/motor run starting at **Z465**, with the actual gameplay Camera enabled and Cinemachine following the player. Instrumentation was attached **before** requesting the dev start, avoiding missing a short run. Recorded **302 normal-camera, ready-state frames** across player Z465.000–519.122 and player Y0.893–16.082. Median camera trailing distance **9.5645 m**, min **8.0 m**, max **9.9742 m**. Vertical velocity showed four negative-to-positive reversals at Z482.87, 499.44, 516.80, 519.12, consistent with real physical bounces; the PlayerBounced event was **not independently subscribed**, so do not cite an exact event count.

| Test-grade amount | At the follow target (elapsed, player Z) | At the default camera trigger (elapsed, player Z) | Camera delay | Extra player travel |
|---|---|---|---:|---:|
| 50% / exposure 0.80 | 0.2859 s, Z465.860 | 0.9231 s, Z475.688 | **0.6372 s** | **9.8276 m** |
| 90% / exposure 1.44 | 0.7836 s, Z473.676 | 1.4553 s, Z483.521 | **0.6717 s** | **9.8449 m** |
| 99% / exposure 1.584 | 1.0707 s, Z478.003 | 1.7256 s, Z487.855 | **0.6549 s** | **9.8520 m** |

The **follow-target stack began grading earlier** and never reversed exposure during the Z465–483 transition: **0** detected decreases of more than 0.01 in either stack. The high Y extent of the test Volume excluded artifically height-induced grade pumping while the player rose/fell. The follow-target exposure exceeded camera-position exposure in 80 recorded normal-camera frames. Note the first recorded follow-target exposure was already above the 10% threshold, so a precise 10% crossing time is not reported.

Raw evidence:

- `work/authored-course-phase9-20261113/V02_camera_trigger/V02_live_devstart_physics_camera_follow.csv`
- `work/authored-course-phase9-20261113/V02_camera_trigger/analyze_v02.py`
- `work/authored-course-phase9-20261113/V02_camera_trigger/V02_motion_trigger_metrics.json`

### Important screenshot limitation

A separate run was paused during **actual physical gameplay at player (0,12.225,476.094)**, follow (0,12.575,476.094), normal camera (0.490,17.522,466.277), with vertical speed −12.251. Four native `RenderPipeline.SubmitRenderRequest` frames were captured while alternating the `UniversalAdditionalCameraData.volumeTrigger` between Camera/default and follow transform, eight warm-up render requests per state.

**All four forced-render PNGs had identical SHA256s** despite the two independent native VolumeStack calculations disagreeing. The paused explicit render-request path therefore **cannot be accepted as a real pixel A/B of trigger sampling** in this setup. Those screenshots are kept as rejected/inconclusive evidence, not claims of visible variation or art approval. The actual V02 decision is grounded in the synchronized **live-physics camera/follow positions and native VolumeManager samples**.

## Implemented and persisted

On the **original authored prototype scene** (not the streamed gameplay scene), assigned the normal `Camera` GameObject's `UniversalAdditionalCameraData.volumeTrigger` directly to the existing player `CameraFollowTarget` Transform. No new MonoBehaviour or runtime object is needed. The first native Unity scene save also normalized one unrelated TMP font-size prefab override `38.8→42.1`; this **was explicitly restored** by a single anchored change before acceptance. Final exact scene diff from backup contains **only** the serialized `m_VolumeTrigger` assignment and the corresponding required stripped Transform reference. No other prefab override, field, hierarchy, APV, shader, profile, volume, quality, lighting, camera transform or startup condition changed.

Saved original scene before V02 SHA256 `dffd1260876e6bbe3049d8a8ddec4e05320c0115230a506cba0b0e8092297d15`; final after isolated V02 diff SHA256 `d7a8433d32fc69950a5eaada3dc20eb58f461f87adefd13de068fb9731a44a02`.

Native `EditorSceneManager.OpenScene` reloaded the final disk file and confirmed the `m_VolumeTrigger` serialized objectReference equals the existing player follow Transform. A separate fresh Play Mode confirmed it again, the normal camera has post-processing enabled, Default volume layer mask 1, and the `SlingShotCamera` continues using its original null/default trigger.

All temporary V02 test GameObjects and in-memory test VolumeProfiles were destroyed, and normal Play Mode exited; final original scene **clean in Edit Mode**, the source PC RP selected, 1 existing global Volume and **0 local test Volumes**, APV not baking, Console **0 errors**. No build, Git commit, or changes to project QualitySettings/source RP/user scene outside this isolated prototype.

Rollback: `work/authored-course-phase9-20261113/V02_camera_trigger/before_selected_trigger.unity`; exact accepted change `V02_saved_scene.diff`.

## Chosen configuration and next step

**KEEP gameplay Camera → `CameraFollowTarget` as the local grading trigger.** This removes the ~0.65s/9.8m transition lag relative to player progress during the measured 15 m/s movement, without modifying the Cinemachine Camera itself or introducing extra per-frame sampling scripts. In V04–V06 use sufficiently tall and wide local biome Volumes that follow-target motion during a jump does not leave their bounds; place their transition zone using the player/target Z rather than Camera Z.

**Next V03:** verify the existing RP `SampleSceneProfile` baseline/day LUT/Bloom against a prototype-owned global beauty treatment on a matched gameplay-camera shot. Avoid modifying `PC_PP_Profile` or project RP defaults just to fake a neutral baseline. V04–V08 will add and test actual Spring, Swamp and Fall grades separately.
