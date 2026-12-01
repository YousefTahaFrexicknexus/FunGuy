# 02 — Graphics, quality and URP Renderer
[Back to handbook](README.md)

## Start here: make two quality assets, not one universal profile
In Project Settings > Graphics inspect Default Render Pipeline. In Quality inspect the platform's selected tier and its Render Pipeline Asset. Duplicate your target URP asset and the renderer data it references (assign duplicate in Renderer List, default renderer index0). Save separate Mobile and PC QA assets. Changing a shared renderer feature affects every RP pointing to it; duplicating only RP is not enough for SSAO. Test branch uses scene-owned P07 RP and P04 renderer; the original PC and Mobile assets remain independent. Use runtime QA toggles only in Development and restore after test. Never ship an uncapped test tool.

### Exact comparison (serialized main vs selected prototype)
| Setting / Inspector location | Main Mobile | Main PC | Final test PC (P07) | Action for new levels |
|---|---|---|---|---|
| Quality default for Windows | Yes | Excluded | PC included, selected | choose intended tier |
| Render Scale (Quality) | 1 | 1 | 1 | keep 1 for fair test |
| HDR (Quality) | Off | On | On | mobile test separately |
| MSAA (Quality) | Off (1 sample) | Off | 2x | only if edges need |
| Depth Texture (Rendering) | Off asset | On | On | camera may override; needed effects |
| Opaque Texture | Off | On | On, downsampling 1 | water/refraction uses it; inspect |
| Rendering Path (Renderer) | Forward+ | Forward+ | Forward+ | preserve if GRD supported |
| SRP Batcher | On | On | On | leave enabled |
| GPU Resident Drawer | InstancedDrawing | Disabled | InstancedDrawing | PC first test enable |
| GPU occlusion culling | Off | Off | Off | don't enable blindly |
| Light Probe System | Legacy | Legacy | APV | choose only after shader/bake/device test |
| Main shadows | On | On | On | keep depth/readability |
| Shadow Distance | 160 | 50 | 120 | use shortest safe camera coverage |
| Main Shadow Atlas | 512 | 2048 | 2048 | PC already 2048; not a main saving |
| Cascades | 1 | 4 | 2 | PC candidate 2; mobile 1 already |
| Soft shadows | Off | On High | On High | test lower on mobile |
| Additional lights / limit | 2 | 4 | 8 | not a required increase |
| Additional shadow support | Off | On | On, actual local casters0 | disable on nonessential lights |
| LOD bias (Quality) | 1 | 2 | 2.5 | don't raise blindly |
| SSAO | No feature | Full resolution | Half resolution | PC downsample; mobile not needed by default |
| Texture mipmap streaming | Off | Off | Off | memory test separately |
| VSync | 0 | 0 | 0, profiling uncapped | release cap separately |

Files: `Assets/Settings/Mobile_RPAsset.asset`, `Mobile_Renderer.asset`, `PC_RPAsset.asset`, `PC_Renderer.asset`, `Custom_Mobile_RPAssett.asset`; `ProjectSettings/QualitySettings.asset`, `GraphicsSettings.asset`. Final assets under `Assets/_Game/LightingExperiments/AuthoredCourse/SceneOptimizations/`: P02_PC_RPAsset_TwoCascades_Authored.asset, P03_PC_RPAsset_TwoCascades_2048Atlas_Authored.asset, P04_PC_RPAsset_HalfResolutionSSAO_Authored.asset + P04_PC_Renderer_HalfResolutionSSAO_Authored.asset, P07_PC_RPAsset_MSAA2_Authored.asset. Assigned through AuthoredCourseRuntimeQualityOverride on AuthoredCourseDevStartController in prototype only. Current main PC already has 2048, no MSAA, shorter shadows; the experimental predecessor 120/4096/4/4x is different.

## Step 1 — GPU Resident Drawer (GRD)
Select target RP asset > Rendering > GPU Resident Drawer > Instanced Drawing. Verify Renderer uses Forward+, SRP Batcher enabled, and compatible shader variants. Check actual GRD enabled in live Unity and Frame Debugger/Rendering Debugger. Avoid per-instance materials via renderer.material, unique materials and unnecessary material property overrides; compatibility depends on shader, renderer and API, not every object joins. Test with and without and compare. Main Mobile already serialized on; main PC off. Prototype P07 on. GPU occlusion off kept; do not assume enabling occlusion helps dense moving foliage.

[EDITOR-DRAWS] Same frozen Spring camera On 540 draws/242 SetPass, Off1264/492, restored540/242 (57.3% fewer draws, 50.8% fewer SetPass). Fall On488/211, Off1106/444, restored488/211 (55.9%, 52.5%). Tris comparable, not identical. Not a 57% GPU-ms reduction. This is a very high priority for actual PC quality if currently off; diagnose CPU submission and material incompatibility. 
![Native GRD on-off-on comparison](Images/06_GRD_Comparison.jpg)

## Step 2 — Main shadows
Select RP > Lighting > Shadows. Keep directional shadows; tune Distance first based on near/mid/far camera (far clip200, follow8–10, jumps). Compare PC four cascades to two (split .25); shadow distance50 in current main PC is already shorter than test120. Do not raise simply for speed. Mobile160 with 512/one cascade may be too long/soft-detail trade; test 80/100/120, not blindly assume better. Atlas 4096→2048 is a 75% reduction in shadow atlas texel count, **not** 75% GPU or total memory savings. Current main PC already 2048, Mobile512. Two cascades reduces shadow partitions and repeated caster submissions; keep high visible detail. Bias test PC depth .1/normal .5, mobile depth1/normal1; inspect acne and detached shadows. Keep soft shadows only where needed. Don't remove all canopy shadows.

![4 vs 2 cascades historical test](Images/07_Cascades.jpg)
![Shadow atlas historical screenshots](Images/08_Atlas.jpg)

[PLAYER-MS historical Nov10 PC scene, RTX3060 DX12 1080p baseline GPU7.5745ms, independent one-at-a-time]:
- Distance120→80: 7.0687ms, saving .5058ms (6.7%). 120→40: 6.1379, saving1.4366ms (19.0%).
- Cascades4→2: 5.8051, saving1.7694ms (23.4%).
- Atlas4096→2048: 5.8368, saving1.7377ms (22.9%); 1024: 5.0975, saving2.477ms (32.7%) but rejected visual loss.
- Sun shadows Off: 3.3966, saving4.1779ms (55.2%); rejected scene depth loss.
Each uses original high-cost baseline, not current main, not additive. P02 actual authored Spring 512→420 draws, 0.445% significant pixels; Fall ~465→390; LateSwamp ~470→355. P03 2048 Spring .61133% pixels vs4096; 1024 3.4058%, rejected. No individually measured current P07 GPU-ms delta for these exact same scene changes.

## Step 3 — SSAO
Select **Renderer Data**, not Volume Profile. PC_Renderer > Renderer Features > Screen Space Ambient Occlusion. Test setting: Active; Blue Noise; Source Depth Normals; Downsample On (half); After Opaque Off; sample Medium 8, blur High bilateral, intensity .4, direct lighting strength .25, radius .3, falloff100. This is a renderer feature, not a Volume. Main PC full-resolution same core settings; Mobile no SSAO. Keep DepthNormals compatibility on custom shader. Half width and height = approximately quarter pixel work for affected AO textures, but depth normals, full-screen upsample and other passes remain. Do not promise 4x faster frame. 
![Full vs half SSAO](Images/09_SSAO.jpg)

[VISUAL] Spring .041897%, Fall .035310%, LateSwamp .008169% significant RGB change. Draws essentially same. Low4 samples and Gaussian blur also tried; kept 8/high. Historical [PLAYER-MS] full SSAO Off saved2.5436ms (7.5745→5.0309), not the half-resolution savings. Exact half-resolution GPU ms not isolated. Test main PC full→half, then Low only if movement remains clean; Mobile no feature already.

## Step 4 — AA, HDR, texture copies
URP asset MSAA controls geometry multisampling; camera Universal Additional Camera Data > Anti-aliasing FXAA (post) is separate. Test 4x→2x with high FXAA, retained edges. 1x/Off trial not selected. Historical GPU 4→2 saved .2017ms (2.7%); 4→Off .3963ms (5.2%). Main already Off; adding 2x may cost rather than save. Compare high-frequency grass, motion shimmer. HDR Off saved only .0123ms (.2%) in old test; keep artistic bloom range for PC, profile mobile. 4x to2x reduces sample storage for MSAA attachments, not all GPU costs. 
![4x vs2x MSAA](Images/12_AA.jpg)

Depth texture and opaque texture: don't disable in a project whose soft particles, water, volumetric depth and SSAO need them; inspect actual camera overrides. Main camera requires depth On, opaque Use Pipeline Settings; Mobile URP asset flags don't tell whole story. Test independently only with screenshots. Render scale .8 reduces pixel count to64% of native (theory), but changes clarity and is not a native1080p optimization. Only evaluate separate device preset. LOD bias1.5 historical7.425 vs7.5745 saves .1495ms (2%); current test keeps2.5 for look. No blanket asset texture limit change was adopted. 

## Step 5 — Combined and validation
P08 matched same authored geometry and camera, original experimental quality vs P07/P05: Spring514→421 draws, Fall464→388, LateSwamp469→355 (18.1%,16.4%,24.3%). These are Editor submissions, not FPS or main-vs-test. Significant screenshot differences2.99/1.20/1.39%. Save separate preset with named asset, keep old preset for rollback. Reopen and Play-test actual pipeline. See chapter07 for final real standalone numbers and historical delta ledger. 
