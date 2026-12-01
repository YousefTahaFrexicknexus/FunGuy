# 04 — Post-processing, materials, water, fog and shafts
[Back to handbook](README.md)

## 1. Global Volume and actual runtime profile
Current main uses Other.prefab > Post-Processing Volume and PostProcessingPlatformController.cs. Global weight .436, priority0. Inspect assigned mobile/PC/default references; desktop selects PC_PP_Profile even if Quality uses Mobile URP. Paths:
`Assets/Toon Fantasy Nature/Post Processing/Used profiles/PC_PP_Profile.asset` and `Mobile_PP_Profile.asset`.
The raw serialized current-main profiles are below. Values after Volume interpolation/defaults may differ. Use active Game Camera Rendering Debugger or native VolumeManager stack to inspect effective values; a selected profile in Edit Mode is not proof that it is active. The PC test retained the original global beauty baseline and added local overrides, rather than recolor all levels.

| Override | Main PC raw | Main Mobile raw | Selected test effective / action |
|---|---|---|---|
| Bloom intensity |1.35|.85|.786 Spring/Fall; .72 Swamp |
| Bloom threshold |.85|.625|.3847 Spring/Fall; .46 Swamp |
| Bloom scatter |1|.6|.718 in sampled final stack |
| Bloom downscale |Half|Half|Quarter |
| Bloom max iterations |6|6|6 retained |
| High quality filtering |Off|not overridden|Keep off unless clearly needed |
| Color Lookup |Day LUT contribution1|same|Keep global TFF_LUT_Day_1 baseline |
| Vignette |.385, smoothness .2|same|Retained effective .385/.2 |
| Tonemapping |None|None|None |
| Chromatic aberration |.1|.1|Original retained |
| Color adjustments |Exposure0, contrast0, sat0, hue0|same|Local biome values below |
| White balance |0/0|0/0|Local biome values below |
| Depth of field |None|not in raw mobile|Off |
| Motion blur |Intensity0|not in raw mobile|Off |
| Film grain |Intensity0|not in raw mobile|Off |
| Panini / lens distortion / screen flare |Zero effective intensity/distance|same|Retain inactive effect |
| ShadowsMidtonesHighlights / ChannelMixer / LiftGammaGain / SplitToning |Neutral|Neutral|Do not stack redundant grading |
| ProbeVolumesOptions |Bias .05/.1, noise .1, leak reduction2|same|APV only relevant when enabled |

Use actual Volume override toggles. An active component with zero intensity may not execute a pass; don't claim deleting neutral components saves GPU. Use Rendering Debugger and Frame Debugger. If the game looks different on mobile and PC, first check HDR, shader, URP and runtime-selected profiles.

## 2. Bloom and tone mapping — retain the look at lower resolution
Select a Volume Profile (create copy in your level-specific folder), Bloom > Downscale > Quarter. In test, this is an isolated global Volume P05_BloomQuarter_Authored on the dev controller, priority110, weight1, only the downscale parameter overridden. Thus biome blending and original threshold/intensity preserved. Quarter width/height instead of Half: one quarter as many pixels for first bloom level (theory; total frame not four times faster). Downscale changes are render-target/filter cost, whereas changing intensity/threshold changes image, not guaranteed processing cost.

![Half and Quarter bloom actual view](Images/10_Bloom.jpg)

P05 [VISUAL] quarter Bloom significant pixel changes Spring1.661%, Fall1.090%, Late Swamp.982%; selected. Spring intensity x.8 tested and rejected as unnecessary; threshold +.15 changes38.103% of pixels and alters desired glow, rejected. Neutral tonemap changed34.221%, ACES99.994%, darker water/foreground and color changes, rejected. Keep None in this specific stylized game; ACES is not generally bad. No isolated measured GPU-ms for quarter Bloom; quantify in new level with actual same-camera A/B.
![None vs rejected ACES](Images/11_Tonemap.jpg)

## 3. Local grade volumes for distinct biomes
1. Create empty grade parent. Add Volume, mode Local; BoxCollider (isTrigger as appropriate for local bounds; exclude from gameplay collision), layer included in actual camera Volume Layer Mask (prototype Default). Create profile per biome; override only Color Adjustments and White Balance and intended Bloom values.
2. Extend volumes laterally and vertically enough to cover any reachable jump. Test camera/trigger behavior: actual Game Camera Volume Trigger = player's CameraFollowTarget in prototype. Use a stable follow target so FOV/camera movement doesn't abruptly pump grades; verify before/after jumps.
3. Priority higher than global; blend distance55m, weight1. Prototype X −100..100, Y −98..122, Z intervals below. Scale to your levels, not universal length. Choose intentional priority hierarchy when boxes overlap. Local Volume grading is not additional realtime lights or local APV scenario.

| Biome | Priority | Exposure | Contrast | Saturation | Temperature | Tint | Bloom intensity / threshold |
|---|---:|---:|---:|---:|---:|---:|---|
| Spring |10|+.04|+2|+5|+3|-1|.786 / .3847 (global baseline) |
| Swamp |8|-.045|+2.5|-3|-3|-1|.72 / .46 |
| Fall |9|+.015|+3|-2|+5|+1|.786 / .3847 |

Test profiles `Assets/_Game/LightingExperiments/AuthoredCourse/Profiles/V04_Spring_LocalGrade.asset`, V05_Swamp_LocalGrade.asset, V06_Fall_LocalGrade.asset. Route Swamp0–480, Spring480–1120, Fall1120–1600, Spring connector1600–1760, Swamp1760–2240, Spring finale2240–2400. Each local Volume weight1, blend55m. Keep sky, LUT, shadows and underlying materials consistent. Sample grades every few meters and at jump heights. Our 3,603 sample sweep Z0–2400 step2 at Y0/12/40 had zero same-Z height change for tested grade fields. Actual moving boundary QA still needed for a different level.
![Before and after Spring boundary at separate READY views (not exact pixel A/B)](Images/16_Biome_Transition.jpg)

## 4. Material look — make vegetation, ground and water work together
Duplicate materials/textures into your new level-specific art folder. Keep original shared atlas/material unchanged; don't use one per object, reuse a small number for the biome. In prefab or selected scene instances, replace only the correct material slot. Preserve original shader keywords/texture alpha/cutout, wind, normal map and shadow behavior; verify batching.

**Vegetation atlas (D07):** create recolored copy of source 2048×2048 atlas, preserve alpha and non-green accents/trunks. Actual Spring_Vegetation_Atlas_EmeraldGold.png in Textures; imported DXT5, sRGB, Repeat, no mipmaps matching then-source class (not a blanket recommendation; test mipmaps for shimmer/distance). Material Materials/TFF_Atlas_Vegetation_SpringTrial.mat uses _TextureSample copy, original _TextureRamp TFF_Toon_Ramp_1B. Applied 347 slots across Spring segments4–6. Ramp-only tint was negligible; atlas recolor visibly richer emerald shade and warm leaf tips. 32.11% pixels >=8/255 in historical comparison; not performance savings.

**Matte grass/moss (D08):** TFF_Grass_Patch_SpringTrial.mat applied96 slots in segments5–6. _Color1(.405,.535,.335), _Color2(.160,.292,.162), _Color1Level .38, Highlights0. Keep original toon/wind and cutout. No stone/rock specular rewrite.

**River (D08):** TFF_Water_SpringTrial.mat applied2 Spring slots. Deep(.095,.260,.300), shallow(.180,.530,.600); Fresnel .60→.46, reflection opacity1→.82, toon reflection scale5→7, cutoff.40→.46, foam hardness.123→.23, foam opacity1→.83. Preserve waves, colliders and tags. Opacity .55, opacity depth17, shallow depth4. Existing main material path Assets/_Game/Material/Water/TFF_Water_01A 1x2.mat. Shader Toon/TFF_ToonWater, transparent queue3000. General water opacity .55→.65 test changed11.39% significant pixels and rejected. A reduction in opacity doesn't automatically reduce transparent overdraw; geometry coverage, shader complexity and layers matter. D08 combined grass/water visual change39.09% significant pixels. 
![Final Swamp actual 1080p](Images/03_Final_Swamp.jpg)
![Final Fall actual 1080p](Images/02_Final_Fall.jpg)

## 5. Atmosphere and fog
Prototype built-in RenderSettings.fog disabled. Existing large transparent Fog MeshRenderer uses SimpleFog URP Particles/Unlit queue2999, RGBA(.522,.765,.816,.7843137), soft particle fade30/100, follow TransformMimic offset(0,200,250). It covers a lot of the screen; inspect transparent pass and depth. Reducing global alpha20% changed10.713% significant pixels but no proven GPU saving. Raising follow offset8 had negligible effect, rejected. Keep overall haze, reveal important landmark.

Finale-only fade: on existing Fog mesh add a small scene-local progress-based fade, driven by player's world Z (not time); smoothstep multiplier from1→.65 between Z2240 and Z2280. Script AuthoredCourseFinaleFogFade.cs under Scripts, MaterialPropertyBlock sets _BaseColor alpha (.5098039 final) without modifying shared material. When player returns earlier or script disabled restore original. Ensure one owner of MPB. Test reset, reverse/teleport and approach. Our chosen .65 made terminal doorway more visible, preserves haze; no GPU-ms claim.
![Finale visibility exact camera test](Images/13_Finale_Fog.jpg)

## 6. Volumetric shafts: place one intentional reveal
Create a bounded mesh volume with appropriate raymarch/depth-aware shader, transparent sorting, depth support; don't use a fullscreen effect for every biome. Existing Spring shaft `SpringVolumetricShaft_Z821`, pos(-1,17.5,821), scale(16,34,22), Z rotation12.35, material Materials/VolumetricSunShaft_SpringTrial.mat, warm tint(1,.87,.66), intensity.8, density.064, edgeFade.35, scatter.31, range60, queue2990. Three separate lightweight decorative additive side beams Z834/863/900 queue3025; not raymarch volume copies. Test foreground trunks occlude shafts, landing pads readable, sky/river don't look detached. Keep volume away from camera if artistic; test high occupancy and overlapping views. 
AuthoredCourseShaftQuality component exposes Off (disable renderer), Low8 samples, Medium16 default via MPB; no duplicate material. Off affects raymarched shaft only, decorative beams remain. Low vs Medium selected static image changed3.46% significant pixels; Off37.24%. 
![Actual shaft quality A/B](Images/15_Shaft_Quality.jpg)
[PLAYER-MS] Corrected ordinary runs measured Medium-Off .26–.45ms; Low saves .18–.20ms. Final stress same high-occupancy camera One4.808, Two5.638, Three6.416, Off4.095 GPU median; bracketed one-off .776ms. P95 6.824/7.889/8.763 for1/2/3. No linear extrapolation. Added Fall and LateSwamp candidate shafts at different poses changed 0/0.025/0/4.266% significant pixels; no meaningful landing improvement. Reject extra volumes. Three coincident shafts washed foreground. 
![Actual zero/one/two/three shaft standalone screenshots](Images/14_Shafts.jpg)

**For new levels:** author one focal reveal per meaningful region, not one per block. Use cheaper stylized additive beam if it meets art goal, verify occlusion and blending; never claim no cost. Benchmark real camera, keep the current sample settings only if suitable for target hardware. Sources: Phase6 D04–D09, Phase7 S01–S12, Phase9 V01–V08, Phase11 P05–P09, Phase12 X01–X06, final stress report.
