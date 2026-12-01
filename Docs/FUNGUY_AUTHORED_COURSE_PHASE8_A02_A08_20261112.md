# FunGuy — Phase 8 A02 verified / A04 prepared / A05–A07 audited / A08 placed

**Date:** 2026-11-12  
**Project:** `D:/Work/FunGuy` — `Test-Great-Look`  
**Isolated scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`  
**Original pipeline:** `Assets/Settings/PC_RPAsset.asset`  
**Trial pipeline:** `Assets/_Game/LightingExperiments/AuthoredCourse/APVTrial/APVTrial_PC_RPAsset.asset`

**Results:** **A02 PASS** — actual gameplay-camera APV-enabled pipeline verified and restored; **A04 PARTIAL** — trial Baked Indirect settings prepared but no GI bake; **A05 PARTIAL** — static contributor/Meta-pass audit, no objects marked static; **A06/A07 preliminary** — relevant shader GI paths inspected but no baked probe reception proven; **A08 PASS** — local Spring APV volume placed and verified, no bake; **A09 PARTIAL** — one-scene/one active sun bake architecture confirmed, but no bake performed. No Windows build, GI bake, restart, Git commit, production quality change, or source shader edit.

## A02 — APV actually rendered by the Spring gameplay camera

The APV-only clone `APVTrial_PC_RPAsset.asset` has `m_LightProbeSystem=1` (Adaptive Probe Volumes); the source `PC_RPAsset.asset` retains `m_LightProbeSystem=0` (Light Probe Groups). The renderer list points to the independent prototype renderer asset created in A01.

An initial temporary Play Mode switch to the clone produced render-pipeline events, but **none from the target gameplay camera** because the launch `SlingShotCamera` was active. That first run is discarded as A02 gameplay-camera evidence, although its automatic rollback succeeded.

The actual Spring first-pad approach was then staged with the existing physical Rigidbody-based developer start. Its output confirmed the real `Camera` was active at approximately `(4.30,9.05,804.47)`; player was falling toward the first Spring pad at `(3.800,3.822,812.631)`. No production object/asset was saved by staging.

A temporary **Editor Play Mode-only** `QualitySettings.renderPipeline` override selected the cloned pipeline while a `RenderPipelineManager.beginCameraRendering` listener recorded real camera renders. A self-removing `EditorApplication.update` callback restored the original pipeline after the earlier of 24 target events or a 3.2-second failsafe. This was **not** a committed quality change, scene bootstrap or retained runtime toggle.

- Total render-pipeline callback events: **48**.
- Actual `Camera` / `CameraType.Game` events: **24**.
- **24/24** actual gameplay-camera events observed both `QualitySettings.renderPipeline` and `GraphicsSettings.currentRenderPipeline` equal to the trial APV clone; renderer type `UniversalRenderer`.
- After capture: **restored=true**, callback failure string empty, `scene.isDirty=false`; source RP selected for Graphics and Quality again.
- A screenshot was captured during the temporary APV pipeline selection. Its FPS overlay is a transient editor reading and **not valid GPU or APV-performance evidence**, especially during pipeline switching/shader warmup.
- Console error/warning query returned zero entries after the test.
- SHA256 before/after matched for **both** `ProjectSettings/QualitySettings.asset` and `ProjectSettings/GraphicsSettings.asset`, source PC RP/renderer, original isolated scene, and trial RP assets at the end of A02.

This demonstrates the trial **pipeline** ran on the real gameplay camera. It **does not** demonstrate probe sampling or bounced light: no APV bake/data existed at that point.

**Evidence:** `work/authored-course-phase8-20261112/A02_live_camera_test/`: `A02_live_GameCamera_capture.csv`, `A02_first_attempt_launch_only.csv` (discarded for camera verification), `A02_APV_active_GameCamera.png`, `A02_APV_active_preview.jpg`, `A02_spring_approach_status.txt`, `baseline_hashes.json`, the self-restoring capture script, and camera discovery trace.

## A04 — Mixed Baked Indirect set in the *trial* lighting asset (not yet baked)

The prototype's actual active directional sun was already `LightmapBakeType.Mixed`, soft shadows, shadow strength **0.35**, and original Euler **(77.647438,90,90)**. Its GameObject is scene-local, not a source-prefab edit.

Only `APVTrial_LightingSettings.lighting` changed: `mixedBakeMode` from `Shadowmask` to `IndirectOnly` (Unity's **Baked Indirect** mode), with `bakedGI=true`, `realtimeGI=false`. This was a direct isolated asset edit, not a prototype scene/save or original PC pipeline edit. No bake was started; the original PC RP remains active, so there is **no verified baked bounce** and direct-shadow behaviour under baked probes remains to validate. Leave **A04 unchecked** until actual baked indirect and realtime shadow-map behaviour are compared.

**Evidence:** `work/authored-course-phase8-20261112/A04_baked_indirect_preparation/` includes prechange asset backup and checksums; only the dedicated trial lighting-settings asset hash changed.

## A05–A07 — GI contributors and receiver feasibility

Edit Mode inventory found **192 renderers overlapping Spring world Z760–875**; **189** belong to the fixed `AuthoredEnvironment` root, plus two decorative sunshaft meshes and the main volumetric shaft. **Zero** of those renderers are currently marked `StaticEditorFlags.ContributeGI`. A tighter fixed-geometry audit (Z780–850, with renderer bounds overlap) identified **14 rock/slab renderer candidates**, **2 PlayerPath ground renderer candidates**, and **31 Aspen LOD0 renderer candidates**, plus **6 dynamic/water-plant-like objects** to exclude until independently verified. These are **candidate counts**, not a complete approved static selection; several visible items are large scaled source prefab instances.

The current typical source `Toon/TFF_CustomToonOutline` material reported `Material.FindPass("Meta")=-1`, so its colour contribution in the lightmapper must be checked before relying on it. However its **actual compiled shader source** contains `SAMPLE_GI`, `SAMPLE_SH`, and a `PROBE_VOLUMES_L1/L2` branch calling `SampleProbeVolumePixel`; therefore lack of a Meta pass does **not** imply its runtime APV *receiving* code is absent. The representative URP/Lit PlayerPath does expose a Meta pass, but the sampled PlayerPath renderer was inactive in this Edit Mode audit, so its suitability as the main GI authority is not yet established. Existing mesh UV2 data is present on sampled rocks/trees but does not itself prove correct reflected colour.

No `ContributeGI` flags, scene prefab overrides, material overrides, Receive GI settings, or source shader edits were applied. **A05/A06/A07 stay open**. Next select only immobile, prototype-owned terrain/rocks/suitable canopy, preserving moving runner, lily pads, active game controls and water; then verify baking/receiving on a small representative test before scaling across the course.

**Evidence:** `work/authored-course-phase8-20261112/A05_staticGI_audit/`: `spring_renderer_inventory.tsv`, `root_counts.txt`, `candidates_quality.txt`, and corresponding read-only inspection scripts.

## A08 — Local APV volume saved and verified

Created exactly one Unity-native scene object:
- **Name:** `APVTrial_SpringLocalVolume`
- **Component:** `UnityEngine.Rendering.ProbeVolume`
- **Mode:** `Local` (value 2, not global)
- **World position:** `(0,12,816)`
- **Volume size:** `(60,36,88)`
- **Bounds:** min `(-30,-6,772)`, max `(30,30,860)`
- **Overrides subdivision levels:** disabled; standard renderer filters retained.

The bounds contain **6/6 representative points** spanning the physical approach, real bounce apex, camera approach, lane, contact and Z800 seam. The authored fixed-course prototype scene was saved and reloaded cleanly. The probe object is scene-local and does not alter the retained source PC RP, lighting material, beam size, or sun. This is an APV preparation object; **no probe samples or indirect light have been baked yet**.

Unity's scene saver again normalized two unrelated prefab UI font-size overrides (`89.45→89` and `135.2→135.65`). Both were restored from a pre-action scene backup, and a fresh YAML diff confirms the only remaining scene differences are the new `GameObject`, `ProbeVolume`, `Transform`, and the root reference. Reload confirmed the volume still exists with correct mode/size/position and the scene is not dirty. **A08 passes its spatial coverage check**.

**Evidence:** `work/authored-course-phase8-20261112/A08_spring_apv_volume/`: full scene backup, before/after YAML diffs, original saved-but-UI-normalized copy, UI-only correction script, and bounds/reload verification.

## A09 — Single-scene bake architecture (prepared; not executed)

The prototype currently has **one loaded scene**, `MushroomRunnerAuthoredCoursePrototype.unity`; its authored environment is instantiated as prefab objects within that scene. Two directional lights exist, but **only one is active and enabled** (user's sun, Mixed, 77.647438/90/90). The other is disabled (Realtime, alternate angle). The scene points to the dedicated trial Lighting Settings, and Unity's GI workflow is **OnDemand**. There are **zero current baked lightmap textures**, and `Lightmapping.isRunning=false`.

The appropriate initial test is an **isolated single-scene APV bake**, using only the active scene's sun and static contributors. Do not bake separate streamed prefab blocks as though they are automatically additive scenes; if sections later become separately loaded Unity scenes, establish an explicit APV Baking Set containing those scenes and manage one authority for their shared sun and probe data. No Baking Set was created and no bake performed, so **A09 remains open** until the actual bake scope/path is verified.

**Evidence:** `work/authored-course-phase8-20261112/A09_bake_architecture/A09_scene_bake_audit.csbody.txt` and live Editor interrogation.

## Current preservation and next step

- Saved Spring raymarch shaft: **16 samples**, preserved.
- User directional-sun angle: **(77.647438,90,90)**, preserved.
- Active/current PC RP: **original production `Assets/Settings/PC_RPAsset.asset`**, preserved.
- Both project Graphics/Quality settings: **unchanged**.
- Original `MushroomRunnerGameplay.unity`: not edited.
- Only intended durable changes: **trial Baked Indirect Lighting Settings** and **prototype-only native APV volume**, plus documentation/checklist.
- No GI bake, build, restart, commit, source material override, or permanent Editor runtime tool.

**Next executable work:** choose a small eligible fixed-surface GI contributor pilot for **A05** (with proven GI Meta/albedo behavior) and a static receiver configuration for **A06**, without marking reactive objects static. Real runner/APV reception **A07** and completed Baked Indirect **A04** require actual probe data after a controlled bake. Do not claim green bounced lighting is solved until that comparison exists.