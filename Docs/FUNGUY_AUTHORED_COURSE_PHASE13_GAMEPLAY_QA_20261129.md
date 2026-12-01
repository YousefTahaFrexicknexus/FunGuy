# FunGuy — Phase 13 controlled gameplay and lighting QA

2026-11-29 | Test-Great-Look | Unity 6000.3.9f1, Windows DX12 Editor. Scene: Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity. P07/P05 saved profile, current 72-cell APV, Medium16 shaft and finale fog fade preserved. No build or commit.

## H02: lighting comparison screening
Actual SpringMain READY camera, player Z815, seed1337, same frozen generated state within each A/B/A. 766x511 game-view captures. P07 active, APV loaded, user sun (77.65,90,90), quarter bloom. Temporarily swapped unsaved copy of P07 with m_LightProbeSystem=0; confirmed native APV unloaded, restored original pipeline and loaded data. Separately changed only directional sun rotation to original vertical (90,0,0), restored exact rotation from runtime ledger. Source hashes unchanged in both tests.

| Change from final | RGB >=12/255 changed | Baseline restored >=12 difference | Editor draws |
|---|---:|---:|---|
| APV off | 0.130804% | 0%, RGB pixel-identical | ~419 both |
| Vertical sun | 61.197519% | 0.007920% | ~419 vs ~416–417 |
APV warmup/trial differ slightly (.079709% significant), and first status sample during swaps showed temporarily reset grade values; subsequent samples returned expected .04/2/5. Do not overinterpret precise tiny pixel differences. Vertical-sun restoration not pixel-identical but negligible residual. Original baked data unchanged, so vertical direct-light comparison is not a rebake with matching vertical indirect light. Retain user's side-lit sun and APV. Earlier V08 matched APV comparisons with real moving dynamic frog and neutral sphere on prior 58-cell bake, S11 current Medium/Low/Off screenshots and earlier actual shaft bounce, P08 quality-only combined comparison and D05 historical sun/canopy visuals are supporting evidence, not an identical full original-scene baseline. True original unmodified realtime scene vs final complete moving A/B and real GPU timings remain deferred. Current H02 development screening complete, not performance signoff.

## H03/H04/L06: actual gameplay motor, staged tests

- Ordinary hammock launch API (not human gesture): 1 launch event, 66 samples and 4 native game-view captures, actual dynamic player and input/camera active. Z -0.279 to 39.532, peak Y16.230, FOV reached ~80. No new environment instances. First attempt before warmup refused; successful repeat after seam tests and hammock reset.
- Existing Swamp linked mushroom/lilypad at Z200.4: staged physical approach with injected forward input and initial momentum4/velocity55, one PlayerBounced and one OnMushroomLanding, 86 samples; peak Y28.389, final observed maxZ306.244, linked visual local Y range -.1262 to .0136. No generated environment blocks. Staged not normal human input.
- Same-scene READY dev starts, actual dynamic motor, initial 30 forward velocity and forward MovementInputFrame, 1.4s sampling intervals; exact same 15 section IDs, 334 active colliders and 2601 active enabled renderers (incl LOD alternatives), zero spawned environment blocks, APV loaded in all 53 samples.
| Case | Samples | Player Z observed | Boundary crossed |
|---|---:|---|---|
| BeforeSpring | 13 | 465.17–485.89 | 480 |
| BeforeFall | 13 | 1105.19–1126.59 | 1120 |
| BeforeLateSwamp | 13 | 1745.11–1766.36 | 1760 |
| NearFinale | 14 | 2284.00–2296.91 | approach only |
One failure event occurred after the recorded late-swamp crossing and before first finale sample; not a seamless uninterrupted run. Five reset events include harness dev starts/final reset, not five deaths. Speed decays under motor constraints; initial 30 is not sustained maximum. All recorded samples had APV loaded (old legacy LightmapSettings probe_count=-1 in summary is not evidence APV unloaded).
- Finale: real existing motor staged Z2284/Y9.5 momentum4, forward velocity50 (peak observed76.46), actual end launcher Z2312.5, existing trigger at terminal geometry: 189 samples, peak observed Z2399.993/Y66.768; ToBeContinuedScreen visible and hasTriggered true, timeScale0 at first observed finale, one later failure and reset to hammock with grid48, timeScale1. This confirms the actual endpoint transition, not completion from a normal unassisted run. Geometry Z2400, finite spawner cap2360, grid cap2260 verified by current H08 assertions and 15 section inventory. Distinguish these three caps. Peak Y66.768 in this staged finale is not a proof of globally largest possible jump.
- Current Phase12 captures and resource/overlap audits include dense Spring, Fall, Late Swamp and finale at exact READY camera. Historical V07/V08 actual separate motor crossings include connector boundaries1600/2240 with previous lighting setup; these are not current uninterrupted full-course runs.
- H03/H04 and L06 development screening closed under deferred user testing instruction. Full human gesture/input, uninterrupted complete course, maximum reachable jump and full-speed natural LOD/visible-pop/grade, precise performance/motion/device acceptance remain deferred, not passed. No static environment changes.

## H05: real death-plane/restart
Three separate staged drops from Y=-4 (real death height=-5), body downward velocity -4 after normal launch/developer-start flow. No ReportFailure or manual GameplayReset during observation. Actual DeathPlaneResetVolume caused FellBelowDeathPlane and exactly one reset per case.
| Staged Z | Failure | Reset | Observation time to holding/reset check (s) | Score | Grid | Section IDs | APV |
|---:|---:|---:|---:|---:|---:|---|---|
|110|1|1|.603|0|48|same|loaded|
|480|1|1|.896|0|48|same|loaded|
|2284|1|1|.604|0|48|same|loaded|
All returned to Z approximately -.395, hammock holding, player state Active, flow ready, one loaded scene, 15 fixed blocks, zero new environment objects. Sampled tracked allocated memory 1530279152/1529917664/1530561900 bytes; not monotonic substantial growth, not a long-session leak proof. Harness disabled input during drop observation and restored prior flag on completion; no claim of post-reset touch/UI visual or long-run/device memory pass. H05 development death lifecycle completed.

## H13 coverage and blockers
Current continuous physical samples are short separate segments: hammock -0.279..39.532, Swamp staged bounce around 200.4 to306.244, staged crossings465..486,1105..1127,1745..1766, finale staged approach2284..2399.993. All other areas only have prior historical moving runs, static checkpoints, scene inventory or numeric grade/APV coverage. Current seed is insufficient for pixel-deterministic replay across reset; compare same generated state. No uninterrupted 2400m full-course run. No proof of peak reachable jump or no-pop dynamic APV. H13 coverage classification recorded; no unsupported 60FPS claim.

Pending: L01/H06/H07 hardware startup, true CPU/GPU frame times and RAM/VRAM; D09 baked green bounce A/B not established; S10 shaft GPU timings and overlap stress, S12 further selective shaft placement, G11 decor measured GPU budget; H09 explicit player build approval, H11–H12 final handover/index, H14 checklist reconciliation, H15 explicit production adoption. Git-ignored experiment dependencies remain transfer blocker. No shared scene/pipeline/material/bake edits in this batch. Final scene SHA256 e355311c8c73d97a073106243fefa2caae7ae63ceb7fdd12d5426e55b191920a matches baseline, clean Edit Mode 18 roots/15 segments, timeScale1. Evidence folder work/authored-course-phase13-gameplay-20261129/ includes H02 PNG/ABA JSON/metrics, R06 launch CSV and captures, R08 bounce CSV, L06 high speed CSV/status, H05 deaths CSV/status, R10 finale CSV/status and exact baseline scene backup. No build or commit.
