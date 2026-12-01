# FunGuy — Phase 10 G03: matched-camera Aspen animated-crossfade A/B/A

**Date:** 2026-11-16  
**Branch:** `Test-Great-Look`  
**Scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`  
**Unity:** 6000.3.9f1, Windows Editor DX12, URP Forward+, GPU Resident Drawer active  
**Status:** **PROTOTYPE TRIAL REJECTED — no saved scene/art/LOD modification. G03 remains OPEN.**

## Why this experiment

Earlier moving-player trials used different bounce/steering routes between the baseline and a 10-Aspen `LODGroup.animateCrossFading` pilot. Their different draw counts could not be attributed to cross-fading. The live LOD census found 722 CrossFade LODGroups, 586 with `animateCrossFading=false`, and 1,922 zero fade-transition widths. A model estimated possible hard transitions near the Before Fall path but did not prove a visible defect.

This test isolates that *single setting* using the exact same game-camera poses and a BEFORE/OFF → ON → RESTORED control, without touching the meshes, transforms, shadows, LOD thresholds, fade widths, shaders, materials, scene or camera settings on disk.

The selected objects are the same **10** `TFF_Aspen_Tree_03B` authored scene LODGroups previously enumerated around world Z1291–1389 and X±29–35. All had `fadeMode=CrossFade`, `animateCrossFading=false`, and their original fade widths/materials/LOD selections were not otherwise changed.

## Integrity / setup

In the existing isolated prototype, staged `AuthoredCourseDevStarts.BeforeFall` (player Z1105, deterministic grid seed1337). The normal Game Camera's stage pose at preparation was position approximately (0.50, 20.30, 1097.00), Euler (16.24, 358.06, 0), FOV70°. Original camera transform/quaternion/FOV, CinemachineBrain state and ten scene LODGroup instance IDs were backed up in Unity Editor `SessionState` before testing.

For the comparison only, `Time.timeScale=0` froze gameplay physics; CinemachineBrain was temporarily disabled; camera poses and FOV were driven directly on the **real Game Camera**. No collider, player motor, AI/input, scene geometry, static-GI, APV, shadow-mode, RP or quality changes. The benchmark measures native **Unity Editor draw calls, SetPass calls and submitted triangle counts**, not GPU milliseconds. The full world is frozen, but some shader/unscaled effects and GameView screenshot delivery can still vary across passes.

The three **stationary** matched poses were sampled from the prior real BeforeFall camera trace (XYZ and FOV):
- **P0** (0.83, 13.67, 1169.46), FOV87.56°.
- **P1** (2.77, 5.61, 1203.16), FOV70.79°.
- **P2** (9.20, 5.27, 1217.52), FOV70.05°.

**Important qualification:** The earlier CSV contained camera XYZ/FOV but did not record rotation. For this A/B/A the rotation was held identical to the original BeforeFall stage rotation. It is therefore **exactly matched between variants**, but not a full replay of every camera orientation in the genuine player run.

## A. Three stationary poses: OFF / ON / RESTORED

Only the 10 selected Aspen scene groups' `animateCrossFading` flags were enabled during ON. All ten were returned to false before RESTORED. Scene remained not dirty.

| Pose | Editor metric | OFF | ON (10 animated) | RESTORED |
|---|---|---:|---:|---:|
| P0 | Draw calls | 449 | 503 | 449 |
| P0 | SetPass | 191 | 226 | 191 |
| P0 | Triangles | 696,004 | 696,004 | 696,004 |
| P1 | Draw calls | 385 | 458 | 387 |
| P1 | SetPass | 172 | 207 | 172 |
| P1 | Triangles | 636,358 | 635,952 | 637,510 |
| P2 | Draw calls | 395 | 477 | 394 |
| P2 | SetPass | 172 | 204 | 172 |
| P2 | Triangles | 657,410 | 656,509 | 656,930 |

The repeated OFF restored render-submission counts approximately, unlike the temporary ON. At these poses **ON cost +54/+73/+82 draws and +35/+35/+32 SetPass calls**. Triangles changed only slightly.

Matched full GameView beauty screenshot comparison at resolution **766×511**:
- ON versus OFF pixels with any RGB-channel difference ≥12/255: **P0 0%; P1 0.0003%; P2 0.0005%**.
- RESTORED versus OFF: **pixel-identical all three poses**.
- There was no demonstrated beauty-image improvement *at the frozen poses* from the much larger rendering submission count.

Evidence:
- `work/authored-course-phase10-g03-exact-camera-aba-20261116/G03_ABA_OFF_P0-1.png` (the valid P0 baseline; an earlier exploratory P0 screenshot also exists), `G03_ABA_OFF_P1.png`, `G03_ABA_OFF_P2.png`
- `G03_ABA_ON_P0.png` through `G03_ABA_ON_P2.png`
- `G03_ABA_RESTORED_P0.png` through `G03_ABA_RESTORED_P2.png`
- `G03_ABA_MatchedCamera_Contact.jpg`, `G03_ABA_MatchedCamera_ImageMetrics.json`, amplified difference images and `analyze_matched_crossfade.py`.

## B. Motion-only controlled 90-pose camera replay

To distinguish steady-view cost from *transient* smoothing, repeated the **90 recorded Game Camera XYZ/FOV samples** from the previous BeforeFall guided run, following the original per-sample elapsed-second timestamps. No player movement or physics in this comparison: `Time.timeScale=0`, source camera rotation fixed to the BeforeFall stage, game-camera brain disabled only for replay. This is a controlled camera-only comparison, **not a second playable gameplay run**.

Replay order: original flags OFF → same camera trace with selected 10 `animateCrossFading=true` → original flags restored OFF. Each phase had **90** native Editor stats samples, **9** GameView screenshot requests (every 10th pose), total **270** samples and **27** images. On completion a Play-only callback restored camera position/rotation/FOV, `CinemachineBrain.enabled=true`, `Time.timeScale` preparation state, all selected LOD flags, and background behavior. Safety timeout 55 seconds; actual completion status `COMPLETE`, **0 runtime errors**. All sampled entries had APV loaded, fixed authored root15 and clean scene.

| Metric, mean across 90 camera samples | OFF | ON | RESTORED |
|---|---:|---:|---:|
| Editor draw calls | **419.63** | **483.24** | **419.71** |
| Editor SetPass calls | **183.03** | **213.41** | **183.00** |
| Submitted triangles | 672,435 | 671,947 | 672,073 |
| Animated Aspen groups | 0 | 10 | 0 |

Paired by the same camera-trace index:
- ON vs OFF: mean **+63.61 draw calls**, **+30.38 SetPass**, **−487 triangles**; ON draw calls increased in **89/90** samples.
- RESTORED vs OFF: mean **+0.08 draw calls**, **−0.03 SetPass**, **−362 triangles**. The restored control returned almost exactly to original submission counts. The minor triangle differences across time are not a demonstrated LOD geometry change.

Matched screenshot evidence: **9 same-index 766×511 images per state**, checked with Pillow:
- Mean fraction of pixels with any RGB difference ≥12/255, ON vs OFF: **0.14503%**.
- RESTORED vs OFF: **0.10443%** (time/capture/world effects also vary).
- Mean absolute RGB-channel difference, ON vs OFF **0.06116** on a 0–255 scale; RESTORED vs OFF **0.03962**.
- Largest ON-vs-OFF pixel-change frame was index1 (0.27208% ≥12); its RESTORED-vs-OFF control changed 0.03909% at the same index.
- By comparison, the **OFF** sequence's consecutive moving-view images have mean absolute RGB-channel difference **30.09**, as expected during large camera movement.

The tiny matched-frame differences and restoration control do **not** prove cross-fading never helps during a particular threshold crossing. They demonstrate **no convincing visual improvement in this limited sampled replay**, alongside a repeatable, substantial extra Editor submission count.

Evidence:
- `G03_ReplayedCamera_A_B_A_90Samples.csv` — 270 matched trace rows and render statistics.
- `G03_Replay_OFF_Frame00.png`–`08.png`, `G03_Replay_ON_Frame00.png`–`08.png`, `G03_Replay_RESTORED_Frame00.png`–`08.png`.
- `G03_Replay_MovingCamera_ABA_Contact.jpg`, `G03_Replay_MovingCamera_ABA_ImageMetrics.json`, `G03_Replay_MaxDifference_x5.png`, and `analyze_moving_camera_replay.py`.

## Decision — REJECT the 10-Aspen animated-fade switch

**Do not apply `animateCrossFading=true` to these ten scene Aspen groups**, and especially not globally to the 586 unanimated CrossFade groups, based on this test. The exact-camera A/B/A demonstrated a recurring Editor submission increase of roughly 64 draws and 30 SetPass across the 90-pose trace with negligible measured image differences at the captured intervals. **No GPU ms or frame-time improvement is established.**

This experiment did not alter the first-vs-last LOD shadow caster configuration and does not prove shadow-map cascade behavior, native water reflections or fast-player appearance continuity. Crossfade and shadow risks remain to be validated if exact frame-by-frame threshold popping is observed in gameplay. GPU/per-pass performance remains G08.

**G03 stays OPEN:** genuinely playable high-speed multi-biome traversal approaching target speed60, time-continuous silhouette/LOD/reflection/shadow acceptance, actual shadow-pass evidence, and any proposed further LOD settings require their own controlled visual + GPU-cost checks. No scene LOD, APV, renderer/prefab or shader change was promoted.

## Final verified state

At completion, the Unity callback reported `COMPLETE`, 270/270 samples, 27 screenshot requests, 0 errors, all ten original Aspen cross-fade flags restored, original camera pose and CinemachineBrain restored, scene clean. A follow-up full LOD census in Play reported **722 groups, 136 animated**, zero leftover pilot Aspen flags, quality LOD Bias2.5. Then explicitly set Time.timeScale=1, application run in foreground, cleared the backup ledger, and exited Play Mode. Unity Editor returned clean Edit Mode with **18 scene roots**, 15 protected authored children and **0 Console errors/warnings**.

Original saved test-scene grass-shadow and scene-owned coin-shadow optimizations and GPU Resident Drawer remain as previously applied. No build, no commit, no persistent code/scene/lighting/quality changes.
