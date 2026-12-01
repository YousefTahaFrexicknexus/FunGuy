# 03 — Lighting, static GI and Adaptive Probe Volumes
[Back to handbook](README.md)

## Goal: build atmosphere from light, not from expensive clutter
The selected look uses one warm side-lit sun, authored material hues, baked indirect light for stable receivers, a carefully placed ray-marched shaft and local grading. We did not simply turn everything static or add more realtime lights. APV is a lighting-quality system with memory and runtime sampling cost, not an automatic FPS optimization.

![Final Spring player capture](Images/01_Final_Spring.jpg)

## Step 1 — Establish a reliable directional light
Main WIP scenes serialize an unshadowed realtime Directional Light (intensity1.3) and the Other prefab's mixed directional (intensity2, warm RGB1/.799/.429, shadow strength.35, original rotation90/0/0). Check actual active lights in Play, not simply serialized records.

1. Open your new level; establish one main sun. Assign it as Sun Source in Window > Rendering > Lighting > Environment if appropriate for the sky setup. Avoid redundant directionals. In the prototype, the original secondary sun was inactive; the retained mixed sun has Euler approximately (77.65,90,90), intensity2, color(1,.7986,.4292), soft shadows, strength.35, bounce1. These are the selected art values, not universal constants.
2. Start with the sun angle. View an actual jump, launch and landing camera. Change direction to make trunks/canopies cast readable cross-route shadows while keeping the next platform visible.
3. Verify neutral rocks, frog, mushroom caps, ground and water are still readable. Keep baked and direct light direction consistent; changing direction after bake does not update stored indirect lighting.
4. Avoid filling every dark region with realtime point lights. If a local accent light is necessary, start shadowless and bounded. In our tests a cool fill changed <0.3% of pixels, and the later green fill only .0103%; neither justified a new light. No added green realtime fill or flat green ambient was retained.
5. Retain valuable trunk/canopy shadows. Main sun OFF historical player saved4.18ms but destroyed the desired depth. Selective small caster reductions are in chapter05.

The same frozen final Spring view with vertical vs selected side sun changed61.20% significant pixels; we retained the selected side direction. It is not a GPU savings result. Separate current APV-off comparison changed .1308% of significant pixels at one view, not a proof APV has no value.

## Step 2 — Prepare your geometry before the bake
Use a finite hand-authored level with known geometry, not a moving/instantiated static scenery source. In Hierarchy inspect MeshRenderer and Static dropdown. Enable **Contribute Global Illumination** only for selected truly static bake contributors. Keep static flags separate from batching, occlusion, navigation and shadows; do not select Everything indiscriminately. Set visible receivers to the appropriate Light Probes / receive GI mode. Avoid marking animated shaders/foliage as bake occluders just because the parent transform doesn't move.

| Object | Contribute GI? | Realtime shadow? | Why |
|---|---|---|---|
| Large fixed rocks / ground / logs | Selected representative meshes | Keep where grounded | Stable geometry occludes and bounces light |
| Tree trunks | Bark-only bake proxy if combined mesh | Visible source trunk/canopy retained | Wind-animated leaves should not become permanent baked shadows |
| Grass, flowers, vines, leaves | No by default | Small grass/flower off; valuable canopy on | Animated cutouts / thin surfaces / high bake cost |
| Water, lily/lotus, moving mushrooms, coin, player | No | Selective; preserve leaf/cap shadows | Interactive or animated; sample APV where shader compatible |
| Background decoration | Decide by visible contribution | Usually no small-detail cast | Avoid unneeded bake geometry |

Our actual audit found 269 rock/stone, 36 fallen wood, 912 tree LOD renderers and 1,144 grass/flower/etc. The old 31 GI contributors left gaps. Broad bake of 315 contributors (66 bark proxies) took277.5s and 233.392MiB disk; rejected. Accepted 111 total scene contributors (110 under AuthoredEnvironment), including 60 large rocks/logs (four per 15 sections), 23 bark-only proxies and previously valid contributors. This is not a mandate to copy a fixed number for every new level.

## Step 3 — Bark-only GI proxies (combined wood/leaf mesh)
Source Aspen/Birch LOD0 often has two submeshes: bark slot0, leaves slot1. Marking whole renderer GI bakes leaf motion as stationary shadows. Build a new scene-owned mesh from bark triangles only, preserving geometry/transforms/normals/UVs and correct material. Place aligned proxy under the original tree. Mark it ContributeGI; ensure it contributes during bake; do not use it as another visible runtime object. Assign EditorOnly and an Editor Play guard, or other verified bake-only exclusion. Keep visible source tree and LODGroup unchanged; make sure bake geometry and normal scene renderer are not both contributing combined foliage.
Prototype paths:
- Assets/_Game/LightingExperiments/AuthoredCourse/APVTrial/GITrunkMeshes/
- __APV_BarkOnly_StaticGI child objects, 23 selected.
- Assets/Editor/FunGuyAuthoredCourse/FunGuyAPVTrunkProxyPlayGuard.cs.
Native check: all23 proxy MeshRenderers disabled in Editor Play; player strips EditorOnly. Test that proxies really contribute in bake and aren't accidentally visible in runtime.

## Step 4 — Set up APV on a separate PC quality preset
1. Select your URP asset > Lighting > Light Probe System > Adaptive Probe Volumes (not Legacy). Select a compatible renderer and shaders. Main PC and Mobile currently legacy. Enable only on a tested device tier; main mobile may not have memory/bandwidth for this.
2. Window > Rendering > Lighting > Adaptive Probe Volumes. Create/select a Baking Set for the exact scene(s) you intend to bake. Keep scenario Default, no scenario blending unless actual day/night states need it. Set min probe spacing2m as starting recipe (not 2m uniform everywhere), simplification levels3; tune to geometry/cell budget. For longer routes tailor bounds. Final prototype uses APVTrial_SpringSingleScene_BakingSet.asset (name historical, covers full route).
3. Add a Probe Volume. Use scene bounds/size to cover traversable paths and camera/player high jumps, not the entire infinite sky. Our volume center (5.01,62.46,1221.02), size (98.22,283.93,2606.82), covers 0–2400m route. Cell side162m; size is not intended for all other level layouts.
4. Back up current scene, baking set, data binaries and metadata. Confirm correct scene, baking set, sunlight, static flags, shader Meta compatibility. Generate lighting/bake probe data. Do not delete or overwrite a valid existing bake until replacement passes validation.
5. Use Lighting/Rendering Debugger APV probe/cell views. Probe visualization may need to be explicitly enabled; absence of visible debug spheres does not by itself prove no bake. Inspect bake status, active baking set, scene references and runtime loaded data. Validate neutral Lit sphere plus actual frog/ground/rock receiver. Check seams, jump apex, edges and under trunks. If leak seen, use localized adjustment volumes / geometry and re-bake only after reproducing issue; do not blindly add global fill.
6. Check actual memory and startup in a player build. Full bake covers sample positions, not necessarily perfectly interpolated lighting. If mobile budget is too high, reduce contributor footprint/volume complexity or use different lighting strategy, not merely copy PC bake.

| Bake version | Contributors | Cells | Duration | Disk |
|---|---:|---:|---:|---:|
| Earlier APV trial |31|58|47.63s|60.596MiB|
| Broad trial, rejected |315|79|277.5s|233.392MiB|
| Accepted |111|72|65.3s|109.014MiB|

Accepted: 22,436 bricks; 1,435,904 declared probe slots; 5 data binaries114,309,696 bytes. Unity estimate video resource cost98.65MiB, **not** actual isolated VRAM usage. Against broad trial, bake took ~212s less, disk ~124MiB less. More data than old trial (+48.4MiB disk); quality/coverage improved, not free. APV loaded72/72. 405 diagnostic points across15 sections inside volume and baked cells, 404 within8m low-invalidity candidate, all within16m, max8.66m. This establishes sampled coverage, not irradiance perfection. No scenarios or streaming change needed for this PC keep-loaded route.

## Step 5 — Toon shader compatibility (essential)
A source custom Toon shader can render fine yet lack a usable Meta pass for baking or a compatible forward receiver path. Test original shader in Editor and actual player, not just check a static box. We created prototype-owned wrappers using custom bake Meta passes and original Toon rendering passes; initially UsePass wrappers looked normal in Editor but two shaders unsupported in IL2CPP player. Repair directly embedded the original vendor runtime passes while preserving the existing custom Meta pass and same shader names/GUIDs. Original vendor shaders unchanged. Native repaired shader pass counts10 (Outline),9 (Vegetation), no errors; standalone 30 unique active materials,93 wrapper slots, zero unsupported. Don't copy source wholesale without checking your current shader versions; use a separate material/shader for your new level, preserve alpha cutouts, URP depth normals, shadow caster, wind and batching compatibility.

Exact paths under APVTrial/MetaPilot:
- TFF_ToonOutline_MetaUsePass.shader
- TFF_ToonVegetation_MetaUsePass.shader
- TFF_Atlas_1A_D_MetaUsePass.mat / A15_GroundAtlas1_MetaUsePass.mat / A05_SpringVegetation_MetaPilot.mat.
Dynamic frog/lotus APV receiver experiments verified actual response with neutral sphere and moving samples; choose a compatible shader variant for moving characters, not mark them ContributeGI. APV cannot bake moving foliage accurately. After modifying any source shader, use shader support check and screenshots from a new actual player build; no unsupported/magenta material allowed.

Sources: FUNGUY_AUTHORED_COURSE_STATIC_GI_APV_REBAKE_AND_G01_BASELINE_20261113.md; PHASE8 A05/A11/A12 reports; SHAFT_APV_BATCH_20261129; PHASE13_SHADER_REPAIR_20261130; FINAL_STRESS_AND_CLOSEOUT_20261201. 
