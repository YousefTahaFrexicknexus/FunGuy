# FunGuy — Phase 10 G02 Aspen LOD threshold audit and controlled Spring tests

**Date:** 2026-11-15  
**Branch / Unity:** `Test-Great-Look` / 6000.3.9f1 DX12 Editor  
**Test scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`  
**Result:** **G02 threshold pilots inconclusive for meaningful performance gains; no change accepted or persisted.** All temporary Play-only LODGroup settings were restored; saved scene's grass/coin shadow optimizations, APV bake and original production assets retained.

## Start state

Resumed after completing G01 PC Editor inventory + native URP overdraw (`Docs/FUNGUY_AUTHORED_COURSE_PHASE10_G01_NATIVE_OVERDRAW_OPTIMIZED_20261115.md`). Existing scene-specific coin prefab and profile remain assigned, grass shadows saved Off. No changes made to the separate original streamed gameplay scene or PC RP asset.

Prior G02 trials (`Docs/FUNGUY_AUTHORED_COURSE_PHASE10_G02_COIN_SHADOW_LOD_TRIALS_20261115.md`) forced 25–49 Aspen trees to the **lowest LOD** at 30–220m. They changed 0.44–20.14% of beauty pixels; in the farther two trials SetPass increased (+13/+14). Those results were rejected. This new run tries **smaller natural LOD transition changes**, not forced lowest LOD.

## Current Aspen LOD source inventory

On the saved authored course:
- **722** `LODGroup` components in `AuthoredEnvironment`.
- **342** named `TFF_Aspen_Tree...`; **178** have three or more LOD levels.
- Samples show `fadeMode=CrossFade`, with all levels using shared `TFF_Atlas_1A_D/Toon/TFF_CustomToonOutline` and `TFF_Atlas_Vegetation_1A_D/Toon/TFF_CustomToonVegetation` materials, not new per-level shader instances.
- One representative 3-level large Aspen: LOD0 **2,858 triangles, casts shadows On**, LOD1 **2,020 triangles, casting Off**, LOD2 **1,208 triangles, casting Off**; first relative height threshold approximately 0.498 and middle threshold 0.148, last/culling threshold approximately 0.0048.
- Other 3-level Aspen mesh sample: LOD0 2,044 triangles, LOD1 1,416, LOD2 652; casting On only at LOD0.
- Example two-level small Aspen: 1,136-triangle LOD0 (casting On), 792-triangle LOD1 (casting Off); LOD0 threshold approximately 0.446 and last/culling threshold approximately 0.0044.
- These are **sampled mesh index-count triangles**, not whole-frame `UnityStats.triangles`. Actual active LOD selection is owned by Unity's camera/LOD rendering system. Any speculation about GPU Resident Drawer refresh or culling is unverified.

## New reversible A/B tests

Used actual game camera in SpringMain Play start, player Z815, camera Z807, APV loaded and scene clean. Time scale was temporarily set to 0 for static matched camera while background GameView rendered. Before each trial captured a baseline screenshot, kept all objects/materials visible, changed only the `LODGroup.GetLODs()[1].screenRelativeTransitionHeight` of selected **three-or-more-level** Aspen groups, called `LODGroup.SetLODs`, measured **three** `UnityEditor.UnityStats` snapshots and took camera screenshot. Original per-group transition thresholds stored as float-roundtrip strings alongside Editor instance IDs in `SessionState`, then restored exactly using `SetLODs`.

| Trial | Filtered visible-range 3+ Aspen groups | LOD1 transition threshold | Editor draws | Editor SetPass | Submitted triangles | Image pixel difference ≥12 RGB |
|---|---:|---:|---:|---:|---:|---:|
| Baseline Spring Z815 | — | existing ~0.146–0.148 | **535** | **242** | **859,024** | — |
| Distant mild | 18, forward 80–220 m | **0.18** | **535** | **242** | **859,024** | **0%** (pixel-identical) |
| Distant stronger | Same 18 | **0.30** | **535** | **242** | **859,024** | **0%** (pixel-identical) |
| Nearer mild | 12, forward 20–100 m | **0.22** | **535** | **242** | **859,024** | **0.0003%** (one pixel) |

Both restored reference screenshots were **pixel-identical** with their respective baselines. All modified groups were restored, no missing group IDs; the scene never became dirty. `Renderer.isVisible` was true for each of the 12 near frustum candidates, but that does **not** guarantee a particular LOD contributes pixels in the gameplay camera.

**Interpretation:** This range of threshold adjustments did **not** yield geometry or submission savings in the sampled frozen camera. Potential explanations include no actual automatic LOD switch at these thresholds/view, occlusion/culling, or an unsupported runtime LOD refresh path, but **none are proven**. An unchanged `UnityStats` value is not evidence that aggressively adjusting thresholds is safe in motion. Do not persist these ineffective changes just to claim optimization.

**Evidence files:**
- `work/authored-course-phase10-g02-lod-threshold-20261115/G02_Spring_AspenThreshold_EditorStats.csv`
- `G02_Spring_Z815_Base.png`, `G02_Spring_Z815_AspenLOD1Threshold018.png`, `G02_Spring_Z815_AspenLOD1Threshold030.png`, `G02_Spring_Z815_Restored.png`
- `G02_Spring_Z815_Near20to100_Base.png`, `G02_Spring_Z815_Near20to100_Threshold022.png`, `G02_Spring_Z815_Near20to100_Restored.png`
- `G02_Spring_Aspen_Threshold_AB_Contact.jpg`, `G02_Spring_Aspen_Threshold_AB_Metrics.json`, `G02_Spring_NearThreshold_AB_Contact.jpg`, `G02_Spring_NearThreshold_AB_Metrics.json` and their reproducible analyzers.

## G02 next step and acceptance

**G02 remains unchecked.** Rather than increasing LOD thresholds blindly, first verify **which LOD is actually rendered** during fastest camera movement (G03) and whether GPU Resident Drawer/SRP Batcher refreshes LOD selection after runtime `SetLODs` (G07). Use Frame Debugger or native render stats to distinguish active near/mid/far Aspen mesh draws. If a real scene-specific lower-detail mesh/threshold offers measured savings **without composition/popping or more SetPass**, save it into the dedicated test scene and validate by reopening and running the complete scene. Preserve the already accepted grading, APV, terrain, water and foliage silhouettes.

**Final editor:** Original authored scene clean Edit Mode, 18 roots, 15 fixed authored segments, all previous LOD thresholds restored (both SessionState backup keys erased), zero console errors/warnings, native debug Off; Play exited with timescale1 and runInBackground false. **No build, no Git commit, no permanent render/scene changes in this G02 investigation.**
