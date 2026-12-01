# FunGuy — Phase 10: Promoted Tested Shadow Optimizations Into the Authored Prototype Scene

**Date:** 2026-11-15  
**Branch:** `Test-Great-Look`  
**Saved scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`  
**Unity:** 6000.3.9f1 / Windows Editor; existing MCP for Unity at `http://127.0.0.1:8090`  
**Result:** **PERSISTENT TEST-SCENE IMPLEMENTATION PASS.** Both the accepted grass-shadow and coin-shadow improvements are now ON in the actual saved authored-course scene by default, without enabling either old Editor-only pilot menu.

## Reason for this change

The user explicitly clarified that this is an **isolated test branch and dedicated test scene**, and that beneficial optimizations should be **applied persistently** rather than left only as temporary Editor toggles. Prior G02/G06 prototype-only pilots correctly established cost/appearance candidates but failed to promote those good results into the scene. This session corrected that workflow. **Future approved changes should be authored, saved, reloaded and tested in the prototype scene by default.** Temporary reversible A/B tools may still be used to evaluate unproven changes. Rejected aggressive Aspen LOD trials are *not* promoted because they increased SetPass or damaged visuals.

## Before changing anything

- Verified branch `Test-Great-Look`, correct prototype scene open in clean Edit Mode, `AuthoredEnvironment` fixed 15 direct children.
- Backed up the scene file byte-for-byte to `work/authored-course-phase10-scene-promote-20261115/PRECHANGE_MushroomRunnerAuthoredCoursePrototype.unity` with **SHA-256 `7da9f6c5fc61674107dc0f013d477635afaa654532a74783d1147d8cb8b23096`**.
- Source original `bundle of coins.prefab` SHA-256: `8e949121fb088b4b93415de43ff9d7d4bcde358c34814f8fd4ef254d8d44ae26`.
- Original `GridCourseGenerationProfile.asset` SHA-256: `583047ac7a8802741df792a33d6833a60d8676d92d90c2f49a449a645b2bc351`.
- Existing accepted optimized APV Baking Set SHA-256: `fed338dbf1ef4a991773aea4c48db3ad4d7bf2dcd23d31696c9b9652bb621ac3`.

## Change 1 — Persistent G06 grass shadows in prototype scene

Inspected all 580 active grass-name/grass-shader renderers under `AuthoredEnvironment`: **364 had shadow casting enabled**, 216 were already Off. All 580 are prefab-linked instances in the dedicated prototype scene; original source prefab assets must remain unchanged.

Using Unity Editor's prefab instance modification APIs, recorded and saved scene-local `Renderer.shadowCastingMode=Off` overrides on the **364** formerly casting grass renderers. Grass remains **visible** and uses its existing mesh, materials, LODs, shaders and receive-shadow settings. No child objects were added to the protected 15-segment root. No forced tree LODs or outline changes.

Rollback ledger: `work/authored-course-phase10-scene-promote-20261115/G06_OriginalGrassRendererModes.csv` (original Renderer GlobalObjectIDs, instance IDs, original shadow enum and Z). The complete original scene backup offers an even simpler rollback option.

**Persistence verification:** Saved via `EditorSceneManager.SaveScene`, then explicitly reopened the exact scene from disk using `EditorSceneManager.OpenScene`. Reloaded scene remained clean and showed **580 active grass renderers, 0 grass shadow casters, 15 fixed-segment children, 18 scene roots**.

The prior *matched* G06 Editor A/B results (not retested as a new GPU timing result) showed reduction of median draws BeforeSpring 596→550, Spring 612→564, Fall 571→526, LateSwamp 511→508 while images changed at most 0.3781% of pixels by ≥12 RGB; all prior restore images pixel-identical. Source: `Docs/FUNGUY_AUTHORED_COURSE_PHASE10_G06_GRASS_SHADOW_PILOT_20261115.md`.

## Change 2 — Coin shadows applied to the actual scene-generation dependencies

Unlike grass, coin bundles are dynamically instantiated and recycled by `GridCourseStreamer`. Changing live Play renderer modes would not persist; attaching Editor-only scripts would not work in a build. Instead created **test-only copies** of the exact existing prefab and grid profile, preserving all shared asset references and gameplay components:

- `Assets/_Game/LightingExperiments/AuthoredCourse/SceneOptimizations/CoinBundle_NoCastShadows_Authored.prefab`
- `Assets/_Game/LightingExperiments/AuthoredCourse/SceneOptimizations/GridCourseGenerationProfile_AuthoredOptimized.asset`

Used Unity `AssetDatabase.CopyAsset` for independent test-owned assets. In the **copied** coin prefab, disabled casting on its **four renderers** and saved it with `PrefabUtility.SaveAsPrefabAsset`; only its shadow modes were intentionally changed. The copied profile's `coinEntries[0].prefab` now references the copied coin prefab. **Saved the prototype scene's `GridCourseStreamer.generationProfile` scene reference** to this copied profile. The original source prefab and shared generation profile retain their original references and values.

Unity verified original and copied coin prefabs contain **4 renderers, 4 colliders and 4 `Collectable` components**, and retain the **same referenced materials**. Source still has four casters; scene-owned copy has **0 casters**. Both original and cloned grid profiles retain **three mushroom entries**; source's coin entry still points to the original prefab, copy's to the optimized coin prefab.

**Persistence verification:** Reloaded the scene from disk. Its assigned grid profile was the test-owned asset and that asset's coin entry referenced the optimized prefab with all four renderer shadow modes Off. This uses normal spawn/pool lifecycle with **no per-frame or periodic scanning** and no gameplay source-script modifications.

## Runtime acceptance: real saved scene, both Editor pilots OFF

After explicitly reopening the saved scene, entered Play. Confirmed both `FunGuyAuthoredGrassShadowPilot` and `FunGuyAuthoredCoinShadowPilot` remained `enabled=False` with no tracking.

- Natural startup: **8 optimized coin bundles, 32 active coin renderers, 0 active coin shadow casters**; **580 grass renderers, 0 grass casters**, fixed-root child count 15, scene clean.
- **SpringMain player Z815 / camera Z807**: 8 new coin bundles / 32 renderers / 0 casters, 0 grass casters, loaded APV; observed 534 Editor draws / 242 SetPass in one snapshot.
- **FallMain player Z1450 / camera Z1442**: 8 optimized bundles / 32 renderers / 0 casters, 0 grass casters, loaded APV; observed 496 draws / 211 SetPass in one snapshot.
- **LateSwampMain player Z1955 / camera Z1947**: 8 optimized bundles / 32 renderers / 0 casters, 0 grass casters, loaded APV; observed 477 draws / 199 SetPass.
- **BeforeSpring player Z465 / camera Z457**: 8 optimized bundles / 32 renderers / 0 casters, 0 grass casters, loaded APV; observed 522 draws / 199 SetPass.
- Captured actual gameplay-camera screenshot `work/authored-course-phase10-scene-promote-20261115/Spring_Z815_AfterSavedSceneOptimizations.png`. These draw stats are individual Editor observations, **not strict paired GPU time comparisons**; previous paired G01/G02/G06 A/B evidence is the reliable source for isolated submission differences.

Four saved-scene static pose readings are also in `work/authored-course-phase10-scene-promote-20261115/PersistentScene_FourPose_EditorStats.csv` for convenient regression comparison.

**Moving and reset test:** Started FallMain with both Editor pilots OFF and ran **7 seconds with no input**. A fresh application log callback monitored only new Error/Exception/Assert messages. Captured **14 samples**, with player movement Z1450→1472.5 and subsequent natural reset to Z−0.4. On reset, optimized spawned bundles grew from **8 to 9** and renderer count from **32 to 36**. At **every sample**:
- Grass casters **0**.
- Optimized coin casters **0**.
- Original-source coin bundle spawns **0**.
- Fixed authored-root child count **15**.
- **Zero newly captured runtime errors**.

Raw log `work/authored-course-phase10-scene-promote-20261115/PersistentScene_FallMovingQA_7s.txt`. This is movement/reset verification, **not a user-input-guided full-course successful run**.

## Final integrity and ownership

- Saved prototype scene SHA-256 **changed intentionally** to `fa29c91f85e5266ea2d555aefe519fed4fb35122f0d91ea982ce061ca136e3b0` (590,795 bytes), from prior 526,159-byte original. Same scene GUID and 18 scene roots, 15 fixed segments.
- Accepted APV Baking Set SHA-256 **unchanged**: `fed338dbf1ef4a991773aea4c48db3ad4d7bf2dcd23d31696c9b9652bb621ac3`; no new bake performed. Existing trunk-only baked lighting proxies, postprocess and lighting preserved.
- Original shared prefab and profile SHA-256 **unchanged**: `8e949121...1291` and `583047ac...b351` respectively. The separate optimized copies live exclusively in `SceneOptimizations/`.
- No changes to production streamed gameplay scene, source prefab/material/shader, original grid generation profile, or production URP settings. Other pre-existing working-tree changes preserved; **no Git commit, Unity restart or player build**.
- Exited Play with `Time.timeScale=1`, `Application.runInBackground=false`, both Editor pilots disabled, original authored scene active in clean Edit Mode.
- The old opt-in grass/coin profiling menus remain available as historical diagnostics, but **no longer need to be enabled**: changes are already active in the saved prototype scene.
- Prior **rejected** Aspen LOD forcing remains unapplied. Actual GPU-time and input-driven visual/grounding verification remain open; we are not inventing FPS gains.

## Rollback

1. Exit Play and close/reopen the scene cleanly if necessary.
2. To roll the prototype back wholesale, restore `PRECHANGE_MushroomRunnerAuthoredCoursePrototype.unity` over the authored prototype scene file (after backing up any newer user edits). This restores the original 364 grass shadow values and the original grid profile reference without modifying source assets.
3. The two `SceneOptimizations/` test-owned asset copies may be left for comparison or deleted **only after** the scene no longer references them.
4. To undo grass only, use the saved original Renderer GlobalObjectID/mode CSV; to undo coins only, set the `GridCourseStreamer.generationProfile` scene reference back to the original `GridCourseGenerationProfile.asset`.

**Next:** treat the current authored scene as the working optimized baseline. Apply future accepted scene-specific improvements directly to this test scene/branch, with rollback plus reloaded-Edit and true-Play verification. Keep unverified/rejected variants in reversible A/B testing until chosen. Record valid GPU profiling only when the tooling provides stable evidence or a player build is authorized.
