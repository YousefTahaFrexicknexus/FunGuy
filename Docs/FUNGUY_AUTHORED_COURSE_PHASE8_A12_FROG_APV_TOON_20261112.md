# FunGuy — Phase 8 A12: real Frog Toon vs URP Lit APV acceptance, prototype-only shader fix

**Date:** 2026-11-12  
**Workspace:** `D:/Work/FunGuy`, branch `Test-Great-Look`  
**Scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`  
**Result:** **A12 PASS** for repeated real movement and same-camera APV on/off tests, plus a conservative prototype-only Frog shader fix. **A07 PARTIAL / OPEN** (reactive mesh and shade–sun transition verification outstanding). **A05/D09 OPEN** (green environmental bounce still artistically insufficient).

No Windows player build, no GI rebake, no Editor restart or Git commit. The original Toon shader/material, original game prefab, user directional sun and production PC renderer settings are unchanged by A12.

## Important pre-existing state change discovered before A12 testing

At the start of this turn, Unity was initially dirty and briefly reported an active APV bake. It then returned to a clean scene without intervention. Inspecting the saved files showed that the prototype's local `ProbeVolume` had already been expanded to position approximately `(5.0069,62.4630,1221.0176)`, size `(98.2192,283.9262,2606.8218)`, the Spring Baking Set had expanded beyond the previous 8 cells, and `Assets/Settings/PC_RPAsset.asset` now has `m_LightProbeSystem=1` (APV enabled). These changes were **present before A12 character-material edits** and were **not reverted or authored by this task**. Final Unity verification reports **26 cell descriptors** and an active baked set. The earlier A11 eight-cell Spring debug report is therefore historical evidence for the earlier local set, **not proof of complete coverage for this expanded 26-cell asset**.

To perform APV-OFF comparisons without changing production RP files, the test instantiated a temporary in-memory clone of the *current* PC pipeline, modified only its `m_LightProbeSystem=0`, and selected it in Play Mode. After every A/B test, restored the user's current PC pipeline (`m_LightProbeSystem=1`). That temporary RP clone was never an AssetDatabase asset and was destroyed after restoration. The last saved `QualitySettings.asset` and original PC RP were reverified unchanged from their **current pre-character-edit** SHA256 values.

## A12 control: actual Frog vs URP Lit, same physical player

A real `MushroomRunnerPlayer` is physically staged to the first Spring pad using its movement motor and actual scene-linked pad, then allowed one genuine `MushroomRunnerEvents.PlayerBounced` event before freezing at the real post-bounce apex. Tests recorded **one bounce / zero RunFailed**. The Frog's visible `Cube` and `Plane` skinned meshes use `Toon/TFF_CustomToonOutline`, each with `LightProbeUsage.BlendProbes` and no static GI flag. The disabled placeholder `Visual` uses URP Lit but is **not** the visible runner.

Created a **temporary play-only** neutral-gray URP Lit sphere, attached as a non-colliding child of the runner, with `BlendProbes`, no static flags and shadows off. It moved with the physically controlled player. Recorded the same fixed camera, full PC postprocessing and source sun at two positions.

At APV-enabled first-pad approach and real bounce apex, the native `ProbeReferenceVolume.DataHasBeenLoaded()` check was **true**. Switching to the temporary APV-OFF pipeline made `enabledBySRP=false`, `DataHasBeenLoaded=false`. When restored to the source PC pipeline, the screenshot returned to its earlier appearance exactly in the lit-control and isolated Frog ROIs.

| Image ROI (913 × 499 screenshots) | APV ON vs OFF, pixels changing ≥12 RGB: approach | Same at actual apex |
|---|---:|---:|
| Neutral URP Lit control | **49.561%** | **48.256%** |
| Original Frog Toon isolated from sphere overlap | **0.000%** | **0.013%** |

**Caution:** An initial apex ROI mistakenly included a sliver of the Lit sphere and showed 2.1% changed pixels. Corrected `A12_frog_isolated_from_Lit_control.json` excludes the sphere; the Frog-only APV response was almost invisible. All percentages are percentages of screenshot **pixels exceeding a 12/255 RGB-channel threshold**, not percentage luminance changes.

Evidence: `A12_approach_APV_onoff_metrics.json`, `A12_apex_APV_onoff_metrics.json`, `A12_frog_isolated_from_Lit_control.json`, `A12_approach_on_off_restored.jpg`, `A12_apex_on_off_restored.jpg`.

## Proven cause: missing runtime APV shader variants in original Toon Forward pass

The source `Assets/Toon Fantasy Nature/Shaders/TFF_CustomToonOutline.shader` contains the conditional `SampleProbeVolumePixel(...)` branch inside `ASEIndirectDiffuse`, but the Forward pass **does not declare** a `#pragma multi_compile _ PROBE_VOLUMES_L1 PROBE_VOLUMES_L2` variant set. Unity's own `shader.keywordSpace.FindKeyword` confirms both APV keywords **invalid** for the source Toon shader and **valid** for the URP Lit shader.

The source's missing variants explain why the conditional APV branch did not visibly activate on the Frog. Created a standalone duplicate named `FunGuy/APVTrial/ToonOutlineAPVRuntimeTrial` by changing the shader name and adding only the APV multi_compile directive to the Forward pass. It compiled with **9 passes, both APV keywords present, zero errors/warnings**. Its cloned Frog material keeps the original `_TextureSample` atlas, ramp and base color. At APV **OFF**, its Frog core matched the original material almost exactly (mean absolute RGB difference **0.0008**), proving the original look is preserved in the fallback.

The initial screenshot captured immediately after material hot-swapping appeared bright cyan; this was **not a stable final look**. Unity's Game View screenshot request is asynchronous. Subsequent tests kept each material and camera unchanged for several seconds and captured **two separate completed screenshots** before comparing. Settled repeats showed **0% pixels changing above the threshold within the Frog ROI** for the same material.

In settled, same-camera APV-on comparisons, the full APV branch increased Frog illumination (source vs 100% APV: **32.854% Frog-core pixels differing ≥12 RGB**, mean abs RGB **4.1963**) while preserving the green surface colour. This confirmed functional APV sampling without changing the source shader.

## Accepted conservative blend: 18% APV + 82% original SH

To avoid over-brightening the Frog, created an **isolated conservative variant** based on the full APV shader. In the APV branch only, its `ASEIndirectDiffuse` returns a linear `lerp(SampleSH(normalWS), SampleProbeVolumePixel(...), 0.18h)`; when APV is disabled, it takes the unchanged original `SampleSH` fallback. The full original material properties, original Toon Forward/ShadowCaster/DepthOnly/... passes, 9 total pass structure and texture atlas remain otherwise intact.

Prototype-owned accepted assets:
- `Assets/_Game/LightingExperiments/AuthoredCourse/APVTrial/MetaPilot/TFF_ToonOutline_APVBlend18Trial.shader`
- `Assets/_Game/LightingExperiments/AuthoredCourse/APVTrial/MetaPilot/Frog_APVBlend18Trial.mat`

Settled comparisons against the original Frog material, using the real Game camera and physically controlled Frog:

| Same-camera test | Frog core changed ≥12 RGB | Frog core mean absolute RGB difference | Observed behaviour |
|---|---:|---:|---|
| First-pad physical approach, 18% APV | **0.157%** | **0.8258** | Mild additional green/cool indirect colour |
| Real one-bounce apex, 18% APV | **0.383%** | **1.0073** | Mild additional indirect colour; no washed-out Frog |
| First-pad approach, full 100% APV | 32.854% | 4.1963 | Noticeably stronger, not selected |

The background changed by zero or effectively zero pixels in the compared scene ROIs. Reapplying the original material restored its screenshot **exactly**. The stronger variant remains **unused** but can be reconstructed from the test assets; it is not referenced by the scene.

The 18% factor is a visual test value, **not a tuned shipping parameter**. It is currently a shader constant in an isolated prototype-only shader. Future refinement may expose an artist-adjustable material property after validating SRP Batcher / GPU Resident Drawer compatibility and benchmarking shader variants on Windows hardware.

## Persisted change and fresh-start validation

After material test approval, stopped Play Mode, backed up the current user-edited prototype scene and protected hashes, and saved **only** the two visible Frog skinned renderers `Cube` and `Plane` with the new prototype-only `Frog_APVBlend18Trial.mat` as scene-local prefab-instance material overrides. The Unity scene was clean; the final YAML diff was **exactly two** `m_Materials.Array.data[0]` object-reference overrides, with no sun, volume, UI, transform, gameplay, or other property changes. No original Frog material, source Toon shader, shared player prefab or other original assets were touched.

Reopened `MushroomRunnerAuthoredCoursePrototype.unity` from disk and verified 2/2 saved materials, both `BlendProbes`, both static flags zero, source PC APV mode = 1, current expanded probe volume retained, `HasBeenBaked=True`, sun Euler `(77.6474,90,90)`, and Spring shaft still 16 steps. Then started Play Mode **from that fresh persisted scene**, without any runtime material swapping: the trial material was automatically active on both Frog renderers, APV data loaded, and the real first-pad Spring jump completed with **1 bounce, 0 failures**. Captured `A12_PERSISTENT_STARTUP_APPROACH.png` and `A12_PERSISTENT_STARTUP_APEX.png` (the Frog retains its green appearance).

The final Editor state is **Edit Mode, clean scene, no running bake, user-current PC RP and quality settings preserved**, all source-hash checks passed. No Windows build or Git commit.

## Remaining acceptance

- **A12 complete:** matched physical-movement A/B with URP Lit control, APV on/off, exact restored images, root-cause shader keyword proof, and a safe prototype-only fix.
- **A07 still open:** the Frog now has a working blended APV path, but reactive meshes and longer natural shade/sun transitions still need test evidence; do not mark every dynamic renderer as accepted.
- **A05 / D09 still open:** a valid APV receiver is not proof that static green canopy/terrain produces the intended visible bounced lighting. The previous three-large-Aspen rebake cost ~31 min and was rejected; don't repeat unchanged.
- **Current expanded 26-cell APV:** differs from the eight-cell A10/A11 baseline; recheck the full-course seam/validity/streaming coverage before claiming multi-section acceptance. Profiling and player VRAM remain A14 and Windows build permission gates.

### QA evidence directory

`work/authored-course-phase8-20261112/A12_runner_lit_20261112/` contains source and runtime shader-keyword audits, original/variant/Lit control PNG A/B captures, two-frame settled comparisons, real physical bounce trace/status, material manifests, current-scene before-save backup, `A12_scene_raw_diff_after_save.txt`, `A12_Frog_ShaderVariant_keyProof.json`, `A12_SETTLED_source_full_blend_metrics.json`, `A12_APEX_Blend18_metrical_comparison.json`, and the persistent-startup captures.

No original assets overwritten; any data collected from the updated 26-cell APV is labelled as that new current state rather than the older 8-cell controlled bake.