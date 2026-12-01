# 07 — Performance evidence and diagnosing main's 40 FPS
[Back to handbook](README.md)

## First: compare frame time, not just FPS
40 FPS corresponds to 25.0ms per frame; 200 FPS corresponds to 5.0ms. The difference is about 20ms of whole-frame duration. The user's 40 FPS observation has not been reproduced in the current main build. Our approximately 200 FPS observation is an uncapped, native 1920x1080, DX12 RTX3060 Development player at selected prototype checkpoints. Main sets targetFrameRate60, uses different scene content and defaults to Mobile quality on Standalone. A capped FPS number and an uncapped benchmark are not comparable. A 60 FPS cap alone does not explain 40 FPS. GPU and CPU overlap; frame time may be governed by CPU, GPU, synchronization or pacing. Do not add CPU time + GPU time as the total frame time, nor assume lower draw submissions translate directly into GPU milliseconds.

### The most actionable hypotheses from the actual current main audit
| Priority | Finding | Why it matters | How to verify |
|---|---|---|---|
| 1 | Level_1/2 authored blocks plus active BlockSpawner, six pre-spawn, Level_2 repeats five Z placements | Possible duplicated geometry, colliders, shadows, object lifecycle and overdraw | Play intended level, count actual active instances, inspect world bounds/Frame Debugger, compare single-owner QA variant |
| 2 | Windows build profile contains old finite/infinite scenes rather than WIP levels; different FPS cap and active quality | May be comparing a different game scene, resolution, quality and pacing | Log build commit/scene, exact API/resolution, effective RP/renderer, FPS cap; uncapped QA only |
| 3 | GRD disabled on main PC asset, enabled on main Mobile and test PC | Huge potential submission cost **if PC asset is actually used**, or if shader compatibility fails | Verify effective asset + actual batching; A/B GRD on/off and compare render-thread CPU/GPU |
| 4 | Main PC SSAO full resolution and four cascades | Expensive if using PC; Mobile has no SSAO and already one cascade | Same-state PC full/half SSAO, two/four cascades. Don't add them to Mobile |
| 5 | Shadow-casting detail and repeated asset/material variants; main levels have no scene-local caster overrides | Extra shadow submissions, material state changes, possibly overdraw | Count *visible* casters and actual shadow passes; test grass/coins/flowers/stems separately |
| 6 | Two serialized directional lights, camera state, fog/water coverage | Possible redundant passes/lighting or heavy fill at a given camera | Inspect active renderer/cameras/lights during launch and gameplay; GPU Profiler/Frame Debugger |
| 7 | Instantiation, pooled object updates, physics, GC, runtime shader/data uploads | Potential CPU spikes; not solved by rendering-only changes | CPU Timeline + Profile Analyzer, Memory Profiler and actual timed runs |

These are hypotheses and verified source findings, not a ranked measured attribution of the current 40 FPS. Main Mobile is already lighter than selected PC in several features; lowering test PC quality is not the explanation for a 5x difference. If main is CPU-bound, reducing Bloom won't solve it. If GPU-bound, first identify pass/overdraw/shadow cost. Do not use settings from a different scene as proof.

## Actual benchmark history — distinguish three evidence sets
### A. Historical matched Windows GPU A/B, November 10
Source: ../FUNGUY_GPU_TIMING_AND_GRAPHICS_AB_20261110.md. Different older production-style scene; PC high-quality experimental baseline, same frozen camera, native1080p DX12 RTX3060, GRD on, VSync off/uncapped. Baseline GPU median 7.5745ms, CPU median 7.6215ms. Restore GPU7.552ms. One setting changed per trial; 677–931 valid samples each. The numbers are transferable as *candidate priorities*, not guaranteed savings for current main.

| Independent trial | GPU median ms | Saved GPU ms vs 7.5745 | Saved % | Decision / context |
|---|---:|---:|---:|---|
| Shadow distance 120→80 |7.0687|.5058|6.7|Try if no visible pop; retained120 in final look |
| Shadow distance 120→40 |6.1379|1.4366|19.0|Not universal; main PC already50 |
| Four→two cascades |5.8051|1.7694|23.4|Selected in test |
| 4096→2048 atlas |5.8368|1.7377|22.9|Selected in test; main PC already2048 |
| 4096→1024 atlas |5.0975|2.4770|32.7|Rejected for Spring visual detail |
| Full SSAO→Off |5.0309|2.5436|33.6|Rejected as blanket visual choice; selected half res instead |
| 4x→2x MSAA |7.3728|.2017|2.7|Selected in test; main PC/Mobile already off |
| 4x→Off MSAA |7.1782|.3963|5.2|Rejected in test for edge quality |
| HDR Off |7.5622|.0123|.2|Retained HDR PC |
| Sun shadows Off |3.3966|4.1779|55.2|Rejected; depth/look damaged |
| LOD bias 2.5→1.5 |7.4250|.1495|2.0|Retained selected look |

**Do not add these savings.** Shadow distance/cascades/atlas interact; SSAO and MSAA alter pass configuration; the original GPU pipeline/scene and resolution differ. Actual half-res SSAO and Quarter Bloom were not independently timed in final prototype. Historical old Mobile-tier opening benchmark from November10 is also a different scene/preset (frame median4.17ms, P95 4.76, P99 5.76); not current main. 

### B. Matched authored prototype Editor tests
Same camera/scene, restore between changes. Draw submissions not GPU time:
- GRD On vs Off: Spring540 vs1264 (57.3% fewer); Fall488 vs1106 (55.9%). SetPass reduction50.8/52.5%. Correctly identify current active tier before making this change.
- Grass: Spring612→564; Fall571→526. Coins29–30 fewer. Lotus flower6 fewer at Spring/Fall. Stem16/18 fewer at Spring/Fall. These overlap/interact, don't sum.
- P08 original experimental rendering vs selected P07/P05 on *same geometry*: Spring514→421, Fall464→388, LateSwamp469→355. Current main not part of P08.
- Actual native Frame Debugger pass events at Spring: 147 opaque,27 shadow,18 depth/normals,9 transparent,16 bloom,5 SSAO,19 UI,8 other; counts only. Use profiler for timings.
- APV optimized bake vs broad rejected trial: 111 vs315 contributors, 65.3s vs277.5s bake, 109.014 vs233.392MiB data on disk. Not runtime GPU time. 
- SSAO half and Quarter Bloom accepted based on minimal image changes and lower expected workload, not a claimed measured ms delta. 
- Fixed environment stable15 IDs and zero generated environment blocks; no matched current-main timing.

### C. Final real corrected standalone
Two runs of repaired shader player, same hardware DX12 native1080p, scale1, P07 PC, APV loaded, 15 fixed environment sections, zero generated blocks, 30 unique active materials,93 wrapper slots, zero unsupported. No unsupported shader warnings. Both runs exited normally. Camera fixed and settled; short staged motion separate.

| Environment | First CPU P95 / GPU P95 (ms) | Repeat CPU P95 / GPU P95 (ms) | First frame P99 | Repeat frame P99 |
|---|---|---|---:|---:|
| Hammock |5.441 / 5.361|5.203 / 5.014|6.500|5.304|
| Spring |5.559 / 5.095|4.936 / 4.831|7.026|5.161|
| Fall |5.200 / 5.226|4.649 / 4.733|6.579|4.862|
| Late Swamp |4.577 / 5.244|4.186 / 4.527|5.526|4.355|

First19,931 / Repeat20,237 unique timestamped records. Fixed checkpoints have ample headroom on this PC, not sustained 60FPS certification. First short moving Spring4 and LateSwamp2 frame-budget misses; repeat LateSwamp1 (includes reset). Frame time max63.617ms first moving Spring. User's 40 FPS current main not tested against this. 
| Memory / startup | First | Repeat |
|---|---:|---:|
| Player READY |10.219s|3.326s|
| Coordinator startup |4.236s|.638s|
| OS working set peak |1001.39MiB|993.27MiB|
| Private bytes peak |1617.29MiB|1624.39MiB|
| Dedicated GPU process peak |559.02MiB|567.67MiB|
| Shared GPU process peak |276.07MiB|275.82MiB|
| Unity allocated first hammock → final |~318.8→326.1MiB|~320.9→324.4MiB|

Not cold OS boot, only sampled peaks; actual process counters not Unity allocation total. Warm cache helps startup. Final stress 9,742 unique records; high-occupancy Spring fixed GPU median Off4.095/One4.808/Two5.638/Three6.416ms, P95 6.018/6.824/7.889/8.763. Restored one medians4.795/4.946. Post-restore short motion max108.126ms, 2 frame misses. No extra shaft saved. Shutdown warnings on all three corrected players:1 TempJob,123 Persistent allocation warnings; telemetry ~9.24MB at exit. Not proved a long-running leak, not diagnosed/fixed. No guarantee of 60 FPS on target phone, nor full uninterrupted user-controlled course.

Sources: ../FUNGUY_AUTHORED_COURSE_PHASE13_WINDOWS_CORRECTED_RUNS_20261130.md and ../FUNGUY_AUTHORED_COURSE_FINAL_STRESS_AND_CLOSEOUT_20261201.md.

## Reproduce a proper main vs optimized performance comparison
### Step 1 — standardize
Make separate Development QA build in a local test branch/worktree from current main, no migration. Select correct WIP Level_1/2 in copied Build Profile. Enable Frame Timing Stats in Player Settings > Other Settings if necessary; ensure actual DirectX12 (Windows), same RTX3060, 1920x1080, render scale1, same scene output camera. Disable VSync and set targetFrameRate=-1 **only for QA**, confirm actual value after GameplayManager initializes. Keep release frame cap. Record commit, scene path, camera Z/FOV, quality tier, URP asset, renderer, active post profile, screen, API, GRD enabled, APV and platform. Keep player data isolated and existing builds untouched. For mobile compare actual target device/API (Vulkan vs GLES), native resolution/scale, refresh cap, power and thermal conditions; don't use PC results as mobile performance.
 
### Step 2 — measure baseline before changing
Unity Profiler > CPU Usage Timeline, GPU Usage if supported, Rendering, Memory. Use Development Build + Autoconnect Profiler; use Deep Profile only for specific script diagnosis (overhead changes FPS), Profile Analyzer for capture comparison. Frame Debugger for rendered objects, shadows, depth, transparencies, bloom and duplicate cameras (don't run timing benchmarks with it paused/enabled). Memory Profiler snapshots after startup and repeated resets, plus OS process memory and dedicated/shared GPU counters. Take screenshots of actual camera, not Scene View. Record median/P95/P99 CPU/GPU/frame intervals, 16.7ms misses, actual rendered resolution and valid frame timestamps. Discard delayed/zero/invalid GPU timing and avoid duplicates. 
At same camera and unchanged generated state, warm up at least2 seconds after settings switch. Record settled 20–30s or sufficient unique samples, then restore original and confirm baseline returns. For runtime stall testing do not freeze time: full normal launch, actual motion across all regions, player input, jumps, death/restart and finale. Repeat two fresh processes and long thermal run for mobile. Do not diagnose moving spikes by a static screenshot.

### Step 3 — identify limiting system
| Observation | Next investigation |
|---|---|
| GPU time near25ms while CPU render/main faster | GPU pass profiler, shadow atlas/casters, transparencies/overdraw, full screen features, resolution |
| CPU frame near25ms with GPU far lower | CPU Timeline main/render thread, scripting, physics, excessive submissions, Instantiate/Destroy, GC, render-thread sync |
| CPU & GPU both near25ms | paired toggles and thread timelines, waits and bottleneck coupling; do not add times |
| Frame interval ~25ms but CPU/GPU both low | cap/VSync/refresh cadence, waits, driver/present, device thermal/power; verify sample alignment |
| Intermittent spikes at block boundaries/reset | Instantiate/Destroy, uploads, pool initialization, GC, physics rebuild, asset warmup, scene load |
| FPS lower in Editor only | Scene View/Inspector overhead, editor player stats; test standalone |

### Step 4 — run ordered A/B
1. Compare actual current scene root overlap (single environment owner vs current). This is the most urgent level authoring fix candidate, not a proved benchmark cause.
2. Same quality/resolution/API, actual GRD On vs Off if PC uses disabled asset. Check batching/compatible shader variants.
3. Keep sun, selectively disable detail caster groups and test cascades. Main Mobile already low atlas/one cascade, current PC already2048/50m; don't raise to test values as an optimization.
4. PC SSAO Full→Half and Bloom Half→Quarter; measure independently. On Mobile no SSAO feature, focus real GPU passes.
5. Inspect transparent layers and density, LOD/mipmap/import settings if real GPU pass cost high. Compare visual quality. Test water/fog/AA/HDR separately, preserve effect dependencies.
6. If CPU bound, investigate procedural runtime vs fixed geometry, grid lifecycle, expensive Update, physics and UI rebuild rather than disabling visual quality.
7. Compare chosen combined configuration vs current main at **same real camera and gameplay route**, repeat restores. Save candidate only when measured improvements and visually accepted. Record exact asset paths and reason.

## Benchmark record template for every new level
| Field | Value |
|---|---|
| Main commit / QA build path / scene | |
| Hardware, API, 1920x1080 or device resolution, render scale | |
| Effective quality/RP/renderer/post profile, cap/VSync | |
| Actual camera X/Y/Z/FOV, player Z/speed, seed | |
| Active cameras/lights/GRD/visible objects and duplicate count | |
| Baseline CPU p50/p95/p99, GPU p50/p95/p99, frame p95/p99 | |
| Candidate CPU/GPU/frame percentiles; valid GPU samples and misses | |
| Restore measurement; screenshot links; visual differences | |
| RAM/private/GPU dedicated/shared peaks, ready time | |
| Decision: accept/reject, rollback path, remaining device risks | |

No current-main build/benchmark was run in this documentation task. The fastest useful next action is the current Level_1/Level_2 runtime census plus a matched uncapped main baseline, then verify the first suspect rather than perform another prototype-only optimization.
