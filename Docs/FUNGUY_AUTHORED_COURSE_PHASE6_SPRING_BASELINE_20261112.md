# FunGuy — Phase 6 D01–D03: isolated Spring lighting baseline

**Date:** 2026-11-12. **Status:** D01/D02/D03 verified in Unity Editor. **Not an approved final art-direction treatment, lighting bake, volumetric shaft, APV configuration, GPU benchmark or player build.**

## D01 — safe prototype-owned copies

Prepared `Assets/_Game/LightingExperiments/AuthoredCourse/`:

| Prototype-owned trial asset | Original source | Purpose |
|---|---|---|
| `Profiles/PC_PP_SpringTrial.asset` | `Assets/Toon Fantasy Nature/Post Processing/Used profiles/PC_PP_Profile.asset` | Independent Windows/Editor post-processing profile |
| `Profiles/Mobile_PP_SpringTrial.asset` | `Assets/Toon Fantasy Nature/Post Processing/Used profiles/Mobile_PP_Profile.asset` | Independent source Mobile comparison, not switched into game |
| `Materials/TFF_Atlas_Vegetation_SpringTrial.mat` | `TFF_Atlas_Vegetation_1A_D.mat` | Spring canopy/foliage shader experiment |
| `Materials/TFF_Atlas_Terrain_SpringTrial.mat` | `TFF_Atlas_1A_D.mat` | Rock/terrain/atlas response |
| `Materials/TFF_Grass_Patch_SpringTrial.mat` | `TFF_Grass_Patch_01A.mat` | Nearby blades and grass shader response |
| `Materials/TFF_Water_SpringTrial.mat` | `Assets/_Game/Material/Water/TFF_Water_01A 1x2.mat` | Linked Spring water appearance response |
| `Spring_TrialLightingRig_DISABLED.prefab` | Scene's active directional sun and Volume from `Assets/_Game/Prefab/Environment/Other.prefab` | **Disabled** independent Light and Volume, custom Volume references independent PC profile, default weight 0 and priority 10 |

The Spring source scan found 416 shared renderer material slots for vegetation atlas, 361 for terrain atlas, 144 for grass, and 2 for the original water material across Spring segments 3–6. Counts are material *references*, not GPU draw calls or unique objects.

**Safety:** Before changes, copied/hash-checked the 9 relevant original files into `work/authored-course-phase6-20261112/checkpoint_before_D01/`. After creating assets, `D01_asset_integrity_manifest.json` confirmed **9/9 originals byte-for-byte unchanged** and six independent Unity asset GUIDs. The inactive rig was built in a temporary additive Editor scene and saved as an independent prefab. **It is not instantiated in the playable scene**; no original `Other.prefab` light, PostProcessingPlatformController, shared profile, original material or production quality asset was overwritten. The authored prototype remained clean.

## D02 — Spring bloom/fog neutralization, matched A/B

The runtime scene's active `Post-Processing Volume` is on the `Other.prefab` instance, isGlobal, priority **0**, weight **0.436**, and switches to source `PC_PP_Profile` on Editor/Windows. Source Bloom override is active with intensity **1.35**, threshold **0.85** and scatter **1.0**. Actual `RenderSettings.fog` was already **false**, so no fog setting needed to be changed.

For a source-safe comparison, moved the **existing gameplay player/camera** to Spring via the existing Editor-only SpringMain dev start, then paused gameplay at player world approximately **(0,15.82,819.14)** and gameplay camera approximately **(0.58,20.37,809.28)**. Recorded source Game View screenshot with active original PC profile, then added a **temporary, nonpersistent, high-priority global Volume** containing *only* a Bloom intensity override set to **0**, priority 100 and weight 1; recorded a second screenshot from the identical camera position with physics paused. Removed that temporary Volume and its in-memory profile, resumed timeScale=1 and reset, restoring original PC profile and background/fog state before exiting Play Mode.

Evidence:
- `work/authored-course-phase6-20261112/captures/D02_spring_bloom_original.png`
- `work/authored-course-phase6-20261112/captures/D02_spring_bloom_neutral.png`
- `work/authored-course-phase6-20261112/captures/D02_spring_original_vs_neutral_comparison.png` (three-panel Original / Neutral / amplified difference)
- `work/authored-course-phase6-20261112/D02_spring_visual_AB_analysis.json`

Captures are native **765×499 Editor Game View**, not true 1920×1080 PC benchmark captures. They are visually matched and nonblank, with mean absolute RGB difference **(17.68,19.97,18.87)**, and about **92.4%** of pixels differ by at least 8 in one channel. This demonstrates a visibly different lighting/post-process comparison, **not** that one is the final approved look or that bloom alone accounts for every pixel delta (temporal rendering may contribute).

## D03 — effective directional sun and shadows

Inspected original linked source **in Edit Mode** and confirmed effective `RenderSettings.sun` again in **Play Mode**:

| Property | Actual effective sun | Inactive scene light (not used) |
|---|---|---|
| Source | `Assets/_Game/Prefab/Environment/Other.prefab` | Scene-level `Directional Light` |
| Rotation | X90°, Y0°, Z0° | X34°, Y332°, Z0° |
| Direction | World (0,−1,0): straight down | (−0.389,−0.559,+0.732) |
| Color | (1.000,0.799,0.429) warm amber | (1.000,0.960,0.900) |
| Intensity | **2.0** | 1.3 |
| Shadows | **Soft**, strength **0.35**, bias **0.075**, normal bias **0.10** | None |
| Layer masks | Culling mask −1, rendering layer mask 1 | Same |
| Light bake type | **Mixed** | Realtime |
| Active / RenderSettings.sun | **Yes / Yes** | No / No |

The new disabled rig Light matches the original effective sun rotation/intensity/shadow strength and cannot replace the effective sun accidentally. The original PC pipeline's shadow distance remains 120, four cascades, 4096 atlas from the previous baseline; no quality asset changed.

**Next executable task D04:** Use the independent trial sun in prototype-only Editor Play Mode to compare X35°, X40° and X45° and choose Y angle by Spring canopy direction. Capture approach/apex/landing and shade readability, testing without silently changing source sun or shared materials. D04 will remain uncompleted until a visually readable diagonal light route and landing framing are shown. Additional future shaft/APV/grade work remains pending.

**No Windows player build, Editor restart, lighting bake, source scene material edit or Git commit.** Final Editor scene was clean, Play Mode false, `runInBackground=false`.
