# FunGuy — Phase 10 G02 exploratory render optimization and coin-shadow QA

**Date:** 2026-11-15  
**Project:** `D:/Work/FunGuy` · branch `Test-Great-Look` · Unity 6000.3.9f1 · MCP for Unity HTTP Local `127.0.0.1:8090`  
**Scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`  
**Acceptance:** Four-biome static camera **coin-shadow A/B passed**; Aspen lowest-LOD simplification candidates were **rejected or left unaccepted**. **G02 remains PARTIAL** for visually approved playable mid/far simplification and reliable GPU timing. The earlier **G01 GPU/real overdraw gate remains OPEN**.

## Start state and safety

Resumed from `Docs/FUNGUY_AUTHORED_COURSE_PHASE10_G01_CONTROLLED_AB_20261113.md` and the implementation plan. The project was on `Test-Great-Look`; the correct authored prototype was open and clean in Edit Mode, compilation idle. The existing MCP server was reachable on port 8090 with one session `FunGuy@4c74fdf52ee2a695`. There was a nonfatal deprecation message for the legacy Input Manager in the initial Unity console.

All actual A/B experiments were conducted **only in prototype Play Mode**, with existing `AuthoredCourseDevStarts.RequestStart(...)`, gameplay camera and APV loaded. A temporary Editor-update observer set `Time.timeScale=0` when the developer start became ready, and `Application.runInBackground=true` allowed the unfocused GameView to render frames. The normal parent camera stayed at X0.5/Y20.3 and Z=(playerZ−8). Renderer shadow modes and LOD overrides were **restored after each trial** using in-memory instance IDs stored in Editor SessionState.

The first G01 static Spring tests remain in the older report; **the values below are new live Editor snapshot comparisons at four poses**, **not 48-frame medians, GPU millisecond savings, or player/device benchmarks**.

## Source and runtime prefab/material audit

Inspection of the active `_Runtime/GeneratedMushrooms` hierarchy at **SpringMain Z815** found **128 enabled renderer components**, 98 approximate camera-frustum-bounds candidates, and **114 shadow casters**. Renderer breakdown by immediate runtime prefab group:

| Runtime prefab group | Enabled renderer count |
|---|---:|
| `MushroomLauncher 1(Clone)` | 70 |
| `bundle of coins(Clone)` | 32 |
| `Holy Mushroom(Clone)` | 18 |
| `Chilling Mushroom(Clone)` | 8 |
| **Total** | **128** |

Of the 114 shadow-casting renderer components, **32 belonged to coin bundles** and **82 to the mushroom groups**. The remaining 14 were mostly particle renderers with shadows already Off. Material slots: 128, **0 slots with `Material.enableInstancing=true`**. Toon/outline materials (`NormalMushroom`, `NormalMushroom 1`, `NormalMushroom 2`, `Gold Material`, `GoldenMushroom`) use `Toon/TFF_CustomToonOutline`, opaque queue 2000, with **nine shader passes available**. Other materials include `Universal Render Pipeline/Lit` for ice; some particles use `Cartoon FX/Remaster/Particle Ubershader` and `Shader Graphs/HS_Blend_CG` in transparent queue 3000. Nine declared shader passes do not imply nine passes are executed for each object in every frame.

**No `LODGroup` components were present under `GeneratedMushrooms`.** The game’s active streaming/pooling and `GridCourseGenerationProfile` prefabs are production content: this session **did not change** these scripts, prefabs, shaders or materials. Increasing instancing or authoring new mushroom LODs requires a separate validation against the existing URP/SRP Batcher and gameplay visibility; neither is assumed beneficial yet.

For context, the previously completed G01 Spring group-removal test found **175 draw calls and 94 SetPass calls** attributed to temporarily hiding the entire GeneratedMushrooms renderer group. Gameplay platforms and collectible cues must not be removed or permanently hidden to achieve that artificial saving.

## Reversible coin-shadow-only trial: four biomes

Each location used the existing Editor-only developer start, 32 visible/active coin renderer components with their `shadowCastingMode` temporarily set Off. Coins remained rendered, material/shaders unchanged. The same game camera was captured as normal, shadows-off and after restoring original shadow mode values; screenshot size **766×511 RGB**, without screen-space HUD. Screenshot-change threshold: at least one RGB channel delta >=12/255.

| Game start | Baseline draw calls | Coins shadows-off draw calls | Draw reduction | SetPass reduction | Pixels changed at threshold | Baseline/restore image |
|---|---:|---:|---:|---:|---:|---|
| BeforeSpring Z465 | 593 | 564 | **29** | **4** | **0.0263%** | pixel-identical |
| SpringMain Z815 | 612 | 583 | **29** | **4** | **0.0000%** | pixel-identical |
| FallMain Z1450 | 568 | 538 | **30** | **4** | **0.0000%** | pixel-identical |
| LateSwampMain Z1955 | 508 | 479 | **29** | **4** | **0.0238%** | pixel-identical |

**Interpretation:** A reliable **29–30 fewer PC Editor draw calls** with no more than **0.0263%** noticeably changed screenshot pixels at the four exact frozen cameras. This supports a **prototype-only coin-shadow suppression pilot** during a later moving-course test, **not a permanent source prefab change** or a claimed GPU-time improvement. Since unscaled VFX and runtime LOD decisions can cause occasional counter fluctuations, these are static one-view snapshot comparisons; never add the effect independently to G01's other group removal figures.

**Related Spring one-view trial:** Disabling shadows on only the **82 non-coin mushroom casters** gave approximately **34 fewer draw calls**, a **0.0125%** RGB-pixel difference at threshold in that one frame, and restored all 82 original shadow modes. Although also small in that pose, landing-surface grounding and moving shadows matter more for mushrooms than distant coin bundles. No permanent changes.

**Data:** `work/authored-course-phase10-g02-20261115/G02_CoinShadow_CrossBiome_Stats.csv`, `G02_CoinShadow_MultiBiome_ImageDiff.json`, `G02_Spring_Z815_Shadow_AB_Metrics.json`. Original, no-shadow and restored images are under the same folder for all four poses; `G02_Spring_Z815_Shadow_AB_Contact.jpg` includes the Spring baseline/coin/mushroom comparison. Repro scripts: `analyze_coin_shadow_cross_biome.py`, `analyze_shadow_ab.py`.

## Reversible Aspen LOD-range trials in Spring

The authored fixed environment contained **722 enabled LODGroups across the whole scene** (380 with 2 levels, 206 with 3, 136 with 4); this is a scene total, **not** a visible frame count. Approximate camera frustum bounds and Z range +30..+180 contained 65 eligible groups (49 Aspen, 16 grass). Scene trees contain real existing LODs; this test deliberately **did not** reauthor meshes or foliage.

We temporarily forced qualifying Aspen LODGroups to **their last existing (nonempty) LOD**, used same Spring gameplay camera, recorded native `UnityStats`, and restored auto LOD with `ForceLOD(-1)`. All source asset settings and scene serialization remained intact. Distance is approximate **world-Z ahead of camera**, not precise radial camera distance or projected pixel radius.

| Temporary Aspen last-LOD range | Groups | Draw calls off vs reference | SetPass off vs reference | Submitted triangle difference (approx.) | Pixels changed |
|---|---:|---:|---:|---:|---:|
| 30–180m | 49 | 551 vs 608 (**−57**) | 252 vs 250 (**+2**) | **−350k** | **20.1359%** |
| 80–220m | 35 | 605 vs 610 (**−5**) | 264 vs 250 (**+14**) | **−244k** | **1.9536%** |
| 120–220m | 25 | 616 vs 611 (**+5**) | 262 vs 249 (**+13**) | **−153k** | **0.4394%** |

**Decision:** **No forced-LOD change accepted**. The 30m cutoff severely alters recognizable mid-distance canopies. The other cutoffs retain more of the scene but can **increase SetPass** and even total draws, despite reducing geometry. GPU time could improve or worsen; cannot infer it from triangle count. Baseline UnityStats triangles fluctuate between individual Editor frames due to dynamic systems; triangle deltas are approximations. The **30–180m** trial's full restored screenshot was pixel-identical to its baseline. Subsequent 80–220m and 120–220m trials were each restored to automatic LOD and `Scene.isDirty=false` before cleanup.

**Data:** `work/authored-course-phase10-g02-20261115/G02_AspenLOD_ControlledTrials.csv`, individual `G02_Spring_Z815_AspenLOD_*.png`, contact, and pixel metrics `G02_Spring_Z815_AspenLOD_*_Metrics.json`. Image analyzer scripts retained in the folder.

## Closeout, safeguards, blockers

- Both temporary Editor SessionState keys `FunGuy_G02_ShadowTestBackup` and `FunGuy_G02_ForcedLODIDs` were confirmed **empty** after restoring all modified renderer shadow modes and automatic LODs.
- Restored `Time.timeScale=1` and `Application.runInBackground=false`; `manage_editor.stop` succeeded, original prototype scene active in Edit Mode and **not dirty**, 18 roots.
- APV was loaded during the four starts. SHA-256 verified **unchanged** for the authored scene: `7da9f6c5fc61674107dc0f013d477635afaa654532a74783d1147d8cb8b23096`, and the APV Baking Set: `fed338dbf1ef4a991773aea4c48db3ad4d7bf2dcd23d31696c9b9652bb621ac3`, matching prior verified values.
- Two Unity warnings during Play: **"Couldn't create a Convex Mesh ... maximum polygons limit (256). The partial hull will be used"**, source mesh names `Mushroom_9.1_Mushrooms_0.002` and `Cap`. **Do not assume the warnings are new or introduced by the A/B tests.** They merit an independent physics/collider accuracy audit before gameplay signoff; no collider changed here.
- G01 still lacks valid GPU/per-pass frame-time and quantitative game-camera overdraw data; previous FrameTimingManager numbers were zero/implausible. This G02 test used only Editor UnityStats and image deltas. No Android/Windows build authorized, no Git commit, and no permanent renderer/quality/profile/prefab/source code edits.

## Next actionable steps

1. Implement and independently QA **prototype-only, opt-in** coin-bundle shadow suppression at spawn/pool activation, or keep it reversible in Play Mode, then test moving camera near coins, first-person landing sequences and all biomes. Do not silently change production coin prefab. Use real per-pass GPU timing when feasible.
2. For **G02**, design a properly authored **mid/far Aspen LOD** that preserves silhouette/shadow pass compatibility and includes appropriate transition/cross-fade, rather than forcing the last existing LOD at an arbitrary Z cutoff. Then test matched camera views **and movement transitions**; report real GPU timing if possible.
3. For **G06**, repeat the prior Spring grass-shadow-only promising result (50 draws removed, 0.2021% image difference) during movement and other biomes; do not disable shadows globally without GPU/grounding QA.
4. Keep **G01** open for real GPU timing / per-pass attribution and reliable full-frame overdraw visualization; do not claim Editor draw-submission reductions imply device FPS.
5. Investigate the convex MeshCollider hull warnings as a separate collision-accuracy issue.

**Status:** G02 exploratory evidence saved; **G02 not complete** without an accepted cost-justified appearance-preserving LOD change. G01 still partial; G06 unchanged. All previous APV/static GI, post-processing and authored course work preserved.
