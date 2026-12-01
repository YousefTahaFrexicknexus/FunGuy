# FunGuy — Phase 8 A05: isolated Toon Meta-pass pilot (no GI bake)

**Date:** 2026-11-12 · **Project:** `D:/Work/FunGuy` · **Branch:** `Test-Great-Look` · **Prototype:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`

**Result:** Prototype-only Meta-capable material **saved and realtime-appearance verified** on exactly the two previously approved fixed Spring rock GI contributors. **A05 remains OPEN**: no APV/GI bake was performed, so lightmapper output, bounced colour and actual baked-probe quality are unverified. No Windows player build, Editor restart, source shader/material/prefab change or Git commit.

## Problem and exact GI material input

The active material `TFF_Atlas_1A_D` uses source shader `Toon/TFF_CustomToonOutline`, which has no material Meta pass (`FindPass("Meta") == -1`). The source forward shader samples its albedo from `_TextureSample` using **mesh UV0** transformed by `_TextureSample_ST`, and uses `_TextureRamp` for its stylized direct lighting. Its forward pass does support runtime GI/APV keywords, but that is not proof that the lightmapper can extract correct albedo. The shared original material, source shader and atlases were left untouched.

## Rejected direct source-shader duplication (do not use)

First, copied the generated Amplify shader into a new prototype-only shader `TFF_ToonOutline_MetaPilot.shader`, changed only its shader name and appended a simple Meta pass reading the original UV0 atlas. Unity imported the shader reporting 10 passes and no compile messages; however, when applied only during paused Play Mode to the two fixed rock renderers, the rocks became **magenta**. A console warning identified an SRP Batcher/GPU Resident Drawer incompatibility: `_TextureSample_ST` was placed outside `UnityPerMaterial` in the new Meta pass. Moving the property into a matching constant buffer removed that warning but the trial rocks rendered **cyan**, still severely wrong. Matched camera changed ≥12 RGB pixels by **30.831%** in the magenta case and **32.895%** in the cyan case; the Play-only material was restored immediately each time, returning the original image within 0.12–0.13% frame noise. That variant was **rejected and never saved to the scene**.

The rejected shader and unused material are still present as **unreferenced prototype-only test assets** under `MetaPilot`; a guarded Unity deletion attempt was blocked by the Editor safety check. They must not be used as the final GI pilot. Source assets and scene references were not affected. Their files can be removed in a separate explicitly authorized cleanup if desired.

## Accepted variant: reuse all native Toon passes + add one Meta pass

Created the separate, small prototype-only shader:

`Assets/_Game/LightingExperiments/AuthoredCourse/APVTrial/MetaPilot/TFF_ToonOutline_MetaUsePass.shader`

It contains the source shader's original Properties declarations and **nine `UsePass` declarations** referencing the source shader's existing ExtraPrePass, Forward, ShadowCaster, DepthOnly, SceneSelectionPass, ScenePickingPass, DepthNormals, MotionVectors and GBuffer passes. It adds a single `LightMode=Meta` pass that:
- uses Unity URP `MetaInput.hlsl` / `UnityMetaVertexPosition`;
- uses the original UV0 atlas `_TextureSample` and `_TextureSample_ST`, rather than a flat or invented colour;
- fills `MetaInput.Albedo` with that texture RGB and `Emission=0`;
- matches the source shader's `UnityPerMaterial` constant-buffer layout so it remains GPU Resident Drawer / SRP Batcher compatible.

Created `TFF_Atlas_1A_D_MetaUsePass.mat` by copying the original material and assigning the new shader. Only material name and shader GUID differ in the serialized material. Texture atlas, ramp, outline and all other material values remain identical. Unity reports `ShaderHasError=false`, **10 passes**, Forward index **1** and Meta index **9**. In a real Spring first-pad falling approach, paused at the same camera with normal PC postprocessing and user sun, swapping only the two pilot rock materials between original and corrected variant produced:
- **0.135%** of full-frame pixels changed by ≥12 RGB per channel;
- mean absolute RGB difference **0.055**;
- no shader warnings or errors. The compared images remain visually the same in the tested gameplay view.

Evidence: `work/authored-course-phase8-20261112/A05_meta_variant_20261112/A05_usepass_comparison.jpg` and `A05_usepass_metrics.json`.

## Persisted scene-only pilot and independent Play Mode replay

Assigned `TFF_Atlas_1A_D_MetaUsePass.mat` only to these **two** authored-prototype rock renderers, via scene-local prefab overrides:
- `TFF_Rock_Large_03A` at `(-16.310,-0.820,816.720)`;
- `TFF_Rock_Large_03A (3)` at `(16.998,0.570,815.282)`.

Each has exactly one material slot, one mesh submesh, ContributeGI, Receive GI = Light Probes and BlendProbes; source prefab instances remain geometrically and behaviorally unchanged. Unity saved the scene, then its unrelated known font-size rounding on two UI prefab overrides was **surgically reverted** to the exact original values (`89.45`, `135.2`). The final YAML diff against the before-action scene contains **exactly two new `m_Materials.Array.data[0]` overrides**, nothing else. No additional copies of renderers or bake-only proxy meshes were introduced.

After reloading the saved scene from disk, Unity verified **2/2 Meta-variant pilot rocks** with ContributeGI and ReceiveGI=LightProbes, **3 total** scene GI contributors (including one previously existing), **zero** of **184** `TFF_Lotus_*` / `WaterBlock` renderers marked ContributeGI, and no scene dependency on the two rejected shader/material assets.

A second real Play Mode physical Spring approach under the **saved** material configuration confirmed the runtime image again. With the camera paused, switching those two rocks temporarily back to the source material changed **0.158%** of frame pixels ≥12 RGB (mean absolute RGB **0.075**), and restoring the saved Meta material reproduced its initial frame with **0.000%** pixel differences. Unity reported **0** new shader errors/warnings.

Evidence: `A05_meta_material_scene_diff.txt`, `A05_saved_Meta_vs_original.json`, all three `A05_savedMeta_*.png` captures, and `reload_final.csbody.txt`.

## Preservation and next acceptance gates

The original `TFF_CustomToonOutline.shader`, `TFF_Atlas_1A_D.mat`, PC renderer and RP asset, and `APVTrial_LightingSettings.lighting` were not edited. The current prototype still has the local Spring Probe Volume, original user directional-sun Euler `(77.647438,90,90)`, 16-step Spring ray-marched shaft and original production PC RP active. No baked lightmaps or probe data exist; no GI bake ran.

**A05 remains unchecked** until a controlled isolated APV lightmap/probe bake demonstrates that the new Meta pass actually supplies correct atlas colour/albedo and that bounce is acceptable. Then assess whether to expand ContributeGI to other *suitable fixed* terrain/rocks/canopy—not all vegetation indiscriminately. **A06 remains checked** (the two pilot static receivers retain their probe modes). **A04, A07 and D09** remain unverified until baked lighting changes can be compared; **A09** single-scene bake architecture remains prepared, not executed. Do not interpret ShaderHasError=false or realtime-image equivalence as proof of baked indirect colour.

All scripts, original source hashes and screenshot comparisons are under `work/authored-course-phase8-20261112/A05_meta_variant_20261112/`.