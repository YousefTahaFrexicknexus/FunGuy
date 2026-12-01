# FunGuy — Phase 8 A14: expanded APV disk, CPU-buffer, GPU-estimate and streaming audit

**Date:** 2026-11-12, current `Test-Great-Look` branch, `D:/Work/FunGuy`  
**Scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`  
**Status:** **A14 complete as a carefully bounded Editor/Play Mode cost audit.** No new player build, GPU capture, bake, scene/RP change, restart or commit. Unsupported values are explicitly labelled **UNAVAILABLE**. The current **26-cell** Baking Set was already present and is different from the previous accepted **8-cell Spring-only** baseline. This task did not create, modify or accept those extra baked cells.

## Exact disk footprint

Measured seven current actual APV files by filesystem byte count, excluding `.meta` and unrelated resources. Compared against the SHA256-validated previous 8-cell two-rock backup from `work/authored-course-phase8-20261112/A05_green_contributors_20261112/previous_baked_APV_backup`.

| Baked file | Previous 8-cell bytes | Current 26-cell bytes |
|---|---:|---:|
| `BakingSet.CellBricksData.bytes` | 7,248 | 311,616 |
| `BakingSet.CellSharedData.bytes` | 65,536 | 1,376,256 |
| `BakingSet.CellSupportData.bytes` | 2,097,152 | 44,040,192 |
| `BakingSet-Default.CellData.bytes` | 1,048,576 | 22,020,096 |
| `BakingSet-Default.CellOptionalData.bytes` | 1,048,576 | 22,020,096 |
| **Five binary data files** | **4,267,088 (4.0694 MiB)** | **89,768,256 (85.6097 MiB)** |
| `BakingSet.asset` | 11,186 | 25,310 |
| `LightingData-0.asset` | 11,812 | 11,812 |
| **Binary + BakingSet + LightingData** | **4,290,086 (4.0913 MiB)** | **89,805,378 (85.6451 MiB)** |

Binary-only size increased **21.037×** (+**81.5403 MiB**). Seven-file total increased **20.933×**. This is **uncompressed local asset payload**, not actual player download size, runtime CPU RAM, GPU allocations or VRAM residency. Generated build compression/packaging has not been measured. All exact file sizes and SHA256 checks are in `work/authored-course-phase8-20261112/A14_probe_memory_20261112/A14_exact_apv_disk_sizes.json`.

## Bake duration and conventional probe reference

- **Earlier accepted 8-cell two-rock isolated bake:** `AdaptiveProbeVolumes.BakeAsync` launched at 0.82 s and completed at 42.37 s elapsed in its native Editor trace. The A10 report documents the exact settings.
- **Rejected 3-large-Aspen expanded GI trial:** after an apparent stall, Unity eventually reported completion after **1,861.96 seconds (31.03 minutes)**; that data was never accepted and was rolled back to the verified 8-cell set at the time. The current subsequent 26-cell Baking Set is distinct from that rejected trial.
- **Current 26-cell bake duration: UNAVAILABLE.** The existing current files are verified loaded, but there is no trustworthy start/end trace for their original generation in this task. File modification timestamps are not a duration.
- **Traditional (non-APV) light-probe comparable baseline: UNAVAILABLE.** The prototype currently has **0 `LightProbeGroup` components**, `LightmapSettings.lightProbes == null`, and **0** standard lightmaps. It would be incorrect to quote a CPU/GPU cost ratio versus a separately baked conventional probe solution that does not exist. The 8-cell prior APV bake is a real APV-to-APV baseline, not a conventional Light Probe Group baseline.

## Baked cell geometry and a significant mid-course coverage gap

Read actual Unity `ProbeVolumeBakingSet.cellDescs` in the current Editor, not a hand-written expected grid:

- **26 cell descriptors** (8 near the Spring and 18 in a distant high-Z cluster)
- **19,476 bricks**, **1,246,464 declared probe slots** (both about **43×** the earlier 8-cell baseline: 453 bricks/28,992 slots)
- **81 m cell side length**, SH band setting **L1**
- Current cell Z indices are **9, 10, 29, 30, 31 only**.

| Z cell index | Cells | Bricks | Declared probe slots |
|---|---:|---:|---:|
| 9 | 4 | 148 | 9,472 |
| 10 | 4 | 305 | 19,520 |
| 29 | 6 | 7,105 | 454,720 |
| 30 | 8 | 11,271 | 721,344 |
| 31 | 4 | 647 | 41,408 |

**Important rollout warning:** There are **zero baked cell descriptors for Z indices 11–28**, corresponding to world Z **891 through 2349**, a continuous **1,458 m gap** between the two populated cell clusters. The expanded Local Probe Volume itself spans approximately **Z -82 to +2524**, so volume bounds alone do **not** establish baked coverage. Missing cells cannot provide local APV probe indirect lighting in the middle course. Shaders may instead use fallback spherical harmonics; this does not imply the level goes physically unlit. This is a **verified baked-data coverage gap**, not a verified visible flicker/leak. Do not check A15 full-course/boundary acceptance or present the existing 26-cell data as continuous coverage.

The current set contains one `ProbeVolumePerSceneData` and `HasBeenBaked=True`; Unity's runtime accepts all existing cells. Correcting the missing region will require separately planned source-geometry/probe-placement/bake work and a new validation, **not** simply increasing the Local Probe Volume bounding box again.

## Real Play Mode residency and streaming state

The current production PC RP contains:
- `m_LightProbeSystem=1` — APV enabled
- `m_ProbeVolumeMemoryBudget=1024` — runtime enum reports **MemoryBudgetMedium**; do not casually interpret enum token 1024 as a measured MiB allocation
- `m_ProbeVolumeBlendingMemoryBudget=256`
- `m_SupportProbeVolumeGPUStreaming=0`
- `m_SupportProbeVolumeDiskStreaming=0`
- `m_ProbeVolumeSHBands=1` — L1

Three direct native Unity `ProbeReferenceVolume` state snapshots during Play Mode (scene start, warmed game, physically staged Spring first-pad approach) returned the **same**:

- `DataHasBeenLoaded()=true`, `isInitialized=true`, **1** registered scene-data component
- **26/26** tracked cells flagged loaded, `m_LoadedCells.size=26`
- `m_ToBeLoadedCells.size=0`, `hasUnloadedCells=false`
- `gpuStreamingEnabled=false`, `diskStreamingEnabled=false`

Thus **all 26 cells are resident according to Unity's APV loader**, even when the Game camera/player is near the first Spring pad and cannot see the distant group. This is not distance-based cell streaming. It is an actual potential **scalability cost** of expanding the current one-scene bake; the 26-cell split itself does not guarantee partial residency.

## Approximate GPU resources, directly reported

`ProbeReferenceVolume.GetVideoMemoryCost()` returned **103,446,936 bytes (98.6547 MiB approximately)** in the Editor and the same estimate at scene start, warmed Play Mode and first Spring approach. The package implementation sums estimated pool, index, cell-index, blending-pool and temporary-location resource sizes. The estimate need not correlate linearly with the file bytes or mesh count; the medium-preset pool can allocate budgeted resources.

**Actual discrete GPU VRAM residency, GPU busy-frame timings, peak runtime GPU allocations and standalone player VRAM: UNAVAILABLE** (not measured via a Windows player/GPU profiler). Do not cite 98.65 MiB as a profiler-confirmed hardware VRAM sample. A new Windows build was intentionally not made.

## CPU native-buffer calculation and Editor-level memory context

In Play Mode, enumerated all 26 already-loaded `ProbeVolumeBakingSet.GetCellData(id)` instances and their created `NativeArray<T>` properties and scenario buffers. Excluded compiler-generated backing fields to avoid double-counting the same buffers. The aggregate across **234 created arrays**, 0 inaccessible types, is **67,748,160 bytes (64.6097 MiB)** of counted typed-array payloads (bricks, SH data, probe positions, offsets, validity and support). Breakdown:

| APV native array family | Bytes |
|---|---:|
| Brick data | 311,616 |
| Offset vectors | 16,515,072 |
| Probe positions | 16,515,072 |
| Per-probe touchup interaction | 5,505,024 |
| Per-probe validity | 5,505,024 |
| Validity neighbour mask | 1,376,256 |
| Default L0/L1 SH (ushort buffer) | 11,010,048 |
| Default L1 SH green/red channel data | 5,505,024 |
| Default L1 SH blue/red channel data | 5,505,024 |
| **Counted native-array payload sum** | **67,748,160 (64.6097 MiB)** |

This is a **source-data native buffer inventory**, not a direct measurement of process resident RAM nor an exhaustive APV allocation total. It excludes object/dictionary/allocator overhead, RP pool/index CPU caches, Unity Editor, engine and build packaging. See `A14_cell_native_buffer_estimate.txt` and source script `A14_loaded_native_probe_buffers.csbody.txt`.

`UnityEngine.Profiling.Profiler` returned whole-Editor-plus-Game **total allocated 1.839–1.887 billion bytes** across warm-up snapshots and **total reserved 2,434,383,872 bytes**. These numbers include the entire Unity Editor/loaded game and cannot be assigned to APV; no before/after equivalent-scene traditional-probe comparison exists. Managed `Process.PrivateMemorySize64` was invalid (reported 0) via the Unity bridge and is excluded as a runtime metric.

**Actual APV-attributable process working-set RAM, standalone peak RAM and conventional-probe RAM comparison: UNAVAILABLE.** No unsupported numerical claim is made. The 64.61 MiB native payload and 98.65 MiB GPU-resource estimate are useful **planning proxies**, not substitutes for a verified player capture.

## Decisions and next safe follow-up

1. **A14 audit gate complete** with exact APV disk bytes, 8-cell historical bake time, rejected Aspen bake time, 26-cell current cost, real loaded 26/26 residency, disabled streaming state, counted native buffer payload, GPU estimate, and explicit missing baseline/player timings. No bake, build or RP configuration change was required.
2. **A15 is not accepted.** Before rolling full-course lighting out, resolve the 1,458 m missing APV cell corridor and verify adjacent-section boundaries; the existing enlarged volume is insufficient. Do not trigger a large re-bake or blindly enable streaming without a scoped plan and validation.
3. **A05/D09 remain open** for artistically visible green indirect lighting on the neutral rock/character. Previous big Aspen rebake was costly; do not repeat unchanged.
4. **GPU/CPU hardware profiling remains gated** by the established rule requiring explicit permission before creating a Windows player build. In a later isolated test, validate whether a streamed APV configuration can reduce **actual loaded cells** and memory without probe popping; do not turn on flags blindly in the active PC RP.
5. An independent, safe next step is **V01** (audit current Volume / camera grading precedence) while the APV quality gate awaits further art/bake decisions.

## Integrity and evidence

After the runtime snapshots, exited Play Mode. Final Unity read reported **clean Edit Mode**, original active PC RP, no running bake, `HasBeenBaked=True`, sun Euler `(77.6474,90,90)`, Spring volumetric shaft steps=16, and unchanged existing expanded volume size `(98.22,283.93,2606.82)`. SHA256 checks for all seven protected original scene/RP/Quality/Graphics/BakingSet/Frog/Lotus files **passed** against start-of-A14 hashes.

All numeric data/scripts are in `work/authored-course-phase8-20261112/A14_probe_memory_20261112/`:
- `A14_exact_apv_disk_sizes.json`
- `A14_baked_cell_inventory.txt`
- `A14_runtime_readouts.txt`
- `A14_cell_native_buffer_estimate.txt`
- `A14_read_editor_probe_setup.csbody.txt`
- `A14_runtime_snapshot.csbody.txt`
- `A14_loaded_native_probe_buffers.csbody.txt`
- `source_baselines.json`

No scene, prefab, RP, Quality Settings, bake, Windows build, user sun, shader or gameplay behaviour was modified.


