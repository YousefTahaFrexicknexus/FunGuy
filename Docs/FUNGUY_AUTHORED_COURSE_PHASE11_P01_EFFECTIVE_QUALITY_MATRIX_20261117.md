# FunGuy — Phase 11 P01: effective PC quality-settings matrix

**Date:** 2026-11-17
**Branch/scene:** Test-Great-Look / Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity
**Environment:** Unity 6000.3.9f1, Windows PC Editor / DX12 / active PC Quality level, URP Forward+.
**Decision:** P01 settings inventory and decision matrix COMPLETE, with GPU cost explicitly UNMEASURED. This is not P02–P08 visual/GPU acceptance, and the scene, materials, prefabs, quality profile, post-processing profiles and production scene were not modified by P01.

## Verified runtime configuration

Effective active quality pipeline in Edit Mode: PC_RPAsset (Assets/Settings/PC_RPAsset.asset) using default renderer PC_Renderer (Assets/Settings/PC_Renderer.asset). Serialized settings, checked against the live pipeline asset:

- Main directional shadows supported, main shadowmap atlas **4096**, max shadow distance **120m**, cascade count **4**, split fractions approximately (0.123, 0.2926, 0.536); cascade border0.10776. Main light active intensity2, Mixed soft shadows strength0.35.
- Additional light shadows are allowed by the URP asset (additional shadow atlas2048) but actual gameplay Spring/Fall/LateSwamp active **local light shadow count is 0**. Three Spring point lights and one point light per Fall/LateSwamp were active at sampled starts; none cast shadows.
- URP **MSAA 4×**, render scale **1.0**, HDR enabled, depth and opaque textures required, color grading LUT32, SRP Batcher enabled and GPU Resident Drawer active. Do not interpret those features as measured performance wins.
- Main active gameplay Camera URP additional data: anti-aliasing **FXAA** (FastApproximateAntialiasing), quality High, post-processing true, Camera.allowMSAA true and allowHDR true. This currently combines pipeline 4× MSAA and camera FXAA; visual benefit/cost not measured. The inactive CharSelectCamera instead reports no additional AA/post-processing in the current sampled state.
- PC_Renderer has **one enabled ScreenSpaceAmbientOcclusion renderer feature**, serialized settings: Downsample **0/full-resolution**, AfterOpaque0, Source1 (depth normals path), intensity0.4, DirectLightingStrength0.25, Radius0.3, NormalSamples1, Samples1, BlurQuality0, Falloff100. Native G08 Frame Debugger previously counted five SSAO events in a Spring frame; events are NOT GPU milliseconds.
- Built-in RenderSettings.fog **false** in the sampled Play and Edit scenes. Existing visual atmosphere comes from the authored water/fog/shaft systems, so fog-off is **not** evidence that the whole scene has no atmospheric rendering cost.
- Source global volume: Post-Processing Volume, enabled/global/priority0/weight0.436, shared profile Mobile_PP_Profile. Local per-biome authored volumes actively provide color/white-balance overrides; Spring priority10, Fall priority9, Swamp priority8. Tonemapping override on the global profile is **None**, not Neutral or ACES. Global Bloom profile has intensity0.85/threshold0.625, but blended values at runtime differ. Global Vignette intensity0.385, smoothness0.2, overridden.

## Live effective volume stack at four real gameplay checkpoint cameras

Each checkpoint was reached in Play with AuthoredCourseDevStarts READY and Time.timeScale0, protected AuthoredEnvironment root15. Values below came directly from the runtime VolumeManager stack, not only from source asset YAML:

| Actual player start / Camera Z | Effective bloom intensity | Bloom threshold | Exposure | Contrast | Saturation | White Balance temp/tint | Local shadow casters |
|---|---:|---:|---:|---:|---:|---|---:|
| BeforeSpring Z465 / Camera457 | 0.720 | 0.460 | 0.03368 | 2.037 | 4.405 | +2.55 / -1 | 0 |
| SpringMain Z815 / Camera807 | 0.786 | 0.3847 | +0.040 | +2 | +5 | +3 / -1 | 0 |
| FallMain Z1450 / Camera1442 | 0.786 | 0.3847 | +0.015 | +3 | -2 | +5 / +1 | 0 |
| LateSwampMain Z1955 / Camera1947 | 0.720 | 0.460 | -0.045 | +2.5 | -3 | -3 / -1 | 0 |

Other runtime volume values at all four: tone mapping mode None, vignette0.385/smoothness0.2, Bloom downscale Half, scatter approximately0.718, max iterations6. Spring/Fall bloom threshold0.3847 comes from blended active volume overrides, not raw global profile threshold0.625. The BeforeSpring state is partly blended across an authored boundary; do not substitute raw per-biome asset values as its final effective grade. All cameras used FOV70 once READY.

## Current / proposed / expected visual risk / measured GPU cost / decision matrix

| Setting | Effective current state | Controlled P02–P07 candidate | Expected visual impact to CHECK | GPU-pass cost evidence | Decision |
|---|---|---|---|---|---|
| Sun shadow distance | 120m | 100m, then80m at fixed 4 cascades | Far tree/ground shadow end/popping and landing depth; moving+side checks | **Unknown GPU ms**; native shadow events available, not timing | Retain120 baseline; P02 reversible A/B |
| Cascade count / splits | 4 cascades, splits0.123/0.2926/0.536 | 2 cascades at distance120, compare same camera | Shadow stability around player and far bank, visible cascade seams | Unknown | Retain4; P02 test separately from distance |
| Main shadow atlas | 4096 | 2048 and possibly1024 with other settings fixed | Branch/leaf definition, ground grounding, soft-shadow shimmering | Unknown | Retain4096 pending P03 |
| Active local light shadows | 0 actual active casters; URP asset supports extra shadows (atlas2048) | No variant for now; optional compare enabling supported shadowless point fills only if visuals require | Additional light spill/overlap near mushroom effects | Unknown; **no current local shadow maps attributable** | Keep short-range shadowless local lights |
| SSAO | Renderer feature enabled, full-res (Downsample0), strength0.4/radius0.3, 5 Frame Debugger events in prior Spring sample | Downsample ON, compare intensity/blur separately with enabled baseline | Tree root/rock crevice separation vs ugly halos/dirty pad rims | Unknown | Retain baseline; P04 one-at-a-time |
| HDR & rendering precision | HDR ON, render scale1, LUT32 | Keep HDR constant while testing grading, no quality knob mixing | Highlight/glow, shaft clipping and pad edges | Unknown | Keep baseline until targeted evidence |
| Tonemapping | None (runtime) | Neutral vs ACES (do not change exposure concurrently) | Water/shaft highlights, mushroom-pad legibility, warmer/cooler leaf hue | Unknown | None baseline; P05 A/B |
| Bloom | Enabled, runtime 0.786 Spring/Fall and0.72 swamp, downscaleHalf | Small threshold/intensity variants with fixed tonemapping separately | Overexposed pads, white shaft halos, specular water glints | Unknown; native prior bloom event count16 | Keep current; P05 beauty-first |
| Fog / atmosphere | Built-in fog OFF; authored fog, shafts, water visible | Modest fog adjustments separately from water and local grade | Near pad rim/landing depth and biome boundary visibility | Unknown; transparency/overdraw already sampled in G01 | Do not enable built-in fog blindly; P06 |
| Anti-aliasing | URP MSAA4× plus Camera FXAA High | Compare MSAA4+FXAA vs MSAA2+FXAA vs FXAA-only/alternate approach | Thin branches, leaf tips, toon outlines, shimmer at real top speed | Unknown | Retain baseline pending P07 moving comparisons |
| Depth/opaque copying | Depth ON, Opaque ON, opaque downsample serialized1 | Keep stable initially | Water/refraction/postprocess dependencies | Unknown | Deprioritize to protect visuals |
| Combined quality preset | Current PC profile with per-biome grading | Only after controlled individual selections | Interactions: shadows/SSAO/AA/tonemapping/highlights | Unknown | P08 later; do not premix unmeasured variants |

**GPU cost column is deliberately unknown**: earlier FrameTimingManager GPU readings (zero or implausibly small) are invalid and do not justify predicted milliseconds, FPS, p95 or p99. “Potential quality savings” are experiments only, not realized budget. For each P02–P07, save baseline and A/B/A actual camera PNGs, native Frame Debugger events and Editor UnityStats submissions; report actual GPU timing only if a credible supported measurement becomes available. No Windows player build without user approval.

## Evidence, integrity and handoff

Local raw results: work/authored-course-phase11-p01-20261117/P01_EditMode_Settings.txt, P01_BeforeSpring_Runtime.txt, P01_SpringMain_Runtime.txt, P01_FallMain_Runtime.txt, P01_LateSwampMain_Runtime.txt; repeatable read-only scripts P01_AuditEffectiveURP.cs, P01_RuntimeEffectiveVolumeStack.cs, P01_StageBeforeSpring.cs, P01_SaveNativeAudit.py.

Native earlier G08: 249 total Spring Frame Debugger events after Lotus change (147 opaque,27 main shadow,18 depth/normals,9 transparent,16 bloom,5 SSAO,19 UI,8 other). That count was captured before the further scene-owned mushroom-stem optimization, so no same-frame delta is inferred.

All source hashes unchanged at end of P01/G04: authored scene 0374c7a67a93250f83dd75b02534882cb1fc4b179c0450c7a4971382b617b55f; scene-specific grid profile 185d40647d066bfda99cbd438177dbf499d9cc86e66a38405a8517a899d2497b; PC RP asset 62acd88bf1c0f39768c477d0b77bbd46b6a4a15ce023226c57669d68b49c2ffb; PC_Renderer 13f85fba57a55e3a68efd59b3016f0c6f2d971b99f5e213ed52a7b84dd679789; production scene f72a87ee0070b3a794cce445738fa679df2d46b54de291894f4e9bae9716f7ed.

Editor exited Play cleanly: scene 18 roots / fixed authored15, dirty false, Time.timeScale1, native MCP still connected. No build, commit or scene/pipeline change in G04/P01.

**P01 is [x] COMPLETE as a documented baseline and comparison decision matrix** (not validated cost). **Next P02 [ ]**: isolate shadow distance versus cascade count using reversible original-property backup and matched gameplay views. G11 remains pending measured budget.
