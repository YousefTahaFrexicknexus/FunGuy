# FunGuy — Phase 11 P06–P09: atmosphere, AA, combined quality and rollback presets

Date: 2026-11-29. Branch Test-Great-Look. Test scene Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity. Unity 6000.3.9f1 Windows Editor; live MCP 8090. User previously deferred final manual/device validation; the four development checkpoints are closed with limitations explicitly retained.

## P06 — Atmosphere: retain current authored look

Built-in RenderSettings.fog false (unused settings ExponentialSquared density .01). Active atmosphere is a large transparent Fog MeshRenderer with SimpleFog URP Particles/Unlit material (queue2999, base RGBA .522/.765/.816/.784, soft particle fades30/100), following MushroomRunnerPlayer via TransformMimic offset(0,200,250); Spring camera READY playerZ815, fog worldY216/Z1065, extent250. Water shader Toon/TFF_ToonWater queue3000, eleven authored water renderer slots, 9 common material/2 SpringTrial material. Both opacity .55, opacity depth17, shallow depth4. Spring water has distinct shallow/deep colors, foam opacity .83 and reflections .82. Volumetric shaft queue2990 density.064 edgeFade.35 distance60; 3 additive Spring side shafts queue3025 opacity.32. Existing depth/opaque texture requirements unchanged.

Same-session frozen actual GameCamera A/B/A at 759x500 RGB, temporary material clones or serialized runtime offset, restore exact materials and transform values; no shared material edit.
- Spring SimpleFog alpha .784 -> .627451: 10.7130% pixels with RGB channel change >=12/255; visual atmosphere changes without demonstrated cost benefit.
- Spring water opacity .55 -> .65 across eleven renderer slots: 11.3937% significant pixels; reject to preserve existing material/depth appearance.
- Direct fog Y+8 Spring was overwritten by TransformMimic, 0% delta is invalid height evidence. Corrected LateSwamp TransformMimic positionOffset.y 200->208; actual fog Y216->224, 0% significant pixel changes (0.012385% any-level). Restore offset200 and worldY216. No useful visible improvement.
All restored images pixel-identical; native Editor draws effectively unchanged. Preserve current fog, water and shaft settings; no new geometry/material change. Height and density tested as mesh offset and material opacity, not unsupported volumetric fog density. Full moving depth/transparent ordering and reflection QA deferred. P06 development complete (no accepted edit).

## P07 — AA: saved scene-only 2x MSAA plus existing FXAA

Spring 4x->2x and 4x->1x MSAA frozen native image changes 0%; disabling camera FXAA while retaining 4x MSAA changed 4.346509% significant pixels. 2x at Fall and LateSwamp also pixel-identical at selected stable capture. All restorations exact. Actual allocated native HDR camera color/depth attachments at 759x500 verified 4x and 2x in the same session at Fall/LateSwamp (B10G11R11 color and D32_SFloat_S8_UInt depth); this verifies sample-count reduction, not measured total VRAM or GPU milliseconds. Other RTs remain single-sampled. Prefer conservative 2x, retain FXAA; 1x not promoted based only on one Spring still capture. User deferred full speed shimmer/motion, GPU and actual device quality; P07 checked as development candidate, not moving quality pass.

Copied P04 scene-owned RP into Assets/_Game/LightingExperiments/AuthoredCourse/SceneOptimizations/P07_PC_RPAsset_MSAA2_Authored.asset. Asset diff exactly name + m_MSAA 4->2, retained P04 independent renderer (half SSAO, 8 samples/high blur), 120m/2 cascade/2048 atlas. Existing scene controller now references P07, P05 quarter-bloom child unchanged. Removed two unrelated TMP font size drifts after save; final scene diff exactly one profile GUID line. Reopened clean 18 roots and 15 sections, active PC_RPAsset in Edit Mode; P07 verified at all three real READY gameplay starts in P08. Scene SHA 7a48fd341bedd3705289e0d51e7c885d3a83967f7d5a5d159dd6700f9ebbcf9b; new asset SHA 3100e5cd943c5a989a7015f04c1786a4924b95bfc38316097bf735d3d5c73577. Shared tracked original PC_RPAsset, PC_Renderer, QualitySettings, source Mobile_PP_Profile, production scene, prior P03/P04 and P05 assets remained unchanged (hashes verified).

## P08 — Combined selected settings, same-session real gameplay camera comparisons

After disk reopen, READY Spring/Fall/LateSwamp, frozen gameplay camera at same stage seed1337. A/B/A saved P07 120m/2c/2048/half SSAO/2x MSAA + P05 quarter bloom vs ORIGINAL shared PC_RPAsset 120m/4c/4096/full SSAO/4x MSAA + P05 volume disabled (Half bloom), restored saved quality and volume in finally. FXAA, color grade, intensity/threshold, scene geometry, previous grass/coin/mushroom/APV/shaft edits unchanged; this compares quality changes ONLY, not initial unoptimized whole project. Representative last stable native samples:
| Camera | Original draws | Saved optimized draws | Original SetPass | Saved SetPass | RGB>=12 changed |
|---|---:|---:|---:|---:|---:|
| Spring Z807 | 514 | 421 | 238 | 228 | 2.988142% |
| Fall Z1442 | 464 | 388 | 211 | 207 | 1.197628% |
| LateSwamp Z1947 | 469 | 355 | 199 | 191 | 1.392095% |

Every restored PNG pixel-identical, source and scene/profile hashes unchanged during controlled switches. Actual P07 quality and quarter bloom active and reactivated correctly. Pipeline swaps can cause transitional submission spikes; use stable samples only, no claim that spikes reflect normal gameplay. Editor submissions are NOT GPU ms/FPS; frame-pacing, shader variant/full-course/moving/alternate camera acceptance and actual device measurements deferred. The P08 combined test completes development integration only, no assertion of production readiness. Stopped Play clean, 18 roots/15 sections, timeScale1, original shared PC quality restored. No build or commit.

## P09 — Reversible quality presets, inspector workflow

Existing AuthoredCourseDevStartController has AuthoredCourseRuntimeQualityOverride (serialized authoredScenePipeline) and child P05_BloomQuarter_Authored (global Volume priority110, layer0, weight1, only bloom downscale override). This provides two independently reversible inspector controls without editing project quality settings or production scenes. In Edit Mode select controller and assign the appropriate asset from SceneOptimizations; select the child and toggle active. Save only the test scene. Start Play to use the selected pipeline. Stop Play to restore the shared PC profile automatically.

| Preset | Pipeline assigned in controller | Quarter bloom child | Intended use |
|---|---|---|---|
| Original PC quality (rendering only) | Disable AuthoredCourseRuntimeQualityOverride | Off | Original shared PC 120m/4c/4096/full SSAO/4x, Half bloom; previous scene geometry optimizations remain |
| P02 checkpoint | P02_PC_RPAsset_TwoCascades_Authored | Off | 120m/2c/4096/full SSAO/4x |
| P03 checkpoint | P03_PC_RPAsset_TwoCascades_2048Atlas_Authored | Off | 120m/2c/2048/full SSAO/4x |
| Conservative 4x | P04_PC_RPAsset_HalfResolutionSSAO_Authored | On | 120m/2c/2048/half SSAO/4x, quarter bloom |
| Selected test quality | P07_PC_RPAsset_MSAA2_Authored | On | 120m/2c/2048/half SSAO/2x, quarter bloom; current default |

Original PC is a rendering comparison, NOT a full rollback of baked lighting or geometry. Enable override again when selecting any of the P02–P07 profiles. The volume affects any camera with matching volume mask and post processing within test scene only. Production player-accessible Low/Balanced/High presets should be defined after real device CPU/GPU/frame-time, motion and thermal tests; no unsupported FPS targets or production quality edits, no player-facing UI added at this stage. User-accessible inspector options and independent saved profiles are sufficient for current reversible test-scene preset plan. P09 [x] documentation/preset workflow complete.

Evidence and backups: work/authored-course-phase11-p06-p09-20261129/ (Batch_* and P08_* ABA/metrics PNGs, RT audits included in Fall/LateSwamp MSAA2 JSON, C# scripts, original scene backup). Prior reports P02–P05 retained. Next return to remaining shaft/APV prerequisites before Phase12 rollout; S10 requires credible paired GPU timing, not available yet. S11 and S12 should avoid new shaft density without budget; first address remaining visual/quality switch/coverage tasks. G11 remains pending true GPU budget.
