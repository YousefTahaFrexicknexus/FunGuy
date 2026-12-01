# FunGuy — Phase 2 completion report: fixed authored environment

**11 November 2026 · Workspace:** `D:/Work/FunGuy` · **Branch:** `Test-Great-Look` · **Unity:** 6000.3.9f1  
**Status:** Phase 2 F01–F12 environment-authoring tasks completed with explicit runtime restrictions. No Windows player build, commit, production scene overwrite, URP quality change, material bake or source prefab edit.

## Deliverables

| Deliverable | Location | Purpose |
|---|---|---|
| Isolated prototype scene | `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity` | Original gameplay scene duplicated with a new GUID and an additional `AuthoredEnvironment` root containing **15 linked prefab instances** |
| Stable placement manifest | `Assets/_Game/Scenes/MushroomRunnerAuthoredCourseManifest.json` | 15 stable ordinal/source-index/Z identities, exact source prefab and BlockData GUIDs, cap and authored end |
| Editor-only placement/validation tool | `Assets/Editor/FunGuyAuthoredCourse/FunGuyAuthoredCourseEditorTool.cs` | Non-destructive dry run, edge-case tests, staged incremental link placement, validation, save/reopen and scene-open menu |
| Original-source safety snapshot | `work/authored-course-phase2-20261111/checkpoint-before-F02/` | 41 original scoped scene/config/logic/source-prefab files plus five Phase 0/1 planning docs, Git index/status and SHA256 manifest |
| Raw QA output and captures | `work/authored-course-phase2-20261111/` | F02–F12 step-level evidence, 36 seam screenshots, linked scripts, runtime rotations and QA summaries |

## F01 — Safety checkpoint

Requested repository-wide checkpoint **failed** because the automatic checkpoint tool refused an unrelated `Atlas_01_Base_Color.tga` larger than its **16 MiB limit**. Instead, recorded a **scoped independent on-disk snapshot**:

`work/authored-course-phase2-20261111/checkpoint-before-F02/`

It copies all **41 baseline-hashed source files** (original scene, quality/URP settings, prefab sources, generation and shared logic) and **five current authored-course documents**, along with Git status, HEAD `7bfce2e`, tracked binary diff, staged index listing and a separate SHA256 manifest. **46/46 copied file hashes matched their live originals.** This is a scoped rollback source, **not a full repository history/working-tree checkpoint**; untouched large texture assets remain under existing Git/source control.

## F02 — Independent scene

Used Unity `AssetDatabase.CopyAsset` rather than copying scene text by hand. Unity issued a **distinct scene GUID**:

- Original scene: `Assets/_Game/Scenes/MushroomRunnerGameplay.unity`, GUID `934e6d4d12711724b8b9095e02006c17`
- Prototype scene: `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`, GUID `87a627f881c83ef42b018f3306568312`

Verified scene opens in Edit Mode, contains the original 11 root GameObjects, one player, hammock, finite grid streamer, BlockSpawner, coordinator, UI canvas and **three cameras**; **0 missing script references** at copy time. The 15 linked authored environment instances are an *additional* root and do not replace the original spawner.

## F03–F04 — Deterministic placement and bounded skip behavior

The Editor tool reads `BlockSpawner`'s real serialized `blockSequence`, `initialSpawnZ`, `maximumDistance`, and `loopSequence`. Its dry-run output `F03_dry_run_source_sequence.csv` records each source BlockData/prefab GUID, index, start/end Z, asset path and intended stable scene ID **without instantiating a single object**.

The planner matches the current source `TrySpawnNext` semantics:
- Null BlockData, missing prefab and nonpositive/NaN/Infinity Z length are **skipped without advancing world Z**.
- Looping wraps the sequence index; a nonlooping sequence exhausts at the end. An invalid-only looping sequence terminates after a bounded scan rather than hanging.
- A finite maximum Z cap limits the **start** of new blocks: a valid last 160-unit prefab beginning Z2240 is retained **whole to Z2400**, despite cap **Z2360**.
- The Editor-only operation refuses unbounded (zero/NaN/infinite) maximum-distance authoring, which is a safety guard and does not change `BlockSpawner` runtime behavior.

`F04_editor_planning_self_tests.txt`: **10/10** edge cases passed, including invalid entries, repeated source GUID, finite limit overshoot, nonloop exhaustion, offset start and invalid-only loop.

## F05–F08 — All 15 linked instances and manifest

Instances are direct **Unity-linked prefab instances**, not baked meshes, nested ad-hoc scenery, or cloned mesh/material assets. Their common root is `AuthoredEnvironment`. Child identities use the format:

`ACSEG_000_SRC_00_Z0000000_0000160`

They are ordered from source sequence index **0 to 14** in exactly these stages:

| Stage | Linked placements | World Z coverage | Result |
|---|---:|---:|---|
| F05, early swamp | 0–2 (**3**) | 0–480 | Validation 0 errors |
| F06, spring/fall/connector | 3–10 (**8 more**) | 480–1760 | Validation 0 errors |
| F07, late swamp/connector | 11–14 (**4 more**) | 1760–2400 | Validation 0 errors |
| F08, saved manifest | **15 total**, 14 unique source prefabs | 0–2400 | Exact sources, world positions/rotations/scales and renderer/collider/launcher counts match |

The same source prefab used at sequence positions 10 and 14 is represented by separate authored instance IDs. The manifest stores *source prefab and BlockData GUIDs* plus exact placement Zs, independent of runtime spawning.

**Crucial endpoint distinction:** environment spawner finite cap remains **Z2360**, last placed authored prefab physically extends to **Z2400**, but the separate finite grid still stops at **Z2260** and end launcher sits at **Z2312.5**. No endpoint alignment was silently changed; it remains to resolve in R10/Future gameplay checks.

## F09 — 14 seam inspections and source-authored water transitions

Each of **14 joins** has exactly matching authored start/end Z; **0 exact cross-segment duplicate enabled collider volumes** were detected in the geometry audit. Captured **14 forward + 14 elevated-side + 8 additional top-down** Editor scene renders at **1280×720**, all nonblank and unique. Contact sheets:

- `work/authored-course-phase2-20261111/F09_seam_contact_sheet_1.jpg`
- `work/authored-course-phase2-20261111/F09_seam_contact_sheet_2.jpg`
- `work/authored-course-phase2-20261111/F09_suspect_seam_topdown_sheet.jpg`

The forward camera review shows a coherent route across material/biome transitions without obvious assembly offset or a duplicated collision stack. However, **do not equate source `WaterBlock` bounds with complete walkable-ground meshes**. Four continuous-water joins have adjacent water bounds meeting exactly; other joins intentionally involve land/water material changes or source water mesh footprints that end short of the Z boundary.

Known recorded source `WaterBlock` gaps: **Z960 ~13.53 units, Z1600 ~13.53, Z1760 ~14.86, Z2240 ~10.35**. These occur at *original source-prefab bank and water transitions*, not from missing placement gaps; the screenshot views show ground/bank geometry in their vicinity. No arbitrary water fills or production prefab edits were made. A genuine physics/hazard traversal at those seams remains a **Phase 3/full-course Play Mode acceptance check**, rather than an assumed guarantee.

Evidence: `F09_seam_audit_summary.json`, `F09_seam_geometry_and_camera.csv` and `F09_seam_audit_summary.csv`.

## F10 — Dynamic linked prefab preservation and isolated Play Mode

Every one of the **15 linked prefab roots** matched its corresponding source component counts with **0 unexpected script/collider overrides**:

| Original component preserved | Total |
|---|---:|
| `LilypadMotion` | **81** |
| `MushroomLauncher` | **81** |
| `WaterBlock` | **11** |
| All source `MonoBehaviour` components | 173 |
| Colliders (including enabled/disabled and triggers) | **375** |
| Renderers | **2,645** |

An isolated Editor Play Mode test temporarily disabled the *prototype's* coordinator, BlockSpawner and grid streamer **without saving those disabled settings**, preventing automatic runtime duplication. In that run:
- Exactly **15** authored roots remained, with **0** generated spawner blocks and **0** generated grid slices.
- All **81** lily-pad motions were active with rotation enabled; source-defined translation motion was disabled on all 81 pads.
- Five sampled lily-pad transforms changed orientation during six seconds (absolute signed change **~5–59 degrees**).
- The source `DipLaunchPad` method was manually invoked once; its visual local-Y response was **not detected** in that isolated check and **must be investigated in R08**. This is not evidence of a successful bounce-dip reaction or final interaction QA.
- After leaving Play Mode, all three source-linked prototype runtime components were restored to their original enabled state and the prototype scene was saved.

Evidence: `F10_dynamic_component_preservation.csv`, `F10_verified_dynamic_summary.json`, `F10_lilypad_runtime_motion.csv`, `F10_dip_resurface_runtime.csv`, and restoration logs/code.

## F11 — Save, reopen, validate, idempotence

An additional `PlacePrefix(15)` test reported **placed=0** with the existing 15 unchanged. The Editor tool saved the prototype, opened the original production scene (unloading the prototype), then reopened the authored prototype and revalidated.

**PASS:** 15/15 linked prefab roots, 15 matching manifest entries, expected source GUIDs, Z0–2400, no missing/doubled placement, 0 validator errors and `Scene.isDirty=False` after reopening.

Evidence: `F11_save_reopen_validation.txt`, `F08_placement_validation.txt`, and F11 Editor execution logs.

## F12 — Editor entry point and build scene protection

The tools are available in the Unity menu:

`Tools → FunGuy → Authored Course`

- **00 Dry Run (No Scene Edits)** — compare the source sequence/manifest safely
- **01 Planning Edge-Case Self-Tests** — run pure sequence skip/loop tests
- **10 Place Swamp 0-2**, **20 Extend Through 10**, **30 Complete All 15** — incremental/idempotent linked placement
- **40 Validate Linked Placements**, **50 Save Reopen Validate 15** — audit the current active prototype
- **60 Open Authored Prototype (Edit Only)** — **preferred Edit Mode preview scene**; warns that the fixed-mode runtime bridge does not yet exist
- **70 Open Original Gameplay** — returns to the untouched streamed production scene

`F12_menu_entry_validation.txt` records a successful round-trip from prototype → original → prototype and zero fresh validation errors. At verification time the existing `EditorBuildSettings.scenes` contained **three enabled scenes** (`MainMenuPGC.unity`, `MushroomRunnerGameplay.unity`, `MushroomRunnerGameplay_Infinite.unity`), all of which remained **unchanged**. The authored prototype is **not** added to build settings.

**Do not Play the prototype in normal mode yet.** Until Phase 3 introduces an opt-in fixed-environment provider/adapter, the copied original `RunFlowCoordinator` and `BlockSpawner` will try to instantiate runtime environment blocks *on top of* the 15 authored linked scene instances, causing duplicates. F10's isolated test temporarily disabled generation for measurement and restored it; that is **not** a durable runtime solution. Start the runtime bridge at **R01**.

## Verification and limitations

- Phase 2 delivers a **correctly duplicated, static linked scene structure**. It is **not yet a full playable fixed authored course**; the user-facing no-build rule remains in force.
- No original runtime logic, URP settings, original scene or source prefab assets were overwritten.
- Original source hashes, Git branch/status and Unity Editor compilation should be reverified at final closeout and recorded in the main plan.
- Ongoing issues: real start/reset lifecycle, grid collider-readiness sequencing, seam physics, water/bounce trigger interactions (including unobserved manual dip animation), full-route gameplay and Z2260/Z2312.5/Z2360 endpoint divergence. All belong to later steps.

**Next Phase 3 task:** `R01` choose the *opt-in fixed-mode environment readiness provider/adapter* and validate it independently without changing legacy streamed finite/Infinite behavior.
