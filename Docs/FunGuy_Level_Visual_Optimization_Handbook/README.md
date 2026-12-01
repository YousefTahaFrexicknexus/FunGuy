# FunGuy — Level Visual & Optimization Handbook
**Version 1.0 | 2026-12-01 | Unity 6000.3.9f1 / URP | Prepared for building new levels independently**

This is a reproduction guide, not a migration patch. Current main was audited at commit `45771b1261956a83479b0cbbd16d3d8efbe2c797` (November 30, Level 1 + Level 2 WIP), local origin/main identical. Test-Great-Look HEAD `680f9406af541d0e2ce75c81615f6c41b5e966b7` plus actual saved test assets. Neither branch was switched or modified for this audit; only documentation/evidence created on the current working branch. Main was read directly using Git objects and SHA-verified local LFS contents. No current-main player build or runtime profiling was performed, so the reported 40 FPS is a user observation, not an independently verified matched measurement.

![Finished Spring actual Windows player](Images/01_Final_Spring.jpg)

## Read in this order

| Chapter | What you will learn |
|---|---|
| [01 — Current main audit](01_Current_Main_Audit.md) | Actual current branch settings, WIP levels, duplicate-generation risk, why 40 vs 200 is not a fair comparison yet |
| [02 — Graphics, quality & renderer](02_Graphics_and_Renderer.md) | Exact inspector steps, PC/mobile differences, GRD, shadows, SSAO, MSAA, HDR |
| [03 — Lighting & Adaptive Probe Volumes](03_Lighting_and_APV.md) | Direct light, static contributors, bark-only bake proxies, APV setup and shader compatibility |
| [04 — Post-processing, materials & atmosphere](04_Postprocessing_Materials_Atmosphere.md) | Global profiles, biome grades, camera trigger, emerald atlas, matte grass, water, fog, shafts |
| [05 — Geometry, prefab & asset optimization](05_Geometry_Prefabs_Assets.md) | Grass, coins, Lotus, mushrooms, LOD, animation, textures, collision safety |
| [06 — Level authoring & generation](06_Level_Authoring_and_Generation.md) | Fixed environment vs streaming, prevent overlap, route caps, camera composition, practical new-level recipe |
| [07 — Performance evidence & bottleneck diagnosis](07_Profiling_and_Performance.md) | Actual ms savings from controlled historical tests, Editor submission differences, final standalone performance and main investigation protocol |
| [08 — Production checklist & change ledger](08_New_Level_Checklist.md) | Step-by-step reusable checklist with signoff, file paths, rejected experiments, and remaining risks |
| [Image gallery](09_Visual_Reference_Gallery.md) | Actual captured visual comparisons (not current-main captures) |
| [Change ledger CSV](Change_Ledger.csv) | Searchable setting/asset, previous and selected values, evidence category |
| [Source audit JSON](Evidence/MainAudit.json) | Read-only serialized scene and prefab census from current main |
| [Main volume profile values](Evidence/MainProfiles.json) | Raw serialized PC/mobile Volume overrides |
| [Main level placements](Evidence/LevelPlacements.txt) | Actual prefab placement Zs and activation overrides |

## Most important conclusions
1. Verify the real build scene, API, resolution, FPS cap and active URP before comparing. Main's Windows build profile currently lists the old finite/infinite scenes and menu, not Level_1/Level_2. Main Standalone defaults to Mobile and excludes PC. The test profiling player deliberately selects PC and runs uncapped. Main GameplayManager requests 60 FPS. A requested cap is not evidence of a 40 FPS bottleneck.
2. Main WIP levels mix authored blocks with an active procedural BlockSpawner (6 pre-spawn, 200m ahead, 20m behind); Level_2 contains five same-Z pairs of authored root placements. Check which are active and whether generated blocks overlap them. Correct this before lowering visuals. The prototype uses one fixed environment owner, no duplicated generation, 15 sections resident and separate pooled gameplay grid.
3. Preserve the look first: one directional sun, selective small-detail shadow reductions, compatible batching, indirect baked light where justified, authored biome grades and landmark composition. Do not remove canopy shadows or force distant LOD indiscriminately.
4. Main's Mobile pipeline already has GRD enabled, SSAO absent, no MSAA, HDR off, 512 atlas and one cascade. Test PC is higher quality in several respects. Main's PC pipeline has GRD off, SSAO full, 4 cascades, 2048 atlas. Do not copy 120m shadows, HDR, SSAO or APV to Mobile just because test PC is fast.
5. FPS is the reciprocal of whole-frame duration; 40 FPS = 25ms, 200 FPS = 5ms. Historical matched tests measured meaningful savings, but no single tested setting accounts for the claimed ~20ms gap. Main current runtime cause is unresolved until matched profiling. Use the measured evidence, not speculative sums.

**Evidence labels:** [PLAYER-MS] real standalone paired GPU timing; [EDITOR-DRAWS] matched submission counters, not GPU ms; [VISUAL] matched image changes, not GPU cost; [THEORY] workload direction, not measured savings; [MAIN-STATIC] current main serialized/source evidence, runtime not verified. Historical 2026-11-10 player is not current main. P08 quality comparison is not a before/after comparison of two branches. 
