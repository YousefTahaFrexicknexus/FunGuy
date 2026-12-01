# FunGuy — Phase 8 A10: Verified Single Scene APV bake record

**Date:** 2026-11-12  
**Scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`  
**Branch:** `Test-Great-Look`  
**Status:** **A10 complete** for the first **successful, controlled two-rock APV probe bake**. The unsuccessful-to-verify 3-Aspen extension is excluded from this baseline. **A05 green bounce, A07 dynamic player response and D09 visual acceptance remain open.**

## Successful controlled bake (source of truth)

The first APV bake was started through Unity's native `AdaptiveProbeVolumes.BakeAsync()` under the isolated, APV-enabled trial render pipeline, with **Single Scene** baking set `APVTrial_SpringSingleScene_BakingSet.asset` containing only authored prototype scene GUID `87a627f881c83ef42b018f3306568312`.

The saved `bake_trace.csv` records `BakeAsync_True` at 0.82 s and `bake_stopped` at **42.37 s** (elapsed since the guarded trial activation); status says `FINISHED launched=True restoredProductionRP=True HasBeenBaked=True error=`. There are **8 baked APV cells** in the verified set, with **one** `ProbeVolumePerSceneData` in the saved prototype scene and `LightingData-0.asset` attached. No conventional lightmaps were generated (`LightmapSettings.lightmaps.Length=0`), as the trial was probe-only.

**Authoritative evidence:** `work/authored-course-phase8-20261112/A05_APV_real_bake_20261112/bake_trace.csv`, `bake_status.txt`, `bake_scene_intended_diff.txt`, `reload_validate_bake.csbody.txt`, `A05_APV_source_comparison.json`. The editor was reopened again after its later stalled green-canopy trial; restored scene verified with **3 GI contributors (2 fixed rocks + 1 preexisting), 0 static Aspens, 0 static lotus/water**, one `ProbeVolumePerSceneData`, `HasBeenBaked=True`, no active bake, and the original production PC RP selected.

## Settings captured

- **Local Probe Volume:** `APVTrial_SpringLocalVolume` at world `(0,12,816)`, size `(60,36,88)`, enclosing the first Spring path (X -30..30, Y -6..30, Z 772..860).
- **Bake mode:** dedicated trial Lighting Settings `APVTrial_LightingSettings.lighting`; baked GI enabled, `MixedLightingMode.IndirectOnly` (Baked Indirect). One active `Mixed` directional sun retained realtime `Soft` shadows, strength **0.35**, Euler `(77.647438,90,90)`.
- **Baking set:** `singleSceneMode=1`, one prototype scene; `bakedMinDistanceBetweenProbes=1`; scene probe offset zero. `enableDilation=0`, `useVirtualOffset=1`; no scenario switching (Default).
- **Progressive GPU lightmapper-related serialized settings:** `m_BakeBackend=2`, `m_PVRDirectSampleCount=32`, `m_PVRSampleCount=512`, `m_PVREnvironmentSampleCount=256`, `m_LightProbeSampleCountMultiplier=4`, `m_PVRBounces=2`, `m_PVRMinBounces=2`, `m_BakeResolution=40`. These are recorded serialized values, not a claim that every value controls the APV-specific probe solver identically.
- **Eligible GI contributors:** two immobile Spring rock LOD renderers with prototype-only Meta-capable atlas materials, plus one preexisting static contributor. The moving runner, lotus pads and water are excluded.

## Generated output (exact verified on-disk bytes)

| File | Bytes |
|---|---:|
| `APVTrial_SpringSingleScene_BakingSet.CellBricksData.bytes` | 7,248 |
| `APVTrial_SpringSingleScene_BakingSet.CellSharedData.bytes` | 65,536 |
| `APVTrial_SpringSingleScene_BakingSet.CellSupportData.bytes` | 2,097,152 |
| `APVTrial_SpringSingleScene_BakingSet-Default.CellData.bytes` | 1,048,576 |
| `APVTrial_SpringSingleScene_BakingSet-Default.CellOptionalData.bytes` | 1,048,576 |
| **Five APV binary files total** | **4,267,088 bytes (4.069 MiB)** |
| `LightingData-0.asset` | 11,812 |
| `APVTrial_SpringSingleScene_BakingSet.asset` | 11,186 |
| **Binary + Lighting Data + Baking Set** | **4,290,086 bytes (4.091 MiB)** |

The counted total excludes `.meta` files, source geometry/texture assets, compressed build data, runtime allocations and any cache; do **not** present it as measured VRAM. No Windows player build or GPU residency measurement has been performed. Track player VRAM/RAM separately in A14.

## Live loaded-data and visual interpretation

In a real first-pad Rigidbody approach and a true post-bounce apex, the PC trial pipeline was temporarily selected with the same camera and normal postprocessing. After warm-up, `ProbeReferenceVolume.enabledBySRP=true`, `DataHasBeenLoaded()=true`, one scene-data registration and `hasUnloadedCells=false`. The original PC pipeline was restored after each A/B comparison. The output was visually very similar to the unbaked source: **0.200% of full-frame pixels changed ≥12 RGB at the approach; 0.154% at the apex**. This **passes A10's bake success, time and output-size recording**, not the stronger A05/D09 green-bounce quality gate.

## Distinct later Aspen trial (do NOT substitute)

The attempt to add three large static Aspen LOD0 meshes caused an extended `BakeAsync` run that stopped after **1,861.96 seconds** (≈31.0 minutes), far beyond the successful 42.37-second baseline. Although Unity ultimately logged `FINISHED...HasBeenBaked=True` and restored the source RP, the experimental foliage data **was not independently validated** and was already rejected/recovered via backups. The **previous successful two-rock scene, 14 Baking Set/APV files and original Quality Settings** were restored byte-for-byte. The active scene was subsequently reloaded and verified clean, showing exactly the original 3 GI contributors. Do **not** treat the long Aspen bake as an accepted result or repeat it unchanged.

**Next:** A11 probe-coverage diagnostics, then A12 moving runner against a URP Lit control where feasible; A05 should use a much smaller green surface and a limited bake scope before expanding.
