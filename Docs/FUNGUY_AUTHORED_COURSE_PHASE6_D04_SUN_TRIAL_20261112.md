# FunGuy — Phase 6 D04 exploratory Spring sun-angle comparison

**Date:** 2026-11-12 · **Status:** D04 **PARTIAL**, five real Editor visual variants compared; **no final lighting angle selected or applied**.

## Experiment controls

- Scene: `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`, normal gameplay Camera/Cinemachine from SpringMain dev start.
- Paused shared camera: approximately **(0.52, 20.21, 809.59)**, runner near Z819.49; no view, input or collider modifications between captures.
- Original direct sun: active source from `Assets/_Game/Prefab/Environment/Other.prefab` at X90/Y0, amber color (1,.799,.429), intensity2, Soft shadow strength .35.
- Trial direct sun: **runtime instance of the disabled** `Assets/_Game/LightingExperiments/AuthoredCourse/Spring_TrialLightingRig_DISABLED.prefab`. Original source sun **temporarily disabled in Play Mode only**, `RenderSettings.sun` temporarily pointed to trial Light. Kept original intensity/color/shadow strength unchanged. Trial rig's secondary Volume remained disabled.
- Post-process control: a **temporary runtime-only Bloom=0 override** for all six captures; original production Volume and cloned profile assets were not changed. Unity scene fog was already disabled.
- Captures: native **765×499 Editor Game View**, not a Windows player, not a GPU benchmark. The HUD FPS readout during paused capture is not a trustworthy timing comparison.
- On completion, trial rig/Bloom override destroyed, source sun restored at X90/Y0, Time.timeScale=1, runInBackground=false, normal PC Volume restored, gameplay reset and Unity Play Mode exited with prototype **scene.isDirty=false**.

## Actual variants at the same camera

| View | Sun rotation | Approx. in-game middle-region luma* | Difference vs X90 original | Interpretation for further review |
|---|---|---:|---:|---|
| Original | X90, Y0 | 71.90 | Reference | Straight-down light; baseline dark central path |
| Trial 1 | X35, Y0 | 80.54 | 38.1% pixels change by >12 in at least one channel | Brighter central approach, diagonal shadow direction |
| Trial 2 | X40, Y0 | 80.25 | 40.6% | Good working reference for approach/landing review |
| Trial 3 | X45, Y0 | 80.49 | 40.4% | Similar central brightness, slightly different shadow geometry |
| Trial 4 | X40, Y−25 | 76.53 | 42.4% | More lateral shadow asymmetry; central lane darker |
| Trial 5 | X40, Y+25 | 74.34 | 44.6% | Strongest lateral change; central lane darker |

*Luma is the image's grayscale mean in a fixed central-lane crop (X22–81% of screenshot, Y32–83%). This is a **pixel-value comparison**, not a lighting-quality score or proof of correct PBR, GI, shafts, shadowing or performance.

### Evidence files

- `work/authored-course-phase6-20261112/captures/D04_sun_angles_montage.png` — all six views in a labeled 3×2 image
- `work/authored-course-phase6-20261112/captures/D04_X90_Y0_original_sun.png`
- `work/authored-course-phase6-20261112/captures/D04_X35_Y0_trial.png`
- `work/authored-course-phase6-20261112/captures/D04_X40_Y0_trial.png`
- `work/authored-course-phase6-20261112/captures/D04_X45_Y0_trial.png`
- `work/authored-course-phase6-20261112/captures/D04_X40_Yminus25_trial.png`
- `work/authored-course-phase6-20261112/captures/D04_X40_Yplus25_trial.png`
- `work/authored-course-phase6-20261112/D04_sun_angles_analysis.json` — exact pixel metrics and hashes

The visual comparison retains a readable nearby lily pad and forward path for X35–45 Y0; increasing yaw asymmetry darkens parts of the central lane. **X40 Y0 is a provisional reference for more screenshots, not an accepted scene setting.**

## Why D04 remains incomplete

The original D04 completion check requires a diagonal warm sun *route* and readable landing **from approach, apex and landing camera states**, with the canopy gap/light pool framing those positions. Current evidence is **one fixed Spring camera** only; no actual moving A/B, canopy reauthoring, volumetric shafts, material/GI adjustment, player-body lighting comparison or measured GPU cost. Do not check D04 off until those tests and visual signoff are complete.

**Next:** Stage representative Spring approach/apex/landing views using the same independent trial sun (X40/Y0 as reference, compare X35/45 and yaw variations), ensure legibility under the game's actual PC post-processing, then proceed to D05 canopy gap work if needed. No original sun, material, scene or quality asset should be overwritten. Never build the Windows player without asking.
