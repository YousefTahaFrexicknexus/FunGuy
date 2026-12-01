# FunGuy — Phase 10 G02 opt-in coin-shadow pilot implementation and QA

**Date:** 2026-11-15  
**Project / branch:** `D:/Work/FunGuy` / `Test-Great-Look`  
**Scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`  
**MCP:** Existing MCP for Unity HTTP Local `127.0.0.1:8090`  
**State:** **Prototype-only Editor pilot implemented, compiled, and Play-tested.** Off by default. Source prefabs, materials, shaders, RP/Post Processing, original gameplay scene, APV and current authored scene were not changed.

## Implemented file and how to operate

New Editor-only source and imported Unity `.meta`:

- `Assets/Editor/FunGuyAuthoredCourse/FunGuyAuthoredCoinShadowPilot.cs`
- `Assets/Editor/FunGuyAuthoredCourse/FunGuyAuthoredCoinShadowPilot.cs.meta`

Open the **separate authored course prototype**, enter Play Mode, and select:

**Tools > FunGuy > Authored Course > Profiling > Enable Coin Shadow Pilot**

The menu is a checked **on/off toggle** and is unavailable outside the authored course Play Mode. It is strictly **Editor-only** (`#if UNITY_EDITOR`, `Assets/Editor`); does not run in Windows or Android player builds. No scene component or production prefab is required, and the feature is **disabled by default** every Play session. No object removal, collision, mesh or material changes.

The pilot scans only `_Runtime/GeneratedMushrooms` every 0.15s via Editor updates, filtering immediate children starting with the existing runtime name `bundle of coins` (case-insensitive). It includes inactive pooled children and active newly spawned children. It stores each individual `Renderer`'s original `ShadowCastingMode` before changing **only the casting mode to Off**. Re-enabling the renderer visually still draws the coins. The dictionary prunes destroyed renderer references during long play/reset sessions. Disabling the pilot or exiting Play Mode restores the original mode of each surviving renderer; an assembly reload also triggers restoration. No prefab/source materials are altered or saved. Diagnostic `GetStatus()` shows enabled flag, tracked objects, lifetime changes, active coin renderers and active coin shadow casters.

## Editor compile/import QA

Initial external file write required a **full Unity asset import**; requesting script compilation alone had not registered the new `.cs` asset. Full `refresh_unity` import created the `.meta` and compiled `FunGuyAuthoredCoinShadowPilot` successfully into `Assembly-CSharp-Editor`. After adding stale-renderer pruning, another full refresh recompiled successfully.

Final `validate_script(level=standard)` returned **zero errors** and two broad analyzer performance warnings about `GameObject.Find` and string concatenation in an Update path; this is an intentionally intermittent **Editor-only QA** scanner, not a runtime production update loop. Actual Unity Editor console returned **zero errors and zero warnings** at final closeout. Previously observed unrelated obsolete-`Lightmapping.giWorkflowMode` warnings during an earlier compile are outside this pilot.

## Play Mode test — Spring static camera

Staged SpringMain using existing `AuthoredCourseDevStarts`; APV loaded, player Z815, actual Game camera approximately (0.50, 20.30, 807). Froze simulation to compare matching frames and set `Application.runInBackground=true` because the editor was unfocused.

- With pilot **off**, `UnityStats` reported approximately **608 draws / 249 SetPass**, active coin renderers **32**, active coin shadow casters **32**.
- Enabled through the actual Unity menu: pilot **on**, **40 tracked coin renderers** (including 8 pooled inactive), active coin renderers **32**, active coin shadow casters **0**. Stable Editor snapshot approximately **577 draws / 246 SetPass** — **31 fewer draws / 3 fewer SetPass** in this pose.
- Changed no object visibility, mesh, material, shader, GI, post-processing or light settings. These values are **PC Editor submission stats**, not GPU time, FPS or Android gains.

The prior four-biome *manual* coin-shadow A/B (29–30 fewer Editor draws; no more than 0.0263% image difference, all restored images pixel-identical) is documented separately in `Docs/FUNGUY_AUTHORED_COURSE_PHASE10_G02_COIN_SHADOW_LOD_TRIALS_20261115.md`. That static pixel evidence is complementary, not a new screenshot captured by this script.

## Spawn/pool/continuous update QA

While the pilot remained enabled, called the existing `FallMain` dev start, allowing the normal runtime reset/regeneration. The pilot stayed **enabled**, tracked **40** coin renderer objects and the **32 active coins all had shadow casting Off**.

Recorded **16 samples over 8.0 seconds of unfrozen gameplay**. The actual Game camera moved from **Z1446.2 to Z1464.5** and the player from **Z1455.3 to Z1472.5**. The normal run then reset at approximately 4.7 seconds to camera **Z−8.4**. Throughout all 16 samples, with varying active coin counts (32–36), **active coin shadow casters stayed 0**. This proves the pilot held its rule during observed movement and a reset; it **does not prove a successful uninterrupted course playthrough**, all moving angle/sun combinations or GPU performance.

Raw exact event log: `work/authored-course-phase10-g02-20261115/G02_CoinPilot_LiveFallMotion_20261115.txt`.

**New and inactive pooled object smoke tests:**
- With pilot already On, created a temporary inactive Play-only child named `bundle of coins(QA Inactive Spawn)` with a MeshRenderer whose original shadow mode was On. The next pilot update changed its shadow to **Off** and tracked count rose from **40 to 41**. Switching pilot Off restored that synthetic renderer to **On** and the 32 live coin casters to their original **On** modes. Removed the synthetic object.
- After introducing destroyed-reference pruning and recompiling, repeated with a synthetic inactive test child. Tracked count changed **44 -> 45**, the new inactive object's shadow turned Off, then destroying the object while the pilot remained On caused tracked count to fall back to **44**, demonstrating stale-reference pruning. The synthetic object was removed. No scene dirtiness.
- Toggling pilot Off explicitly yielded `enabled=False tracked=0`, 32 active coin renderers and **32 active coin casters** restored.
- Finally tested **Play exit while pilot was still On**: immediately before exiting: `enabled=True tracked=44 activeCoinShadowCasters=0`. After exiting Play Mode: `enabled=False tracked=0`, with the original authored scene clean. Play-only `Time.timeScale=1` and `Application.runInBackground=false` were restored before exit.

## Final safety and decision

- Active scene: `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`, Edit Mode, **isDirty=false**, root count 18.
- Original authored scene SHA-256 **unchanged**: `7da9f6c5fc61674107dc0f013d477635afaa654532a74783d1147d8cb8b23096`.
- APV Baking Set SHA-256 **unchanged**: `fed338dbf1ef4a991773aea4c48db3ad4d7bf2dcd23d31696c9b9652bb621ac3`.
- Source prefab, shader, material, RP asset, post-processing, original streamed gameplay and existing PlayFab/gameplay systems unchanged by this task. Existing Git changes under `Assets/Settings`, `Assets/Toon Fantasy Nature`, and `BlockSpawner.cs` were **preserved**. No player build or commit.
- **Accepted:** opt-in Editor-only coin shadow pilot is functional, reversible and reset/pool-aware.
- **Not accepted:** any permanent production coin prefab shadow override, claimed device GPU frame-time improvement, or successful uninterrupted player course. Real GPU measurement remains **G01/G08 open**; G02 mid/far geometry/LOD completion is separate and still open; the planned **G06 grass-shadow** across-biome GPU/visual test remains open.

**Next:** use pilot during a controlled, input-driven full-course QA to verify coin visual grounding from close range and collect device/standalone GPU timings when a player build is separately approved. Consider prototype-only spawn-time integration only if Editor poll overhead/latency proves insufficient. Keep existing automatic Aspen LOD settings unchanged.
