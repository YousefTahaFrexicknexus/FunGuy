# FunGuy — Phase 9 V07: whole-course biome grading and overlap QA

**Date:** 2026-11-13
**Project:** D:/Work/FunGuy, branch Test-Great-Look
**Scene:** Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity
**Result:** **V07 grading PASS**. A separate intermittent **Editor-only developer-start issue remains OPEN**.

## Implemented

The course manifest confirms two additional Spring sections that previously used only global post-processing. Added two prototype-owned local Volumes under the existing AuthoredCourse_BiomeGrades hierarchy, both **reusing the existing V04_Spring_LocalGrade.asset** (no new profile):

| Volume | World center | Collider bounds Z | Priority / weight / blend |
|---|---|---|---|
| Spring_LocalGrade_Z1600_1760 | (0,12,1680) | 1600–1760 | 10 / 1 / 55 m |
| Spring_LocalGrade_Z2240_2400 | (0,12,2320) | 2240–2400 | 10 / 1 / 55 m |

Each BoxCollider is a trigger, X±100 and Y−98..122. With 55 m fades on a 160 m segment, each short Spring island has a 50 m fully graded core. The resulting full route is **Swamp 0–480 → Spring 480–1120 → Fall 1120–1600 → Spring 1600–1760 → Swamp 1760–2240 → Spring 2240–2400**. One global and six local Volumes now exist.

## Priority / component ownership

**Global priority0; Swamp8; Fall9; Spring10.** Native VolumeManager stacking verified that shared exposure, contrast, saturation and WhiteBalance fields use the higher-priority Spring profile in overlap, **not additive double exposure**. Fall SplitToning and Swamp SplitToning/Bloom can still influence the mixed area because Spring does not override those fields.

| Border Z | Effective common color at boundary | Neighbor component transition |
|---|---|---|
| 480 Swamp→Spring | Spring +0.04 exposure, +3 temperature | Swamp Bloom/tone fades by Z535 |
| 1120 Spring→Fall | Spring color; becomes Fall +0.015 exposure/+5 temperature by Z1175 | Fall copper/plum split-tone already applies at 1120 |
| 1600 Fall→short Spring | Spring color is fully active | Fall split-tone fades by Z1655 |
| 1760 short Spring→Swamp | Spring color; becomes Swamp −0.045 exposure/−3 temperature by Z1815 | Swamp Bloom/tone full at border |
| 2240 Swamp→final Spring | Spring color fully active | Swamp Bloom/tone fades by Z2295 |
| 2400 course end | Spring still full | Smooth return to global by Z2455, outside authored course |

The short Spring between Fall and Swamp has no three-way tonal overlap: Fall tone tails off around Z1655 and Swamp tone starts around Z1705. These overlapping different-component adjustments are deliberate and **technically smooth**. Their combined appearance under APV remains for V08 artistic lighting evaluation.

## Native complete-course speed and bounce-height QA

The original PC RP's native VolumeManager.Update was sampled **6,342 times**, with 2,114 distinct Z positions from **Z−66 to 2470**, at **1.2 m increments** and Y=0/12/40. This spatial step emulates **60 m/s at 0.02 s**, but is **not a real 60 m/s physics run**.

- All **6,342 APV states loaded**. Across 14 checked grading/Bloom/tone values, **same-Z variation across jump heights was zero**.
- Spring Z1680 and Z2320 now both receive +0.04 exposure/+3 temperature, as intended; Fall and Swamp interiors keep their original grades.
- Maximum adjacent spatial-sample differences across the entire route: **0.00366 exposure**, **0.25819 temperature**, **0.34425 saturation**, **0.00284 Bloom intensity**. No sudden step or vertical grading pump at any section boundary.
- Native samples establish expected component priority, not exhaustive visual approval or device/GPU performance.

Evidence: work/authored-course-phase9-20261113/V07_overlaps/V07_fullcourse_native60mps.csv and V07_QA_metrics.json; reproducible script analyze_v07.py.

## Actual gameplay camera and Rigidbody checks

**Spring→late Swamp, border Z1760:** Two clean Editor developer starts succeeded. The successful real-motor crossing logged **74 active frames**, player Z1745–1768.62, max forward **18 m/s**, camera lag ~8–9.93 m, max adjacent exposure delta **0.0002** and APV loaded in every frame. A normal RunFailed event occurred after the player fell below the course at Z1768.62; that was **not** a grading discontinuity. CSV: V07_late_swamp_real_crossing.csv.

**Late Swamp→final Spring, border Z2240:** Bypassed the unreliable developer-start method, launched the original hammock and staged the **real dynamic Rigidbody/motor** at Z2209 with Tier4 input. **238 active frames** crossed player Z2220.18–2291.06, max observed speed **32.22 m/s**, Game Camera FOV90, **0 failures**, APV loaded throughout. Max adjacent sample changes: **0.0015 exposure / 0.1061 temperature**. After excluding the initial 0.3-second artificial-camera-teleport settling period, the camera followed smoothly (max frame-to-frame Z step 0.624 m), trailing ~8.52–11.86 m. CSV: V07_RealTier4_SwampFinalSpring_Z2240.csv.

**Two repeated Spring visual captures:** Native GameView ScreenCapture at real-motor positions, both **923×511** and with APV loaded:

| Image | Player Z | Camera Z | Speed | Result |
|---|---:|---:|---:|---|
| V07_ShortSpring_Z1680_GameView.png | 1678.338 | 1666.374 | 32.108 m/s | Frog and mushroom-pad route readable |
| V07_FinalSpring_Z2320_GameView.png | 2314.067 | 2302.160 | 32.173 m/s | Frog, green pad and terminal path readable |

These are **not** matched grade on/off photos; they verify the live Game camera, real-motor composition, active shared Spring grade and APV. V04 separately established matched Spring on/off appearance.

## Intermittent Editor-only distant developer-start defect — unresolved

The optional developer-start test behaves inconsistently. First BeforeLateSwamp request succeeded in **~1.01s** with a 52-frame cursor trace; second succeeded and enabled the 74-frame crossing above. A **third** BeforeLateSwamp request then stalled with **IsPreparing=true, hidden cursor at Z100 for at least 17 seconds**. The Unity Editor was unpaused, Time.timeScale=1, frames kept advancing, and the Console showed no error. V05 had previously observed another stall near grid end Z1292.5.

**Do not claim the dev-start defect fixed.** The last attempted dev-start-dependent screenshot timed out and produced no image. The two accepted repeated-Spring screenshots were instead made with the normal hammock and motor in a fresh Play Mode session. No production streaming code or developer-start source was changed without a demonstrated root cause. A dedicated tooling follow-up should instrument the coroutine lifecycle and reset/streaming calls.

## Safety and V08 handoff

- Exact original-scene backup: work/authored-course-phase9-20261113/V07_overlaps/before_v07_scene.unity; SHA256 **7b43b7e3db623b7ea3957891a7a224c6bd9d48ab5a46ea89e8e15338e972476d**.
- Final scene SHA256 **3a2dbf8e615279b9b03e1379757be78bf73210f391f54234faf691e78bc890f2**. V07_scene_diff.txt is **158 lines**, adding just **8 Unity native objects** (two GameObjects, Transforms, BoxColliders, Volumes) and parent child references. No removed/modified preexisting scene fields or UI/font overrides.
- Original Spring profile SHA256 0dabaa1c..., Swamp 891e9379..., Fall b26659ca..., PC RP 62acd88b..., QualitySettings cd82d283..., PC_PP_Profile 47ca6879..., and editor developer-start source all unchanged. No rebake of A15, source prefab/material changes, build or Git commit.
- Native Unity final check: original authored scene **clean in Edit Mode**, Time.timeScale1, source PC RP, V02 Game Camera sampling at CameraFollowTarget, **one global plus six local Volumes**, all local weights1, same Spring profile on all three sections; no temporary V07/cursor objects, APV not baking, Console **0 errors/warnings**.

**V07 grading/transition acceptance COMPLETE.** **Next V08:** evaluate actual Game-camera character/indirect-light coherence at APV biome transitions, not just native VolumeStack values. Keep subjective art feedback, Android/VRAM profiling and the intermittent Editor-only dev-start defect as separately tracked concerns.
