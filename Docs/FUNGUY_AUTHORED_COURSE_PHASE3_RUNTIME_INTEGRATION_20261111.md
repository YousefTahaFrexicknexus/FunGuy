# FunGuy — Phase 3 runtime integration completion

**Date:** 11 November 2026  
**Project:** `D:/Work/FunGuy` · **Branch/HEAD:** `Test-Great-Look` / `7bfce2e`  
**Environment:** Unity 6000.3.9f1, Editor Edit/Play Mode. **No Windows player build, Editor restart, commit, production scene overwrite or quality/prefab change.**

## Decision and implementation — R01

The prototype uses an **opt-in component beside the existing BlockSpawner**, rather than replacing `RunFlowCoordinator` or changing the legacy scene generation system.

- **New source:** `Assets/_Game/Scripts/Blocks/AuthoredFixedEnvironmentProvider.cs`. Requires `BlockSpawner`; component attached exclusively to `Main2EnvironmentBlockSpawner` in `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`. Serialized `authoredRoot` points to the scene's `AuthoredEnvironment` root.
- **Shared, guarded dispatch only:** `Assets/_Game/Scripts/Blocks/BlockSpawner.cs` now caches the optional `GetComponent<AuthoredFixedEnvironmentProvider>()` and delegates its coordinator-facing `ResetSpawner`, `EnsureSpawnedThrough`, `UpdateStreaming`, `ClearSpawnedBlocks`, `CopyActiveBlockViews`, and `ActiveBlockCount` behavior **only when that explicit provider exists**. With no component, the old finite and Infinite code branches run as before.
- **No edits to `RunFlowCoordinator.cs`, `GridCourseStreamer.cs`, source prefab assets or production scenes.** `SetRunFlowManaged`, `SetStreamingTarget`, the coordinator's warmup cursor, grid cleanup/build, player lifecycle and event dispatch remain existing implementations.
- **Provider contract:** Refuse fixed-mode use outside the exact prototype scene path, a missing/inactive or displaced root, wrong 15-element sequence/root count, changed stable placement IDs, wrong Z/rotation/scale, missing colliders, a nonfinite request, or a request beyond authored Z2400. Validate colliders and call `Physics.SyncTransforms()` on each `ResetFixedEnvironment` **before coordinator's grid generation**. `EnsureReadyThrough` and `UpdateFixedStreaming` allocate **zero environment GameObjects**. Fixed scene prefab instances remain alive across resets. No per-frame full-scene Physics sync.
- **Readiness observability:** `IsEnvironmentReady`, `ResetCalls`, `EnsureCalls`, `StreamingCalls`, `LastResetFrame`, `LastEnsureFrame`, `LastColliderSyncFrame`, `SegmentCount`, and `AuthoredEndZ`.
- **Editor entry point:** `Assets/Editor/FunGuyAuthoredCourse/FunGuyAuthoredCourseEditorTool.cs` now calls the scene's menu **Tools → FunGuy → Authored Course → 60 Open Authored Prototype (Fixed Mode)** rather than incorrectly reporting Edit Mode-only. The existing environment placement/validation menus remain.

**Safety checkpoint:** `work/authored-course-phase3-20261111/checkpoint_before_R01/` includes the original spawner, production finite/Infinite scenes, prototype/manifest, Editor placement tool, main plan, Git status/HEAD, and an eight-file hash manifest.

## Direct coordinator calls accounted for — R01 to R05

| Existing coordinator phase | Environment call | Behavior with explicit fixed provider | Evidence |
|---|---|---|---|
| `Awake` / `TakeGenerationControl` | `SetRunFlowManaged`, `SetStreamingTarget` | Existing ownership and streaming targets, no replacement coordinator | R02 Play startup |
| Warmup setup | `ResetSpawner`, `EnsureSpawnedThrough`, then `BuildInitialGrid` | Validate 15 scene prefab instances and active colliders, physics sync, then unchanged generated grid | R02 Play startup |
| Warmup cursor / regular Update | `EnsureSpawnedThrough`, `UpdateStreaming`, then `gridStreamer.UpdateStreaming` | Provider counts requests, confirms retained world; never instantiates/recycles authored environment blocks | R04 warmup/streaming counters |
| `RunInternal` start/reset | `gridStreamer.ClearGeneratedWorld` → `ResetSpawner` → `EnsureSpawnedThrough` → `BuildInitialGrid` | Existing grid cleanup, complete environment readiness/sync, generated grid rebuild and player reset | R03 Play probe, R09 cycles |
| Inspecting environment | `ActiveBlockCount`, `CopyActiveBlockViews`, `NextSpawnZ` | 15 source-linked scene objects, stable GUID-derived IDs, finite authored end Z2400 | R01 Editor probe; R12 Edit Mode |
| No explicit provider in old scenes | All above | Original streaming/pooling/finite/unbounded generation behavior | R11 legacy regressions |

The real finite grid is still generated from its original profile, uses its existing physics raycast against authored colliders and has **48 visible slices**. Grid pooled objects are correctly reused on reset; an initial test incorrectly required *new* grid instantiations, which was fixed to accept existing pool hits. The corrected same-frame reset readiness/order/idempotence check passed.

## R01–R06 — Startup, warmup, reset and real hammock launch

- **R01 Editor guard smoke:** 15 linked views, fixed `ActiveBlockCount=15`, `NextSpawnZ=2400`, zero environment instances created, Reset/Ensure/Update delegate invoked once. Source scene remained clean.
- **R02–R05 Play Mode:** Built actual 48-slice generated grid against loaded authored world. Warmup completed to `StartupProgress=1`, `IsStartupReady=true`; initial spawner created zero environment blocks and 15 authored objects remained. Real `GameplayReset` fired exactly one reset event, same-frame `LastResetFrame`/`LastEnsureFrame`/`LastColliderSyncFrame`, same 15 scene instance IDs, grid rebuilt using pooled slices, and 0 new environment objects. See `work/authored-course-phase3-20261111/R02_R05_play_reset_probe.txt` (final `PASS=True`).
- **R06 real hammock launch:** One launch event; actual Rigidbody/motor enabled and player state Active, gameplay camera enabled and FOV moved from around **81° to 80°**. Sampled 54 player/camera readings over ~2.5 seconds, runner advanced to ~Z44.2. Four true 1280×720 camera captures and `R06_real_hammock_launch_camera.csv`; this is a targeted launch, not a full biome traversal.

## R07–R08 — Score, coins, death plane, bounce/pad response

- **R07 score + HUD:** Real short launched traversal advanced distance score to **25** and HUD score text to **25**. Calling the real enabled `Collectable.Collect()` twice generated **one coin event**, set `IsCollected=true`, and advanced HUD coin count **0→1**. Raw evidence `R07_score_coin_hud.csv` and `R07_score_coin_status.txt`.
- **R07 death:** Real player below active `DeathPlaneResetVolume` threshold Y=-5 produced exactly **one `FellBelowDeathPlane`** and **one RunReset**. Returned to hammock near Z−0.4; grid48, fixed blocks15, no environment allocations. Evidence `R07_death_plane_lifecycle.csv` and `R07_death_status.txt`.
- **R07 finale:** Covered in R10 below.
- **R08 collision and animation:** Verified a *linked* authored pad's `MushroomLauncher.OnLaunchPlayer` UnityEvent persisted with target `LilypadMotion.DipLaunchPad`. A staged real Rigidbody collision near pad Z200.4 caused **one PlayerBounced event and one landing event**; the linked pad visual dipped to **−0.1417 local Y** and resurfaced. Environment remained at 15, none generated. Evidence `R08_linked_pad_bounce_dip.csv`, `R08_status.txt`. This resolves the Phase2 manual dip uncertainty **for the tested pad**. It is **not** an exhaustive all-81-pad collision test.

## R09 — Six reset cycles across the course

`R09_start_and_mid_seam_reset_cycles.csv` and `R09_reset_status.txt`:

- **Three** resets at start and **three** initiated from staged real-motor approaches near Z**479.12**, **1119.25**, **1759.33** (6 cycles total).
- **One RunReset event each**; same 15 linked prefab instance IDs, unchanged authored root, **0** generated environment instances, **48** grid slices, successful player return to the start hammock near Z−0.4.
- Deliberately did **not** implement an unsupported mid-course checkpoint. Changing the coordinator spawn pose alone is overridden by the existing hammock behavior; the test validated resetting **from** the mid-course seams back **to** the regular start.

## R10 — Near-end / final launcher / finale / post-final reset

`R10_end_approach_runtime.csv`, `R10_end_approach_status.txt`:

- Kept distinct endpoints: generated grid cap **Z2260**, standalone generated final launcher **Z2312.5** (10 × 5-unit cells plus center past grid end), fixed environment spawner cap **Z2360**, final authored geometry **Z2400**, and source finale transition collider centered near **Z2403.1**.
- Staged an actual motor traversal starting at **Z2284**, saw the generated end prefab, reached finale at approximately **Z2399.85**, triggered the `GlassBreakTreanstion` ending screen, then observed exactly **one failure/reset** afterward and Time.timeScale restored to 1. Environment retained its 15 linked roots with 0 environment allocations.
- This confirms *one staged end-to-end final-segment path*, not every possible finale trajectory or a full Z0–2400 player-driven run. The endpoint policy remains a design decision for future T05/full-course QA; do not silently align the four coordinates.

## R11 — Both original modes regressions, actually played

| Original scene | Real Unity Play Mode result | Fixed marker? |
|---|---|---|
| `MushroomRunnerGameplay.unity` | **PASS.** Warmup succeeded; source streamed 6 active blocks at start, catch-up to 8 and Z1280, standard grid48, one reset event, 6 active blocks after reset | None |
| `MushroomRunnerGameplay_Infinite.unity` | **PASS.** Infinite spawner and grid endpoints, streamed 6→10 active blocks and Z1600, standard grid48, one reset, 6 blocks afterward | None |

Evidence: `R11_finite_runtime_regression.txt`, `R11_infinite_runtime_regression.txt`. Both source scene assets remain unchanged.

## R12 — Repeatable automated Edit/Play Mode assertions

`Assets/Editor/FunGuyAuthoredCourse/FunGuyAuthoredFixedModeTests.cs` adds repeatable programmatic checks through **Tools → FunGuy → Authored Course → 80 Run EditMode Fixed Checks / 90 Run PlayMode Fixed Checks**. These are Editor menu-run assertions, **not** results from Unity Test Runner NUnit assemblies.

- **Edit Mode: 45/45 PASS**, including all 15 stable IDs, true Unity prefab-source links, each 160-unit Z segment, all 375 colliders, direct dispatcher Reset/Ensure/Update/Clear idempotence, no extra prefab instances, and no fixed-mode marker in finite or Infinite original scene files.
- **Play Mode: 17/17 PASS**, including original startup warmup, readiness and sync, grid48, three successive run-reset cycles with one event each, unchanged 15 instance IDs/no generated environment blocks, and distinct endpoint values.
- Final post-compile **Edit Mode rerun again passed 45/45**; the saved prototype remained clean and no temporary test scene roots were left behind.

Evidence: `R12_editmode_fixed_checks.txt`, `R12_playmode_fixed_checks.txt`, `R13_final_editor_validation.csbody.txt`.

## R13 — Source integrity, compiler and console

- Unity Editor finished script compilation and assembly reload, **zero compiler errors**.
- The latest Editor console reports **14 warnings**, all in pre-existing Editor lighting/QA utilities (12 `CS0618` obsolete `Lightmapping.giWorkflowMode`, 2 `CS0414` unused fields); **0 diagnostics in new authored-course/provider/test source**. See `work/authored-course-phase3-20261111/R13_console_latest.json`.
- Phase0 baseline `phase0_source_hashes_sha256.txt` has 41 original files; **40/41 unchanged byte-for-byte**, with the **sole intended exception `Assets/_Game/Scripts/Blocks/BlockSpawner.cs`**, which contains guarded opt-in behavior. Both original gameplay scene files, all original captured prefab/config assets and PC URP/quality assets retain their baseline hashes.
- One original grass material (`TFF_Grass_Patch_01A.mat`) acquired an unexpected single-property `_Color1Level: 0.35→0.156` change after the clean R01 checkpoint during Unity Phase3 testing. The changed file, original, and Git patch were saved under `work/authored-course-phase3-20261111/R13_grass_material_auto_restore/`; the live material was returned **byte-for-byte to HEAD**. Git content hash and `git diff` agree no material content delta remains.
- **Git tracked content diff now includes only intentional `BlockSpawner.cs`.** All other new files are isolated prototype/Editor tooling/docs; no Git commit was made.
- Unity finished in **Edit Mode** with `MushroomRunnerAuthoredCoursePrototype.unity` active, **scene.isDirty=false**, 15 placements, 3 expected cameras, 0 temporary QA roots, and placement validator **0 errors**. See `work/authored-course-phase3-20261111/R13_phase3_integrity_summary.json`.

## Important scope distinctions / remaining risks

**Phase 3 establishes a playable fixed-scene runtime in Unity Editor**, verified by staged probes and both legacy mode regression checks. It does **not** yet prove a **continuous human/player-input-driven Z0–2400 run**, every spring/fall/late-swamp reachability margin, all 81 pad contacts, full-course seam physics, Windows player GPU/frame-time results or the later APV/lighting strategy.

No new scene was added to `EditorBuildSettings.scenes`. Never make a Windows player build, enable APV or edit production URP/lighting files without following the plan's approval and safety checks.

**Next task:** `T01` — Create the 15-placement course overview with landmark/jump/grade/shaft/APV coverage status, referencing the existing precise scene manifest and baseline QA. Then T02 prototype-only biome entry points and subsequent full-course testing.
