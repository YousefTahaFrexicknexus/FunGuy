# FunGuy — Phase 6 D06 / D07: no-extra-fill decision and saved Spring emerald foliage

**Date:** 2026-11-12. **Workspace:** D:/Work/FunGuy · **Branch:** Test-Great-Look · **Prototype:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`.

## Summary / actual saved state

**D06 — completed as a zero-extra-fill decision.** Prior tests of a selective blue Point light (intensities 0.55 and 1.6, 4 frog/pad renderers only) changed less than 0.3% of the Game view; there was no practical readability win. We did **not** add or leave a cool light. The user's side sunlight, stylized warm shaft pool and a stronger emerald Spring foliage/brightness contrast preserve the visible frog silhouette and nearby mushroom across scripted lateral movement and a genuine bounce apex. This is a *rejected fill variant plus verified no-fill design decision*, not an APV/baked indirect lighting pass, and no runtime GPU cost claim.

**D07 — new saved visible Spring-only vegetation treatment.** The source vegetation atlas has substantial teal-green foliage. A first ramp-only tint test was rejected as negligible (~0.4% of Game view pixels changed by >=8). Next we made a prototype-owned, alpha-preserving recolored copy of the **source 2048×2048 vegetation texture**:
- Original: `Assets/Toon Fantasy Nature/Textures/TFF_Atlas_Vegetation_1A_D.tga` — unchanged.
- New: `Assets/_Game/LightingExperiments/AuthoredCourse/Textures/Spring_Vegetation_Atlas_EmeraldGold.png`, imported **DXT5 (2048×2048, no mipmaps, repeat, sRGB)**, matching source texture compression class. Spring-only copy keeps source alpha cutout silhouettes, red/orange accents and original ramp shape.
- Spring-owned material: `Assets/_Game/LightingExperiments/AuthoredCourse/Materials/TFF_Atlas_Vegetation_SpringTrial.mat`; its `_TextureSample` now uses the new atlas. `_TextureRamp` remains the original `TFF_Toon_Ramp_1B` (the preliminary tint-only ramp was not chosen).
- Direct saved **prefab-instance material overrides for 347 existing Spring renderer material slots**, no new runtime helper or editor menu: 161 in authored segment 4, 100 in segment 5, 86 in segment 6. Original shared tree prefab materials and other biomes are unmodified.
- Intended color design: richer emerald foliage in shade and greener spring leaf faces with warmer yellow-green tip/sunlight tones; non-green flowers and trunks not purposefully recolored. Material keeps the source Toon vegetation shader, wind settings, cutout and shadow behavior.

## Verification in real Unity Game view

| Verification | Result / limitations |
|---|---|
| Matched original-vs-new SpringMain paused camera screenshot, original PC post-processing | **32.11%** of pixels changed by >=8 in at least one RGB channel, **21.04%** changed by >=20; mean absolute RGB difference ~ (8.47, 7.97, 7.79). Unlike ramp-only tint, the change is visibly present around shaded reed banks, warm canopy and backlit top leaves. |
| Directly saved scene and Play Mode asset references | Exactly **347 cloned Spring vegetation material slots**, **0 original vegetation material slots in the affected Spring segments**, confirmed on Play entry; scene remains clean after save. |
| Scripted actual motor lateral RIGHT | X3.800→**5.754**, Active player, real velocity ~(5.80,−13.03,2.52) and a corresponding camera shift; frog and target lily pad visible in 765×499 Game View. |
| Scripted actual motor lateral LEFT | X3.800→**1.686**, Active player, real velocity ~(−6.44,−12.67,2.97); frog and next pads visible. |
| Genuine linked-pad bounce apex | **One PlayerBounced, zero RunFailed**, runner (3.80,1.73,816.69), negative vertical velocity after the bounce; next pads visible in Game view. |
| Environment and original sun | All **15** linked authored environment blocks and 3 pre-existing stylized warm sunbeams remain. User's effective sun Euler **(77.647438,90,90)** retained. No additional cool fill added and trees remain shadow casting. |
| Source integrity | Git tracked change still only the previous `Assets/_Game/Scripts/Blocks/BlockSpawner.cs`. The source vegetation material's SHA256 still **344bf958…1f962**. Source atlas `.tga`, source environment prefab, production scenes and PC quality assets were not edited. |
| Save consistency | The saved prototype scene was checked after exiting Play Mode, material references and player start position were as expected. A final save produced **zero text differences** from the on-disk scene just before that save; no accidental runtime transforms were serialized. |

**Evidence:**
- `work/authored-course-phase6-20261112/D07_spring_ramp_20261112/spring_original_vegetation_ramp.png`
- `.../spring_emerald_gold_atlas_preview.png`
- `.../spring_emerald_atlas_game_AB.png` (source view, new view, amplified difference)
- `.../D06_D07_lateral_spring_montage.png`
- `.../D06_frog_lateral_right_saved_spring.png` and `D06_frog_lateral_left_saved_spring.png`
- `.../D07_emerald_atlas_true_bounce_apex.png`
- `.../D06_lateral_right_status.txt`, `D06_lateral_left_status.txt`, `D07_new_atlas_apex_status.txt`
- `.../source_hashes_before.json`, `saved_scene_before_final_cleanup.unity`

**Boundaries:** These tests are **Editor Game View and scripted physics checkpoints**, not a human-controlled full-course playthrough, not a Windows player build, not true APV/indirect lighting or reliable GPU timing. The new Spring-only 2048² DXT5 texture may add approximately **4 MiB** of texture storage when resident, *inference based on format, not a measured GPU allocation*. Distinct Spring material could also change batching; defer to dedicated profiling. Production source tree materials are unchanged.

## Next executable task

**D08 — tune moss matte versus wet surfaces:** inspect source toon terrain, grass and existing water materials, prototype-only clones, and select one clear visual treatment in the Spring segment. Save visible changes directly to test scene if verified; do not change production renderer/URP assets or build the Windows player without permission.
