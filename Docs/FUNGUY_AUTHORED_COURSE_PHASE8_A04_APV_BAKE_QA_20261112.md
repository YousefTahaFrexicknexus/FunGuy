# FunGuy — Phase 8: Spring APV bake, A04 shadow verification and A05/A07 visual limits

**Date:** 2026-11-12  
**Project:** `D:/Work/FunGuy`, branch `Test-Great-Look`  
**Only baked scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`

**Verdict:** **A04 PASS**: Mixed Baked Indirect probe data generated, loaded by the real Spring Game camera, and realtime sun/shadow appearance preserved. **A05 OPEN**: two-rock Meta-input pilot bakes, but the resulting indirect bounce is far too subtle to approve visible green reflected light. **A07 OPEN**: actual moving-runner probe response is not independently established. **D09 OPEN**: green bounce and intended aesthetic still unverified. A09 remains complete. No Windows player build, source-prefab or production URP edit, restart or commit.

## Isolated bake preparation and result

Before baking, backed up the prototype scene, trial Lighting Settings and Baking Set, quality setting and PC renderer; recorded SHA256 hashes for eleven protected files under `work/authored-course-phase8-20261112/A05_APV_real_bake_20261112/source_baselines.json`.

Strict runtime preflight verified one active authored prototype scene, one native local APV volume, one Single Scene Baking Set with exactly that scene GUID, one enabled directional sun, `IndirectOnly` (Baked Indirect), two Meta-capable static rock contributors and one prior GI contributor, **zero** static Lotus or Water objects, trial URP clone ready, and the production PC RP initially selected.

Temporarily selected the **isolated APV-enabled URP clone** via `QualitySettings.renderPipeline` in the Unity Editor, registered an automatic restoration callback, then called Unity's `AdaptiveProbeVolumes.BakeAsync()`. The async job **succeeded** in about **42.37 seconds** (from the captured bake trace), with **no job error**. The restoration callback set the original PC pipeline and the Bake Set reported `HasBeenBaked=true`.

New output files were generated only under `Assets/_Game/LightingExperiments/AuthoredCourse/APVTrial/`: `APVTrial_SpringSingleScene_BakingSet-Default.CellData.bytes` and `CellOptionalData.bytes`, `CellBricksData.bytes`, `CellSharedData.bytes`, `CellSupportData.bytes`, and `LightingData-0.asset` (with their Unity .meta files). The Baking Set now serializes eight cell descriptions. These assets are expected and intentionally retained.

The Unity bake inserted **one** scene-root `ProbeVolumePerSceneData` referencing the trial Baking Set and a `LightingDataAsset` reference. Saved the prototype scene, then corrected Unity's unwanted rounding of two unrelated prefab UI font size overrides back to their original exact values (`89.45`, `135.2`). The final scene YAML diff contains **only** the intended Lighting Data reference, the single `ProbeVolumePerSceneData` root/Transform and APV cached transform/hash state. It does not contain any unrelated UI changes. After reloading the on-disk scene, `HasBeenBaked=true`, exactly one scene-local `ProbeVolumePerSceneData`, clean scene, original sun angle and 16-sample shaft were independently reconfirmed.

**No traditional lightmaps were generated** (`LightmapSettings.lightmaps.Length=0`), which is consistent with this specific probe-only APV test, not evidence of a failed bake.

**Evidence:** `bake_status.txt`, `bake_trace.csv`, `source_baselines.json`, `bake_scene_intended_diff.txt`, and `reload_validate_bake.csbody.txt` under `work/authored-course-phase8-20261112/A05_APV_real_bake_20261112/`.

## A04 — Mixed sun and Baked Indirect verification

The source-owned directional sun remains `LightmapBakeType.Mixed` with **Soft** shadows and strength **0.35**, retaining the user Euler `(77.647438,90,90)`. The dedicated trial `APVTrial_LightingSettings.lighting` remains `MixedLightingMode.IndirectOnly`, bakedGI enabled. After the successful bake, the sunshaft still renders with the original saved 16 samples. The production PC RP source asset and renderer remained byte-for-byte unchanged.

In real Spring Play Mode with the moving Rigidbody physically staged to the first-pad approach, a native Unity Game camera was frozen at `(4.300,8.960,804.497)`. The Game camera captured original PC pipeline, APV-enabled trial pipeline, and restored source pipeline views at the identical pose. A second test resumed real physical motion through one `PlayerBounced` event (**1 bounce, 0 failure**) and froze at the genuine first post-bounce apex, player `(3.800,1.649,816.765)`, camera `(4.310,5.844,807.905)`, then repeated the same fixed-camera three-way comparison.

**Essential runtime APV verification:** after setting trial RP, its initial frame reported `ProbeReferenceVolume.enabledBySRP=false` and `DataHasBeenLoaded=false` while pipeline initialization was pending. After subsequent Game-view frames, both became **true**, `perSceneDataList` had one registered prototype entry, and `hasUnloadedCells=false`. The APV screenshots used for final comparison were captured only after that loaded-state confirmation. This is important; an immediate shot after RP switching cannot prove probe contribution.

The shaft remained visible and the sunlit/shadowed Spring composition intact during trial APV rendering. The direct shadows remained realtime by configuration; their observed appearance did not disappear or become washed out. This passes **A04**'s defined *bake and shadow-continuity test*. It does **not** mean the green-bounce artistic target has been achieved.

## A05/A07 visual A/B outcome — technically working but too subtle

Matched A/B snapshots under baked original versus baked APV trial, at the same paused actual gameplay camera:

| View | Source PC vs APV, pixels differing ≥12 RGB | Source PC vs source-restored baseline | Central lane difference ≥12 RGB |
|---|---:|---:|---:|
| Physical first-pad approach | **0.200%** | 0.143% | **0.109%** (source-restored 0%) |
| Actual first post-bounce apex | **0.154%** | 0.130% | **0.061%** (source-restored 0%) |

The small but nonzero central-lane changes occurred with baked probe data actually loaded, while restored source screenshots matched exactly in those scene ROIs. Nevertheless, the whole-frame effect is almost imperceptible. **Do not claim meaningful green indirect light or a convincing change on the player**. Baked cells existing and `DataHasBeenLoaded=true` establish correct loading, not the independent shader response of each dynamic character/prop.

The current pilot has only two static Toon-atlas rocks with its separate correctly compiling Meta material and one other prior static contributor. There are no green floor/canopy contributors yet. A05's artistic completion condition remains **open**; the likely next controlled step is to select a small number of **genuinely immobile, prototype-owned green ground/canopy surfaces** with correct Meta albedo, test them as ContributeGI, and repeat the same baked-probe A/B; never mark the lily pads, moving scenery, water, or player static. Do not blanket-enable all tree/grass GI or add duplicate renderer proxies without cost/behaviour checks. A07's test of changing probe reception during real dynamic movement is also **open**.

**Evidence:** `A05_APV_source_comparison.json`, `A05_APV_side_by_side.jpg`, `A07_apex_APV_source_metrics.json`, `A07_real_apex_apv_3way.jpg`, the original/loaded APV/source-restored PNG screenshots, `physical_approach_status.txt`, `APV_real_apex_status.txt`, and `APV_approach_to_real_apex_trace.csv`.

## Preservation / cleanup

The temporary quality override required an additional **File → Save Project** after callback restoration to flush the original source RP GUID back to `ProjectSettings/QualitySettings.asset`. The final file matches its backed-up pre-bake version **byte-for-byte** (SHA256 `CD82D2830F2E39C73EBC0FBF50386EEFF04FDB6BA330150AE2FA43F985AD5443`). `ProjectSettings/GraphicsSettings.asset`, the original `PC_RPAsset.asset`, `PC_Renderer.asset`, trial Meta shader/material, trial LightingSettings, and original `MushroomRunnerGameplay.unity` also match their preflight SHA256. The only persistent asset changes are exactly the intended baked prototype scene references, Baking Set and newly generated APV data.

After the two Play Mode comparisons, Unity exited Play Mode and the original PC RP was restored and saved. No player build, production scene change, source shader/prefab edit, quality tweak, editor restart or Git commit occurred.

**Next actionable A05 work:** controlled green static-surface eligibility and Meta albedo selection, followed by one targeted APV rebake and real runner/shaft A/B comparison. Continue preserving the user sun orientation and the Spring shaft.
