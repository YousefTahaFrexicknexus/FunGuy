# FunGuy — Phase 6 D08 Spring matte grass / crisp water treatment

**Date:** 2026-11-12 · **Branch:** Test-Great-Look · **Scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`.  
**Status:** D08 **PASS for stylized matte-versus-wet visual differentiation** in the prototype. Not physical PBR roughness or a Windows-player benchmark.

## Saved, directly visible changes

The user asked for direct, permanent test-scene changes rather than more temporary menus. We used two prototype-owned material clones already made in D01 and **saved prefab-instance material overrides to the current Spring scene**:

| Surface | Spring-owned material | Applied slot count | Saved visual changes |
|---|---|---:|---|
| Grass/moss-like ground vegetation | `Assets/_Game/LightingExperiments/AuthoredCourse/Materials/TFF_Grass_Patch_SpringTrial.mat` | **96** (segment5=64; segment6=32) | More natural muted forest green (`_Color1=(.405,.535,.335)`), darker emerald shade (`_Color2=(.160,.292,.162)`), `_Color1Level=.38` and **Highlights=0**; keeps matte stylized vegetation with wind and shadows. |
| Shallow/deep river surface | `Assets/_Game/LightingExperiments/AuthoredCourse/Materials/TFF_Water_SpringTrial.mat` | **2** (segments5 and6 each1) | Deep teal `(.095,.260,.300)`, shallow teal `(.180,.530,.600)`; reduced blue fresnel intensity **.60→.46** and reflection opacity **1→.82**, sharpened the toon reflection scale **5→7**, cutoff **.40→.46**, foam hardness **.123→.23** and foam opacity **1→.83**. Retained existing wave setup, shaders and original water colliders. |

The **347 existing emerald Spring vegetation** slots from D07 remain, as do all 15 authored environment roots and three saved stylized warm shafts. The original effective sun is still user Euler **(77.647438,90,90)**.

**No stone/rock material was modified.** The wet versus matte distinction here is toon river reflection/foam and grass shading, not a measured change in rock microsurface roughness. Existing rocks stayed readable and did not acquire overbright specular highlights. The original shared terrain/stone material and both production source grass/water materials are unchanged.

## Verification

- Paused SpringMain Editor Game View with **normal `PC_PP_Profile`** and user's sun: source water/grass versus exact same frozen camera with modified Spring-owned clones. Screenshot difference affected **39.09% of pixels** by >=12 in at least one RGB channel; mean absolute difference approximately R6.01 / G3.75 / B4.32.
- Image review: nearby bank vegetation becomes more natural muted green, water shows stronger dark teal/more defined reflective/foam edges, while white/light-colored stones and pads remain below clipping and easy to see.
- In actual Unity **Play Mode**, confirmed persisted scene material references: **96 Spring grass clones, 2 Spring water clones and all 347 Spring emerald vegetation clones**, all with 15 environment sections present, original user sun intact and original PC postprocessing Volume active.
- Source-material integrity: SHA256 of `Assets/_Game/Material/Water/TFF_Water_01A 1x2.mat` and `Assets/Toon Fantasy Nature/Models/Materials/TFF_Grass_Patch_01A.mat` matches the immediate pre-D08 checkpoint. No original toon shader, PC URP asset or production scene edits.
- After stopping Play, the current test scene was saved clean. Its final-save YAML had **zero text changes** from the on-disk saved scene captured just before the cleanup save; no unexpected runtime transforms got serialized.
- No player build, valid GPU timing, APV bake, reflection probe test or Git commit.

Evidence and rollback checkpoint under:
`work/authored-course-phase6-20261112/D08_spring_surface_20261112/`
including `D08_spring_water_grass_original.png`, `D08_spring_water_grass_trial.png`, **`D08_water_moss_AB.png`**, `source_hashes_before.json`, `scene_before_D08.unity`, the two clone material backups, and `saved_scene_before_cleanup.unity`.

**How to view:** Open `MushroomRunnerAuthoredCoursePrototype.unity`, enter Play Mode and use existing SpringMain at Z815. The scene's matte ground vegetation and wet river shader treatment are **saved and active by default**, along with the green vegetation atlas and warm sunshafts. There are no new toggles.

## Next step

**D09 — compare indirect green bounce, a localized authored tint and a short-range shadowless fill**. The zero-cool-light D06 decision is still preferred until actual visual/bounce and rough GPU cost evidence supports another lighting cost. Do not silently overwrite production PC URP/materials or bake APV as a shortcut. The prior D06 targeted fill was too subtle, and this D08 water/grass experiment does not prove baked GI.
