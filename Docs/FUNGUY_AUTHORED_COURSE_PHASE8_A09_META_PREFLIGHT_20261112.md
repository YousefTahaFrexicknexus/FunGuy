# FunGuy — Phase 8 A09 single-scene APV Baking Set and A05 GPU Meta-albedo preview

**Date:** 2026-11-12 · **Workspace:** `D:/Work/FunGuy` · **Branch:** `Test-Great-Look`  
**Prototype scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`

**Outcome:** **A09 PASS** — a dedicated Single Scene Baking Set now belongs only to the authored-course prototype, with one active sun and the prepared APV/Baked Indirect settings. **A05 STILL OPEN** — the prototype-only two-rock Meta shader now produces visible UV0 atlas albedo through an actual GPU Meta-pass draw, but a completed bake/probe-light colour comparison remains necessary. **No GI bake or Windows build, no production RP switch, no scene change, no restart and no Git commit.**

## A09 — one-scene bake scope explicitly configured and verified

The inspected Unity 6 editor package implements `ProbeVolumeBakingSet` with an Editor-only `SetDefaults` initializer, `TryAddScene`, Single Scene mode and a scene GUID–to–Baking Set association. Unity documentation identifies Single Scene baking as using only the active scene; it also requires a suitable Baked/Mixed light and GI contributors/receivers. Reference: https://docs.unity.com/en-us/engine/6000.3/manual/lighting-overview/lighting/probevolumes/use and https://docs.unity.com/en-us/engine/6000.3/manual/lighting-overview/lighting/probevolumes/lighting-panel-reference.

Before creating the asset, the active, clean Edit Mode prototype scene had **no associated Baking Set**; the sole preexisting set found by AssetDatabase belonged to a Unity package sample. The trial currently has **one loaded scene**, with **one active directional sun** (plus one disabled alternate), the local `APVTrial_SpringLocalVolume`, trial-owned `APVTrial_LightingSettings.lighting` (bakedGI enabled, Mixed Lighting = Baked Indirect), and a clone pipeline configured with `m_LightProbeSystem=Adaptive Probe Volumes` but **not** selected as the global Quality/Graphics RP.

Created:

`Assets/_Game/LightingExperiments/AuthoredCourse/APVTrial/APVTrial_SpringSingleScene_BakingSet.asset`

Using native Unity `ProbeVolumeBakingSet`, default bake settings, `singleSceneMode=true`, `TryAddScene` and the editor baking-set registry sync. The asset contains **exactly one scene GUID**, `87a627f881c83ef42b018f3306568312`, corresponding to `MushroomRunnerAuthoredCoursePrototype.unity`. The set contains **no original gameplay scene and no other streamed area**.

A fresh verification loaded the Baking Set directly from its path and resolved its owner from the active Unity scene. All checks returned **PASS**: owner mapping equals new set, exactly one matching GUID, Single Scene mode true, one enabled directional sun of two in the scene, exactly one active local ProbeVolume, trial Baked Indirect true, clone APV flag true, and **original production `PC_RPAsset` remains active** in Graphics and Quality. Sun Euler remained **(77.6474,90,90)**, scene `isDirty=false`, no baked lightmaps, no running bake. SHA256 unchanged for the scene, trial Lighting Settings, original PC RP/Renderer assets, and ProjectSettings/GraphicsSettings and QualitySettings.

This **passes A09's defined architecture/scope completion check**. It does not mean GI has been baked. If separate additive-scene loading is adopted later, update to a deliberate multi-scene Baking Set with one authoritative sun and one coordinated bake, rather than baking each streamed prefab separately.

**Evidence:** `work/authored-course-phase8-20261112/A09_single_scene_baking_set/`: `preflight_hashes.json`, `A09_read_only_preflight.csbody.txt`, `create_A09_baking_set.csbody.txt`, `A09_verify_and_bake_readiness.csbody.txt`.

## A05 — real GPU Meta-pass UV0 atlas albedo check, still not a bake

The two previously approved immutable Spring rock instances still use the isolated material `TFF_Atlas_1A_D_MetaUsePass.mat`. Its shader `FunGuy/APVTrial/ToonOutlineMetaUsePass` reuses all nine original Toon source passes via `UsePass` and adds a single `LightMode=Meta` pass sampling the same `_TextureSample` / UV0 atlas.

To examine the bake-only pass without a costly GI bake, generated an **in-memory** UV0-quad test mesh and 256×256 RenderTexture, submitted one GPU `CommandBuffer.DrawMesh` using the material's **Meta pass index 9**, with the Unity lightmapper's global Meta controls selecting the albedo output. Read the result back into `A05_Unity_Meta_Albedo_preview.png` and disposed the temporary mesh, RenderTexture and CommandBuffer. This did **not** add a scene GameObject, material override or shader file. Of 65,536 pixels, **65,455** were visibly nonblack; the image contains the expected detailed multicolour atlas regions, with mean RGB about (117,104,88). This verifies actual GPU Meta-pass execution and nonblack textured UV0 colour, not only `FindPass` or shader import success.

For comparison, GPU-blitted the original material's `_TextureSample` texture (`Assets/Toon Fantasy Nature/Textures/TFF_Atlas_1A_D.png`) to a second 256×256 texture. The spatial colour arrangement matched; per-channel spatial correlations between Meta and normal blit were **0.954/0.951/0.938** for R/G/B. Their mean values differed considerably (Meta brighter, mean absolute RGB difference ≈47) because they use different shader/output conversion paths; this is **not a one-to-one photometric colour match** and should not be used to approve final baked bounce. The earlier independent real Spring Game-camera A/B with the saved material remains the realtime-appearance proof (0.158% frame difference ≥12 RGB).

**Evidence:** `work/authored-course-phase8-20261112/A09_single_scene_baking_set/`: `A05_Unity_Meta_Albedo_preview.png`, `A05_Source_Atlas_GPU_blit.png`, `A05_Meta_Preview.jpg`, `A05_meta_vs_source_atlas.jpg`, `A05_Meta_color_relation.json`, preview shader draw/readback scripts and comparison metrics.

**A05 remains open** until an actual isolated APV probe bake confirms that the two rocks supply correct lightmapper albedo, their indirect bounce is acceptable and the runner receives it. Do not expand ContributeGI to canopy or terrain yet. **A04, A07 and Phase 6 D09** likewise remain dependent on real baked data. The original Toon material/shader and production PC pipeline are untouched.

## Suggested next controlled acceptance

Once GI baking is explicitly approved, select only the isolated `APVTrial` RP temporarily, bake **probe volumes only** for the Single Scene set, and restore the production RP automatically. Record whether Unity generates valid APV probe data, check the two-rock material albedo and a real Spring physical approach/bounce with baked GI compared against the unbaked baseline, including sun shadow readability. Only then mark A05/A04/A07 or D09 based on the actual results. This document makes no claim that a bake has happened.

**Source protection:** All preflight SHA256 hashes for current scene, trial Lighting Settings, project Graphics/Quality settings and original production PC RP/Renderer matched after A09 setup. No GI bake, player build, restart, production change or Git commit was performed.