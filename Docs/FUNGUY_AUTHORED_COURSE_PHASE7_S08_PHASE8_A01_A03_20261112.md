# FunGuy — Phase 7 S08 diagnosis and Phase 8 A01–A03 isolated APV setup
**Date:** 2026-11-12 · **Branch:** `Test-Great-Look` · **Prototype:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`

**Result:** S08 remains **open** (no genuine automatic LOD handoff in the observed Spring camera corridor); A01 **complete**, A02 **partial**, A03 **complete**. Trial assets and one scene-local Lighting Settings reference were saved. No Windows build, GI bake, production quality change, editor restart, or commit.

## S08 — why no automatic foliage LOD transition was observed

A fresh physical first-pad Spring approach loaded the proper runtime environment, with unchanged user sun Euler `(77.647438,90,90)`. The existing seven-frame automatic-LOD moving-camera review already showed no visible rectangular light leak; earlier forced LOD0/LOD1 tests demonstrated *possible* visual differences, not an actual transition. This session audited the actual LODGroup sizes and Unity quality settings rather than forcing more visual variants.

- Active PC `QualitySettings.lodBias=2.5`; camera vertical FOV **70°** during this probe. The Spring trial shaft's camera-range parameter remains **60**.
- **23 active nearby LOD groups** intersect the Spring camera-route search bounds (world Z785–855, X −39–39); all had `LODGroup.fadeMode=CrossFade`.
- `LODGroup.size` is stored in **local space**, so the relevant approximate world-space size is local size multiplied by the largest absolute lossy-scale component. The inspected right Aspen `TFF_Aspen_Tree_03C (1)` has local LOD size **7.4** but approximate world size **100.51**, explaining why its LOD threshold is not reached near the camera.
- Projected relative size was estimated using the world size, camera-to-reference-point distance, 70° FOV and quality LOD bias; at **X4.311, Y5.844, Z780/795/810/825** every inspected group stayed **above** its first transition threshold. The smallest projected-size/LOD0-threshold ratio among those samples was **2.89×**.
- For scale, estimated first LOD0→LOD1 distance at this quality level is **~132.9 m** for one small Plant, **~227.6 m** for a Grass patch, and often over **300 m** for Aspen trees. These are approximate idealized distance estimates; real Unity crossfade/hysteresis and visibility may differ. In particular, Spring shaft-local cameras do not approach these threshold distances while still evaluating the 60 m shaft.
- Therefore, **do not claim to have tested a natural LOD handoff**. No such handoff was shown in the current Spring corridor. The forced-LOD1 screenshot differences are an artificial stress case, not evidence of popping during normal player movement. A potential *performance* concern is that close and mid-range foliage remains in highest detail, but no cost was measured and no prefab/LOD thresholds were altered. Flag for Phase 9 G03 alongside GPU profiling.

**Decision:** Leave S08 unchecked under its literal acceptance condition (must observe a transition without shimmer/leak); treat this as a documented **not-exercised-in-current-Spring-camera-range** limitation, not a graphical failure. Avoid inventing an LOD transition through forced quality changes.

**Evidence:** `work/authored-course-phase7-20261112/S08_natural_lod_20261112/` — `LOD_transition_candidates.csv`, `S08_Lod_worldscale_findings.json`, `asset_baselines.json`, `approach_status.txt`. Existing S08 moving/forced screenshot evidence resides in `work/authored-course-phase7-20261112/S08_lod_bloom/`.

## Phase 8 A01 — independent PC URP and renderer assets

Created **prototype-owned** copies with Unity `AssetDatabase.CopyAsset`, in:
- `Assets/_Game/LightingExperiments/AuthoredCourse/APVTrial/APVTrial_PC_RPAsset.asset`
- `Assets/_Game/LightingExperiments/AuthoredCourse/APVTrial/APVTrial_PC_Renderer.asset`

The copied pipeline's `m_RendererDataList[0]` explicitly references the cloned renderer (new renderer GUID `351dcb1caee4d914cbf068e5b5a3c44a`); the cloned pipeline has GUID `795ce4c40d532fa4db42f372471b8ee0`. The renderer copy retains the same number of `AssetDatabase.LoadAllAssetsAtPath` subassets as the source (**2** including embedded renderer feature). The active Editor RP and current Quality RP both remain `Assets/Settings/PC_RPAsset.asset`; the production source still points to `PC_Renderer.asset`.

SHA256 comparison verified **no change** to the original PC RP asset, its .meta, PC renderer asset and its .meta, or original prototype scene during A01. No production renderer features or quality settings were edited. **A01 pass.**

## Phase 8 A02 — configured isolated APV, live assignment pending

The cloned pipeline alone now has `m_LightProbeSystem=1` (**Adaptive Probe Volumes**). The original source RP remains `m_LightProbeSystem=0` (**Light Probe Groups**). The active and quality-selected render pipeline **still uses the original source RP**. This protects other scenes.

Because URP render pipeline selection is normally quality/global rather than a serialized per-camera or per-scene reference, simply storing an APV-enabled RP clone does **not** mean the Game camera actually renders under APV. No global RP switch was attempted and no scene bootstrap or extra runtime toggle was added. **A02 remains unchecked** until the isolated trial is deliberately activated, verified against the real Game camera and restored without altering production defaults. Avoid false claims that APV is running or baked.

## Phase 8 A03 — dedicated baked-GI Lighting Settings, scene-local reference

Created `Assets/_Game/LightingExperiments/AuthoredCourse/APVTrial/APVTrial_LightingSettings.lighting` as a distinct `UnityEngine.LightingSettings` asset, with **bakedGI=true** and **realtimeGI=false**. Only `MushroomRunnerAuthoredCoursePrototype.unity` was linked to it, using scene `m_LightingSettings` asset GUID `86adfce894ce0ed47afa061f3a39e98e`; the original `MushroomRunnerGameplay.unity` was unmodified. This is a configuration-only step; **no lightmaps, probes or baked bounce have been generated**, and the sun remains realtime in the active production RP.

Unity's automatic scene save originally normalized **two unrelated UI prefab font-size overrides**. Those alterations were **rejected**: the pre-A03 scene was restored byte-for-byte except for the *single intentional* `m_LightingSettings` reference substitution, then the test scene was reloaded cleanly through EditorSceneManager. Unified diff against the before-A03 scene confirms **exactly one changed serialized field**. The scene references the new settings after reload, reports `isDirty=false`, preserves the sun Euler `(77.6474,90,90)` and keeps active PC RP on its source. **A03 pass.**

**Evidence:** `work/authored-course-phase8-20261112/A01_isolated_urp/` (original source hashes, inspection and asset cloning) and `work/authored-course-phase8-20261112/A03_lighting_settings/` (scene baseline, hashes, unwanted-save backup, one-field diff and reloaded-scene verification).

## Next actions and blocked gates

1. **A02**: plan a fully reversible, Editor-only method to activate the APV pipeline for the isolated prototype *without persisting a project-wide quality change or adding runtime override tools*. Verify the actual Game camera uses it; keep A02 open until observed.
2. **A04–A09**: only after APV trial activation, proceed with Mixed Baked Indirect, selective static GI, actual probe coverage and a verified bake. D09 baked green bounce remains unverified.
3. **Phase 7 S07/S10/S11/S12**: still require trustworthy paired Windows-player GPU timings and user approval before any build. **S08** should not be retested pointlessly in the same fixed Spring route; investigate actual LOD transition/optimization in G03 or a camera path where a natural handoff happens.

No player build, editor restart, production scene material modification, shader edit or Git commit was performed.