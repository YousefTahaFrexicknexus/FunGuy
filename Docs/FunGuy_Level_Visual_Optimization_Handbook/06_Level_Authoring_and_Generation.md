# 06 — Level authoring and generation
[Back to handbook](README.md)

## 1. Distinguish authored scenery from dynamic gameplay grid
Original finite gameplay uses BlockSpawner sequential environment geometry and GridCourseStreamer generated mushrooms/coins. For finite hand-authored levels, design one **environment owner**. Current main WIP Level_1/Level_2 already have static/root placements and enabled streaming. This is the first runtime check to perform (chapter01). Main BlockSpawner uses blocksParent, blockSequence, preSpawnCount6, spawnAheadDistance200, despawnBehind20, initialSpawnZ0. Level_2 contains two placements at each of Z0/160/320/480/640, not proven concurrently active. The existing coordinator calls reset then ensure environment exists before grid probes. A new level must not create a second copy of preplaced environment.

### How we implemented the prototype
- Created separate scene `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`, kept original finite/infinite gameplay intact. Created manifest `MushroomRunnerAuthoredCourseManifest.json` for 15 fixed placements of 160m. Parent AuthoredEnvironment, exactly15 direct children.
- Added `Assets/_Game/Scripts/Blocks/AuthoredFixedEnvironmentProvider.cs` and opt-in bridge in BlockSpawner.cs. The provider only recognized exact isolated authored scene and uses authored bounds for existing spawner contract. Reset does not destroy/recreate fixed environment; runtime dynamically generated blocks =0. Original procedural scenes use existing behavior when no provider. Do not import previous scripts blindly; reimplement equivalent interface based on current RunFlowCoordinator code and current movement/level system.
- Run flow still initializes grid after environment available. Generated mushrooms/coins remain pooled (GridCourseStreamer generation profile visibleGridCount48, cell dimensions width10 height5 length5); finite maximumDistance grid2260, end prefab10 cells after end, environment spawner cap2360, authored geometry0..2400. These caps are deliberately distinct. New level length/launcher/finale should have explicit appropriate values; don't copy 2260/2360/2400 blindly.
- Developer starts in AuthoredCourseDevStarts.cs only Editor/explicit Windows Development opt-in, not production. Seed1337 and READY checkpoints enable controlled screenshot comparisons; cross-reset frames not pixel-identical (other animation/random state). Freeze same generated state for rendering A/B. Never ship developer bypasses to users.

## 2. Choose keep-loaded or sector streaming
For this 2.4km route, keep fixed 15 sections resident to avoid spawn/destruction stalls and preserve APV lighting. Avoided additive scene complexity where savings not established. Runtime 15 unchanged IDs, one scene, no generated environment across READY views and three resets. This is not universal: memory on low-end mobile matters. Our prior design thresholds for introducing sectors: demonstrate at least512MiB or25% environment-attributable resident memory reduction, or ~1s cold startup improvement / actual load problem >3s; no new >8ms main-thread handoff spike, pop, uncovered probe/collider gap. These are project decision gates, not engine limits. For many longer/heavier levels, profile each; additive scenes/APV streaming may be worthwhile. Do not keep all levels in memory at once.

## 3. Build a level with a clear visual plan
1. Create level scene and a dedicated root for fixed scenery; place blocks and variants at explicit non-overlapping route intervals. For alternative layouts, keep only the intended active variant or use a level configuration; no duplicate roots at same Z unless geometry bounds prove intended composition. Include readable start, one focal landmark per region, consistent path and end transition. Maintain a section ledger with start/end Z, biome, surfaces, landmark, grade, expected casters, GI contributors, local lighting and perf checkpoints.
2. Keep colliders and surface tags required by GridCourseStreamer (Ground/Water etc). Verify the grid only samples intended surface, no double collider or missing landing area. Preserve launchers, cap/leaf animations and pickups.
3. Tune camera/lighting in actual Game View. Reference real output: current prototype camera follows ~8–10m; 70–90 vertical FOV/far200. Test maximum normal gameplay speed, apex, lateral input, front/side light, deep shadow, branch overlap and final landing. At scene seam check ground/water continuity, grade blend, light coverage and LOD transitions. Don't use Scene View visual approval as substitute.
4. Author global directional light and local grades, select distinctive foliage/water material variants, APV only after geometry final. Reuse recipe from chapters03–04. Only bake static contributors. 
5. Apply GRD/renderer/shadow optimizations from chapters02/05 to the actual platform, not simply test's PC profile. Keep default visual preset then change one setting at a time; rollback saved.
6. Add test level to dedicated Build Profile (correct scene, output path, product data, API and resolution), verify menu loads intended scene; avoid unintentional merge. Validate startup, actual movement, scene transitions, death/restart, finish, object count, memory and per-frame timings; use chapter07.

## 4. Example accepted authored route
| Region | Z range | Treatment |
|---|---|---|
| Opening Swamp |0–480|cool grade, teal water; preserve lily pad |
| Spring |480–1120|emerald foliage, warm side sun, single shaft near821 |
| Fall |1120–1600|warm copper foliage, contrast |
| Spring connector |1600–1760|Spring grade; avoid mismatch |
| Late Swamp |1760–2240|cool grade, readable pads |
| Spring finale |2240–2400|fade fog 2240–2280 to reveal end landmark |

15 fixed sections, each160; use as composition template, not actual Level_1 or Level_2 length. Main WIP Level_1 root Zs go up to2400, some larger spacing reflects differing prefab lengths; inspect actual extents, don't assume all160. 
![Final hammock capture](Images/04_Final_Hammock.jpg)

## 5. What was tested in the prototype
45 EditMode +17 PlayMode fixed-mode assertions passed, including three reset event cycles. Three actual staged death-plane falls Z110/480/2284 triggered exactly one failure/reset each, returned score0, hammock, 48 grid slices, 15 original IDs, APV loaded. Staged crossings480/1120/1760 succeeded; one failure after late-swamp crossing. Actual launcher and ending screen triggered in staged finale, observed Z2399.993/Y66.768. Current fixed image and grade sweeps plus short moving segments; not an uninterrupted human run, not a new-main gameplay proof. New levels require their own endpoint, movement, input and death/reset QA. No production migration or copying old movement code is required to learn from this.
