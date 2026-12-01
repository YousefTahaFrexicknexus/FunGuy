# FunGuy — Phase 10 G01 native URP overdraw, optimized scene baseline and source attribution

**Date:** 2026-11-15  
**Project/branch:** `D:/Work/FunGuy` / `Test-Great-Look`  
**Scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`  
**Unity:** 6.3 / 6000.3.9f1, Windows Editor, URP 17.3  
**Result:** **G01 inventory + controlled scene-group and native overdraw/Frame Debugger diagnostic criterion achieved as a Windows PC Editor evidence gate.** Leave actual GPU milliseconds, device/frame-time attribution and approved scene LOD optimization for **G08/G02/G03**; **no new permanent art change accepted** during this diagnostic because the only isolated Fog-removal candidate visibly altered the atmosphere. Previous saved coin+grass optimizations remain enabled in the test scene.

## Preflight, baseline and methodology

Read `Docs/FUNGUY_AUTHORED_COURSE_IMPLEMENTATION_PLAN.md`, previous G01 Frame Debugger and controlled A/B reports, and the newest report `Docs/FUNGUY_AUTHORED_COURSE_PHASE10_SCENE_OPTIMIZATIONS_APPLIED_20261115.md`.

Confirmed correct local MCP for Unity at `127.0.0.1:8090`, active clean authored prototype in Edit Mode and branch `Test-Great-Look`. The optimized scene's SHA-256 was `fa29c91f85e5266ea2d555aefe519fed4fb35122f0d91ea982ce061ca136e3b0`; the 72-cell APV Baking Set SHA was `fed338dbf1ef4a991773aea4c48db3ad4d7bf2dcd23d31696c9b9652bb621ac3`. These remain unchanged after testing.

Entered Play, used the existing Editor-only `AuthoredCourseDevStarts.RequestStart(Point)` starts to stage the real gameplay `Camera` at BeforeSpring (player Z465, camera Z457), SpringMain (Z815 / Z807), FallMain (Z1450 / Z1442), LateSwampMain (Z1955 / Z1947). Existing Cinemachine/gameplay camera, sun, APV, static GI, volume grades and authored environment were retained. APV loaded in Play at sampled starts.

After staging, used Play-only `Time.timeScale=0` and `Application.runInBackground=true` while capturing native visuals. **No custom replacement shader, Render Feature or RP modification was added.**

Investigated installed package sources:
- URP `Runtime/Debug/DebugDisplaySettingsRendering.cs`: the public `DebugOverdrawMode` supports `None`, `Opaque`, `Transparent`, `All`, and `maxOverdrawCount=10`.
- URP `Runtime/Debug/DebugRenderSetup.cs`: overdraw override uses additive blending in qualifying opaque/transparent render queues.
- URP `ShaderLibrary/Debug/DebuggingFullscreen.hlsl` and SRP Core `ShaderLibrary/Debug.hlsl`: the final display maps normalized accumulated overdraw to a color scale/10-bucket legend.
- These debug views are **rendering diagnostics**, not normal beauty images or a GPU timing query.

For each location captured four 766×511 actual Game Camera PNGs: normal beauty, native opaque overdraw, native transparent overdraw, and native combined overdraw. After each debug sequence set `renderingSettings.overdrawMode=None` again. The debugger uses standard URP diagnostics; it is a real render-graph view rather than manually colorizing the normal beauty screenshot.

**Evidence:** `work/authored-course-phase10-g01-native-overdraw-20261115/`:
- 16 full-size `G01_<pose>_<BEAUTY|OVERDRAW_OPAQUE|OVERDRAW_TRANSPARENT|OVERDRAW_ALL>.png`
- `G01_FourBiome_NativeOverdraw_Contact.jpg`
- `G01_URP_Overdraw_BucketSummary.csv` and `G01_URP_Overdraw_BucketDetail.json`
- Repeatable `quantify_urp_overdraw.py` and Spring `analyze_native_overdraw.py`.

## Overdraw heatmap comparison (controlled camera poses)

For readable comparisons the analysis approximates *displayed overdraw color buckets*, not an exact number of shaded fragments. Classifier samples each screenshot's ten on-screen legend colors and assigns the nearest of buckets 0..10 (10 represents 10 **or more**). The legend/digit overlay in the bottom 70 px was excluded from every image; comparison region: **766×441 = 337,806 pixels**. Anti-aliasing, gamma transforms, shader post effects, noninteger accumulation and temporal visual effects can make pixels fall between legend samples. In transparent views **only ~35–54%** of analyzed pixels matched a discrete legend color within 30 RGB units; all color-bucket metrics below are therefore **approximate ranking indicators, not absolute overdraw-count histograms**.

| Biome view | Transparent debug estimated pixels bucket ≥5 | Transparent bucket ≥8 | Transparent bucket 10+ (saturated) | Opaque debug bucket ≥5 |
|---|---:|---:|---:|---:|
| BeforeSpring Z465 | **18.143%** | 4.779% | 3.492% | 0.086% |
| SpringMain Z815 | **33.674%** | **12.096%** | **9.980%** | 9.242% |
| FallMain Z1450 | **50.620%** | 5.026% | 0.456% | 0.516% |
| LateSwampMain Z1955 | **8.408%** | 1.161% | 0.637% | 0.119% |

**Interpretation:** Fall has broader moderately high transparent overlap; Spring has a more concentrated 8–10+ bucket hotspot. Late Swamp has substantially less visible overlap at this exact view. Neither this ranking nor draw-event count establishes actual pixel shader milliseconds or GPU bottlenecks. Opaque mode's concentrated Spring high bucket also deserves investigation rather than being treated as a directly measured GPU expense.

Compared with the earlier report's **only four named transparent events at BeforeSpring and nine at Spring**, the new native heatmaps are the previously missing **spatial** overdraw evidence. URP color bucket values are not comparable to RenderGraph `UnityStats.drawCalls`, and shader queue `2000` (grass, alpha-clipped foliage) is not the same as queue `3000` transparent blending.

## Native Frame Debugger on the optimized Spring scene

After using real SpringMain with gameplay camera Z807, set Unity Editor paused (necessary for native tool), enabled native Frame Debugger, and retrieved all **249 actual events** in seven pages (40×6 + 9). Saved complete `G01_OptimizedSpring_FrameDebugger_AllEvents.csv`. Frame Debugger was then explicitly disabled.

| RenderGraph category | Optimized scene, new Spring Z815 | Previous G01 Spring Z815 |
|---|---:|---:|
| Main light shadowmap | **27** | 35 |
| Depth/normals | 18 | 18 |
| Opaque | 147 | 147 |
| Transparent | 9 | 9 |
| Bloom | 16 | 16 |
| SSAO | 5 | 5 |
| Screen-space UI | 19 | 19 |
| Other | 8 | 8 |
| **Total** | **249** | **257** |

The **eight-event** reduction is entirely in the captured main-light shadowmap category, consistent with the saved 364 grass/coin shadow suppression. This is a **two-capture cross-date correlation**, not a paired controlled A/B causal claim and not an eight-draw or GPU-ms measurement. Raw native transparent events 203–211 are `DrawTransparentObjects` generic RenderGraph draw labels, **without individual renderer names** in the reflected MCP event data.

Prior controlled `G01_Spring_Z815_Controlled_AB_RenderStats_20261113.csv` established interactive runtime/mushrooms, near, mid and far group deltas using real native Editor submissions. The new event/heatmap captures complete that inventory's missing independent spatial visual evidence. No repeat of the earlier approved APV bake was needed.

## Real transparent renderers and their likely visual coverage

Enumerated all active Renderer material slots with `Material.renderQueue >= 2501`, checked their bounds against the real camera frustum. These are **frustum-bounds candidates, not actual rasterized pixel coverage or per-object Frame Debugger GPU cost**.

- **Spring Z815**: 20 transparent-material candidate slots in view: `SpringVolumetricShaft_Z821` (one 16-step raymarch volume material), three `SpringShaft_01/02/03` `SoftSpringSunshaft` additive ribbons, two `Toon/TFF_ToonWater` water blocks, one huge `Environmental/Fog` with `SimpleFog`/URP particle unlit at world-Z1065 (bounds ~500×500×500), plus particles/trails/glowing lilies.
- **Fall Z1450**: 13 transparent candidate slots in view, including two `Toon/TFF_ToonWater` water blocks, the large `SimpleFog` at world-Z1700, `IceDust`, ray/glow particles and 2 wing trails. This is compatible with broad overdraw despite **fewer** transparent candidate renderers than Spring.
- **Late Swamp Z1955**: 34 transparent material slots existed scene-wide in that snapshot (including 11 water slots, assorted particles and the Spring shaft meshes), with several candidate water/fog/particle bounds overlapping its frustum. The number of candidate slots does not measure their GPU cost.
- Shader queues show that custom grass and common toon vegetation are mostly **opaque** (queue 2000), so the transparent heatmap cannot simply be blamed on grass or tree leaves.

## Reversible fog isolation: rejected, no scene change

Investigated the one Spring `SimpleFog` renderer with bound overlap. Its exact object was `Environmental/Fog` **outside** the protected 15-child `AuthoredEnvironment`; no hierarchy objects were added or removed. Saved its renderer ID and temporarily set only `Renderer.enabled=false` in Play while the game camera was frozen, then restored `enabled=true` and `DebugOverdrawMode=None`. Scene remained clean.

- A sampled Spring draw stat changed by only roughly two calls in this individual Editor snapshot; it is **not a GPU timing result**.
- Transparent heatmap color-bucket ≥5 estimate changed from **33.674%** in the saved baseline capture to **21.671%** in the Fog-off image. That is a coarse diagnostic clue only.
- Fog removal visibly changed the warm atmospheric backdrop/shaft composition: **not visually acceptable**, so **no production/test-scene Fog change was accepted or saved**.
- The beauty-screen baseline-vs-restored control also drifted significantly (**33.338%** pixels changed by ≥12 RGB in screenshots taken at different times), likely from ongoing temporal visuals; therefore the raw baseline-vs-fogoff **60.126%** pixel difference cannot be interpreted as a clean causal fog-only visual measurement. **Do not use those percentages as quality gates.**
- Captured the original, Fog-off, restored beauty and transparent-overdraw images, contact sheet `G01_Spring_FogOff_AB_Contact.jpg`, numerical `G01_Spring_FogOff_AB_Metrics.json`, and the reusable `analyze_fog_ab.py`.

The test included an initial object-filter attempt scoped to `AuthoredEnvironment`, which correctly refused to mutate anything (Fog lives under `Environmental`). The unmodified placeholder captures created by that first attempt were **replaced by verified real Fog-off captures**, not used as evidence.

## G01 acceptance and remaining open gates

**G01 inventory/diagnostic acceptance (PC Editor scope):** The full Phase 10 G01 criterion—representative triangles/materials/draw calls/casters, interactive and near/mid/far cost isolation, real Frame Debugger records, spatial overdraw diagnostics—is now represented by the preceding November 13 reports and this new native URP screenshot/CSV suite.

**G08 and G06 still open:** actual per-pass GPU timing in milliseconds, confirmed device performance/VRAM, and full input-guided moving-playthrough visual/grounding acceptance are **not** established. Native URP overdraw heatmaps measure projected overlap, not fragment shader time. Past FrameTimingManager GPU readings of ~0.06ms alternating with ~1.4ms were unreliable and intentionally rejected; do not extrapolate FPS from the current heatmap. No player build/device capture was authorized.

**G02/G03 next:** investigate mid/far silhouette/LOD thresholds with comparable views and moving transition QA, avoiding the previously rejected broad Aspen forced-last-LOD changes (20% imagery difference and/or extra SetPass). Persist an optimization in the authored scene **only** if it meets visual and submission tests; the test scene is the intended working branch baseline.

## Final state and evidence safety

- `DebugOverdrawMode=None`, default max count 10 restored.
- `Environmental/Fog` renderer enabled/restored; no temporary Play-mode renderer or LOD overrides remain.
- Native Frame Debugger explicitly disabled, Profiler stopped.
- Unity Play stopped; `Time.timeScale=1`, `Application.runInBackground=false`, Editor unpaused.
- Active test scene original location, **isDirty=false**, 18 roots and 15 authored environment segment children; final Unity Console **0 errors / 0 warnings**.
- Scene SHA-256 **unchanged**: `fa29c91f85e5266ea2d555aefe519fed4fb35122f0d91ea982ce061ca136e3b0`.
- 72-cell APV Baking Set SHA-256 **unchanged**: `fed338dbf1ef4a991773aea4c48db3ad4d7bf2dcd23d31696c9b9652bb621ac3`.
- Test-specific coin prefab SHA-256 unchanged: `b1ed93d8653aa106a24714320c65c8a1aa50865c31d8cdcf5e6b6a81e9971291`.
- No original material, shader, prefab, optimized scene, pipeline asset or Git modifications during this session; no player build or commit.

**Decision:** Close G01 **PC Editor diagnostic/inventory** completion criteria and proceed to G02 in the plan; explicitly route final GPU/pass-millisecond attribution to existing G08. The saved grass/coin optimizations remain active in the scene as before.
