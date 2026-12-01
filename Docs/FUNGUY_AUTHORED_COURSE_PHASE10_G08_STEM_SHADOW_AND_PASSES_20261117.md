# FunGuy — Phase 10 G08 continued: pass attribution and mushroom stem-shadow optimization

**Date:** 2026-11-17  
**Branch:** `Test-Great-Look`  
**Unity:** 6000.3.9f1, Windows PC Editor DX12, URP Forward+, GPU Resident Drawer enabled  
**Live Unity MCP:** `127.0.0.1:8090/mcp`  
**Scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`  
**Outcome:** Saved a second independent, scene-owned shadow optimization. G08 development investigation can be closed for scheduling under the user's deferred validation instruction, but **GPU-pass timings, real GPU frame budget, moving visual acceptance and hardware/device measurements are NOT complete**.

## Safe baseline
- Same dedicated authored scene and Git test branch; original streamed `MushroomRunnerGameplay.unity` not changed.
- Scene SHA-256 `0374c7a67a93250f83dd75b02534882cb1fc4b179c0450c7a4971382b617b55f` **unchanged** across this continuation. Previous saved 77-Lotus-flower, grass and coin shadow optimizations remain active.
- Scene roots: 18, protected fixed-segment root: exactly 15 children. Scene and Editor clean Edit Mode at finish.
- Scene-owned generation profile, **before editing**, backed up to `work/authored-course-phase10-g08-20261116/continuation-20261117/PRECHANGE_GridCourseGenerationProfile_AuthoredOptimized.asset`. Old profile SHA `3b7754f9bf9cf4745e970bda4dcd697f5b4f22eafc78e3614df4330ab426aaa0`.

## Native renderer-pass inspection
With real SpringMain gameplay Camera at world Z807 and Time.timeScale 0, paused the Unity Editor to run its native Frame Debugger and collected **all 249 native event names** into `continuation-20261117/G08_Nov17_Spring_AfterLotus_FrameEvents.csv`. Categories:

| Native event type | Events |
|---|---:|
| Opaque | 147 |
| Main directional light shadows | 27 |
| Depth/normals | 18 |
| Transparency | 9 |
| Bloom | 16 |
| SSAO | 5 |
| UI overlay | 19 |
| Other (GPU skinning/copy/final/etc) | 8 |
| **Total** | **249** |

These are **event counts, NOT GPU milliseconds or per-object shaded-pixel cost**. This capture was *after Lotus optimizations but before the new mushroom stem optimization*. The prior Nov 16 Spring count was 253 events (31 shadow), but the cross-session difference is **not** a controlled performance attribution. Frame Debugger was switched off and Editor unpaused after capture.

## Rejected/preserved shadow experiments

1. **144 authored plant LOD0 shadow casters temporarily off (Spring).** PC Editor UnityStats draws 532 -> 529 -> 533 restored, SetPass 242 throughout. Real 766×511 gameplay-Camera baseline/off/restored screenshots pixel-identical. No compelling benefit: **rejected** for persistent scene overrides; all 144 shadow enums restored.
2. **342 Aspen LOD0 shadow casters temporarily off (Spring).** Draws 533 -> 399 -> 533, SetPass 242 -> 230 -> 242. Despite a large submission reduction, **89.0574% of game-camera pixels changed by at least 12/255** RGB, with mean absolute difference 44.27/255. Restored screenshot pixel-identical to baseline. Large canopy shadows are visually essential: **rejected**, all 342 modes restored, no scene/prefab change.

All tests used the same isolated authored Play scene, the gameplay Camera, and SessionState instance-ID ledgers for reversible changes. No global RP quality, shader, sun, APV or production setting was changed.

## Accepted: spawned mushroom stem shadows only

The `GeneratedMushrooms` root holds separate `Stem` and `Cap` renderer children on generated launchers, Chilling and Holy mushrooms. We isolated **only `Stem` shadow casting**, retaining `Cap` shadows, all meshes, colliders, particle/visual effect components, materials, and pooling logic.

For each frozen biome camera we ran **baseline -> stem shadows Off -> original restored**, taking 3 native `UnityStats` samples per state and one matched actual gameplay-Camera PNG each. All on/off/restored 766×511 screenshots were **RGB pixel-identical**, including at a 1/255 per-channel threshold.

| Stage / camera Z | Stem renderers changed in Play | Baseline median draws | Stem Off median draws | Restored median draws | SetPass median |
|---|---:|---:|---:|---:|---:|
| Spring / 807 | 83 | **531** | **515** | 530 | 242 |
| Fall / 1442 | 84 | **481** | **463** | 479 | 211 |
| LateSwamp / 1947 | 84 | **470** | **470** | 471 | 199 |

Spring saving in Editor submissions: **16 draws**; Fall: **18 draws**. Late Swamp: **no measurable savings** because none of the relevant stems were within ±120 world-Z of that sampled camera. Stem geometry and caps remained fully rendered. These are **Editor submission diagnostics only**, not GPU-frame or device-FPS improvements. The first restored Spring UnityStats sample briefly reported the previous Off value before later restored samples recovered; the medians above and image comparison reflect this sampling latency. All temporary shadow modes were returned by instance-ID ledger (83/83, 84/84, 84/84, none missing).

Raw numerical records and camera screenshots:
- `work/authored-course-phase10-g08-20261116/continuation-20261117/G08_{Spring|Fall|LateSwamp}_MushroomStem_ABA.json`
- `G08_{Spring|Fall|LateSwamp}_{BASELINE|OFF|RESTORED}_MushroomStem.png`
- `G08_{Spring|Fall|LateSwamp}_MushroomStem_image_metrics.json`
- `G08_MushroomStem_ABA.py`, `G08_TrialMushroomStem.cs`, `G08_RestoreTrial.cs`, `G08_StableStats.cs`, `G08_ValidateStage.cs`

## Persistent, scene-specific implementation

The original prefabs are shared by other gameplay scenes and were **not modified**. Instead, Unity's `AssetDatabase.CopyAsset` and `PrefabUtility.LoadPrefabContents/SaveAsPrefabAsset` produced exactly three new copies under:

`Assets/_Game/LightingExperiments/AuthoredCourse/SceneOptimizations/`

- `MushroomLauncher_StemNoCastShadows_Authored.prefab` — one Stem Off, Cap still On, 2 renderers/1 collider.
- `ChillingMushroom_StemNoCastShadows_Authored.prefab` — one Stem Off, Cap still On, 4 renderers/1 collider.
- `HolyMushroom_StemNoCastShadows_Authored.prefab` — one Stem Off, Cap still On, 6 renderers/1 collider.

Each has the same renderer and collider counts as its original source prefab. Modified **only** the three `mushroomEntries[i].prefab` fields in the *existing scene-owned* `GridCourseGenerationProfile_AuthoredOptimized.asset`. The copied profile was already the actual generation profile assigned to the authored test scene. Coin entry remained linked to `CoinBundle_NoCastShadows_Authored`. No `GridCourseStreamer`, `BlockSpawner`, runtime script, source prefabs, shaders, lighting, baked GI/APV, or URP assets were altered.

**New scene-owned profile SHA-256:** `185d40647d066bfda99cbd438177dbf499d9cc86e66a38405a8517a899d2497b`. Previously optimized authored scene .unity SHA remains `0374c7a67a93250f83dd75b02534882cb1fc4b179c0450c7a4971382b617b55f`; scene file did not need to change because it already points at the independent profile.

**Runtime Play verification (pilots OFF):**
- SpringMain Z815: 71 pooled/created stems, **0 stem casters**, 40 active stems/0 active casters; 71 caps/71 casters; 36 coins/0 casters. Generated roots included 63 optimized regular launchers, 5 Chilling and 3 Holy, plus 9 optimized coin bundles. Fixed authored segment count 15, scene not dirty.
- FallMain Z1450: 73 stems/**0 casters**, 39 active stems/0 active casters; 73 caps/73 casters; 40 coins/0 casters. Generated roots included 63 optimized regular launchers, 6 Chilling and 4 Holy, plus 10 optimized coin bundles. Fixed segments 15.
- Exited Play with Time.timeScale 1; independently reopened the exact saved authored test scene from disk, checking 18 clean roots, 15 fixed segments and all three optimized mushroom prefab references on the scene-owned generation profile.

Original gameplay scene hash: `f72a87ee0070b3a794cce445738fa679df2d46b54de291894f4e9bae9716f7ed`. Source prefab hashes at end: launcher `def5faee7f5fe47909488575301b48ad1fce693f8657e42799ddb241e2a4a0b9`, Chilling `a80b475ea5315bc69950ccdf3804680c5417e37320834414cd563335fae7e6d7`, Holy `d1cf313728eae587e07d702e2cde946c84831d1d1cc27d2b764bf90834e92bb8`; no edits to those files reported by Git.

## Decision and scope limits

**Accept** the authored-scene mushroom-stem shadow optimization; its shadow-only scope avoids the large visual damage seen from blanket Aspen shadow removal. The previously saved grass, coin and small Lotus flower shadow optimizations are retained.

Under the user's explicit Nov 16 instruction to mark development-phase checkpoints complete and defer final visual/device validation, **G08 is administratively closed as a development investigation**, on the strength of the native pass inventory plus safe isolated tests and persisted changes. This is **NOT** evidence that genuine GPU milliseconds, GPU-pass costs or full-speed course shadows were verified. Any later user feedback can reopen it. Next is **G11**, which must not convert saved *draw-call submissions* into a fabricated GPU frame-time/decorative budget. A conservative scene-only art pilot can be staged, but a numerical GPU budget requires player/device profiling.

No build and no Git commit.
