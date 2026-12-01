# FunGuy — Phase 10 G02/G03/G07: Live LOD Selection, LOD Bias, and GPU Resident Drawer

**Date:** 2026-11-15
**Branch:** `Test-Great-Look`
**Scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`
**Unity / rendering:** 6000.3.9f1 Windows Editor DX12; URP Forward+; SRP Batcher enabled; GPU Resident Drawer configured and **confirmed active** in Instanced Drawing mode.
**Outcome:** **G02 experiment: no newly accepted visual+submission optimization. G03: short movement trace PARTIAL, fastest-speed acceptance OPEN. G07: native batch aggregation confirmed, on/off performance comparison OPEN.** All tests were Play-only, restored, and left the saved test scene, optimized APV bake, production RP/QualitySettings assets and user changes untouched.

## Why the earlier G02 threshold tests had no effect

Read the plan and `Docs/FUNGUY_AUTHORED_COURSE_PHASE10_G02_ASPEN_LOD_THRESHOLD_AUDIT_20261115.md`. Prior trials modified the **second** threshold, `GetLODs()[1].screenRelativeTransitionHeight` (~0.146–0.148), which affects **LOD1→LOD2**, not **LOD0→LOD1**. Both earlier and new attempts left rendered triangles and screenshots unchanged.

Native live editor inspection established:
- `UniversalRenderPipelineAsset.gpuResidentDrawerMode=InstancedDrawing`, `GPUResidentDrawer.IsEnabled()=true` by reflection, renderer path `Forward+`, SRP Batcher `true`.
- Active quality level 1; `QualitySettings.lodBias=2.5`; `maximumLODLevel=0`; GPU Resident Drawer camera occlusion culling disabled.
- 722 authored LODGroups, all enabled and CrossFade; 342 Aspen groups, 178 with three or more LODs.
- Spring gameplay Camera: world Z807, vertical FOV70°, far clip 200m. Many Aspen groups have `LODGroup.size` ≈17.1–19.9 **and transform lossy scale ≈4.5–6.94**. Size used to calculate projected LOD height scales with transform. At the 12 sampled Aspen trees 20–100m forward, approximate projected group-height ratios after multiplying LOD Bias range **1.78–4.30**, all above the LOD0 transition threshold ≈0.498. This is a **model-based explanation** for why changing the first threshold to 0.65 or even 0.85 produced no submissions change. The actual render selection was further validated by the forced-LOD experiment below.
- The large scaling means many trees can remain highest-detail until near the camera far clip; merely raising a threshold to less than 1 may not change their displayed mesh.

**Important:** This is not evidence that the models need their Transform scales changed. **Never rescale the trees to optimize LOD**, as that would break their intended silhouette/scene composition. Tests below altered only runtime LOD state.

## Controlled SpringMain quality LOD Bias A/B

Staged real SpringMain at player Z815, gameplay Camera Z807, APV loaded. Set Time.timeScale=0 but allowed GameView rendering via background updates. Captured same 766×511 camera for each variant, with three small time-separated UnityStats observations. Changed `QualitySettings.lodBias` **only in Play** and restored 2.5, verifying the original `ProjectSettings/QualitySettings.asset` SHA unchanged.

| Play-only Bias | DrawCalls | SetPass | Submitted triangles | Δ vs baseline | Screenshot pixels changed ≥12 RGB |
|---|---:|---:|---:|---:|---:|
| **2.5** original | **531** | **242** | **858,740** | — | — |
| 2.0 | 531 | 242 | 858,740 | no change | 0% |
| 1.5 | 531 | 242 | 858,100 | −640 triangles | 0.0192% |
| 1.0 | **551** | **250** | 827,560 | −31,180 triangles **but +20 draws/+8 SetPass** | 0.4134% |

**Decision: reject lowering the project-wide LOD Bias** for this Spring view: it worsens submission count before offering meaningful triangle savings. This is a PC Editor comparison, not GPU-ms or a device benchmark. Evidence `Spring_Z815_LODBias_*.png`, `analyze_lodbias.py`, screenshot JSON/CSV/contact.

## Forced-level proof: render path responds to LOD changes

On 12 three-level, camera-frustum-candidate Aspen groups 20–100m forward, with the scene unchanged elsewhere:
- ForceLOD(2) last level: **507 draws / 236 SetPass / 711,248 submitted triangles**. This is −24 draws, −6 SetPass, and −147,492 triangles versus baseline. Game-camera BRG stats changed to 227 visible instances, 150,830 visible primitives, 47 commands (baseline 223/163,108/43). A selected LOD level can change both geometry and batching mix.
- ForceLOD(1) middle level: **507 draws / 236 SetPass / 733,268 triangles** (−125,472 triangles versus baseline), but the normal beauty screenshot changed **13.6447%** of pixels ≥12 RGB, versus **13.8642%** for ForceLOD(2). Silhouette/art differences are too large for unreviewed promotion.
- `ForceLOD(-1)` restored **all 12 groups**; render totals returned to 531/242/858,740 and scene remained clean. Source artwork and meshes were never modified.
- Baseline vs later restored screenshot showed ~0.204% temporal drift; do **not** mistake all difference percentages as exact isolated renderer cost.

**Decision:** Forced levels are useful diagnostics and confirm Unity honors LOD selection, but not acceptable scene settings here.

## Correct threshold and scene-local group-size trials

A subsequent safe correction changed the **first transition** (`GetLODs()[0].screenRelativeTransitionHeight`) for 12 nearby three-level Aspens, instead of the second transition as in previous tests:
- Threshold 0.65: **531 draws, 242 SetPass, 858,740 triangles**.
- Threshold 0.85: same, reflecting extremely large projected group height at the current scale/bias.
- Original LOD0 threshold restored for all 12 using per-renderer instance-ID/float SessionState backups.

Changed only `LODGroup.size` on 18 three-level Aspen groups in Spring camera bounds, 80–220m forward:
- Original size: 531 draws, 242 SetPass, 858,740 triangles.
- **0.5× size**: identical submission totals.
- **0.3× size**: **541 draws, 246 SetPass, 839,970 triangles** (−18,770 triangles, but +10 draws/+4 SetPass). The recorded beauty pixel delta ≥12 RGB was 0.2146% vs baseline, while the fully restored control also drifted 0.2039% due ongoing effects; **do not claim a causal 0.2146% visual impact** from this test.
- Restored all 18 original sizes exactly from float-roundtrip SessionState ledger and confirmed baseline stats and clean scene.

**Decision:** reject the size reduction because it increases draw/SetPass submissions. Modifying LODGroup size also changes how Unity calculates size-based selection and may affect culling, requiring especially careful moving-camera and shadow verification. No size or threshold override was saved.

## G07: actual GPU Resident Drawer usage, not just checkbox

Read Unity's installed GPUDriven runtime source, used the internal Rendering Debugger data already provided by Unity, and inspected it via reflection **without changing production RP Asset**:
- `GPUResidentDrawer.IsEnabled()` returned **true**.
- Enabling `DebugRendererBatcherStats.enabled` temporarily for the Editor QA produced **11 live culler views**, including the Scene camera, real Game camera and four split shadow-map views. **Do not conflate the large Scene camera counts with the Game camera.**
- Game `Camera` `GetInstanceID()=284008`, SpringMain Z807: **223 visible GPU-resident instances, 163,108 visible primitives, 43 draw commands**.
- Main-light split 0/1/2/3: visible instances **47 / 97 / 147 / 127**, grouped commands **19 / 44 / 58 / 43**.
- Scene camera: 1,303 instances and 109 commands; **not** gameplay camera.
- In forced-LOD2 test the game-camera group became 227 instances and 47 commands, proving the culler/instance counts respond to LOD changes.
- View stats reported CPU and GPU instances equal in this capture. Camera occlusion was configured off, so no occlusion-comparison savings can be claimed.

**Interpretation:** This *proves active GPU Resident Drawer grouping for actual scene placements* (e.g. 223 camera-visible instances represented by 43 command groups), not just a checkbox. But commands are not exact `UnityEditor.UnityStats.drawCalls` or GPU milliseconds. **G07 stays PARTIAL** pending compatible paired GRD-enabled vs disabled timing/submission comparison if that test can be done safely using a copied RP asset, without overwriting the user's modified `Assets/Settings/PC_RPAsset.asset`. Do not claim a numerical FPS gain.

Raw counters: `work/authored-course-phase10-g02-lodbias-20261115/G07_NativeGRD_ViewStats_Spring.csv`.

## G03: moving camera and LOD selection (partial, not fastest)

With all LOD/bias tests restored and GRD culling diagnostics still enabled, staged FallMain and attempted an eight-second scripted **no-input** moving observer, sampling every ~0.5 seconds via `EditorApplication.update`:
- Safety timeout ended the observer after 10 recorded samples spanning **4.58s**, so it did **not** complete the requested eight seconds.
- The gameplay camera moved from **Z1442 to Z1464.46**, the player from **Z1450 to Z1472.46**, before the usual no-input stall/fall sequence. Not a highest-momentum or input-controlled fastest-speed run.
- Valid real Game camera GRD counters varied approximately **197–200 visible instances and 47–49 grouped commands** after readiness, with native submitted triangles ~787k–798k during the captured stage.
- The very first sample was during a transition (279 draws, 117 SetPass, GRD stats −1) and **must be excluded from any steady-state measurement**.
- **0 errors/exceptions**, authored root childCount **15 at all ten samples**.
- Log `work/authored-course-phase10-g02-lodbias-20261115/G03_FallMoving_GRD_PartialTrace.csv`.
- **G03 stays open:** no fastest-speed momentum test, full-course input-driven moving playback, individual LOD transition screenshots, or shadow/reflection popping acceptance.

## Files and cleanup

Evidence directory: `work/authored-course-phase10-g02-lodbias-20261115/` includes:
- `G02_LodAndGRD_ControlledResults.csv`, `G07_NativeGRD_ViewStats_Spring.csv`, `G03_FallMoving_GRD_PartialTrace.csv`;
- Four full-size `Spring_Z815_LODBias_*.png` beauty screenshots, forced LOD1/LOD2 and auto-restored PNGs, two corrected threshold tests, group-size 50% and 30% screenshots, contact sheets, and reproducible Python diff scripts/results.

**Final safety checks after exiting Play:**
- Original `QualitySettings.lodBias=2.5`, `Time.timeScale=1`, `Application.runInBackground=false`.
- `DebugRendererBatcherStats.enabled` restored to **false**; native URP Overdraw mode **None**.
- All ForceLOD groups reset to automatic; all 12 original first thresholds and all 18 original LODGroup sizes restored. Transient backing SessionState keys cleared.
- Test scene active, clean Edit Mode, **18 scene roots**, protected authored root **15 children**, zero Console errors/warnings, no builds, no Git commit.
- SHA-256 unchanged from before this session:
  - `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`: `fa29c91f85e5266ea2d555aefe519fed4fb35122f0d91ea982ce061ca136e3b0`
  - `Assets/_Game/LightingExperiments/AuthoredCourse/APVTrial/APVTrial_SpringSingleScene_BakingSet.asset`: `fed338dbf1ef4a991773aea4c48db3ad4d7bf2dcd23d31696c9b9652bb621ac3`
  - `ProjectSettings/QualitySettings.asset`: `cd82d2830f2e39c73ebc0fbf50386eeff04fdb6ba330150ae2fa43f985ad5443`
  - `Assets/Settings/PC_RPAsset.asset`: `62acd88bf1c0f39768c477d0b77bbd46b6a4a15ce023226c57669d68b49c2ffb`

**Recommendation:** Keep the already persisted grass/coin shadow optimizations and current quality/LOD configuration. New LOD promotion should prioritize cheaper LOD meshes with **compatible material/shader batching** and visually matching silhouettes, followed by actual moving cross-biome acceptance. Avoid raising only the wrong middle threshold or shrinking LODGroup bounds indiscriminately. G02/G03/G07 remain open for these gates; the achieved technical diagnosis and actual GRD traces are documented.
