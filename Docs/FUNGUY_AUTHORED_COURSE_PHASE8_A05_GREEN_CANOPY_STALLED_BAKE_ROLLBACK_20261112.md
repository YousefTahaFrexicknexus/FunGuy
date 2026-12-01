# FunGuy — Phase 8 A05 green-canopy GI trial and safe rollback (2026-11-12)

**Project:** `D:/Work/FunGuy`  
**Branch:** `Test-Great-Look`  
**Isolated scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`  
**Final state:** **A05 remains OPEN.** The three-tree green-canopy GI trial was configured and its realtime shader appearance passed, but the subsequent APV rebake **did not confirm completion and the Unity Editor became unresponsive to code commands**. The previous successful **two-rock** bake, prototype scene and project Quality Settings were restored **on disk** from verified backups. The **live Unity Editor session is not verified restored**. No Windows build, editor restart/kill, or Git commit.

## What worked: isolated foliage Meta shader and real Game-view comparison

The green Aspen meshes each use **two material slots**: bark `Toon/TFF_CustomToonOutline` and leaves `Toon/TFF_CustomToonVegetation`. Only making the bark Meta-capable would not bake the green leaves. The shared vegetation material uses alpha-clipped wind-deformed foliage; its original source shader has eight rendering passes and no Meta pass.

Created two **new prototype-owned** assets, leaving the original vegetation shader and material unchanged:

- `Assets/_Game/LightingExperiments/AuthoredCourse/APVTrial/MetaPilot/TFF_ToonVegetation_MetaUsePass.shader`
- `Assets/_Game/LightingExperiments/AuthoredCourse/APVTrial/MetaPilot/TFF_Atlas_Vegetation_MetaUsePass.mat`

The variant uses `UsePass` for all eight original vegetation passes (Forward, ShadowCaster, DepthOnly, SceneSelectionPass, ScenePickingPass, DepthNormals, MotionVectors, GBuffer) and adds one `LightMode=Meta` pass. It samples the original `_TextureSample` atlas from mesh UV0, clips alpha at the source's threshold **0.5**, and writes texture RGB to `MetaInput.Albedo`. The Meta pass matches the source `UnityPerMaterial` constant-buffer layout (`_TextureSample_ST`, `_WindJitter`, `_WindScroll`). Unity reported **nine passes total, Meta index 8, no shader compile errors or warnings**. The cloned material retains the original vegetation atlas, ramp, wind noise texture, alpha cutoff and other material parameters.

An actual GPU draw of its Meta pass on a temporary UV0 quad yielded **22,067/65,536 nonblack atlas pixels**; the alpha-cutout areas did not all become solid baking surfaces. This confirms nonblack foliage albedo output, not a completed indirect-light bake.

## Three selected fixed-position Aspen LOD0 meshes

The read-only UV0 atlas sampling excluded multiple red/blue-tinted Aspen variants and selected:

| Instance mesh | World-space renderer center | Leaf/bark material |
|---|---|---|
| `TFF_Aspen_Tree_01B_LOD0` | `(-23.987,49.256,802.603)` | source vegetative atlas / bark |
| `TFF_Aspen_Tree_01A_LOD0` | `(-29.977,56.943,829.903)` | source vegetative atlas / bark |
| `TFF_Aspen_Tree_01A_LOD0` | `(16.522,58.468,839.642)` | source vegetative atlas / bark |

Each was active, source-prefab-backed, a true LOD0 renderer, had valid UV2, had no Rigidbody/Animator/Animation in its hierarchy, and originally had only source material references. Trees do have material-driven wind deformation, which remains a risk for static-GI accuracy; the *world position* of the trees is stationary. No LOD1/LOD2 renderer, lily pad, water mesh, runner, source prefab or source material was edited.

In paused real Spring physical approach, temporarily swapping only those three trees' bark and leaf slots to prototype Meta materials changed **0.1225%** of 913×499 Game-view pixels by ≥12 RGB, versus **0.1719%** original-to-original-restored variance. No shader console errors. Then saved only those three LOD0 instances as ContributeGI / Receive GI = LightProbes, with both prototype-only material slots. The scene diff verified precisely **three static GI flags, three probe-receive overrides and six material-slot overrides**, with Unity's unrelated font-size serialization rounding corrected back to its original values. Reopened scene and verified 3/3 selected, total GI contributors **6**, no Lotus or Water renderers marked static, unchanged sun Euler `(77.6474,90,90)`, source RP active, and 16-sample volumetric shaft.

**Important:** These experimental scene overrides were **later rolled back on disk** because the rebake stalled. They remain preserved in the evidence snapshot, **not** in the recovered prototype scene.

## APV rebake stalled — do not infer success

Before rebaking, backed up all **14 existing Baking Set, cell and LightingData files**, the exact previously verified prototype scene and `ProjectSettings/QualitySettings.asset`. All backup SHA256 checks passed.

The Editor trial-pipeline change and `AdaptiveProbeVolumes.BakeAsync()` successfully began, and wrote `BAKING STARTED` to the status file, but did **not** write a `FINISHED` result. The previous two-rock bake had completed in roughly 42 seconds; this expanded canopy trial remained in progress for more than **7 minutes**, with very little additional Editor CPU activity. The Editor window reported Responding in Windows, but Unity code commands stopped returning usable results. The C# safety timeout was registered through `EditorApplication.update`, but could not execute while the blocking bake occupied the Editor. A separate direct call to `AdaptiveProbeVolumes.Cancel()` through the Unity connector also failed to execute. This is a **live Editor blocker**; it is **not** a successful new bake, and its root cause has not been established.

The attempted rebake changed **six APV files** on disk (the Baking Set and five cell-data files) despite no completion signal. Therefore, the file state had to be treated as potentially incomplete, not as newly verified lighting.

**Status file:** `work/authored-course-phase8-20261112/A05_green_contributors_20261112/green_tree_rebake_status.txt` still reads `BAKING STARTED` at last check. No successful APV data-loading or green-bounce Game-camera comparison was possible for the new foliage trial. No new scene/probe visual acceptance occurred.

## Safety recovery: exact previous bake restored **on disk**

After the native Editor cancellation route failed, first restored the original `ProjectSettings/QualitySettings.asset` from the exact pre-bake copy. The restored hash was `CD82D2830F2E39C73EBC0FBF50386EEFF04FDB6BA330150AE2FA43F985AD5443`, matching the original PC pipeline project configuration.

Created `stalled_bake_capture/` containing the three-tree scene and incomplete APV files for later diagnosis. Then restored the previously verified two-rock prototype scene and all 14 previous APV Baking Set/cell/LightingData files from:

`work/authored-course-phase8-20261112/A05_green_contributors_20261112/previous_baked_APV_backup/`

Checks after copy returned:

- **Previous prototype scene SHA256 matches its pre-green-pilot baseline exactly.**
- **All 14 previous APV files SHA256 match their backups exactly.**
- **`QualitySettings.asset` SHA256 matches its original PC source baseline exactly.**
- Source PC RP, renderer, Graphics Settings, Lighting Settings and shared art assets were not modified.
- Only the two new, prototype-local, **currently unused** vegetation Meta shader/material assets remain from the experiment, along with evidence outside Assets.

**This confirms the restored on-disk project data only.** The Unity Editor still held an active/stalled bake when last queried. Its *in-memory* scene, render pipeline and runtime bake state cannot be certified until the Editor accepts cancellation and reloads the saved scene. **Do not save the stale in-memory prototype scene/project from the stuck Editor** before canceling and reloading; that could overwrite the restored files. We did not restart, terminate or otherwise force-close Unity.

## Updated next step

1. Recover responsiveness by canceling the APV bake from the Unity Lighting window if possible, without saving the stale in-memory state. If the Editor cannot cancel, the user must decide whether to restart; this task did not restart it.
2. Once the Editor is responsive, reopen the restored authored prototype from disk; verify the two-rock Baking Set still `HasBeenBaked`, one `ProbeVolumePerSceneData` exists, source PC RP/quality is active, sun is `(77.6474,90,90)`, and the shaft still uses 16 steps. Check that current disk hashes have not been overwritten by the previously busy Editor.
3. Do not repeat the same three-tree rebake unchanged. Investigate whether the large LOD0 tree bounds, multiple vegetation submeshes, alpha cutout, wind or GPU lightmapper setup caused the stall. Trial a much smaller genuinely fixed, green surface or a reduced isolated APV test before expanding.
4. Leave **A05, A07 and D09 OPEN**, and do not mark new GI coverage/bounce complete without successful completed bake, valid runtime-loaded probe cells and true Game-camera A/B.

**Evidence:** `work/authored-course-phase8-20261112/A05_green_contributors_20261112/` includes `inventory.tsv`, `Aspen_vertex_uv_atlas_green_ratio.tsv`, shader/material scripts, `A05_Vegetation_Meta_Albedo_preview.png`, `tree_shader_AB_metrics.json`, gameplay screenshots, `intended_scene_GI_diff.txt`, exact baselines, `previous_baked_APV_backup/`, `stalled_bake_capture/`, and bake/cancel status traces.