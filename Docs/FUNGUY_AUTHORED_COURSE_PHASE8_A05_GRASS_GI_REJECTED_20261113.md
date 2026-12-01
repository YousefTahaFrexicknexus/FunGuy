# FunGuy — Phase 8 A05: two-patch Spring grass APV GI experiment

**Date:** 2026-11-13  
**Verdict:** **GRASS GI CONTRIBUTOR TRIAL REJECTED.** APV technically baked and loaded, but adding animated grass geometry to static GI made sampled bank irradiance much darker rather than greener. **A05 aesthetic / D09 remain open; A15 full-course coverage remains open.**

## Why this experiment was run

The previous seven-contributor fresh Spring test baked successfully at 2 m probe spacing (eight APV cells, five binary assets totaling 10,143,328 bytes). A custom, Play-only irradiance debug shader directly selected `EvaluateAdaptiveProbeVolume` versus `EvaluateAmbientProbe` without replacing the production PC render pipeline. Eight forced URP render warm-ups per capture made same-state pixel readbacks identical.

Stable six-position baseline from `work/authored-course-phase8-20261113/A05_spring_pilot_bake/v11_spatial_irradiance_map/spatial_irradiance.csv`: near the first pad APV=(125,202,249), left grass bank=(112,196,244), right bank=(121,201,249), seam=(118,196,240), all displayed RGB. These were **sky-blue/cyan**, not green. Canopy-height Y35 recorded zero on that isolated sphere diagnostic and is not proof of complete absence of physical probe coverage. SH-only was black in this debug shader; it is not equivalent to a whole-scene APV-disabled picture.

## Fixed-grass candidate and correct Meta preflight

Native Unity renderer inspection identified four possible near-pad `TFF_Grass_Patch_01_LOD0` objects; two were selected to limit the bake to one patch per bank. Centers **(-24.681,8.980,808.966)** and **(22.841,8.980,827.272)**. Both are active fixed Transform children of 4-LOD groups, each just **104 triangles / 208 vertices**, no Animator/Rigidbody ancestor, but their shader uses **vertex wind speed 1**. They were not static in the accepted source scene.

Their source `Toon/TFF_CustomGrass` shader has **no Meta pass**. Created a *separate* trial `Assets/_Game/LightingExperiments/AuthoredCourse/APVTrial/MetaPilot/A05_GrassMetaUsePass.shader` with all eight unchanged source runtime `UsePass` passes plus a Meta pass sampling `_TextureSample` alpha, `_MaskClipValue` and actual `_Color1/_Color2` height tint. Unity confirmed `shader.isSupported=true`, `Material.FindPass("Meta")=8`.

Created `MetaPilot/A05_Grass_MetaPilot.mat` as a clone of existing prototype material `TFF_Grass_Patch_SpringTrial.mat`. It retained the exact atlas reference and tint properties, including `_Color1=(.405,.535,.335)`, `_Color2=(.160,.292,.162)`. Forced, same-camera 640×354 source/Meta/source-runtime test at two selected LOD0 patches produced **byte-identical PNGs**, SHA256 prefix `9F7BD313A1CA83B8`. Play-only material overrides were restored; saved source material SHA256 `9bac0344da0d4365...` remained unchanged.

## Isolated new bake and measured result

Created **new scene** `Assets/_Game/LightingExperiments/AuthoredCourse/APVTrial/A05_GreenGround_FreshBake.unity`, GUID `293bec912c13ade45ba85e8a4431f0ea`; independent `A05_GreenGround_BakingSet.asset`, GUID `9e13dc96fd24cb04ea68520816aa4aca`, and dedicated lighting settings. This is a copy of the accepted seven-contributor scene—not a modification of it. Applied ContributeGI + Meta material overrides to **two** LOD0 grass renderers only. Native preflight checked **9 total GI contributors / 2 trial grass / 0 Lotus or Water**, one APV volume, single scene GUID, no baked data, 2 m target spacing, original PC RP selected, no pending unloads and a pre-bake six-file SHA256 backup under `work/authored-course-phase8-20261113/A05_spring_pilot_bake/v13_grass_two_patch_before_bake/`.

Invoked `AdaptiveProbeVolumes.BakeAsync()` directly; Unity finished with **HasBeenBaked=true, eight cells, baked spacing=2 m**, production PC RP restored, no stale unloads, clean stage. Five new trial binary files total **10,146,976 bytes = 9.677 MiB** (only 3,648 bytes above prior seven-contributor test; *not a GPU/VRAM measurement*).

Re-ran the direct-irradiance spatial diagnostic at exactly matching world points in this new scene, using 8 warm-up renders per state and verified pixel-identical repeat captures:

| World sample | Seven-GI baseline RGB | Nine-GI with grass RGB | Change |
|---|---|---|---|
| First pad, (3.8,3,816) | (125,202,249) | (118,185,227) | (-7,-17,-22) |
| Left bank, (-24,6,817) | (112,196,244) | (13,40,58) | (-99,-156,-186) |
| Right bank, (22,6,826) | (121,201,249) | (3,19,38) | (-118,-182,-211) |
| Spring seam, (3.8,3,850) | (118,196,240) | (118,189,230) | (0,-7,-10) |

Evidence: `work/authored-course-phase8-20261113/A05_spring_pilot_bake/v14_green_ground_irradiance_map/spatial_irradiance.csv`, paired PNGs and `grass_vs_seven_contributor.csv`.

**Reject the two grass GI flags** for general use: the test primarily introduced dark obstruction of baked illumination at the bank sample positions, and did not shift the irradiance green. Shader vertex wind also makes it a weak choice for fixed baked geometry. These observations apply to the debug irradiance sphere positions and cannot substitute for a full moving-Frog visual QA.

## Preserved and next

The rejected nine-GI scene and Baking Set are retained *separately for evidence*. Unity was returned to clean Edit Mode with the **accepted seven-GI** `A05_GreenCanopy_FreshBake.unity` loaded. Original authored prototype SHA256 `69bfaa915c83e66b77a7...`, original full-size APV Baking Set `aea24b6d18efd171430462d0...`, accepted seven-GI scene `6f330a4277bbd249c8e0d680...`, accepted seven-GI Baking Set `5caea2a0d968a9fa90fbedfe...`, source grass material `9bac0344da0d4365...` and project QualitySettings `cd82d2830f2e39c73ebc0fb...` remained exactly unchanged. No build or commit.

**Next technical/art gate:** inspect *immobile solid green ground or other properly green diffuse surfaces* near player height, rather than static-marking wind-blown grass cards; if none physically exist, do not fabricate "green bounce" in the APV bake. Decide appropriate artistic fill or a local biome grading treatment independently, then complete A15 full-course cell coverage and a real Frog/rotating-pad comparison before promotion. Do **not** automatically scale this two-patch trial to the course.

## Final first-pad solid-surface inventory

Refiltered the complete saved renderer inventory for active/non-water/non-grass/non-Aspen solid MeshRenderers in authored segment 005, `X∈[-35,35]`, `Y∈[-10,20]`, `Z∈[795,855]`. **Exactly five entries**, all `TFF_Rock_Large`, were present: existing GI contributors at (16.998,0.570,815.282) and (-16.310,-0.820,816.720), plus not-yet-static rock meshes at (-0.750,-1.142,802.746), (17.720,-1.000,835.422), and (-16.670,-0.820,846.298). The isolated seven-contributor pilot already included the first two and the (17.720,-1.000,835.422) rock. The near-lane *solid* surfaces are ordinary warm/tan rocks, not green diffuse ground.

**Implication:** this physical scene does not presently offer a substantial stationary, green, near-lane surface that can be included in a physically faithful APV bake. Three green Aspen canopies are high above the player; wind-deformed grass cards are poor substitutes. Avoid increasing APV density just to force nonexistent green bounce. To obtain an actual green reflected-light source, first create a **visible** mossy bank/rock material or green ground art treatment (with matching Meta albedo) in a separate design experiment, then re-test; otherwise treat green tint as a deliberately artistic local-light/grade choice, not as baked GI. Do not silently recolor the user's currently approved warm rock banks.
