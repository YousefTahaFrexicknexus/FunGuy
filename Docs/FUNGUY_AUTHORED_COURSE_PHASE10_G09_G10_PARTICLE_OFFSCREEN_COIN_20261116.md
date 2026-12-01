# FunGuy — Phase 10 G09 / G10 generated-particle and offscreen coin-animation audit

**Date:** 2026-11-16  
**Branch:** `Test-Great-Look`  
**Unity:** 6000.3.9f1, Windows DX12, URP Forward+, GPU Resident Drawer active  
**Test scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`  
**Outcome:** Generated particle culling is **configured without AlwaysSimulate**, and a small offscreen coin-idle update candidate was measured. A Play-only visibility pause test worked, but the straightforward script-fix candidate failed to prevent offscreen updates and was **REVERTED**. **No new optimization accepted or saved.** G09/G10 remain partially open; previously persisted grass/coin *shadow* optimizations are unchanged.

## Why this follow-up was needed

The prior G09 report confirmed 2,051 authored grass/vegetation renderer slots already use GPU vertex wind through six shared materials and do not require per-object Animators. The prior G10 report verified 14 real natural loss/reset cycles, stable instance pooling, correct APV and protected 15-segment environment, but deferred active particles/offscreen animation.

All tests below ran through the existing HTTP Local Unity MCP, in the real optimized authored test scene. Developer starts used real `AuthoredCourseDevStarts.RequestStart`; no save or player build. The active branch and preexisting source/asset modifications were preserved.

## Scene and generated ParticleSystem inventory

In **Edit Mode**, iterating all 18 scene roots by `GetComponentsInChildren<ParticleSystem>(true)` found **8** ParticleSystems:
- `_Runtime`: 5 total, 4 active (player magic poof, stars/lines and speed trails).
- `UIManager_Gameplay`: 3 total, all inactive (character selection effects).
- `AuthoredEnvironment`: **0** (the authored 15 segments do not contain scene-owned particle effects).
- Every other scene root: 0.

The player magic-poof system is non-looping; Speed Air Lines/Wind Trails are looping. Configured culling modes are `Automatic` or `PauseAndCatchup`. No scene-owned `AlwaysSimulate`.

After the real generated grid spawned, the count became **37 ParticleSystem components** including inactive pooled and UI effects, at each representative READY developer start:

| Developer pose | Player Z | Actual Game Camera Z | Active systems | Logically playing | Automatic | PauseAndCatchup | AlwaysSimulate | APV / fixed authored segments |
|---|---:|---:|---:|---:|---:|---:|---:|---|
| SpringMain | 815 | 807 | **18** | 16 | 7 | 11 | **0** | Loaded / 15 |
| FallMain | 1450 | 1442 | **12** | 10 | 3 | 9 | **0** | Loaded / 15 |
| LateSwampMain | 1955 | 1947 | **8** | 4 | 3 | 5 | **0** | Loaded / 15 |

Generated Holy Mushroom effect systems include `Small Stars`, `CFXR3 LightGlow Mushroom`, and `Rays`. Generated `IceDust` is active in Spring/Fall; Late Swamp sampled only one Holy Mushroom group plus player systems. Spring sample showed 8 active particle-renderer bounds outside the Game Camera frustum, Fall 5, Late Swamp 4. These are simple AABB/frustum checks using current `ParticleSystemRenderer.bounds`; particle renderers with no living particles can have empty bounds. `ParticleSystem.isPlaying` can remain true while Unity internally culls simulation. **Do not equate logical playing, particle count or editor AABB checks with measured CPU/GPU cost, particle clipping, or proof that culling failed.**

### Bounded Spring moving interval

With real game physics and camera following, captured four time samples over **1.86 seconds**, camera Z807→829.83, at 0 / .56 / 1.16 / 1.86 seconds. Logged each currently active source's name, position, `MainModule.cullingMode`, AABB frustum status, `ParticleSystem.time`, living count, `isPlaying` and `isPaused`. The 18 initially active sources changed slightly as the streamed grid recycled, resulting in **69 total CSV rows**. Example: offscreen/moving Holy Mushroom `Small Stars` and `Rays` were reported `isPlaying=true` and their times/counts changed as camera/frustum classifications changed. This alone **does not prove offscreen CPU simulation** due to catch-up and renderer AABB semantics.

Evidence: `work/authored-course-phase10-g09-particle-offscreen-20261116/G09_Spring_Particle_Timing.csv`.

## Runtime script/idle-culling check

At the Late Swamp developer start, `_Runtime` contained **471 MonoBehaviour components** in total (including inactive pooled components), **143 active**, across 18 active component types. Representative active counts:

| Type | Active count | Behavior / implication |
|---|---:|---|
| `CoinIdleAnimation` | 32 | DOTween rotation and hover initialized/restarted on enable; visibility callbacks pause/resume; **no MonoBehaviour Update** |
| `CoinMagnet` | 32 | `LateUpdate` with shared player cache, throttled proximity checks, real attraction logic; must not be disabled just for distance |
| `Collectable` | 32 | Coin pickup/reuse state |
| `TransformMimic` | 10 | `LateUpdate` of referenced visuals, potentially relevant for moving geometry |
| `MushroomLauncher` | 9 | Interactive trigger/launch behavior; preserve |
| `MushroomVariation` | 8 | Random material/rotation assignment on enable, no per-frame update |

Source files reviewed: `Assets/_Game/Scripts/Gameplay/CoinIdleAnimation.cs`, `CoinMagnet.cs`, `Assets/_Game/Scripts/TransformMimic.cs`, `Assets/_Game/Funguy.MushroomRunner/Player/RunnerSpeedLines.cs`. The idle animation uses two reusable DOTween instances per active coin and contains `OnBecameVisible` and `OnBecameInvisible` methods intended to pause offscreen loops. CoinMagnet's existing cached/throttled checks and gameplay attraction prevent blindly disabling it based on the camera frustum.

### Four offscreen coin tweens found active

At LateSwampMain, with the actual Game Camera:
- **32** active coin-idle scripts, **28** mesh bounds intersecting the game frustum, **4** outside.
- All 28 inside coins had their rotation tween playing. All **4 outside** also had rotation tween playing despite their renderers reporting `Renderer.isVisible=false`.
- During a **1.60-second real gameplay interval**, the 4 offscreen coin rotations remained active (at 0.46 s, temporarily 8 offscreen/8 rotating due to spawned content; at 1.01 and 1.60 s, 4/4 again). No source mutation was involved.

This is a specific example of offscreen presentation work that may continue when a pooled coin begins outside all cameras or when visibility callbacks are not paired as expected. `Renderer.isVisible` can be affected by any Editor camera, and the exact missed-callback reason is **not isolated**. Sample 4 of 32 = **12.5%** of active coin idle instances in this particular view; **not** a measured 12.5% CPU saving.

Evidence: `G09_CoinOutside_Original_Dynamic.csv`.

### Reversible pause A/B/A

With Spring authored environment and current Late Swamp Game Camera unchanged, manually sent the *existing* `OnBecameInvisible` message to just the **4 offscreen coin mesh components** in Play Mode, captured a screenshot, then sent `OnBecameVisible` to those same exact instance IDs and captured again. This deliberately tested the existing code path, **not** a persistent source change:
- Before: 4 of 4 offscreen rotation tweens playing.
- Forced pause: **0 of 4** still rotating.
- Restore: **4 of 4** rotating again.
- Original / forced-pause / restored GameView screenshots: **pixel-identical 766×511 images**, with 0% RGB differences at ≥12 and ≥32 thresholds. Invisible coins caused no change at that fixed camera.
- Scene remained not dirty, backup instance ledger cleared.

Evidence: `G09_LateCoins_Original.png`, `G09_LateCoins_ForcedPause.png`, `G09_LateCoins_Restored.png`, `G09_LateCoins_PauseAB_Metrics.json`.

### Rejected, fully rolled-back source pilot

To determine whether simply waiting for the first visibility event would fix newly enabled invisible coins, backed up `CoinIdleAnimation.cs` byte-for-byte under `PRETEST_CoinIdleAnimation.cs.txt`. Tested the minimal source edit in Play after Unity recompiled: after `rotationTween.Restart(); hoverTween.Restart();`, call both `Pause()`; existing `OnBecameVisible` should then resume visible ones. **This did NOT solve the issue.**

- Patched Late Swamp fixed start: 28/28 visible-frustum coins rotated, but **4/4 outside** still rotated.
- Patched 1.26-second gameplay interval: at 0.56 s, 6 outside / 6 rotating; at 1.26 s, 4 outside / 4 rotating.
- The basic OnEnable-only approach does not reliably gate offscreen tweens; the Editor's multiple cameras/visibility callbacks may contribute.
- **Pilot rejected and source restored exactly.** Reopened `Assets/_Game/Scripts/Gameplay/CoinIdleAnimation.cs` SHA256 = `7686557031b185d53faefd73689bddbaf4732d7defe68d798723dd13bd15e264`, identical to the **pretest hash**, size 2,156 bytes. No persistent source change.

Evidence: `G09_CoinOutside_PatchRejected_Dynamic.csv` and `PRETEST_CoinIdleAnimation.cs.txt`.

**Decision:** Do not add per-coin `Update()`, global shader modifications, or a shared source patch without measurable CPU benefit and visual proof. If future profiling identifies coin-tween updates as an important CPU hotspot, evaluate a **centralized Game Camera visibility manager / `CullingGroup`** with stable camera-specific callbacks, and test camera transitions, newly pooled coins, attraction and SceneView/editor differences before accepting. This is a candidate, not implemented work.

## Final integrity and warnings

Final Unity state after source pilot rollback: **clean Edit Mode**, `MushroomRunnerAuthoredCoursePrototype` 18 roots, unmodified fixed 15-segment `AuthoredEnvironment`. Source and protected user-modified assets verified byte-for-byte identical to the pretest versions:

- Scene SHA `fa29c91f85e5266ea2d555aefe519fed4fb35122f0d91ea982ce061ca136e3b0`
- APV baking set SHA `fed338dbf1ef4a991773aea4c48db3ad4d7bf2dcd23d31696c9b9652bb621ac3`
- PC RP asset SHA `62acd88bf1c0f39768c477d0b77bbd46b6a4a15ce023226c57669d68b49c2ffb`
- QualitySettings SHA `cd82d2830f2e39c73ebc0fbf50386eeff04fdb6ba330150ae2fa43f985ad5443`
- CoinIdleAnimation SHA `7686557031b185d53faefd73689bddbaf4732d7defe68d798723dd13bd15e264`

Unity recompiled with **no reported C# errors**, but the Console contains 16 existing-style C# warnings (obsolete APIs, hidden fields/methods, async without await, unused fields); separately two convex-mesh 256-polygon warnings were observed when playing (Mushroom mesh/Cap). These warnings are not introduced by the rejected source pilot and are not silently reported as zero warnings.

No persistent scene, asset, prefab, shared shader, code or lighting change was accepted from these tests; old grass/coin shadow scene optimizations, 72-cell APV, grading, GRD and all preexisting user changes remain. No Android build, no Git commit.

## Task status / next work

- **G09 PARTIAL:** foliage wind already optimal structurally (2,051 shader-wind renderer slots), generated particle culling modes sampled in Spring/Fall/LateSwamp (0 AlwaysSimulate), and offscreen coin idle candidate isolated. Still missing profiler-backed CPU particle/tween performance and safe centralized visibility improvement.
- **G10 PARTIAL:** prior 14 natural death/restarts, correct pool/inactive state and Editor memory stable remain validated; late biome offscreen coin idle work is now a tracked item, not a proven leak. Frame-continuous animated bounds/occlusion and intended-device profiling remain open.
- **G03 OPEN:** actual full playable near-60 unit/s traversal and LOD/shadow/reflection popping acceptance are still missing.
- **G08 OPEN:** defensible GPU timing/transparent/shadow passes and target hardware remain missing.

Continue with G03 playable movement/LOD-shadow visual verification or G08 real GPU timing in the existing optimized test scene, retaining rollback discipline.
