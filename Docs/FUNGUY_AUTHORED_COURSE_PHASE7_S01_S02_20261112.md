# FunGuy — Phase 7 S01/S02: installed volumetric system audit and first saved Spring volume

**Date:** 2026-11-12 · **Branch:** `Test-Great-Look` · **Test scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`.

**State:** S01 completed; S02 completed with one prototype-only real ray-marched volume, saved **active by default**, using a distinct prototype-owned material. S03–S12 need moving-camera depth/occlusion and legitimate GPU-cost tests. Existing 3 stylized additive ribbon shafts from Phase6 are separate from this real shadow-map raymarch volume.

## S01 — Original installed shader/menu/pipeline audit

**Existing menu**: **GameObject → FunGuy → Volumetric Sun Shafts**, implemented in `Assets/_Game/Lighting/SunShafts/Editor/VolumetricSunShaftsMenu.cs`. It uses selected Transform or SceneView pivot as anchor, creates a primitive Cube, **removes its Collider**, positions it 4m above anchor, sets initial scale **(14,9,18)**, and assigns `Assets/_Game/Lighting/SunShafts/VolumetricSunShafts.mat`. Renderer shadow casting Off, receiveShadows True, light/reflection probes Off. It does not automatically align to the active sun or create a unique material.

**Shader**: `FunGuy/Volumetric Sun Shafts`, `Assets/_Game/Lighting/SunShafts/VolumetricSunShafts.shader`. Compatible with URP at shader model target4.5 (current PC shader level50). Material has independent **steps=16**, default density .07, intensity .85, max distance44; supports **8/16/24 sample** tiers. Transparent-10 additive color pass, `Blend One One`, `ColorMask RGB`, `Cull Front`, `ZWrite Off`, `ZTest Always`. Each visible cube fragment ray-marches inside volume bounds, clips to `SampleSceneDepth` world surface and `_MaxDistance`, accumulates `GetMainLight/TransformWorldToShadowCoord/MainLightRealtimeShadow` with edge fade, camera fade and forward scattering; if main shadows are unavailable it outputs 0.

**Actual PC prerequisites (Edit Mode verified):** `PC_RPAsset.asset` supports camera depth **true**, main-light shadows **true**; active camera's depth requirement **true**, far clip **200**; saved sun Euler `(77.647438,90,90)`, **Soft shadows**, shadow strength .35; shader `isSupported=true`. These checks establish configuration availability, **not a Frame Debugger proof that each depth/shadow sample resolves correctly in the final player**.

**Transparency limitation:** `SampleSceneDepth` normally contains opaque/depth-writing surfaces; water and many translucent FX do **not** write the depth buffer, so the ray volume can appear in front of water or pass behind transparent foregrounds. Sun shadow-map visibility depends on vegetation's own alpha-clip and shadow caster passes; the shader does not independently raytrace foliage. `ZTest Always` and additive overlapping volumes risk broad screen cost/overbright patches. The shader also forcibly uses full shadow contrast inside the volume rather than honoring the source light's .35 shadow strength; inspect in S04/S08/S09. Transparent correctness has **not** been signed off.

**Source safety:** No edits were made to the installed menu, shader, material, source Environment/Other prefab, existing PC URP asset/renderer, or production scene. Verified shader/material and PC_RPAsset SHA256 identical before/after S02.

## S02 — One saved Spring prototype volume using the existing menu

Created via the **actual menu action** in the isolated authored test scene. Copied the installed source material to a **distinct GUID-owned**:
`Assets/_Game/LightingExperiments/AuthoredCourse/Materials/VolumetricSunShaft_SpringTrial.mat`

Final saved object in scene: **`SpringVolumetricShaft_Z821`**, active by default, not an Editor toggle:
- World position **(-1.0, 17.5, 821.0)**, local Euler **(0,0,12.35)** (light's lateral tilt), scale **(16,34,22)**.
- Prototype material: **Intensity .8, Density .064, EdgeFade .35, ForwardScattering .31, CameraRange60, Samples16**, original warm HDR Tint.
- Exactly one no-collider volume Cube/MeshRenderer, shadowCasting Off, source material untouched. All 15 authored environment blocks remain linked; original user's sun angle and three existing stylized ribbons remain.

### Matched real gameplay approach A/B (same camera, 765×499, active PC postprocessing)

The actual runner reached the falling Spring first-pad approach near **(3.8,3.727,812.654)** with a physically driven Rigidbody (timeScale1 before frame freeze). Tested volume **On versus Off** at this one paused pose; the previous 3 stylized ribbons remained active in both screenshots.

| Trial | Geometry/Material | Pixels changed ≥12 RGB vs Off | Center-lane luma | Main conclusion |
|---|---|---:|---:|---|
| Initial menu volume | Z834, (13×35×21), intensity.48, density.042 | **0.180%** | 90.082→90.209 | Not visible enough, rejected |
| Strong re-position | Z820.5, (22×34×26), intensity2.3, density.095 | **47.571%** | 89.389→127.912 | Unacceptable glowing right-bank washout, rejected |
| Moderate | Z820.5, (22×34×26), intensity.95, density.065 | **31.218%** | 89.389→108.755 | Still too broad/bright on reeds, rejected |
| **Selected narrow volume** | **Z821**, (16×34×22), intensity.8, density.064 | **13.259%** | **89.389→96.237** | Clearly visible warmer local light, frog/first-pad and next-pad retained |

Selected variant near-white frame fraction changed only **7.32%→7.54%**. It is a restrained visible improvement without previous right-bank clipping. The final material and volume Transform were saved directly in **Edit Mode** after Play-only tuning, then a fresh Play Mode inspection confirmed the **same serialized settings** and active volume with user sun unchanged. The saved scene remained clean after returning to Edit Mode. No source prefab/material or production quality mutation.

**A/B evidence** under `work/authored-course-phase7-20261112/S02_spring_volume/`:
- `S02_realVolume_OFF_SpringApproach.png` and `S02_realVolume_ON_SpringApproach.png`.
- `S02_strong_near_pad_AB.png` (negative excessive exposure).
- `S02_moderate_near_pad_AB.png` (negative broad spill).
- **`S02_narrow_firstPad_AB.png`** and `S02_narrow_metrics.json` (selected).
- **`S02_PERSISTED_SpringRealVolume_APPROACH.png`** (independent Play load of final saved settings).
- `scene_before_S02.unity`, source material copy and `protected_before_hashes.json` (rollback/reference).

## Remaining risks and next work

**S03**: Inspect **approach, actual bounce apex, inside the volume and exit** with moving camera to ensure no sudden cube-plane cut, false occlusion or bloom washout. S04: Frame Debugger/depth and main shadow inputs including alpha clipped canopy casters. S05/S06: individual material control changes and evidence. **S07–S10**: no trustworthy paired GPU milliseconds / alternate sample-tier performance yet; do not infer cost or quality from an Editor FPS overlay. S09: dedicated water transparent boundary test. S12: do not copy volumes elsewhere until single Spring case passes QA.

**How to see in Unity**: Open `MushroomRunnerAuthoredCoursePrototype.unity`, enter Play Mode and use the existing **SpringMain Z815** dev start. The new **`SpringVolumetricShaft_Z821`** is already active in the Hierarchy; no new toggle or menu needs to be invoked.

No Windows player build or Git commit was made.
