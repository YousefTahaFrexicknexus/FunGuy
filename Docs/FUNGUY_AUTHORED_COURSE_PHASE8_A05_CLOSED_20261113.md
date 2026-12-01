# FunGuy authored course — A05 static GI contributors completed

**Date:** 2026-11-13  
**Result:** **A05 implementation complete.** Artistic green-bounce review is optional user feedback, not an A05 blocker. **A15 full-course APV rebake and coverage remains OPEN.**

## Delivered

The correct Spring scene-instance GI selection has been applied to the **actual** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`, promoting only the fixed rock/Aspen contributors previously vetted in the separately baked seven-contributor `A05_GreenCanopy_FreshBake.unity`. The current course already had the initial two fixed Spring GI rocks and one other non-dynamic GI contributor; A05 adds exactly **four** scene-instance `ContributeGI` flags from the accepted pilot, producing the intended **seven-contributor configuration**. No copies of the meshes were created.

Four GI receivers gained `ReceiveGI=LightProbes`, two explicitly gained `LightProbeUsage.BlendProbes`, and the corresponding existing renderer material slots were assigned the accepted isolated Meta-pass-enabled rock/vegetation material copies. Changes are on existing prefab instances, **not** edits to shared prefab assets or third-party source shaders.

**Excluded:** grass cards with vertex shader wind, moving/reactive lily pads, Lotus, water, and animated gameplay actors. Those remain nonstatic. The two-animated-grass trial was previously baked and **rejected** because it darkened both banks; none of that trial's GI overrides are applied here.

## Proven before promotion

- Accepted isolated seven-GI Spring pilot: native Unity `AdaptiveProbeVolumes.BakeAsync()` PASS, eight cells at 2 m spacing, five binary assets totaling 10,143,328 B, and loaded native APV data in Play Mode.
- Original runtime appearance of Meta wrapper materials was compared against source in earlier fixed-camera tests.
- A forced-render, eight-warm-up native APV irradiance debug shader test had pixel-identical repeated captures; it identified naturally blue/cyan indirect illumination at the river lane. It did **not** establish a strong physical green bounce.
- Rejected nine-contributor grass bake: left/right banks became much darker (details in `Docs/FUNGUY_AUTHORED_COURSE_PHASE8_A05_GRASS_GI_REJECTED_20261113.md`).

## Main-scene change verification

Because Unity's local MCP port 8090 stopped listening after the Editor relaunched, the final promotion was applied by a **hash-guarded, narrowly scoped Unity YAML prefab override transfer**, not by a live Editor Inspector save. The operation copied only pre-existing prefab instance block `!u!1001 &873895044` from the already validated successful pilot. Source and donor SHA256 were verified first; the new original-scene SHA256 was independently confirmed afterward.

| Scope | Verified value |
|---|---|
| Original scene SHA256 before | `69bfaa915c83e66b77a7bdfd561d8e473b611a5cc46bf32a6d569083cdacd066` |
| Original scene SHA256 after | `8d28886b81689413fb90bda743e3430025b3dae6a917a3d007e041a8237e1778` |
| Added fixed GI flag overrides | 4 |
| Added `ReceiveGI` overrides | 4 |
| Added `LightProbeUsage` overrides | 2 |
| Extra scene GameObjects created | 0 |
| Main scene's original scene GUID | unchanged `87a627f881c83ef42b018f3306568312` |
| Main scene's `ProbeVolume` size | unchanged **(98.219215, 283.9262, 2606.8218)** |
| Main Baking Set and LightingData refs | unchanged |
| Project `QualitySettings.asset` | unchanged |
| Original GI baked cell data | unchanged; now needs a subsequent A15 rebake |

Backup, after-hashes, exact original-versus-final **115-line prefab-only diff**, and guarded transfer script are preserved under `work/authored-course-phase8-20261113/A05_finalize_original_scene_backup/`. The scene file contains no other asset changes (font, volume, sun, scene GUID, lighting, dev start, player, water/grass/lotus, or prefab additions).

## Explicit remaining work, not A05

**A15:** The current full-course APV Baking Set still has a previously documented approximately **1,458 m baked-cell gap** in the middle of the course. Changing contributor flags cannot fill it without a new, complete full-course bake. Do not report the production-wide APV as fully updated until A15 is done.

**D09 / gameplay/art review:** The emitted probe irradiance is cool/blue in this physical environment, not a proven strong green bounced-light effect. This is retained as the reasonable default rather than falsely static-baking wind-blown grass or silently recoloring the user's warm rocks. The user will review and request changes later. A physical moving-Frog acceptance test after the full-course rebake is a separate check.

**Editor verification note:** The destination scene's YAML transfer was byte-verified on disk, but **a live Unity scene import/reopen inspection is still outstanding** because MCP 8090 became unavailable during the previous Editor relaunch. Do not describe this particular final imported scene as freshly Play Mode tested.

**No Windows/Android build or Git commit performed.**
