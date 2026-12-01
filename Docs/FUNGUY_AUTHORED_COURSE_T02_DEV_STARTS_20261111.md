# FunGuy — T02 prototype-only biome development starts

**Date:** 2026-11-11  
**Workspace:** `D:/Work/FunGuy`, Unity Editor 6000.3.9f1  
**Status:** **T02 complete, 30/30 focused verification checks passed**. Targeted developer entry-point testing, *not* a continuous player-driven course run and *not* a Windows player build.

## Open and use in Unity

Open `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity` (or **Tools → FunGuy → Authored Course → 60 Open Authored Prototype (Fixed Mode)**), enter Editor Play Mode, and allow the original world warmup to finish. Then select:

**Tools → FunGuy → Authored Course → Dev Starts**

The commands start exactly the same authored environment, RunFlowCoordinator, generated-grid system, player motor, gameplay Camera/Cinemachine and HUD as the regular game. They do **not** create a substitute test scene or disable normal collision and interactions.

| Menu command | Requested initial world Z | Purpose |
|---|---:|---|
| 00 Return To Hammock | −0.4 | Restore normal launch, generated grid/profile behavior and zero score |
| 01 Before Spring | 465 | Approach Z480 early-swamp → spring seam |
| 02 After Spring | 495 | Enter spring immediately after Z480 |
| 03 Spring Main | 815 | Representative middle spring area |
| 04 Before Fall | 1105 | Approach Z1120 spring → fall seam |
| 05 After Fall | 1135 | Enter fall immediately after Z1120 |
| 06 Fall Main | 1450 | Fall landmark / linked pad region |
| 07 Before Late Swamp | 1745 | Approach Z1760 connector → late-swamp seam |
| 08 After Late Swamp | 1785 | Enter late swamp after Z1760 |
| 09 Late Swamp Main | 1955 | Representative middle late-swamp area |
| 10 Near Finale | 2284 | Approach generated last launcher and original finale |

A `AuthoredCourseDevStartController` MonoBehaviour is present **only in the authored prototype scene**. Its Inspector exposes optional `startupPoint` and `applySelectedPointAfterWarmup`; both default to **normal Hammock / auto-start disabled**, so simply pressing Play preserves normal gameplay. Manual menu commands work during Play. When choosing another dev start, the tool invokes the game's existing reset, never silently turns a dev start into a mid-course gameplay checkpoint. External death/retry clears the tool's ready indicator and restores the default hammock; select a start again if needed.

## Architecture and source safety

Files:
- `Assets/_Game/Scripts/Blocks/AuthoredCourseDevStarts.cs` — **`#if UNITY_EDITOR`** runtime-only prototype component, not compiled into a standalone player
- `Assets/Editor/FunGuyAuthoredCourse/FunGuyAuthoredCourseDevStartMenu.cs` — Editor Play Mode commands
- `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity` — one additional Editor-only controller root
- Safety snapshot: `work/authored-course-phase4-20261111/checkpoint_before_T02/`

No source `GridCourseStreamer.cs` code, `GridCourseGenerationProfile.asset`, original production scene, environment prefab, material or quality setting was edited.

**Deterministic dev preview:** The source generation profile normally randomizes its seed, so a normal restart is not guaranteed to select the same mushrooms. Dev starts perform a standard reset and build the original first **48 slices**, then use reflection only on the grid streamer's existing **non-serialized** `System.Random`, `consecutiveEmptyMushroomRows` and `consecutiveEmptyCoinRows` to seed late rows with **1337** and reset the two row streaks. A temporary cursor advances the original grid in bounded steps of 50 world units/frame while the player remains at the hammock. The Editor tool then uses the real `HammockSlingshot.LaunchImmediately` transition, resets the motor to the selected **airborne inspection start**, teleports the existing Cinemachine follow target without a lengthy camera pan, restores normal grid streaming from the real player, and calls the score manager's `ResetScore`/`SyncPlayerPosition` so skipping thousands of world units does not award free points.

This is a **developer injection** (requested coordinates around biome boundaries), not an authored gameplay landing/checkpoint or proof those spots have safe reachable jump chains. It never edits the serialized grid profile reference. The in-memory RNG controls newly generated late rows, whereas the first Z0–240 starting rows intentionally still follow normal original-profile behavior. The normal hammock reset restores the game's original randomized generation.

The initial temporary ScriptableObject **profile-clone approach was discarded** during T02 because it dirtied the Editor scene on Play exit, and an extra verification probe stalled once. The replacement uses *non-serialized runtime fields only*. After the final repeated Play Mode checks, the saved authored prototype reopened/returned with **`scene.isDirty=false`** and the original source grid profile still assigned.

## T02 runtime results

`work/authored-course-phase4-20261111/T02_dev_start_matrix_runtime_seed.csv` contains **12 real Play Mode cases**: ten unique developer starts, an extra repetition of Z1135, and restoration to the hammock. Validation is in `T02_final_validation.json`.

All **11 development jumps** passed:
- The same **15 linked authored environment roots and Unity instance IDs** remained; BlockSpawner instantiated **zero** streamed environment blocks.
- Player entered **Active** state, `HammockSlingshot.IsHolding=false`, and the **actual normal gameplay Camera** became active.
- Actual player world Z matched the selected start region (after approximately 0.22 seconds of real motion), normal camera followed about ten world units behind, effective FOV approximately **80–81°**.
- The original grid showed **48 active generated slices** at all points within the grid generation range, while the near-finale jump at Z2284 correctly showed **0** active slices and **the original generated end launcher present**, because the finite grid ends at Z2260.
- Teleport itself did not grant a large distance-score reward. Real movement during the sampled ~0.22 seconds produced a small score of approximately **3**, and the return-to-hammock check showed **0** again.
- The original `GridCourseGenerationProfile` reference remained assigned throughout. The tool's nonserialized developer seed was 1337 for each jump and no longer applied after return to hammock.

**Deterministic generated-row comparison:** Two fresh Z1135 dev starts each produced **25 active generated prefab roots** in sampled world Z1140–1220 with **identical root names and three-decimal world positions**. The SHA256 signatures matched exactly:

`43E678AE82433575B5BE9816D547F7FB620E25235FCD4A62B70FFF272F19F927`

Evidence: `T02_seed_repetition_roots.csv` and the two `T02_seed_root_signature_run_*.txt` files.

Earlier child-`MushroomLauncher` visual samples varied slightly because those animated child transforms are not reliable static placement coordinates. That is **not** a randomized source-prefab placement change. The final repeat comparison uses the actual generated prefab **root** world transforms and passes.

**Repeated position and normal fallback:** The extra AfterFall case returned to roughly world Z1138 after 0.22 seconds with matching original camera/grid and seed. The final "Return To Hammock" restored `HammockSlingshot.IsHolding=true`, the slingshot camera, zero score, original grid profile and 48 initial slices. Source prefab links stayed intact.

## Limits and next phase

This is a **development-start/navigation tool**, tested in Unity Editor. It is not a released feature; no player build or build-settings change was made. Each location received a short post-start motor/camera/grid check, **not a full controlled landing, extended player-input playthrough or proof every obstacle is reachable**. The initial one-location earlier trace also ran ~5 seconds and traversed Z1135→1179 without failure, but that was before the final RNG-only implementation, so do not substitute it for later continuous input testing.

**Next T03:** Actually traverse the early-swamp generated course from the standard starting hammock across **Z0–480**, recording successful player-controlled/simulated forward routes, landed mushrooms, coins, score, death/retry and any unreachable chain. Later T04/T05 similarly test the other seams and end condition. No Windows build without explicit permission.
