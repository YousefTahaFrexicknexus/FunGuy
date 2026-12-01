# FunGuy — Phase 11 P02: Shadow distance and cascade comparison

**2026-11-17** · Test-Great-Look branch · Windows PC Editor DX12 · Unity 6000.3.9f1

**Scene:** Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity

**Outcome:** Adopt the **120m / 2-cascade setting as a scene-only experimental quality variant**. The original PC pipeline and QualitySettings remain unchanged. P02's development trial is complete, but real GPU milliseconds, moving-shadow stability, native reflection behavior, p95/p99 and final user/device acceptance remain unverified.

## Baseline and method

The shared PC_RPAsset has shadow distance 120m, 4 cascades, 4096 main shadow atlas, HDR and MSAA4. Controlled comparisons used the real gameplay Camera in the same Play session after the developer start reached READY; Time.timeScale=0 froze the view. Native camera screenshots were 766×511 RGB. A transient unsaved cloned RPAsset was assigned to QualitySettings.renderPipeline for exactly one variable at a time, then restored in a Python finally block. Unity SessionState stored a rollback ledger. All tested shadow/quality/source/scene hashes remained unchanged during these transient comparisons.

A **no-op** cloned profile retaining 120m/4 cascades produced an exact pixel-identical image, but swapping RP assets caused a persistent UnityStats SetPass shift from 244 to 240 in that Play session. There was also a transitional 1157-draw outlier during the 100m variant. Do not attribute those first-frame effects or swap-induced drift to genuine GPU-time savings.

## Frozen-camera results

| Real camera | Configuration | Stable Editor draws (approx.) | Pixels changed RGB>=12/255 | After restoration |
|---|---|---:|---:|---|
| Spring Z807 | Baseline: 120m / 4 cascades | 512 | — | Same |
| Spring Z807 | No-op cloned 120m / 4 cascades | 512 | 0% | Pixel-identical |
| Spring Z807 | Shadow distance 100m, 4 cascades | 505 | 0.12416% | Pixel-identical |
| Spring Z807 | Shadow distance 80m, 4 cascades | 491 | 0.40340% | Pixel-identical |
| Spring Z807 | 120m, **2 cascades** | 420 | 0.44504% | Pixel-identical |
| Fall Z1442 | Shadow distance 80m, 4 cascades | 433 vs ~465 baseline | 0.05186% | Pixel-identical |
| Fall Z1442 | 120m, **2 cascades** | 390 vs ~465 baseline | 0.000766% | Pixel-identical |
| LateSwamp Z1947 | 120m, **2 cascades** | 355 vs ~470 baseline | 0.09069% | Pixel-identical |

These are **PC Editor UnityStats draw submissions**, NOT GPU milliseconds or FPS. The distances 100/80 risk losing shadows from midrange foliage as the camera moves. The 120m/two-cascade trial showed a larger submission reduction while preserving the full shadow distance at these frozen poses. This is a candidate for the isolated test scene, **not** a validated full-speed quality preset. Cascade seams, aliasing/shimmer at high speed, 90° FOV and other live camera modes were not validated.

## Persistent implementation, fully isolated from shared quality

Saved new copied asset:

Assets/_Game/LightingExperiments/AuthoredCourse/SceneOptimizations/P02_PC_RPAsset_TwoCascades_Authored.asset

The text diff from shared Assets/Settings/PC_RPAsset.asset shows **only 2 field changes**: name and m_ShadowCascadeCount from 4 to 2. Shadow distance remains 120 and main atlas 4096. All URP renderer feature references and other settings are identical.

Created runtime component:

Assets/_Game/LightingExperiments/AuthoredCourse/Scripts/AuthoredCourseRuntimeQualityOverride.cs

The component applies the scene-owned RPAsset through QualitySettings.renderPipeline **only during Play and only if its GameObject is in MushroomRunnerAuthoredCoursePrototype.unity**, caching the previous quality pipeline and restoring it on OnDisable, OnDestroy or OnApplicationQuit. In Edit Mode and other scenes it does nothing. It was attached to the existing AuthoredCourseDevStartController GameObject in the dedicated test scene. No root objects were added; the scene remains 18 roots / AuthoredEnvironment 15 fixed segments.

The scene needed a second explicit save after Undo.AddComponent left it dirty; a disk reopen verified the serialized component and its asset reference, Edit Mode quality still PC_RPAsset/4 cascades, and the scene clean. Comparing the prechange scene backup with the modified scene YAML found **exactly 14 added lines, zero removed**, solely the new component reference and serialized MonoBehaviour. The source shared PC URP asset was not edited.

## Saved-scene runtime verification and cross-session image caveat

The newly saved scene was reopened and entered Play. Real SpringMain and FallMain READY states reported: component.IsApplied=True, GraphicsSettings.currentRenderPipeline=P02_PC_RPAsset_TwoCascades_Authored, shadowDistance120/cascades2, source PC_RPAsset still cascades4, fixed environment15, no dirty scene.

An initial attempt to compare a saved-scene screenshot to an older transient-test screenshot from a **different Play session** produced 30–39% image change because generated objects and mushroom colors differed between sessions. This cross-session difference is **invalid evidence of a pipeline regression**. It was corrected with a fresh **within-the-same-session** A/B/A, toggling the saved two-cascade scene profile -> unchanged original PC four-cascade source -> saved scene profile, at the exact same frozen gameplay camera.

| Correct same-session view | 2 cascades vs 4, RGB>=12/255 changed | Baseline 2 vs restored 2 | Source/scene/quality SHA |
|---|---:|---|---|
| Spring Z807 | **0.317046%** | RGB pixel-identical | Unchanged |
| Fall Z1442 | **0.000000%** (0.008431% any change) | RGB pixel-identical | Unchanged |

Both source4 warmup and subsequent source4 captures were identical. The saved scene profile restored correctly in Play. On exiting Play, QualitySettings.renderPipeline was the original PC_RPAsset with distance120/cascades4, Time.timeScale1 and scene clean. No extra test roots/objects remained.

## Integrity, backup and evidence

- Original shared PC asset SHA256: 62acd88bf1c0f39768c477d0b77bbd46b6a4a15ce023226c57669d68b49c2ffb (**unchanged**).
- ProjectSettings/QualitySettings.asset SHA256: cd82d2830f2e39c73ebc0fbf50386eeff04fdb6ba330150ae2fa43f985ad5443 (**unchanged**).
- Dedicated scene SHA256: previous 0374c7a67a93250f83dd75b02534882cb1fc4b179c0450c7a4971382b617b55f; new caae2ee35d69797cb7abbf71ef2411ceb0d09939c197c5150b54f16d942cd07a (**intentional component-only edit**).
- New scene RP asset SHA256: c9a1181a4119818d8106c9263b1272d78bca1a4316eef1f3a2d9441a10ea3388.
- New override component source SHA256: 3dc384fef8456888285ff073bb8132609a4e1b5483351252cfdcd23b3ac56127.
- Existing scene-owned grid profile SHA256: 185d40647d066bfda99cbd438177dbf499d9cc86e66a38405a8517a899d2497b (**unchanged**).
- Scene backup at work/authored-course-phase11-p02-20261117/PRECHANGE_P02_MushroomRunnerAuthoredCoursePrototype.unity; shared PC and QualitySettings backups in the same folder.

Evidence folder: work/authored-course-phase11-p02-20261117/ contains P02_Spring_*_ABA.json and PixelMetrics.json, P02_Fall_*_ABA.json, P02_LateSwamp_C2_ABA.json, PNG triples for each trial, exact same-session P02_PERSISTED_{Spring,Fall}_ABA.json, *_PixelMetrics.json, screenshots, native runtime preflight and source scripts, and P02_AuditExactDiff.py.

Rollback: Remove/disable AuthoredCourseRuntimeQualityOverride from AuthoredCourseDevStartController in the test scene and save it. The original PC quality asset stays intact. Only after confirming unused may the independent scene RP asset and override script be deleted. Do not replace the whole scene from the backup if newer legitimate scene changes exist without reconciling the diff.

## Status and next action

**P02 [x] = experiment finished and scene-only profile saved**, with final moving/device/GPU acceptance deferred as requested. This is not a claim of GPU-ms/p95/p99 gains.

**Next P03 [ ]:** keep this test scene's selected shadow distance120/cascades2 constant and compare its main shadow atlas4096 vs2048 (possibly 1024) via reversible clones, checking branch/ground shadow quality and actual GPU evidence if available. Never modify the shared PC_RPAsset or project QualitySettings to do so.

G11 remains pending a measured GPU budget. No build or Git commit.
