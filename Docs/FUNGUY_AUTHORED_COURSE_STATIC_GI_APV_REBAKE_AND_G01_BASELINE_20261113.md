# FunGuy — Static GI audit, optimized APV rebake and Phase 10 G01 rendering baseline

**Date:** 2026-11-13
**Project:** D:/Work/FunGuy, branch Test-Great-Look
**Scene:** Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity
**Outcome:** **Static GI audit + optimized APV rebake PASS**. Phase 10 G01 started: native Editor draw statistics recorded, but transparent-overdraw and per-pass Frame Debugger attribution remain OPEN. The user explicitly requested no post-processing changes. No player build or Git commit.

## Rollback and source preservation

Before making any static changes, backed up the original Unity scene and .meta, the original APV BakingSet and .meta, and all five APV binary files and their .meta files. All **14 backup files** passed SHA-256 source-versus-copy verification. Full backup and hash manifest: **work/authored-course-static-gi-rebake-20261113/pre_audit_backup/**.

Original scene SHA256: **3a2dbf8e615279b9b03e1379757be78bf73210f391f54234faf691e78bc890f2**. Retain the pre-audit 58-cell APV bake for rollback or future mobile budget comparison.

## Native scene audit

Scanned **2,678 MeshRenderers** with Unity Editor, exporting instance ID, hierarchy path, enabled/active, world coordinates, static flags, source mesh/submesh, material/shader, LOD, triangles, shadow mode and movement ancestry to **renderer_static_gi_inventory.csv**. Active/rendered: **2,615**. Previous ContributeGI: **31**.

| Active source category | Active renderers | Prior GI |
|---|---:|---:|
| Rock / stone | 269 | 27 |
| Fallen wood | 36 | 0 |
| Aspen/Birch tree LOD renderers | 912 | 3 |
| Grass, flowers, plants, leaves, vines, etc. | 1,144 | 0 |
| Water, lilies, Lotus and interactive | 233 | 0 |
| Other | 21 | 1 |

**Tree discovery:** **358 active LOD0** Aspen/Birch renderers have exactly two submeshes/materials, wood/bark in slot 0 and leaves in slot 1. Marking the entire tree renderer ContributeGI would bake the foliage; therefore the accepted approach uses bark-only mesh copies, not entire tree static flags.

## Baked GI contributor selection

First, a broad fixed-geometry trial selected 201 rocks/logs + 20 slabs + 66 bark-only trunks, giving **315 total scene GI contributors**. This was too heavy after baking and deliberately rejected.

Optimized accepted **111 contributors**:

- **28 existing non-tree GI renderers** retained.
- **60 large representative fixed rocks/logs**, four in each of the 15 authored-course segments. Source scene instance GI flags and existing validated Meta-pass material wrappers only.
- **23 bark-only tree GI proxies**, including replacement of the original three combined bark+leaf tree GI contributors. Tree source prefabs/materials/visible LODs were untouched.

Each bark-only proxy is a child of its original LOD0 tree transform, named **__APV_BarkOnly_StaticGI**, with only source submesh 0, a Meta-pass bark atlas material, fixed ContributeGI, ShadowsOnly bake rendering, no collider/behaviour and the **EditorOnly** tag. Six of eight saved bark-only mesh variants are referenced by the final 23 instances (two extra unused variants remain in the isolated asset folder).

**Assets:** Assets/_Game/LightingExperiments/AuthoredCourse/APVTrial/GITrunkMeshes/

**Runtime safeguard:** Added Assets/Editor/FunGuyAuthoredCourse/FunGuyAPVTrunkProxyPlayGuard.cs so those GI-only meshes contribute during Edit Mode baking but turn off in Editor Play Mode; player builds strip them via EditorOnly. Unity compiled the safeguard successfully, and a real Play Mode check found **23 bark proxy MeshRenderers, 0 enabled**, with APV loaded. The regular visible trees and shadows remain. No grass, wind-leaf, Lotus, water, animated actor or other dynamic renderer was marked ContributeGI.

## Two native APV bakes, first rejected

| Metric | Prior A15 | Broad first trial: REJECTED | Optimized: ACCEPTED |
|---|---:|---:|---:|
| GI contributors | 31 | 315 | **111** |
| Bark-only tree GI | 0 | 66 | **23** |
| Native bake duration | 47.63s historical | 277.5s | **65.3s** |
| Baked cells | 58 | 79 | **72** |
| Probe spacing | 2m | 2m | **2m** |
| APV binaries on disk | 60.596 MiB | 233.392 MiB | **109.014 MiB** |
| Loaded APV cells | 58 in previous tests | Not approved | **72/72 loaded in Play** |

Optimized APV BakingSet path: Assets/_Game/LightingExperiments/AuthoredCourse/APVTrial/APVTrial_SpringSingleScene_BakingSet.asset

**Optimized coverage:** all playable Z cell bands **0–15** present, no gap. Full Z cell index counts: **-1:3, 0:4, 1:4, 2:4, 3:4, 4:4, 5:5, 6:6, 7:4, 8:4, 9:4, 10:4, 11:4, 12:4, 13:4, 14:4, 15:6**. Native serialized data: **22,436 bricks**. All five optimized APV binaries total **114,309,696 bytes**. Unity's GetVideoMemoryCost returned **103,445,208 bytes** (~98.65 MiB): **only a Unity resource-cost estimate, not measured Android GPU VRAM**. The optimized disk cost rose by ~48.4 MiB versus the original; this remains a real mobile budget tradeoff to check after device profiling.

Native Unity scene reloaded clean; started Play, confirmed **ProbeReferenceVolume.DataHasBeenLoaded=true and 72/72 cells loaded**, with the normal game flow ready and source PC RP active. Repeated Play guard test confirmed bark-only proxies are suppressed during gameplay. No APV bake remains active.

## Unrelated scene and profile preservation

After the first Unity scene Save, two existing TMP font-size overrides had been reserialized unexpectedly. They were restored to the original **89** and **135.65** values before accepting this bake. The original Spring grass-trial material overrides were inspected against the pre-audit prefab-instance block; both remain present, even though the Unity YAML line ordering changed.

**Final original scene SHA256:** 7da9f6c5fc61674107dc0f013d477635afaa654532a74783d1147d8cb8b23096.

**Final BakingSet SHA256:** fed338dbf1ef4a991773aea4c48db3ad4d7bf2dcd23d31696c9b9652bb621ac3.

Unchanged existing PC_RPAsset SHA256 starts **62acd88b**, QualitySettings **cd82d283**, Spring V04 grade **0dabaa1c**, Swamp V05 **891e9379**, Fall V06 **b26659ca**. The actual authored APV bounds, original sun, Water/Grass/Lotus/Player source prefabs and postprocessing were untouched. No build or Git commit.

Final native Editor state: **clean original authored scene, Edit Mode, Time.timeScale=1, 111 ContributeGI, 23 bark-only GI meshes re-enabled for future baking in Edit Mode, 0 water/grass/interactive static GI, original PC Graphics/Quality RP, original CameraFollowTarget grading trigger, APV baker idle, zero Unity Console errors/warnings**.

## Phase 10 G01 — real Editor rendering cost baseline

Resumed the previously scheduled G01 task. **G01_segment_geometry_baseline.csv** records all 15 authored sectors: **2,601** active authored-environment MeshRenderer LOD alternatives and **1,829,654 summed triangles across ALL LOD alternatives**, plus **1,607 potentially shadow-casting renderers**. Do **not** mistake these static scene totals for actual submitted frame geometry; LOD selection/visibility reduces them.

In real Unity Editor Play, used normal Frog, Cinemachine/Game Camera and the newly loaded APV. With all 23 EditorOnly GI proxies disabled in Play, recorded **48 UnityEditor.UnityStats frames** for each of four representative biome camera poses (192 actual editor render-stat records). Their median values:

| Native Editor GameView metric | Early Swamp Z235 | Spring Z800 | Fall Z1360 | Late Swamp Z1980 |
|---|---:|---:|---:|---:|
| Draw calls | **594** | **694** | **548** | **547** |
| Batches | 592 | 689 | 544 | 544 |
| SetPass calls | 229 | 279 | 225 | 215 |
| Submitted triangles | 881,247 | 924,690 | 903,344 | 880,869 |

All **192** measurements reported APV loaded. Spring had the most draw calls/SetPass calls among the sampled poses. These are **PC Editor/GameView**, approximately 70-degree-FOV stats—not standalone GPU milliseconds or Android FPS. Captured four genuine GameView screenshots and composite **G01_4biome_EditorCamera_contact.jpg**. Source raw stats: **G01_UnityStats_4biomes.csv**.

**G01 PARTIAL:** Scene materials and potential shadow/transparency contributors are inventoried, and native per-biome frame submission statistics are measured. Exact interactive-vs-near-static-vs-distant attribution, transparent water/foliage overdraw, and per-pass GPU/Frame Debugger evidence still need a dedicated pass. An unattended native Frame Debugger reflection attempt returned **zero events**, so it is NOT reported as a successful Frame Debugger capture.

## Files and next steps

Complete evidence and rollback: **work/authored-course-static-gi-rebake-20261113/**

Includes pre_audit_backup/sha256_manifest.json, read-only renderer inventory and audit scripts, the original/optimized contributor selection CSVs, rejected and optimized rebake status files, FINAL_static_gi_scene_diff.txt, G01 scene inventory and live render stats, and four GameView screenshots/contact sheet.

**Next:** Continue **Phase 10 G01** with actual Frame Debugger/Profiler render-pass breakdown and transparent overdraw, then device-level APV memory/performance. Postprocessing stays unchanged; the previous D09 stronger-green-bounce aesthetic and user approval remain a separate art review, not a reason to rebake or override shared materials.
