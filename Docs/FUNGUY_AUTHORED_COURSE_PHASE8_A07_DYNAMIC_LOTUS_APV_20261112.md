# FunGuy — Phase 8 A07: Spring dynamic Lotus APV receiver QA

**Date:** 2026-11-12  
**Project:** `D:/Work/FunGuy`, branch `Test-Great-Look`  
**Scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`  
**Verdict:** **A07 PASS for the scoped Spring moving-runner and reactive-pad receiver gate.** The Frog was already accepted in A12 with prototype-only 18% APV blending. This pass adds matching **probe-aware Toon shading to five actively rotating Spring lotus pads (five leaves and five flowers)** and verifies real rotation, a genuine first-pad bounce, matched source/variant and APV on/off Game-view screenshots, and fresh-start persistence. **A05/D09 environment green bounce remain OPEN.** A full-course extended shade-to-sun traverse was **not** executed; the verified live-motion segment reached Z823.872 and is not evidence of later level gameplay.

## Eligibility and motion configuration

The Spring neighbourhood (five pads between Z811 and Z897) contains exactly **10** active leaf/flower MeshRenderers with the source shared `TFF_Atlas_1A_D.mat` using `Toon/TFF_CustomToonOutline`. Each has `BlendProbes`, no ContributeGI static flag, and a parent `LilypadMotion` script. All five local `LilypadMotion` components have **`shouldMove=false` and `shouldRotate=true`**, so they **rotate, but do not translate**. They also include the interactive `MushroomLauncher` leaf and flower decoration. None may be marked static for GI.

As established in A12, the source Toon shader has conditional APV sampling code but no compiled `PROBE_VOLUMES_L1/L2` variant keywords; simply leaving these pads on the source material would not prove they receive the actual APV lighting.

## Isolated material change

Created exactly **one** new prototype-only material:

`Assets/_Game/LightingExperiments/AuthoredCourse/APVTrial/MetaPilot/TFF_Atlas_1A_D_APVBlend18_LotusTrial.mat`

It is a direct copy of the **shared source atlas material** and reuses its `_TextureSample`, `_TextureRamp`, base colour and other properties, but selects the previously accepted A12 shader `FunGuy/APVTrial/ToonOutlineAPVBlend18Trial`. This shader retains the original Toon passes, adds `PROBE_VOLUMES_L1/L2` variants, and blends **18% baked APV indirect light / 82% source spherical-harmonics indirect light** in the APV branch. Unity confirms both APV keywords present, zero shader compilation errors and the material copy has identical source textures/colour. The original source shader/material and shared lily prefabs remain unchanged.

**Persistent scene modification:** exactly **10** `m_Materials.Array.data[0]` prefab-instance object-reference overrides, covering only those five leaf and five flower MeshRenderers near the Spring path. No other YAML lines were modified or removed; `A07_final_diff_hash_audit.py` validates **40 inserted YAML lines, no removed lines, and no unrelated UI/scene property changes**. Source `PC_RPAsset`, project Graphics/Quality settings, existing Baking Set, source Toon shader, source atlas material and previously accepted Frog material match their recorded pre-A07 SHA256 hashes.

## Matched real Game-view A/B evidence

First staged the actual Frog Rigidbody to the first Spring pad approach, paused the real Game camera at its gameplay pose (`player≈(3.800,3.812,812.634)`, camera `(4.300,9.070,804.464)`). Rendered source Lotus materials, then temporarily swapped exactly 10 to APVBlend18 and captured two settled frames, then restored source:

| ROI in 913×499 Game frame | Source vs APVBlend18, pixels changing ≥4 RGB | Same test, changing ≥12 RGB | Original-to-original-restored ≥12 |
|---|---:|---:|---:|
| Spring pad ~Z830 | 4.975% | 0.209% | 0% |
| Next pad ~Z848 | 2.140% | 0.082% | 0% |
| Foreground pad ~Z812 | 1.950% | 0.034% | 0% |

Trial-to-trial repeated frames were **identical** in those three pad regions; the Frog/background also remained effectively unchanged. This is an authentic but deliberately subtle indirect-light change, not a strong green environmental bounce. Data: `A07_lotus_AB_metrics.json` and `A07_lotus_AB_overview.jpg`.

Resumed actual motor physics through a first pad impact and stopped at the real vertical apex: **1 `PlayerBounced`, 0 `RunFailed`**, Frog `(3.800,1.650,816.695)`, first lily yaw changed from 224.37° to 226.66°. The live A/B at apex gave a repeatable ~1.954% of pixels changed ≥4 in the left pad ROI, with the original-to-restored and variant-repeat pad ROI identical. Evidence: `A07_reactive_bounce_trace.csv`, `A07_reactive_apex_status.txt` and `A07_lotus_APEX_AB_metrics.json`.

Then resumed a **separate 1.659-second real gameplay segment** with the actual motor and all 10 variant materials still active, logging the five pad rotations and player state. The player advanced to Z823.872 (Y-3.148); there were **0 additional bounce events and 0 RunFailed events** in that interval. Actual measured yaw changes were **+7.88°, +2.51°, -23.79°, -14.14°, -17.58°** for pads near Z811.62/830.23/848.40/880.39/897.46 respectively. This proves the visuals remain APV-capable while five pads rotate, **not** that a later landing or full sunshine/shade route was completed. Evidence `A07_real_motion_rotation_trace.csv` and `A07_real_motion_rotation_result.txt`.

For the rotated pad pose, parked **the actual Unity Game camera** at a scripted first-Spring angle, with all physical pad transforms preserved and frozen, and compared the APV-enabled current PC pipeline against a **temporary in-memory APV-OFF RP clone** (not an asset). It was then destroyed and the original PC APV pipeline restored:

| Rotated pad ROI | APV ON vs OFF changed ≥4 RGB | Changed ≥12 RGB | APV ON vs restored ON ≥12 |
|---|---:|---:|---:|
| Z830 | 4.877% | 0.209% | 0% |
| Z848 | 2.665% | 0.123% | 0% |
| Z812 | 2.261% | 0.007% | 0% |

Original source RP `m_LightProbeSystem=1` remains selected; the temporary clone set it to 0 only during paused Play. Comparisons `A07_rotating_lotus_APV_onoff_metrics.json`, screenshot triptych `A07_rotated_pad_APV_onoff_3way.jpg`. **This shows actual baked-probe contribution on rotating pads without a significant material colour/brightness jump.**

## Persistent scene and fresh-run verification

Exited Play Mode, saved the 10 **scene-local** material overrides, and inspected the exact YAML scene diff. Reopened the scene from disk: **10/10** APV lotus renderers present (**5 leaves, 5 flowers, 5 separate LilypadMotion parents**), all `BlendProbes`, **0 static GI pads**, **2/2** Frog SkinnedMeshRenderers still use the accepted A12 APVBlend18 material. The current already-expanded local APV volume `(98.22,283.93,2606.82)`, source PC RP with APV enabled, directional sun Euler `(77.6474,90,90)` and 16-sample shaft were preserved; native Bake Set remains valid. The current 26-cell expanded Baking Set predates this A07 operation and was not modified.

Started Play **from the reloaded saved scene** (no runtime material swapping) and physically staged the Frog at first Spring pad: after one genuine pad impact the apex result was **1 bounce / 0 failures**, with **10/10** lotus trial materials present and `ProbeReferenceVolume.DataHasBeenLoaded()=true`. Captured `A07_PERSISTENT_FROG_AND_MOVING_LOTUS_APEX.png`.

Final verification after Play Mode: Unity in **clean Edit Mode**; exactly 10 saved Lotus material slots and 2 Frog slots, no static moving pad, source PC RP active, original sun/shaft, current expanded volume, `HasBeenBaked=true`, no active APV bake. No new bake, Windows player build, source asset/prefab modification, Editor restart or Git commit.

## Scope and next steps

- **A07 completed for the Spring receiver/rotation and short physical first-bounce route.** This is not a claim of verified entire course shade-to-sun transitions; later sectors, long gameplay paths and water/fog boundary transitions still need focused checks if changed.
- The `Toon/TFF_ToonWater` renderer remains unchanged. Its shader is not an ordinary baked diffuse GI receiver; applying Frog/lotus APV sampling to translucent water without a water-specific rendering evaluation would be inappropriate. The stylized sunbeam renderers also intentionally use `LightProbeUsage.Off`.
- **A05/D09 remain OPEN** until visible green bounced light from suitable static environment surfaces is demonstrated. The earlier unsuccessful three-large-Aspen rebake must not be silently repeated.
- **A13 remains conditional**: any future leak fix must be tied to an actual observed and reproduced leak. **A14** is the next non-destructive audit: disk, runtime memory and streaming implications of the current expanded APV Baking Set, with GPU/VRAM values labelled unavailable until a valid player profile.

### QA folder

`work/authored-course-phase8-20261112/A07_reactive_shade_20261112/` contains baseline hashes, all C# test scripts, source/variant/APV on-off Game screenshots, real bounce and rotation telemetry, `scene_raw_lotus_overrides.diff`, `A07_final_diff_hash_audit.py`, and saved-scene validation results.
