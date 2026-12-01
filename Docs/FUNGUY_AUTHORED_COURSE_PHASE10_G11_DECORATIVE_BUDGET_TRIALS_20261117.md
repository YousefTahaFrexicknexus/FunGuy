# FunGuy — Phase 10 G11: controlled decorative set-dressing screening

**Date:** 2026-11-17  
**Workspace:** `D:/Work/FunGuy`  
**Git branch:** `Test-Great-Look`  
**Exact scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`  
**Unity:** 6000.3.9f1, PC Editor DX12, native local MCP at `127.0.0.1:8090/mcp`  
**Decision:** **Reject all four exploratory decoration sets; save no additional scenic objects.** G11 remains open for a defensible actual GPU frame-time budget and a decorative candidate with worthwhile camera-visible impact. Advance other independent work rather than spend saved rendering submissions on decorative assets that are almost invisible.

## Intent and hard constraints

Previous G08 work accepted scene-local grass/Lotus shadow modes, cloned no-shadow coin bundle, and three cloned mushroom prefabs with only `Stem` shadow casting Off, all through the existing scene-specific generation profile. These improvements lowered sampled PC Editor draw submissions but **do not establish actual freed GPU milliseconds** or p95/p99 headroom. This G11 session screened actual art candidates under the current optimized state, rather than assuming an unrestricted budget.

The route is a 3D vertical runner with nontrivial camera bounce and side control. All proposed decorations had to be:
- Rooted on existing authored-bank ground colliders outside the central landing corridor, not replacements for bounce pads, terrain, hazards or canopy silhouettes.
- Prefab-based, **without colliders, real-time lights, MonoBehaviours or particles**; all new renderer `shadowCastingMode=Off` in the temporary trial.
- A separate ephemeral top-level `G11_SpringBankFlowerAccents_PILOT` object, **never placed under the protected 15-segment `AuthoredEnvironment`**, never saved into the test scene until a candidate earned its cost.
- Captured using the **actual gameplay Camera** during a completed `AuthoredCourseDevStarts` real Play Mode start and frozen `Time.timeScale=0`. No changes to shared assets, physics, materials, scripts, pipeline, APV or lighting.

The candidate mesh/prefab audit confirmed the asset families under `Assets/Toon Fantasy Nature/Prefabs/Vegetation/`: `TFF_Flower_Patch` LOD renderers with `Toon/TFF_CustomGrass`, `TFF_Bush_03A` with `Toon/TFF_CustomToonVegetation`, `TFF_Glowing_Mushroom` with one mesh and two materials (one transparent, queue 3000), and `TFF_Mushrooms_13A` with three opaque renderers. All were collider-free and script-free. Exact rock-bank sample positions were derived via physics `RaycastAll`, filtered to `AuthoredEnvironment` child `Ground` colliders with mostly upward normals, and projected to the gameplay camera. The sampled Spring and Fall banks are already heavily occupied visually by reeds, trunks and existing mushrooms.

## Four completed Play-only A/B/A trials

All game-camera images are **766×511**, compared in Pillow using per-channel RGB absolute differences. The RGB >=12/255 metric counts pixels where at least one channel differed by 12 or more. Four native `UnityStats` samples were taken per state. These are **PC Editor submission counts, not measured GPU frame time**; some triangle/draw readings drift slightly between snapshots despite frozen camera.

| Candidate and exact staged view | Pilot additions, shadow Off | Median draws before → on → restored | Median SetPass before → on → restored | % of pixels RGB >=12, before versus on | Decision |
|---|---|---|---|---:|---|
| SpringMain player Z815 / camera Z807 | Six flower patches, bank rocks Z830/856/883, scales ~2.35–2.9 | 512 → 518.5 → 512.5 | 244 → 245.5 → 244 | 0.0250% | Reject; visual impact negligible for +~6–7 draws |
| SpringMain player Z815 / camera Z807 | Four accents: two glowing mushrooms on Z830 banks, two vegetation shrubs Z856, scales ~8.5 (tiny glowing source)/1.35 shrubs | 511.5 → 521.5 → 512.5 | 244 → 249 → 244 | 0.0884% | Reject; additional opaque and transparent cost with little image improvement |
| FallMain player Z1450 / camera Z1442 | Two flower patch variant 02A on Z1482 banks, scale 5, no colliders | 463 → 465 → 462.5 | 211 → 213 → 211 | 0.0215% | Reject; high scaling still mostly obscured by existing bank plants |
| FallMain player Z1450 / camera Z1442 | Two ornamental `TFF_Mushrooms_13A` clusters on Z1495 rocks, scale 14, no colliders | 463 → 472.5 → 464 | 211 → 217 → 211 | 0.0899% | Reject; only tiny visible effect but +~9–10 draws/+6 SetPass |

All four **before versus restored** screenshot pairs were **pixel-identical (0% changed even at RGB difference >=1/255)**. Every temporary top-level decoration root was fully destroyed in the same live Play session, with the fixed environment still 15 direct children and the scene remaining not dirty. An additional projected-bounds check on two Fall flower patches found both valid in frustum (`Renderer.isVisible=true`, viewport centers ~0.38/0.64 wide and ~0.42 high), yet their screen impact remained minimal due to existing dense scene contents. This supports rejection on visual/cost grounds rather than a missing renderer.

LateSwampMain Z1955 / camera Z1947 was staged and captured as an **unchanged visual baseline**; no third-biome decoration pilot was created because both pilot biomes showed poor value.

## Trace and evidence

Raw text scripts, PNGs, stats and metrics are under:

`work/authored-course-phase10-g11-20261117/`

Key files:
- `G11_Spring_Floral_ABA.json`, `G11_Spring_Floral_PixelMetrics.json` and `G11_Spring_Floral_{BEFORE,ON,RESTORED}.png`
- `G11_Spring_Accent_ABA.json`, `G11_Spring_Accent_PixelMetrics.json` and `G11_Spring_Accent_{BEFORE,ON,RESTORED}.png`
- `G11_Fall_Flowers_ABA.json`, `G11_Fall_Flowers_PixelMetrics.json` and `G11_Fall_Flowers_{BEFORE,ON,RESTORED}.png`
- `G11_Fall_Mushrooms_ABA.json`, `G11_Fall_Mushrooms_PixelMetrics.json` and `G11_Fall_Mushrooms_{BEFORE,ON,RESTORED}.png`
- `G11_Spring_Baseline.png`, `G11_Fall_Baseline.png`, `G11_LateSwamp_Baseline.png`
- `G11_InspectSceneAndDecorPrefabs.cs`, `G11_AuditCandidatePlacement.cs`, `G11_CandidateBankRaycastViewport.cs`, `G11_AuditDistinctivePrefabs.cs`, `G11_FallBankRaycastViewport.cs`
- Pilot scripts `G11_TrialCreate*.cs`, `G11_TrialDestroy.cs`, `G11_*_ABA.py`, image metrics scripts and `G11_FinalAudit.cs`.

## Final scene integrity

- Live Unity MCP still connected at localhost 8090. Exited Play Mode; `Time.timeScale=1`, scene `isDirty=false`, exactly **15** fixed authored sections, **no** G11 trial root.
- **Authored scene SHA unchanged:** `0374c7a67a93250f83dd75b02534882cb1fc4b179c0450c7a4971382b617b55f` (604,419 bytes).
- **Scene-specific generated-grid profile SHA unchanged:** `185d40647d066bfda99cbd438177dbf499d9cc86e66a38405a8517a899d2497b`.
- **Production gameplay scene SHA unchanged:** `f72a87ee0070b3a794cce445738fa679df2d46b54de291894f4e9bae9716f7ed`.
- Existing APV, grass/Lotus/coin/stem shadow optimizations, lighting and post-processing preserved.
- No source prefab, source material, player script, shared pipeline asset or production gameplay scene changed by G11.
- No build or Git commit.

## Decision and next

**G11 stays [ ]**, because its original completion criterion calls for an accepted visually beneficial addition and actual **p95/p99 per-frame** cost at dense camera poses. Neither was established by four unsuccessful decorative trials; **do not mark achieved or invent a GPU time budget**. The earlier user instruction deferred final device/human visual validation of *completed development work*, but does not turn costly/unconvincing new decoration into a successful addition.

Advance to independent **G04** (isolated background-only impostor/low-poly test under C08 camera safety) or other authored-map design tasks without blocking on a nonexistent G11 GPU budget. Retain G11 for a future demonstrably visible decorative concept and a reliable target-player GPU measurement. The rejected four test layouts are not candidates for permanent scene promotion.
