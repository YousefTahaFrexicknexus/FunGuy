# FunGuy — Phase 7 S04–S06: depth/shadow validation and Spring shaft controls

**Date:** 2026-11-12 · **Branch:** `Test-Great-Look` · **Prototype scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`.

**Outcome:** **S04 PASS for main sun/depth/opaque canopy occlusion**, **S05 PASS**, **S06 PASS**. **S07 is next** (visual 8/16 sample quality plus trustworthy paired GPU timings). Source materials, production PC URP assets, prototype scene and saved Spring volume **not modified**. No Windows player build or Git commit.

## S04 — actual Game-camera Frame Debugger and canopy shadows

The previously empty Frame Debugger result was caused by activating its underlying utility without opening the Frame Debugger window. Using the existing `UnityEditor.FrameDebuggerWindow.OpenWindowAndToggleEnabled` with the actual Play Mode window open produced **205** live **Camera** (not `SlingShotCamera`) render events in the same real first-pad Spring approach.

- **21** named main-directional `Draw Main Light Shadowmap` events.
- **10** `DrawDepthNormalPrepass` event names (URP RenderGraph).
- **13** named `DrawTransparentObjects` events.
- Later Bloom passes, output blit and overlay UI draws.
- The active Game camera's `UniversalAdditionalCameraData.requiresDepthTexture=true`; main directional sun shadow mode `Soft`, strength `0.35`; Toon Outline Aspen material `ShadowCaster` pass index **2**.
- SRP-batched draws don't always provide per-object renderer names. `GetFrameEventData` exposed only one selected event's detailed data through this programmatic path, so we **do not** claim a per-Aspen draw identity from Frame Debugger alone. The shadow-caster response test below supplies independent visual evidence.

**Controlled Game-camera A/B:** normal physical falling approach around player `(3.8,3.675,812.666)`, camera around `(4.300,8.947,804.501)`, paused after genuine physics movement. Captures use real saved Spring volume `SpringVolumetricShaft_Z821`, current PC post FX, user sun `(77.647438,90,90)`. With shadows intact, shaft On/Off changed **10.612%** of pixels by ≥12-channel RGB. Only in Play Mode, disabled **11 enabled local Aspen LOD0 shadow casters** in Z795–842 (no mesh, prefab, position, collision, light or material changes), then repeated shaft On/Off at the identical camera. With their shadows disabled, shaft On/Off changed **35.484%**. Difference between the two isolated shaft contributions changed **29.527%** of the full frame by ≥12-channel RGB. Mean shaft contribution across RGB rose approximately `(4.81,2.64,0.75)` to `(23.68,14.37,4.71)` when the canopy casters were switched off.

The open central sun lane's shaft On/Off changed **15.79%** with casters and **70.86%** without them. The right-hand **opaque foreground trunk** ROI changed only **0.09%** with casters / **0.04%** without casters, showing the volume isn't visibly additive through that opaque foreground at this view. The lower-left ROI was not a reliable isolated opaque-trunk mask and was **not** used as occlusion proof. This is a convincing functional check of **main-light shadow-map canopy occlusion and opaque camera-depth clipping in the sampled view**, not exhaustive LOD-switch motion testing (S08) or transparency validation (S09).

**Restoration:** same Play session restored all **11/11** original `shadowCastingMode` settings from the temporary QA ledger. Shaft active, material property block empty, Frame Debugger disabled and its window closed. Player returned to Edit Mode. Current volumetric shader samples `SampleSceneDepth` and main shadows; **transparent water typically doesn't write that depth** and remains explicitly unresolved until S09. The word “transparent” in S04 does **not** mean perfect refractive-water shadow reception was verified.

**Evidence:** `work/authored-course-phase7-20261112/S04_depth_shadow/`: `GameCamera_FrameDebugger_Events.txt`, `active_local_casters.txt`, `caster_restore_ledger.txt`, `S04_shadowed_volume_{ON,OFF}.png`, `S04_noCanopyShadow_volume_{ON,OFF}.png`, `S04_canopy_shadow_AB.jpg`, `S04_caster_metrics.json`, `S04_opaque_ROI_metrics.json`, pre-edit `preservation.json`.

## S05 — medium 16-sample accepted placement

Actual Play Mode inspector confirmed the saved ray-marched volume **active** at world `(-1,17.5,821)`, Euler `(0,0,12.35)`, scale `(16,34,22)`, distinct source-safe material; active sun Euler `(77.6474,90,90)`; sample count `_Steps=16`. From S02 rejected overbright strong/medium broad variants and S03 physical approach/bounce/volume-entry/exit tests, the narrow current volume is the selected readable band solution. S04's independent shadowed on/off image confirms it remains visible without washing out the landing. No sun/position re-tuning was warranted; preserved both user sunlight and source-owned assets.

## S06 — four independent property A/B controls (temporary material-property blocks only)

Same frozen **real gameplay camera** and Spring scene, no permanent material edits. Rendered a saved-material baseline screenshot, then independently overrode one property per capture using **renderer MaterialPropertyBlock**; cleared it between controls and verified empty afterward. The original material remained `EdgeFade .35 / ForwardScattering .31 / Density .064 / CameraRange 60`.

| Control | One-at-a-time trial | Whole frame changed ≥12 RGB | Spring sun-lane changed ≥12 RGB | Lane mean RGB vs saved |
|---|---|---:|---:|---:|
| Edge fade | .35 → .50 | 6.089% | 14.533% | −2.37 |
| Forward scattering | .31 → .55 | 6.090% | 14.709% | −2.41 |
| Density | .064 → .045 | 3.909% | 8.914% | −1.49 |
| Camera range | 60 → 38 | 0.158% | 0.000% | ~0.00 |
| Camera range, strong diagnostic | 60 → 12 | 7.963% | — | Full-frame −1.65 |

All variants were visibly equal or weaker than the current approved look in the sampled approach, so **retain all saved settings**. In the near-approach view, range 38 barely clips the volume; range 12 is only a diagnostic proving the range control can limit the visible raymarch. Range 12 is **not** a recommended setting. The final restored capture differed from the starting capture in only **0.138%** of full-frame pixels by ≥12 channels (primarily transient overlay differences) and **0.000%** in the sun-lane ROI. Source material remains unchanged.

**Evidence:** `work/authored-course-phase7-20261112/S06_material_tuning/`: `S06_baseline_saved.png`, `S06_edgeFade_050.png`, `S06_scattering_055.png`, `S06_density_0045.png`, `S06_range_38.png`, `S06_range_12_diagnostic.png`, `S06_restored_final.png`, `S06_controls_montage.jpg`, `S06_control_metrics.json`.

## Preservation / next

At test conclusion in Play, **11/11 canopy casting states restored**, shaft active, MaterialPropertyBlock empty, saved volume parameters unchanged, user sun unchanged and scene `isDirty=false`. Editor returned to Edit Mode. SHA-256 for the prototype `.unity`, prototype shaft `.mat`, original `VolumetricSunShafts.shader`, and production `PC_RPAsset.asset` **all exactly matched** the pretest checkpoint. No new editor toggle, component or source scene changes. **S07 next**: compare sample **8 versus 16** under actual movement with paired *valid* GPU frame timings; static Editor screenshots or FPS are not proof of GPU cost. Current user safeguard forbids creating a new Windows player build without explicit permission, so keep timing acceptance open until player-side validation is authorized. Continue S08/S09 separate depth/LOD/water quality work when practical.
