# FunGuy — Phase 9 V04: Spring local grading complete

**Date:** 2026-11-13  
**Project:** `D:/Work/FunGuy`, branch `Test-Great-Look`  
**Scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`  
**Status:** **V04 PASS — standalone Spring local Volume saved and native play-tested.** User will comment on subsequent artistic tweaks; no extra aesthetic approval is required to continue V05.

## Scene placement and what was saved

The manifest explicitly defines Spring sections **3–6, world Z480–1120** (Swamp ends at Z480, Fall starts Z1120). Created one prototype-only parent `AuthoredCourse_BiomeGrades` and child `Spring_LocalGrade_Z480_1120` with a real trigger BoxCollider and an active local `Volume`:

| Setting | Saved value |
|---|---|
| World center | **(0, 12, 800)** |
| Collider size | **(200, 220, 640)** |
| Bounds | X **−100…100**, Y **−98…122**, Z **480…1120** |
| Volume | Local; priority **10**, weight **1**, blend distance **55 m** |
| Layer | Default (normal Game Camera V02 volumeLayerMask = 1) |
| Profile | `Assets/_Game/LightingExperiments/AuthoredCourse/Profiles/V04_Spring_LocalGrade.asset` |

The independent **prototype-owned** Profile uses exactly two override components; no Spring modifications to global profiles:

- `ColorAdjustments`: postExposure **+0.04**, contrast **+2**, saturation **+5**.
- `WhiteBalance`: temperature **+3**, tint **−1**.
- All other fields are not overridden. In particular the source/global **Bloom stays 0.786**, day LUT and existing shafts are preserved, and the A15 APV baked data is not touched.

The normal Game Camera samples the region using V02's existing `CameraFollowTarget`, attached to the player at Y+0.35. This avoids the previous ~9.8 m camera-lag issue. The extremely generous local Y span prevents a normal bounce or jump from crossing a vertical Volume boundary. At 60 m/s, 55 m of falloff spans about **0.917 s** (a design distance-to-time calculation, not a standalone real motor benchmark).

### Profile import fix

The first native profile creation briefly serialized empty component references (`{fileID:0}`) because new Volume components were not stored as assets in the newly created Profile before its first save. **This was detected by native Play Mode inspection: effective grade stayed zero.** Exited Play, repaired the profile using two explicit `AssetDatabase.AddObjectToAsset` sub-assets and persistent references, then re-imported and confirmed its components were valid. Final serialized Profile has **two real nonzero file IDs**, `TryGet<ColorAdjustments>()` and `TryGet<WhiteBalance>()` both succeed. All subsequent testing below uses the **corrected persisted profile**; the initial zero-grade samples were rejected.

## Native VolumeManager gradient QA

Native Play Mode `VolumeManager.Update(VolumeStack, Transform, LayerMask)` evaluated **240 positions**: X = −30, 0, +30; Y = −5, 4, 16, 35; 20 Z positions spanning both Spring boundaries and interior. APV data was loaded for all observations.

| World Z | Effective exposure | Saturation | Temperature |
|---|---:|---:|---:|
| 425 | 0 | 0 | 0 |
| 435 | +0.01322 | +1.65289 | +0.99174 |
| 455 | +0.03174 | +3.96694 | +2.38017 |
| 475 | +0.03967 | +4.95868 | +2.97521 |
| 480–1120 | **+0.04** | **+5** | **+3** |
| 1135 | +0.03702 | +4.62810 | +2.77686 |
| 1155 | +0.02380 | +2.97521 | +1.78512 |
| 1165 | +0.01322 | +1.65289 | +0.99174 |
| 1175 | 0 | 0 | 0 |

At each same Z, native sampled exposure, contrast, saturation, temperature and tint were **identical across all tested X/Y locations**; maximum discrepancy **0** at the recorded precision. Global Bloom stayed **0.786** throughout. The transition uses Unity's actual smooth Volume blending, not a homegrown lerp or per-frame material modification.

## Physical gameplay and high-speed QA

**Real Rigidbody run starting at Z465:** Instrumentation attached before `AuthoredCourseDevStarts.RequestStart(BeforeSpring)` recorded **269 active normal Game-camera frames** with player Z465–519.3565 and Y0.9551–16.0798, APV loaded throughout. Four negative-to-positive vertical velocity reversals appeared near Z482.8, 498.97, 516.90, 519.36 (consistent with pad bounce mechanics; the actual `PlayerBounced` event was not subscribed, so do not claim event counts). Maximum consecutive recorded-frame grade change was **0.0002 exposure** and **0.0137 temperature**. No vertical-trigger pumping.

**Separate genuinely high-speed Rigidbody staging:** Reused existing Tier-4 debug momentum and normal movement input, staged near Z414 with initial velocity Z55 m/s. In **99 records**, observed actual maximum forward speed **49.2969 m/s**; player reached Z472.8354 before a normal gameplay failure/reset (not a test crash). The player traversed most of Spring's entrance blend. Largest per-recorded-frame changes were **0.0014 exposure**, **0.1033 temperature**. This is the **actual high-speed physics result**, not a claim to have reached the full designed 60 m/s.

**Native worst-case movement sampling at 60 m/s:** Used a transient Transform to sample the existing VolumeManager stack at 1.2 m spatial increments (0.02 s per step), 61 positions at each Spring boundary, independent of player physics. Largest exposure step **0.0017**, temperature step **0.1271**; no abrupt discontinuity. Exit was evaluated in reverse (Fall→Spring), which still measures the symmetric edge transition in absolute terms. This is a **synthetic max-speed position test**, not a 60 m/s gameplay run.

## Same physical Game-camera screenshot A/B

After warming the full scene with existing `SpringMain` dev start, used actual Rigidbody fall to stage player near the first Spring pad, then froze only `Time.timeScale=0` with player **(3.800,3.742,812.650)**, active normal Camera **(4.300,8.961,804.497)**, APV loaded. Captured **actual ScreenCapture GameView** at local Volume weight **1 / 0 / restored 1**, at the *same frozen physical camera*, with several editor frames between changes. All three accepted PNGs are **923×511**:

| Real GameView comparison | Mean absolute RGB | Frame pixels changed ≥4 RGB | Frame pixels changed ≥12 RGB |
|---|---:|---:|---:|
| Grade ON vs OFF | **2.5661 /255** | **43.263%** | **9.151%** |
| Original ON vs RESTORED | **0.1189 /255** | **0.248%** | **0.189%** |

This proves the local grade produces a visible yet modest real-camera difference and that restoration closely matches the original. In the accepted image, the frog and next pad remain readable, dark water retains contrast, and the distant Spring shaft is not washed out. These image metrics describe image difference only—not GPU cost or a user's final art approval.

An external MCP request during the asynchronous screenshot sequence returned a timeout, but the Unity callback **later completed normally**. File existence, full 3-way PNGs, its saved status `COMPLETE`, a live inspection of `volume.weight=1`, and final clean Edit Mode verified proper restoration. No stuck screenshot callback remains.

Evidence under `work/authored-course-phase9-20261113/V04_spring_grade/`: original scene backup and exact 119-line new-objects-only diff; `V04_native_stack_sampling_fixed.csv`; physical `V04_beforeSpring_physical_run.csv`, high-speed `V04_fast55_motor_run.csv`, max-speed `V04_60mps_native_control.csv`; 3 PNGs and `V04_Grade_On_Off_Restored.jpg`; `analyze_v04.py`; validated `V04_QA_metrics.json`.

## Clean final state and next work

After exiting Play Mode, Unity confirmed:

- Original authored-course scene **clean**, Editor **not playing**, `Time.timeScale=1`.
- Saved local Spring Volume **enabled/weight1/priority10/blend55** with two real Profile components; scene has **2 active Volumes** (one original global plus Spring).
- V02 Game Camera's `volumeTrigger` still points to the player's existing `CameraFollowTarget`; no temporary V04 objects remain.
- Source PC RP still active, A15 APV not baking, **0 Unity Console errors**.
- Final scene SHA256 **`52aa30ac4cc40f7118700ab3fa87f48b337d61291122ea210c7a31d7e837e513`**, from pre-V04 `d7a8433d32fc69950a5eaada3dc20eb58f461f87adefd13de068fb9731a44a02`; exact diff adds only the new parent and Spring Volume (six native Unity YAML objects plus root reference). **No preexisting font, user sun, player, APV, camera, or source prefab overrides modified.**
- New Profile SHA256 `0dabaa1c0711269e2f6583a31242522c2713ad46284e3c9391551746d6198750`. Source PC RP unchanged `62acd88bf1c0f397...`, `QualitySettings.asset` unchanged `cd82d2830f2e39...`, source `PC_PP_Profile.asset` unchanged `47ca68797857962f...`.

**V04 COMPLETE.** Next **V05**: add prototype-owned Swamp-specific local grading to early Swamp Z0–480 and the late Swamp Z1760–2240 (coordinate repeated Spring islands separately), maintaining V04's independently owned profile. **V07** must later inspect local Volume overlaps between adjacent biomes, priority/weight and actual blend smoothness. No Windows/Android build, Git commit, or source shared-profile changes were performed.
