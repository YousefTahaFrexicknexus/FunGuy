# FunGuy — A05 Spring green-canopy APV isolated pilot: successful fresh bake

**Date:** 2026-11-13  
**Workspace:** `D:/Work/FunGuy`, branch `Test-Great-Look`  
**Status:** **TECHNICAL PILOT BAKE PASS / A05 VISUAL ACCEPTANCE OPEN.** Full-course APV coverage (A15) remains open.

## Scope and safeguard

Tested only isolated assets under `Assets/_Game/LightingExperiments/AuthoredCourse/APVTrial/`. Original `MushroomRunnerAuthoredCoursePrototype.unity`, original Spring APV Baking Set, production gameplay scene, source materials/shaders/prefabs and user's full-size probe volume were not edited. Original authored prototype scene SHA256 still starts `69bfaa915c83e66b77a7`; original prototype APV Baking Set still starts `aea24b6d18efd171430462d0`; `ProjectSettings/QualitySettings.asset` is Git-clean and SHA256 starts `cd82d2830f2e39c73ebc0`. No build, Editor restart or commit.

## Source of the repeated failed rebakes

Earlier isolated Spring pilot at `A05_GI_STAGING_NOT_FOR_BAKE.unity` produced **8 baked cells at 1 m spacing**, approx **11.2 MiB** across five APV binary files. Its native probe ON/OFF fixed-camera comparison changed only **0.14249% of 922 x 510 pixels by >=12 RGB**; restored ON screenshot repeated exactly, so this was a technically visible but artistically weak contribution.

Two subsequent rebake callbacks reported `HasBeenBaked=true` but **did not regenerate any five binary files**: timestamps and hashes stayed identical and `bakedMinDistanceBetweenProbes` remained 1 while configured spacing had become 2. A duplicate empty Baking Set registered to the same staging-scene GUID; removed only its stale scene association, and repaired Unity's scene-to-set cache. That alone did not eliminate the stale APV runtime state.

Created **a distinct fresh scene GUID** `74f5197ba5bfb544788bdb7f458256b0` and its own `A05_GreenCanopy_FreshBakeSet.asset` (GUID `71b1a892f77254448941faafe47ee77f`) and separate Lighting Settings. New scene initially contained no baked data, used only the Spring 98.22 x 200 x 200 m local probe volume, **2 m configured spacing**, and **7 static GI-contributing MeshRenderers**. All 7 had Meta passes. The extra contributors are **3 Aspen LOD0 and 3 nearby rocks**, plus **1 far existing Composition_92_LOD0** outside the Spring volume; Unity reported the latter had invalid UV bounds and excluded it from baking input. **No Lotus or Water object was static.** No duplicate static meshes were made.

Fresh-scene bake attempts still failed finalization in the current Editor session. Inspected `ProbeReferenceVolume.instance` fields and found a **single invalid deferred unload request**: `m_PendingScenesToBeUnloaded[27c0048f603652e4dad0673b39278a60] == null` while no scenes were active. In Unity's `ProbeReferenceVolume.RemovePendingScene` source, a `foreach` over that null cell list throws `NullReferenceException`. Removed **only that entry** from the in-memory queue under strict single-fresh-scene / no-bake / production-RP / no-active-old-scene guards. Did not delete a scene, bake asset, cached blob or saved lighting record.

## Successful direct bake, after repairing in-memory state

Launched `AdaptiveProbeVolumes.BakeAsync()` directly using the already-APV-enabled `Assets/Settings/PC_RPAsset.asset` in memory—**no render-pipeline swap**. Unity reported `DIRECT_APV_BAKE_LAUNCHED=True`. Final native checks:

- `AdaptiveProbeVolumes.isRunning=false`, `HasBeenBaked=true`
- **8 new cell descriptions**, `bakedMinDistanceBetweenProbes=2` (matching configured 2)
- New **five APV binary assets**, timestamps and hashes distinct from first pilot, total **10,143,328 bytes = 9.673 MiB on disk**, ~13.7% smaller than the former five binaries; **not a measured GPU/VRAM saving**
- `ProbeReferenceVolume.DataHasBeenLoaded()=true` during fresh-scene Play Mode
- Returned to clean Edit Mode, `Time.timeScale=1`, no bake running, original PC render pipeline selected, **0 invalid unload requests**, no test sphere left in scene

Generated:
- `Assets/_Game/LightingExperiments/AuthoredCourse/APVTrial/A05_GreenCanopy_FreshBake.unity`
- `Assets/_Game/LightingExperiments/AuthoredCourse/APVTrial/A05_GreenCanopy_FreshBakeSet.asset` plus its five `.bytes`
- `Assets/_Game/LightingExperiments/AuthoredCourse/APVTrial/A05_GreenCanopy_FreshBake_LightingSettings.lighting`

Previous successful pilot and intermediate failing states are backed up under `work/authored-course-phase8-20261113/A05_spring_pilot_bake/` (`v1_backed_up_before_more_trees`, `v2_before_APV_clear` etc.).

## Visual check and limits

Captured a static Spring Game-camera view from `(4.3,9.07,804.46)` looking at `(3.8,2,823)`: `work/authored-course-phase8-20261113/A05_spring_pilot_bake/v6_successful_fresh_bake/A05_fresh7GI_APV_ON_static_spring.png`. The river, pads, trees and shaft render normally and native APV reports loaded.

Added a **play-only, collider-disabled neutral URP Lit sphere** at `(3.8,3,816)` using `BlendProbes`, compared its `LightProbeUsage.Off` state, and restored `BlendProbes`. **This receiver A/B is NOT ACCEPTED as evidence of visible green bounce**: running screenshots were confounded by background animation (restored-ON differed at least as much as ON/OFF), while Editor-paused and `Time.timeScale=0` positioned screenshot calls reused identical imagery even when renderer probe usage changed. Screenshots exist for diagnosis but are not quantitative lighting proof. The temporary sphere and material were removed on exit.

Fresh experiment scene path does not satisfy the existing `AuthoredCourseDevStarts` strict prototype-path guard; its normal flow was not startup-ready. Therefore **no real Spring first-pad movement/bounce was proven in this fresh scene**, and no continuous full-course gameplay or Android/Windows GPU cost test was done.

## Remaining gates / resume

**Keep A05 and D09 OPEN** until a controlled, freshly rendered probe ON/OFF and older-bake/new-bake comparison shows meaningful green indirect bounce on the physical Frog or neutral URP Lit receiver from the actual Spring gameplay camera. Preserve moving Lotus/Water as nonstatic and avoid committing arbitrary canopy flags to the original authored scene. Verify static Aspen foliage Meta albedo/light transport before extending changes. **Keep A15 OPEN**: original 26-cell expanded baking set still has major unbaked Z coverage. Final biome grading approval should follow resolved APV lighting.

**Safe next action:** run a real-camera controlled A/B using a render path that forces a fresh frame per material/probe toggle, then either accept the green bounce or tune only the isolated canopy input and rebake using the direct no-pipeline-switch method. Do not mark A05 complete based on a successful bake alone.

## Continued A05 QA — 2026-11-13, direct irradiance shader control

**Repeatable native APV irradiance diagnostic PASSED; green reflected-light appearance STILL NOT APPROVED.** Source URP Lit sphere's BlendProbes/Off toggle produced byte-identical images despite a verified fresh SubmitRenderRequest path, while red/blue material positive control yielded different files; that toggle is not an APV-off control here.

Added isolated debug shader `MetaPilot/A05_ProbeIrradianceDebug.shader` and guarded Play-only menu `Tools/FunGuy/Authored Course/APV/A05 Capture Irradiance QA (Play Mode)`. This samples actual `EvaluateAdaptiveProbeVolume` versus `EvaluateAmbientProbe` on the same colliderless, shadowless sphere under the same camera/pipeline. An initial capture was rejected due APV warm-up; the v10 run with eight forced render warm-ups per state passed:

- Four APV images pixel-identical; two ambient SH images identical; restored APV identical; gain 2x positive control visibly changed.
- At sphere center near Spring pad `(3.8,3,816)`, PNG sRGB **APV=(125,199,245)**, ambient SH **(12,7,1)**. Actual indirect irradiance is blue/cyan, not the intended green bounce; SH-only is an isolated shader diagnostic, not the whole game's APV-disabled counterpart.
- Evidence and hashes: `work/authored-course-phase8-20261113/A05_spring_pilot_bake/v10_stabilized_irradiance_QA/capture_status.txt`, alongside paired PNGs.

**Potential next green GI inputs:** four active, fixed-transform Spring grass-patch LOD0 renderers around the first pad centered at (-24.681,8.980,808.966), (-26.541,8.980,828.006), (22.841,8.980,827.272), (26.811,7.572,806.062). All currently ContributeGI=false and belong to LODGroups; they have no Animator/Rigidbody ancestor. They share prototype-only `TFF_Grass_Patch_SpringTrial.mat` with shader `Toon/TFF_CustomGrass`, **Meta pass missing**. The atlas is tinted by `_Color1/_Color2` and animated with shader wind. **Do not mark static or bake them** before a correctly color/alpha-matched Meta pass and LOD/wind-motion policy are validated. Original source prefabs/materials/shaders unchanged.

An optional six-position Play-only spatial irradiance mapping menu was also added to the Editor QA script. It requires independent compilation and execution before any numeric spatial results can be asserted.

