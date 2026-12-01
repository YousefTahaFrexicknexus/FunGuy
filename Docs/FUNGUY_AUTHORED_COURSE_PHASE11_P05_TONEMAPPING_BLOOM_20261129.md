# FunGuy — Phase 11 P05: Tonemapping and bloom quality

Date: 2026-11-29. Branch: Test-Great-Look. Scene: Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity. Unity MCP live, Windows Editor, P04 scene-specific quality profile (120m/2 cascades/2048 atlas/half-resolution SSAO with 8 samples/high blur).

## Reversible comparisons

Each native Play trial used a frozen READY gameplay Camera (seed1337, 759x500 RGB capture) in the same session, with an unsaved global VolumeProfile at higher priority than existing volumes and exactly one overridden parameter. The no-op tone None control was pixel-identical. Original profile files were never edited. Removed the temporary Volume and destroyed owned transient objects in finally; all tracked before/after hashes unchanged and all restored images pixel-identical. Verified actual effective VolumeManager stack after warmup, including per-biome grade, exposure, bloom intensity/threshold and downscale. Scripts and PNGs under work/authored-course-phase11-p05-20261129/. JSON key atlas is a reused variant label, not an atlas modification.

| Camera | Candidate | Pixels with RGB delta >=12/255 | Mean absolute RGB difference | Decision |
|---|---|---:|---:|---|
| Spring | None control | 0% | 0 | Valid |
| Spring | Neutral | 34.220553% | 6.7309 | Retain None; reduces established color contrast |
| Spring | ACES | 99.993939% | 25.5314 | Retain None; substantially alters color and darkens water/foreground |
| Spring | Bloom quarter resolution | 1.661133% | 3.2085 | Accept for development |
| Spring | Bloom intensity x0.8 (0.786->0.6288) | 0.502767% | 4.0511 | Retain original intensity |
| Spring | Bloom threshold +0.15 (0.3847->0.5347) | 38.102503% | 8.3722 | Retain original threshold |
| Fall | Bloom quarter resolution | 1.089592% | 2.9427 | Accept |
| LateSwamp | Bloom quarter resolution | 0.982345% | 2.4689 | Accept |

Spring/Fall effective bloom 0.786 intensity/0.3847 threshold; LateSwamp 0.72/0.46. Quarter trials retained all these values, scatter0.718, iterations6, and existing color grade. Inspected actual Spring baseline, Neutral/ACES/quarter/intensity preview and matched Fall/LateSwamp quarter pairs. The bright Spring shaft and pad silhouettes remain readable in these still views. Quarter bloom subtly spreads the glow and changes brightness over much of the frame, so not visually identical; no evidence of major pad obscuration at sampled checkpoints. Draws approximately unchanged (Spring ~420, Fall ~390, LateSwamp ~355). Quarter uses a smaller starting bloom buffer than Half, but no measured GPU milliseconds, p95/p99 or FPS gains. Final moving highlights, aliasing, full course and device approval deferred; other tonemapping variants sampled only in Spring, no blanket artistic claim. No reason to change bloom strength/threshold for a presumed performance gain.

## Saved scene-local change

New independent VolumeProfile:
Assets/_Game/LightingExperiments/AuthoredCourse/SceneOptimizations/P05_BloomQuarter_Authored.asset

Exactly one parameter override, Bloom.downscale=Quarter. Existing None tonemapping, bloom intensity, threshold, scatter, iterations, and other effects continue to blend normally. Added child P05_BloomQuarter_Authored under existing AuthoredCourseDevStartController with a global Volume, layer0 (gameplay volume mask1), priority110, weight1. This is intentionally scoped to this test scene, not a Play-only component; any camera in this scene whose volume mask includes layer0 and uses post-processing can receive the override. Other camera modes still require user QA. No new scene root, no gameplay or geometry change. 18 roots / 15 fixed authored sections remain.

After save, removed two unrelated TMP font-size drifts (89.6->89.8,135.05->134.85); third known field already at baseline38.35. Exact final scene diff adds only child GameObject/Transform/Volume (49 lines plus parent child link); no unrelated edits. Disk reopen clean, one override verified, profile priority110; Play Spring READY verified P04 pipeline and Quarter, intensity0.786/threshold0.3847, None, original grade. Exited Play, clean Edit Mode, timeScale1. All shared tracked source hashes including Mobile_PP_Profile and PC pipeline/renderer, QualitySettings, production scene and P04 RP/renderer unchanged.

Scene SHA256 b9f83fb147a4db131e7e90b128a064a14d1adce0b6e1ff3b065434ea8718dfa0.
Profile SHA256 ce8d2cc20c4def019e925a1cd7eb74be213e88ff8d241d6a8a0adeda116ca733.
Rollback: disable or remove P05_BloomQuarter_Authored child in test scene; original biome bloom profile automatically supplies Half. Baseline scene backup in work folder; do not overwrite newer scene changes wholesale.

P05 [x] development comparison and scene-only variant saved; real GPU pass timing and full-speed human/device quality deferred. P06 next: fog density/height and water visibility with scene-local reversible candidates. Keep P04 and P05 changes intact. G11 real GPU budget pending. No build or Git commit.
