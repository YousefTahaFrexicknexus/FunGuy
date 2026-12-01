# FunGuy — Phase 10 G01 offline render-cost triage (2026-11-13)

**Update later the same day:** The historical connection blocker described below has been resolved. The correct pre-existing MCP for Unity server was active at `127.0.0.1:8090`, not the separate 3847 bridge. Four real gameplay Camera Frame Debugger captures have now been completed. See `Docs/FUNGUY_AUTHORED_COURSE_PHASE10_G01_LIVE_MCP_FRAMEDEBUGGER_20261113.md` for current verified state and remaining G01 work.

**Workspace:** `D:/Work/FunGuy` — `Test-Great-Look`  
**Target scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`  
**Status:** Read-only analytical follow-up; **G01 remains PARTIAL** because the local live Unity operator bridge is not connected and there is no verified Frame Debugger/per-pass capture. No scene, bake, shader, postprocessing, source prefab, RP setting, or player build changed.

## Starting point and constraints

The previous static-GI audit and optimized APV rebake **already passed** (111 GI contributors, 23 bark-only EditorOnly tree proxies, 72 baked cells at 2 m, playable Z bands 0–15 covered, 109.014 MiB on-disk APV binaries). A native Play test loaded all 72 cells. It is neither necessary nor justified to rebake again for G01. The 23 editor-only GI bark proxies are disabled in Play. Full verified audit and rollback are in `Docs/FUNGUY_AUTHORED_COURSE_STATIC_GI_APV_REBAKE_AND_G01_BASELINE_20261113.md`.

**Connection check:** The real Unity 6000.3.9f1 editor process is running with `-projectpath D:\Work\FunGuy`; `unity_bridge_health` reports **MISSING / fetch failed**. Loopback ports 3847 and 8080 did not accept connections. The CoplayDev Unity MCP package is detected but its server is not connected. A previous unattended Frame Debugger probe wrote `eventCount=0 getterCount=0`, which is **not evidence of a successful capture**. Do not claim frame-event timings from it.

## Reanalysis of actual Unity Editor GameView samples

Input: `work/authored-course-static-gi-rebake-20261113/G01_UnityStats_4biomes.csv` and associated status: **192 actual frames**, 48 per sample; all APV loaded, source RP maintained. Numbers below are Editor **render submission** statistics, not hardware GPU milliseconds or standalone/mobile FPS.

| Real camera pose | Draw calls median / p95 | SetPass median / p95 | Submitted triangles approx. median |
|---|---:|---:|---:|
| Early Swamp Z235 | 594 / 595 | 229 / 229 | 881k |
| Spring Z800 | **694 / 695** | **279 / 279** | 925k |
| Fall Z1360 | 548 / 549 | 225 / 225 | 903k |
| Late Swamp Z1980 | 547 / 548 | 215 / 215 | 881k |

**Priority signal:** Spring's sampled draw-call median is **+147 (+26.9%)** over late Swamp, and SetPass is **+64 (+29.8%)**. It also exceeds early Swamp by 100 draw calls and 50 SetPass calls. This is a solid reason to profile Spring **first**, but it does not prove which system caused the difference.

## Source renderer inventory triage

Inputs: `G01_segment_geometry_baseline.csv` plus active/enabled rows from `renderer_static_gi_inventory.csv`. Source counts include multiple LOD alternatives and offscreen/inactive-at-render-time objects. Do **not** equate them to visible geometry or GPU work.

- Whole authored scene: **2,615 active/enabled renderer components**, of which **1,611** have shadow mode On, **1,003** Off and **1** ShadowsOnly in the captured inventory. These are potential casters, not shadow-map draws.
- Most numerous shader groupings: **909** combined outline+vegetation shader entries, **580** custom grass, **564** custom toon vegetation, and **491** custom toon outline. Material/pass/alpha-mode behavior must still be verified per actual rendered draw.
- Highest per-segment summed *all-LOD* geometry: Swamp segment 2 (**253 renderer alternatives, 204,559 triangles**) and Swamp segment 13 (**245, 203,519**); Spring segment 5 (**197, 166,651**). Segment 2 also has **169 potential shadow casters** and **29 water/interactive categories**.
- Fall segment 7 has **141 foliage entries**; the swamp opening segment 0 has **125 foliage entries**. These are foliage-density candidates, not transparency measurements.

For a rough, **non-frustum-culled, all-LOD, Z-only candidate search**, active renderers whose object Z falls within 80 units of the sampled player Z:

| Sample Z | All active nearby renderers | Vegetation-named shader entries | Water/Lotus/Lily/Pad/Pond-name entries |
|---|---:|---:|---:|
| 235 | 222 | 165 | 31 |
| 800 | 187 | 161 | 7 |
| 1360 | 165 | 149 | 0 |
| 1980 | 207 | 163 | 19 |

**Interpretation:** Spring has fewer simple Z-near renderer components than early Swamp despite its higher measured draw calls/SetPass. This supports investigating **material passes, shaft effects, additional draws, shadows, and actual culling** instead of optimizing by static object counts alone. It **does not establish causality**: this nearby count ignores X/Y, visibility, LOD selection and submesh/pass multiplicity.

## G01 live Editor capture plan once bridge is available

1. In the existing authored prototype, verify **Edit Mode, correct scene and PC RP** before entering Play. Use the normal Frog + Cinemachine Game Camera. Confirm APV loaded and all bark-only editor bake proxies disabled in Play; do not save play-state tests into the scene.
2. Start with **Spring Z800** then repeat Early Swamp Z235, Fall Z1360, Late Swamp Z1980 at the **same camera viewpoints and resolution** as baseline. Record camera transform, FOV, frame count, render scale, Unity version and source RP for each capture. Keep original postprocessing, GI and APV on.
3. Use **Unity's actual Frame Debugger window** in a valid captured frame (event count must be **greater than zero**). Record opaque, depth/depth-copy, main shadow/cascades, SSAO, transparency/foliage, volumetric shafts and postprocess event counts/batches, shader pass/material/object identities, and screenshot the expensive/high-frequency events. If the frame debugger again gives zero events, mark the capture BLOCKED, not successful.
4. Use Profiler rendering/GPU modules if supported (device/API/module and GPU sample validity explicitly recorded). Separate actual CPU render-thread time, GPU time and SetPass/event counts. A UnityStats delta by itself is **not** GPU cost.
5. For transparent overdraw, use a supported Overdraw Scene Draw Mode or GPU-render-pass/RenderDoc evidence and paired reversible tests: first native **water**, then **foliage/grass** and **volumetric shaft** material groups separately. Identify actual shader blend/depth-write state, not just vegetation shader names. Avoid all-category blanket toggles and leave source materials/URP/postprocessing untouched.
6. For interactive-vs-fixed-vs-background cost separation, stage controlled **Play-only or rollback-protected A/B isolation** one group at a time, capture matched Game camera and repeat measured frames. Separate (a) player/Lotus and interactive props, (b) nearby fixed rocks/trees, (c) distant geometry, and (d) each major shadow/transparent subcategory. Log visual difference and submitted pass counts; GPU ms only if directly measured.
7. Validate that experimental flags/material changes did not persist, scene is clean, and previous 72-cell APV bake loads unchanged. Continue G02/G03 only after enough G01 evidence exists to justify specific geometry/LOD changes.

## What remains unverified

- Live editor bridge connectivity and active scene state **now** (historical clean-scene checks are valid only at their earlier timestamp).
- Actual Frame Debugger events, per-pass attribution, true transparent overdraw, real GPU frame cost/VRAM.
- Near/static/far and interactive isolated A/B **rendered** costs.
- Mobile performance and streaming budget (no device build authorized).

**Safe resume gate:** Open Unity `Tools > chatgpt-use > Start Local Operator Bridge` (or connect `Window > MCP for Unity` for the alternate installed MCP). Recheck live bridge health and begin Step 1. Do not assume a successful connection from mere process/package discovery.

