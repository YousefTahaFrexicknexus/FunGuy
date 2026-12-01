# 08 — New-level production checklist and traceable changes
[Back to handbook](README.md)

## What to do every time you make a new level
This is the intended workflow for independently recreating the selected look and optimizing your **new** content. Do not merge Test-Great-Look or copy old movement code to main. Use the principles, validated values and tests; reproduce only the changes appropriate to your actual scene and target device.

### A. Level setup
- [ ] Duplicate a proper new-level scene or use an explicit scene template. Set the level length, progression and endpoint first.
- [ ] One environment owner (fixed hand-placed or streamed). Verify no duplicate instances at shared Z, no overlapping variant roots, no double colliders, and correct surface tags.
- [ ] Preserve dynamic grid, pooled pickups, mushrooms, lily pad and launcher interaction. Align caps/geometry end with the actual level length.
- [ ] Add intended scene to a copied QA Build Profile. Verify startup scene and menu loading, exact API/quality/resolution.
- [ ] Document actual gameplay camera far clip/FOV/follow distance; test max ordinary movement and high jump.
- [ ] Build initial section ledger: biome, bounds, landmarks, assets, surfaces, shadows, GI and lighting checkpoints.

### B. Graphics and rendering
- [ ] Separate PC and Mobile RP/renderer data. Confirm effective quality at runtime, not only Project Settings defaults.
- [ ] Forward+ and SRP Batcher; test GRD on actual hardware if not active, validate compatible shader paths.
- [ ] Select correct shadow distance based on visibility. PC two cascades and 2048 atlas are reference; current main PC already2048, Mobile512/one cascade. Keep useful sunlight shadows. Soft quality and additional-light shadows independently profile.
- [ ] PC: SSAO Half if enabled, preserve DepthNormals and visual contact. Mobile: don't add by default.
- [ ] Bloom Quarter as first visual-quality candidate; 2x MSAA only if needed on PC, FXAA separate; HDR tier-specific. Keep native resolution for comparison.
- [ ] Check depth/opaque copies and effect dependency (water/fog/shafts). Only remove unnecessary passes after actual images and profiler evidence.
- [ ] Save separate rollback asset and record settings.

### C. Art and lighting
- [ ] One intentional directional sun, readable cross-route contrast; avoid duplicate realtime lights.
- [ ] Recolor material/atlas variants for biome; keep shared source shader/material untouched, preserve alpha/wind/cutout.
- [ ] Author local grade volumes with safe height, player-follow trigger, gradual blend. Preserve global LUT, tonemap and controlled Bloom.
- [ ] Fog enhances depth without hiding required landing/ending; reveal landmarks locally rather than removing atmosphere.
- [ ] One meaningful shaft reveal; Low/Medium/Off fallback if necessary. Avoid overlapping expensive raymarch volumes.
- [ ] Static GI contributors only if genuinely static; representative rocks/logs, bark-only proxies for combined trees. No bake grass/wind leaves/dynamic objects.
- [ ] If APV selected, create correct Baking Set and bounds, generate data, inspect actual loaded coverage/receivers and verify runtime shader support. Record bake data footprint and device memory.
- [ ] Re-bake only when geometry/light/contributors require it; keep previous data/metadata backups.

### D. Assets and scenery
- [ ] Grass, tiny flowers, coins, stems: selective cast shadows off after same-camera A/B. Keep canopies/trunks/caps and meaningful leaf grounding.
- [ ] Reuse mesh/material assets and atlas; no per-object material duplication, no blanket static or forced LOD.
- [ ] Review existing LODGroups and import overrides; test actual jump/movement/handoff and texture shimmer. Near/mid/far geometry rule from chapter05.
- [ ] Inspect transparent fill/particle culling/animated bounds, actual profiler hotspots, pooling and collider/surface queries.
- [ ] Additional decoration must have a visible purpose; profile marginal GPU cost before acceptance. Don't fill a budget blindly.
- [ ] Test build shader support; no unsupported or magenta active materials.

### E. QA before adoption
- [ ] Actual same-state A/B/A screenshots and unique timestamped frame data. Measure CPU/GPU and full frame interval p50/p95/p99, >16.7ms misses.
- [ ] Real normal movement across every seam, high jump, camera transitions, pause/resume, end launch/finish, human-input continuous course.
- [ ] Three real death/restarts and longer stress run; scene count, active blocks, grid count, score, APV loaded and materials/pool reuse.
- [ ] Measured process RAM/private, GPU memory and startup; Memory Profiler snapshot comparison. Diagnose native shutdown allocations if present.
- [ ] Real target mobile thermal/device performance, not PC extrapolation; quality tiers chosen independently.
- [ ] Save new scene & data with correct asset GUID metadata; check Git ignore/LFS and reproducible transfer. Test new build from clean clone if necessary. Explicit owner approval before production merge.

## Change inventory and file map
The companion Change_Ledger.csv is a machine-searchable index of key decisions with evidence classification. Original detailed source records are in Docs, not rewritten here. The current saved reference scene is `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`. Experiment root `Assets/_Game/LightingExperiments/AuthoredCourse/`. The final P07 PC asset references the independent P04 renderer; P05 global quarter-bloom child and local grade profiles separate. Shared quality PC changed earlier for experiment (120m,4x,4096,GRD/APV etc), final selected scene override differs. Compare final actual active profile, not shared source.
 
| Area | Saved reference location | What to reuse conceptually |
|---|---|---|
| Scene and fixed geometry | scene + manifest; AuthoredEnvironment | one owner, authored blocks, predictable bounds |
| Run flow | AuthoredFixedEnvironmentProvider.cs, BlockSpawner.cs opt-in bridge, AuthoredCourseDevStarts.cs | no repeated fixed geometry, stable grid/reset; reimplement against current gameplay |
| Quality and renderer | SceneOptimizations/P02...P07 assets; AuthoredCourseRuntimeQualityOverride.cs | separate tier/profile, compatible GRD, cascades/SSAO/AA |
| Local grade / bloom | Profiles/V04/V05/V06; SceneOptimizations/P05_BloomQuarter_Authored.asset | blend values, one-parameter quality override |
| Scene GI and baked data | APVTrial/APVTrial_SpringSingleScene_BakingSet.asset + five binaries; GITrunkMeshes | selected static contributors, bake for each new level |
| Shader compatibility | APVTrial/MetaPilot/TFF_ToonOutline_MetaUsePass.shader + TFF_ToonVegetation_MetaUsePass.shader | actual forward+Meta compatibility, avoid unsupported UsePass variant in build |
| Materials | Textures/Spring_Vegetation_Atlas_EmeraldGold.png; Materials/TFF_Atlas_Vegetation_SpringTrial.mat, TFF_Grass_Patch_SpringTrial.mat, TFF_Water_SpringTrial.mat | palette and wet/matte separation |
| Shadows | scene 364 grass/77 Lotus overrides; SceneOptimizations coin and three stem prefab variants; GridCourseGenerationProfile_AuthoredOptimized.asset | remove small caster work without sacrificing visible geometry |
| Fog & shafts | Fog / SpringVolumetricShaft_Z821; Scripts/AuthoredCourseFinaleFogFade.cs, AuthoredCourseShaftQuality.cs | bounded effect with reusable quality and progress fade |
| Development measurement | Scripts/AuthoredCourseWindowsProfiler.cs; H09_Windows_AuthoredProfiling.asset; work evidence | opt-in instrumentation, isolated build and matched A/B |

Rejected or deferred: blanket canopy shadow removal, reduced atlas1024 in Spring, forced tree LOD/proxies, additional green/cool realtime fill, broader GI bake, tone mapping Neutral/ACES, arbitrary bloom threshold/intensity, global fog/water alpha reduction, repeated shafts, unnecessary scenery, unreliable per-coin offscreen patch, blanket texture reduction, APV scenarios or additional sector streaming without proven benefit. Final design keeps atmosphere and silhouettes instead of maximizing numbers at expense of look.

## Remaining limitations
The prototype's 152/153 checklist closure denotes development checkpoint completion, not independent final production certification. H15 owner approval remains open. Main current 40 FPS has not been reproduced or attributed by runtime. The new level recipe must be tested. Native shutdown allocation warnings, short moving frame spikes, full human course and mobile/device thermal QA remain; Git-ignored assets must be transferred deliberately with metadata if any reference is reused. For this handbook, main and test scenes/assets/scripts were not modified; no commit or build performed. 
