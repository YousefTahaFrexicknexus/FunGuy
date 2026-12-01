# FunGuy — Phase 10 G08: Lotus Flower Shadow Pass Optimization (saved authored scene)

**Date:** 2026-11-17  
**Branch:** `Test-Great-Look`  
**Unity:** 6000.3.9f1 / PC Editor / DX12 / URP Forward+  
**Scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`  
**MCP:** existing HTTP-local MCP for Unity at `127.0.0.1:8090/mcp`, initialize and live Scene/code/screenshot commands verified.  
**Decision:** ACCEPT small, scene-only shadow submission optimization. G08 still open for trustworthy native GPU pass time and deeper opaque/shadow/depth attribution.

## Entry state and safety

- Correct **existing authored test scene** was loaded clean, with 18 scene roots and fixed `AuthoredEnvironment` 15 direct children. Branch `Test-Great-Look`. Original production gameplay scene was not loaded or edited.
- Original serialized authored scene SHA-256: `fa29c91f85e5266ea2d555aefe519fed4fb35122f0d91ea982ce061ca136e3b0`.
- Byte-for-byte pre-change scene backup: `work/authored-course-phase10-g08-20261116/PRECHANGE_20261117_MushroomRunnerAuthoredCoursePrototype.unity`, identical SHA above.
- Original optimizations retained: scene-local grass shadow Off, coin prefab/profile copies (shadows Off), optimized 72-cell APV, GPU Resident Drawer, biome lighting, shafts and post-processing.
- Prior Nov 16 G08 Spring Frame Debugger classification: 253 native events = 147 opaque, 31 main shadows, 18 depth/normals, 9 transparent, 16 bloom, 5 SSAO, 19 UI, 8 other. Event *count* is NOT elapsed GPU time. The prior 144-plant-LOD1 shadow test remains rejected/unapplied.

## Target selection

A new native Editor Play/scene census at actual SpringMain camera Z807 found Aspen LOD0, plant LOD0 and Lotus shadows still active. An inspected Lotus hierarchy showed separate visible `TFF_Lotus_Leaf_02A` (large, gameplay-relevant) and small `TFF_Lotus_Flower_02B` renderer objects, each with independent shadow-casting settings. This permitted testing **only the small flower renderers**, preserving leaf and gameplay surfaces.

Across the fixed authored environment, there are **91 Lotus flower renderers**, of which **77** were still casting; the other 14 were already Off. Tested 77 shadow-casting renderers in *Play Mode only*, storing each original Renderer instance ID and ShadowCastingMode in a Unity Editor SessionState ledger. Root hierarchy and meshes/materials remained unchanged. Each A/B/A restored **77/77** original modes with zero missing objects before the next scenario.

## Matched real gameplay Camera A/B/A (Editor, not GPU time)

`AuthoredCourseDevStarts` staged actual SpringMain Z815 / camera Z807, then FallMain Z1450 / camera Z1442, with a temporary Editor update callback that freezes `Time.timeScale=0` immediately upon `IsReady`, to avoid natural no-input reset. This is a frozen view in Editor Play, **not** a continuous-play visual validation.

| Stage | State | UnityStats draws | UnityStats SetPass | Submitted tris |
|---|---|---:|---:|---:|
| Spring Z807 | Shadows originally ON | **530** | **242** | **858,572** |
| Spring Z807 | Lotus flowers OFF | **524** | **242** | **858,508** |
| Spring Z807 | Restored | **531** | **242** | **858,812** |
| Fall Z1442 | Shadows originally ON | **487** | **210** | **784,994** |
| Fall Z1442 | Lotus flowers OFF | **481** | **211** | **784,616** |
| Fall Z1442 | Restored | **485** | **211** | **784,134** |

**Interpretation:** At each frozen view the selected change coincided with **six fewer Editor draw submissions**. Restored views returned close to baseline (±1 Spring, −2 Fall), with some background/time-related SetPass and triangle drift, so these are *small Editor submission observations*, not a tightly quantified GPU improvement. Do not claim 6 fewer *GPU draw calls* or FPS milliseconds from them.

All three actual gameplay-Camera screenshots for each biome were compared at **766×511**, converted to RGB with Pillow. Spring ON→OFF and ON→RESTORED were **pixel-identical** (0% changed even with threshold 1/255). Fall ON→OFF and ON→RESTORED also **pixel-identical** (0% changed even at 1/255). This is limited to those exact two paused views; no claim of zero impact throughout fast gameplay.

Evidence:
- `work/authored-course-phase10-g08-20261116/G08_20261117_{Spring|Fall}_LotusFlowerShadow_{BASELINE|OFF|RESTORED}.png`
- `G08_20261117_{Spring|Fall}_LotusFlower_ImageMetrics.json`
- `G08_analyze_lotus_20261117.py`, `G08_LotusFlowerShadowOff_20261117.cs`, `G08_LotusFlowerShadowRestore_20261117.cs`
- `G08_StageSpringAutoFreeze_20261117.cs`, `G08_StageFallAutoFreeze_20261117.cs`

## Saved application into existing test scene

With Unity in Edit Mode and correct scene/root verified, used `Undo.RecordObject`, set **77** `TFF_Lotus_Flower_*` renderer `shadowCastingMode=Off`, and called `PrefabUtility.RecordPrefabInstancePropertyModifications` on **77/77 prefab instances** before saving the existing scene with `EditorSceneManager.SaveScene`.

No source prefab, material, shader, lightmap, RP asset, quality setting or production scene was changed. Grass, bark-only GI, and leaf shadows were intentionally untouched. A delayed Editor dirty flag after the initial save required an explicit second scene save and immediate reopen from disk; the final reload verified clean.

**On-disk verification after save + reload:**
- New scene SHA-256: `0374c7a67a93250f83dd75b02534882cb1fc4b179c0450c7a4971382b617b55f` (604,419 bytes), changed only in the authored test scene from 590,795 bytes.
- Reloaded scene **18 roots, 15 authored segments, isDirty=false**.
- `TFF_Lotus_Flower_*` renderer count **91**, caster count **0**.
- `TFF_Lotus_Leaf_*` active caster count **82**, unchanged.
- Subsequent Play SpringMain Z815/camera Z807 with no opt-in shadow pilots: **91 flower renderers, 0 flower casters, 82 leaf casters, 0 grass casters, 15 fixed segments**; one native Editor sample was 527 draws/244 SetPass. Do not interpret this unpaired after-save sample as a separate GPU benchmark.
- Production `Assets/_Game/Scenes/MushroomRunnerGameplay.unity` unchanged by this work; PC RP asset SHA remained `62acd88bf1c0f39768c477d0b77bbd46b6a4a15ce023226c57669d68b49c2ffb`; scene-owned optimized coin prefab and profile file timestamps/hashes unchanged.
- Exited Play Mode when done, no build or Git commit.

## Status and next

**Accept** the 77 isolated flower instance shadow removals in the actual authored scene. Benefits are modest but repeatable in submission count, preserve all flower meshes and Lotus leaf shadows, and show no pixel change at both tested views.

**G08 remains IN PROGRESS:** prior 253-event pass breakdown is native Frame Debugger evidence, but there is **no credible native GPU-per-pass timing**, actual device/frame-time budget, or full-course visual acceptance. Next isolate higher-cost actual opaque/large-canopy shadow/depth contributors using controlled cameras and tools that attribute cost (not just events); do not remove main canopy shadows blindly. Native player/device GPU profiling requires a separately authorized build. G04 background impostor experiment is separate, still unattempted. G11 decorative GPU budget should not be fabricated from Editor draws.
