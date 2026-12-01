# FunGuy — Phase 8 A11: baked APV probe coverage and validity debug

**Date:** 2026-11-12  
**Scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`  
**Branch:** `Test-Great-Look`  
**Status:** **A11 diagnostic inspection completed.** The already-accepted two-rock APV bake covers the first Spring approach, bounce apex, both lateral lanes and the *inside* seam. The local volume ends at Z=860; do **not** claim safe adjacent-sector lighting outside it. **A05 green bounced-light quality, A07 dynamic shader comparison and D09 remain open.** No new bake, player build, restart, scene edit, source prefab edit, or Git commit.

## Recovery verified before diagnostics

The previously stalled three-Aspen `AdaptiveProbeVolumes.BakeAsync` returned its completion callback much later (1,861.96 seconds), but that experiment had not been visually accepted. The known-good two-rock prototype and all 14 prior APV data/asset files were already recovered on disk from SHA256-verified backups. In this session Unity became responsive, confirmed no active bake, and explicitly reopened the restored prototype scene **without saving stale data**. The reloaded scene was clean: `HasBeenBaked=True`, one `ProbeVolumePerSceneData`, **3 GI contributors**, **0** Aspen contributors, **0** Lotus/water contributors, source `PC_RPAsset` in both Quality and Graphics, original sun Euler `(77.6474,90,90)`, and 16-sample shaft.

## A11 geometric cell and point audit

Read the actual Unity `ProbeVolumeBakingSet.cellDescs` in the Editor (not manually inferred from a screenshot). It contains **8 cell descriptors**, **453 bricks**, **28,992 declared probe sample slots**, with `cellSizeInMeters=81`. The eight coarse cell positions are the 2×2×2 grid: x {-1,0}, y {-1,0}, z {9,10}, covering coarse bounds X[-81,81], Y[-81,81], Z[729,891]. **This wide coarse cell coverage does not mean the local APV influences everywhere in those bounds**; the actual `APVTrial_SpringLocalVolume` covers X[-30,30], Y[-6,30], Z[772,860].

Checked seven positions against both the serialized cell grid and the local Probe Volume. The first six are inside both; the point just beyond the Spring seam is **outside the local volume** despite belonging to a coarse cell:

| Test point | World (X,Y,Z) | Coarse cell exists | Inside local APV | Nearest loaded probe with validity <0.25 |
|---|---|---|---|---:|
| Approach feet | (3.80,0.20,812.65) | Yes | Yes | 0.896 m |
| Approach body | (3.80,3.75,812.65) | Yes | Yes | 1.151 m |
| Real first bounce apex | (3.80,1.649,816.787) | Yes | Yes | 1.756 m |
| Left lane | (-23,2.50,827) | Yes | Yes | 1.500 m |
| Right lane | (23,2.50,827) | Yes | Yes | 0.500 m |
| Seam inside | (0,1.50,858) | Yes | Yes | 3.354 m |
| Seam outside | (0,1.50,862) | Yes | **No** | 2.500 m (not proof of usable local-volume lighting) |

The seam is the sparsest of the six interior test points (3.354 m to the nearest low-validity probe), and the local volume stops at Z=860. **When extending to an adjacent section, recheck the real seam crossing and increase coverage deliberately**; do not extrapolate from a probe's nearby global position.

## Actual Unity Rendering Debugger evidence

In Play Mode, staged the runner with its normal Rigidbody first-pad approach (no surrogate position) and temporarily switched to the isolated APV-enabled trial PC pipeline. `ProbeReferenceVolume.DataHasBeenLoaded()=true` with one registered scene datum. Enabled Unity's actual `Probe Volumes` debug settings: `drawProbes=true`, `drawCells=true`, `probeShading=Validity`, and took Game-view screenshots of:
- **First-pad approach / feet and body:** `A11_baked_probe_Debugger_Validity_APPROACH.png`
- **Real first post-bounce apex:** `A11_baked_probe_Debugger_Validity_APEX.png`, backed by event trace `A11_debug_approach_to_apex_trace.csv`, **1** `PlayerBounced`, **0** `RunFailed`, player approximately `(3.800,1.649,816.787)`
- **Both lateral lanes:** `A11_Debug_LeftLane_CLEAR.png`, `A11_Debug_RightLane_CLEAR.png` (explicit **scripted centre-to-side camera angles**, not a physical runner path)
- **Inside Spring seam:** `A11_Debug_SpringSeam_VALID.png` (explicit scripted Game-camera position)

Five-shot overview `A11_probe_validity_five_views.jpg` and corrected side-lane images `A11_clear_lanes_seam.jpg` show coloured validity markers over the actual scene. Initial side-lane cameras were blocked by canopy; rejected those screenshots in favour of unobstructed centre-to-side views. **The visible views show markers near the active path but do not certify zero leaks elsewhere in the scene.**

## Raw loaded-probe validity caveats

Inspected loaded `CellData.probePositions` and `CellData.validity` arrays in the actual APV trial Play session. The eight cells each allocate an 8,192-entry validity buffer, but declared probe counts sum to **28,992**. After restricting to each declared count, **13,188 entries had exactly zero position coordinates**; these are not treated as spatial evidence or counted as genuine probes, because their meaning could include missing/culling/padded support data. Of the remaining **15,804 entries with nonzero world positions**, **13,045** had validity <0.25 and **2,752** had validity >0.75 (other entries lie between). This is a **diagnostic threshold**, not a calibrated percentage of leaks, and the high-validity locations were not geographically classified in the present pass.

The six interior points above all had nearby nonzero-position probes with validity 0.000, and the respective nearest-under-0.25 distances are recorded in `A11_real_probe_validity_and_nearest_samples.txt`. **This confirms usable local sample candidates and a valid loaded debug view**, not that every pixel or shader samples the correct blend, nor that a future adjacent-section seam will be continuous.

## Restoration and remaining work

After recording the screenshots, restored the probe debugger to its original defaults (`drawProbes=false`, `drawCells=false`, `probeShading=SH`, probe size 0.3, cull distance 200), reenabled the Game camera's normal Cinemachine brain, switched back to the original source PC RP, exited Play Mode and ran **File > Save Project**. Verified original `QualitySettings.asset`, `MushroomRunnerAuthoredCoursePrototype.unity` and source `PC_RPAsset.asset` match their protected SHA256 baselines. The scene is clean and no APV bake is running.

**A11 is checked** because the requested native Probe Volume debug inspection, valid loaded-data/nearby-probe checks, lateral/seam visual evidence and identified limits are complete. **Do not infer A05/D09 success from A11**: green indirect light remains barely visible. **A12 is next:** compare the physically moving runner's supported shader against a URP Lit control under APV enabled/disabled at matched shade/sun views, and verify A07's real dynamic probe response. **A13** should address an *observed* leak only; don't create arbitrary adjustment volumes.

### Evidence

All source scripts, text results, and five accepted screenshots are under `work/authored-course-phase8-20261112/A11_probe_coverage_20261112/`:
- `A11_cell_geometry_and_sample_point_coverage.txt`
- `A11_real_probe_validity_and_nearest_samples.txt`
- `A11_validity_filtered_nonzero_coordinates.csv`
- `A11_probe_validity_five_views.jpg`
- `A11_clear_lanes_seam.jpg`
- `A11_debug_approach_to_apex_trace.csv`

No player build, GI rebake, production scene/quality/renderer edit, sun-angle change, or Git commit was performed.