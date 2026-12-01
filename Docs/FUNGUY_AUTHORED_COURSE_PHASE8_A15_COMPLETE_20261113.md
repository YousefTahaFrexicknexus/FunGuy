# FunGuy — A15 full authored-course APV coverage: COMPLETE

**Date:** 2026-11-13  
**Project/branch:** `D:/Work/FunGuy` / `Test-Great-Look`  
**Scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`  
**Status:** **A15 technical implementation PASS.** Gameplay appearance remains subject to later user feedback; no build, commit or hardware VRAM measurement was performed.

## What was fixed

The original large Probe Volume already had correct author-defined bounds `(98.219215, 283.9262, 2606.8218)`, but the previous 1 m APV bake contained only **26 cells at world Z indices 9,10,29,30,31** (81 m per cell). Critically, Z11–28 (**891–2349 m**) lacked probes, and the opening sectors also had no APV cells.

Inspected Unity URP/APV source `ProbeGIBaking.Placement.cs`: cells with **no eligible ContributeGI renderers** are skipped unless `ProbeVolume.fillEmptySpaces` is enabled. The original scene had only **7 static GI contributors** (Spring rocks/Aspens plus distant composition) and no statics across the middle nine authored sections.

Selected **24 additional fixed existing rock/stone MeshRenderers**: **17** among the previously empty middle cells plus **7** in opening sections. Each selection was bounded to authored-scene, active/enabled, single-atlas-material, non-moving (no Animator, Animation or Rigidbody ancestors), and appropriate rock/slab names. Existing prefab-instance properties only were changed:

- `ContributeGI` added on the 24 stationary GameObjects, retaining existing other static flags.
- `ReceiveGI=LightProbes` and `BlendProbes` configured on corresponding MeshRenderers.
- Source-appearance-conserving, local Meta-pass atlas material copies assigned. The `TFF_Atlas_1A_D_MetaUsePass.mat` wrapper had already passed Spring material/runtime testing; the second atlas material variant received a separate new `MetaPilot/A15_GroundAtlas1_MetaUsePass.mat`, cloned from `Assets/_Game/Material/Ground Materials/TFF_Atlas_1A_D 1.mat`, keeping the original texture and eight source runtime rendering passes while adding Meta pass 9.
- **0** LilyPad/Lotus/Water static GI renderers, **0** new geometry or duplicate proxies, source shader/material/prefab files unchanged.

Selected APV `ProbeVolumeBakingSet.minDistanceBetweenProbes = 2 m` (from 1 m), keeping its same original single-scene GUID / Baking Set and the unchanged author-sized Probe Volume. The source PC render pipeline had APV already enabled; **no pipeline swap or global QualitySettings change** was needed.

## Two verified real Unity bakes

**First bake — middle corridor:** Started directly with Unity `AdaptiveProbeVolumes.BakeAsync()` on the real authored scene with 24 GI contributors. **42.05 seconds**, new **46 cells** at baked spacing 2 m, Z bands **4–15** filled. This eliminated the original 1,458 m mid-course gap; still exposed the opening Z0–648 m without cells. Five generated binary files totaled **55,000,160 bytes / 52.452 MiB**. This successful intermediate bake and its source scene were independently backed up.

**Final bake — opening and middle through the end:** Added seven more fixed rock/slab contributors (31 total), then rebaked directly with Unity `AdaptiveProbeVolumes.BakeAsync()`. **47.63 seconds**; `HasBeenBaked=true`, **58 cell descriptions**, `bakedMinDistanceBetweenProbes=2`, **no empty playable Z band from index 0 through 15**.

| Z cell index | New baked cells |
|---|---:|
| 0 | 4 |
| 1 | 2 |
| 2 | 3 |
| 3 | 2 |
| 4 | 4 |
| 5 | 4 |
| 6 | 4 |
| 7 | 4 |
| 8 | 4 |
| 9 | 4 |
| 10 | 4 |
| 11 | 2 |
| 12 | 2 |
| 13 | 4 |
| 14 | 4 |
| 15 | 6 |
| **Total** | **58** |

At 2 m probe spacing, Unity cells span **162 m in Z**. All **16 playable Z bands** are represented, covering world Z0–2592, including the full authored course Z0–2400 and extended end. No claim is made that the space below Z0 needs APV coverage for gameplay.

## Memory and loading check

| Metric | Prior incomplete 26-cell APV | Final complete 58-cell APV |
|---|---:|---:|
| APV cell count | 26 (discontinuous) | **58 (continuous Z0–15)** |
| Probe spacing | 1 m | **2 m** |
| Five binary APV file sizes | 89,768,256 B (85.610 MiB) | **63,539,152 B (60.596 MiB)** |
| Play Mode `DataHasBeenLoaded()` | true | **true** |
| Actual Unity APV loaded-cell list | 26 | **58** |
| Pending-to-load list | 0 | **0** |
| Pending invalid scene unloads | 0 after old recovery | **0** |
| Unity estimated APV video-memory cost (not actual VRAM) | 103,446,936 B | **103,445,208 B** |

The APV bytes dropped in spite of better coverage. Unity's GPU resource-cost figure is a **budget/allocator estimate**, not a physical GPU profiler reading. Both GPU and disk probe streaming remain disabled on the tested PC pipeline. A future Android/player runtime performance pass is separate work.

## Boundary QA — real native APV shader readbacks

During Play Mode, native `ProbeReferenceVolume.DataHasBeenLoaded=true` and `m_LoadedCells.size=58`; no loaded-cell work remained. Used an isolated debug shader invoking **`EvaluateAdaptiveProbeVolume`**, not Unity's conventional `LightProbes.GetInterpolatedProbe`, to render a colliderless sphere at **X0, Y3** directly before and after each authored-sector boundary. The camera and renderer were temporary only; they were restored/removed afterward. Tested boundaries Z160,320,480,640,800,960,1120,1280,1440,1600,1760,1920,2080,2240,2400, with samples at **±3 m**.

**30/30 samples** had APV data loaded and returned **nonzero RGB**. The maximum per-channel difference across any one boundary was **18/255**; 0/15 boundaries exceeded 20/255 in this fixed-height, fixed-X diagnostic. This supports technical continuity at these particular sampled points—not an exhaustive mobile/GPU or dynamic-Frog artistic approval. Evidence `work/authored-course-phase8-20261113/A15_seam_QA/probe_seam_samples.csv`.

Unity Console error query returned **0 entries** after testing.

## Cleanup, safety, reproducibility

- Exited Play Mode, with **clean original authored scene** open and source PC RP selected in both Quality and current Graphics.
- **31** final static GI renderers; **3 Aspens**, **0 Lotus/Water** marked ContributeGI. Native APV bake not running, no invalid pending unloads, no leaked QA sphere.
- Original volume dimensions, scene GUID, existing lighting settings/baked data links, main sun, user camera/startup, hierarchy and UI font unchanged. Original authored scene before A15 SHA256 `8d28886b81689413fb90bda743e3430025b3dae6a917a3d007e041a8237e1778`; final scene SHA256 `dffd1260876e6bbe3049d8a8ddec4e05320c0115230a506cba0b0e8092297d15`. File diff verifies only GI flag/renderer material/ReceiveGI prefab-instance overrides: **24 newly static GI flags**, **24 ReceiveGI**, **24 material slots**, **0 added GameObjects**, no APV Volume change or non-GI scene source changes.
- `ProjectSettings/QualitySettings.asset` remained at verified SHA256 `cd82d2830f2e39c73ebc0fbf50386eeff04fdb6ba330150ae2fa43f985ad5443`.
- Full pre-A15 backup (18 files, including the original 85.61 MiB probe binaries, scene and their .meta GUIDs) at `work/authored-course-phase8-20261113/A15_pre_full_course_bake_backup/`. Valid mid-gap 46-cell intermediate bake has a separate 16-file rollback at `work/authored-course-phase8-20261113/A15_midgap_fixed_46cells_backup/`. Both contain SHA256 manifests.
- Actual bake reports: `work/authored-course-phase8-20261113/A15_full_course_bake/status.txt` and `work/authored-course-phase8-20261113/A15_full_course_final_bake/status.txt`; prefab-only scene diff `A15_full_course_final_bake/full_course_scene_diff.txt`.

## Handoff

**A15 COMPLETE** for static contributor selection, full-course APV bake, complete Z-band coverage, current PC Play loading and sampled section-boundary continuity. No further full-course rebake is required solely for the previous coverage gap.

**Next:** Phase 9 V02 (actual Game camera versus follow-target sampling for biome volume boundaries), then V03–V08 color-grading integration. User has chosen to comment on artistic refinements later; D09 green-bounce preference can be revisited without reopening A05/A15. Hardware/device memory and GPU frame timings require a separately authorized build/performance task.
