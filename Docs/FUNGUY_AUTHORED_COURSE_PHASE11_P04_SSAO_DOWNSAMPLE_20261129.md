# FunGuy — Phase 11 P04: SSAO quality screening and scene-only downsampling

Date: 2026-11-29. Branch: Test-Great-Look. Scene: Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity. Native Unity MCP connected at localhost:8090. PC Editor, Unity 6000.3.9f1, existing authored Play-only URP override.

## Baseline and reversible tests

The P03 scene-owned pipeline holds 120m shadow distance, 2 cascades, 2048 main atlas. Shared PC_Renderer uses SSAO full-resolution, BlueNoise, DepthNormals, medium 8 samples, high bilateral blur, intensity0.4, direct lighting strength0.25, radius0.3, falloff100. Installed URP source confirms samples enum High=12/Medium=8/Low=4 and BlurQuality High=Bilateral/Medium=Gaussian/Low=Kawase.

Used separately instantiated unsaved RP asset, renderer data, and SSAO feature clones with actual independent references, verified source feature reference and source hashes. One variable per trial. Frozen actual gameplay Camera, READY developer start seed1337, 759x500 PNG, 4 native Editor stats samples per state; no cross-session image comparisons. P04_Run.py restores original pipeline and destroys transient copies in finally. All before/restored images pixel-identical and tracked asset hashes unchanged in each A/B/A.

| View | Candidate | RGB >=12/255 significant changed pixels | Mean abs RGB | Editor draw samples |
|---|---|---:|---:|---|
| Spring | No-op clone | 0% | 0 | 419–421 stable (restore transient spike 1030 excluded) |
| Spring | Downsample | 0.041897% | 0.068851 | 421 -> 420–421 |
| Spring | Low samples (4) | 0.042951% | 0.089035 | ~420 -> ~420 |
| Spring | Medium Gaussian blur | 0.040580% | 0.055599 | ~420 -> ~420 |
| Fall | Downsample | 0.035310% | 0.078378 | 389 ->389 |
| LateSwamp | Downsample | 0.008169% | 0.019051 | ~349 ->349 |

Retain high blur and medium samples; only downsample adopted as a scene-only development candidate. Downsample reduces AO working resolution, not total scene render resolution; no claim of GPU ms, total bandwidth, FPS, moving halo/shimmer quality or final device acceptance. All image differences are fixed-frame metrics, not human visual ratings. No credible GPU timings available; Editor submissions approximately unchanged. Raw PNGs, ABA JSON, pixel metrics, scripts and backups in work/authored-course-phase11-p04-20261129/. Earlier runner's JSON key 'atlas' is a reused label for the SSAO variant, not an atlas modification.

## Persisted implementation

Copied PC_Renderer.asset into Assets/_Game/LightingExperiments/AuthoredCourse/SceneOptimizations/P04_PC_Renderer_HalfResolutionSSAO_Authored.asset. Verified copied SSAO feature is a distinct subasset in the new renderer. Set m_Settings.Downsample=true only; sample count and blur preserved. Copied P03 RP to P04_PC_RPAsset_HalfResolutionSSAO_Authored.asset, replaced default renderer reference with the P04 renderer. The existing scene AuthoredCourseRuntimeQualityOverride now points at P04 profile. No script changes/new scene objects. Unity auto-upgraded copied renderer asset version2->3, serialized default all-layer prepass mask, null XR data and default depth attachment/texture format, and removed obsolete serialized SSAO shader/noise resource references (current URP obtains resources via GraphicsSettings). These are serialization migration changes in the copy, not additional intentional quality changes. Original PC_Renderer remains byte-identical.

Scene save initially produced the same three unrelated TMP font size overrides seen in P03; isolated cleanup script restored their exact baseline values. Second save, cleanup and disk reopen were successful: scene diff is exactly one quality reference GUID. Reopen clean, 18 roots, 15 authored segments, applied=false in Edit Mode. Play Spring confirmed active P04 downsample=True, atlas2048, cascade2, distance120, samples1/blur0; after final clean disk reopen, Fall READY verified same settings and clean scene. On stopping, shared PC_RPAsset restored, 4096/4 cascades, original full-resolution SSAO. Editor not playing, scene clean. No build or commit.

## SHA256 after P04

- Test scene: fc24e54c422ec22759e186629821435df60fd02a2e44d90f155c24108cdef9cd
- P04 RP: 80e7327396c4d54685c4c24ac6720ba92e3a9d984cc666a344113653764dc228
- P04 renderer: 6a25d20f5f92cf905571f95e9d66b299a9043ebc48c4d31074e16ecbba86de44
- P03 RP unchanged: 98c4d4fd105b5c9407089400775bf3de919d8dd89ce5fb1886660fd0dcfbd74d
- Shared PC_RPAsset unchanged: 62acd88bf1c0f39768c477d0b77bbd46b6a4a15ce023226c57669d68b49c2ffb
- Shared PC_Renderer unchanged: 13f85fba57a55e3a68efd59b3016f0c6f2d971b99f5e213ed52a7b84dd679789
- QualitySettings unchanged: cd82d2830f2e39c73ebc0fbf50386eeff04fdb6ba330150ae2fa43f985ad5443
- Production scene unchanged: f72a87ee0070b3a794cce445738fa679df2d46b54de291894f4e9bae9716f7ed

Rollback: reassign the existing authored scene quality override to the preserved P03 asset and save. Backups BASELINE_scene.unity, BASELINE_P03.asset and BASELINE_renderer.asset in evidence folder; don't overwrite later scene edits wholesale.

P04 [x] development only; GPU timings and final motion/halo acceptance deferred under user instruction. Next P05: compare Neutral/ACES tonemapping and controlled bloom one variable at a time, using scene-owned volume profile copies, never edit shared source PP or biome assets, maintain P04 pipeline. G11 remains pending credible GPU budget.
