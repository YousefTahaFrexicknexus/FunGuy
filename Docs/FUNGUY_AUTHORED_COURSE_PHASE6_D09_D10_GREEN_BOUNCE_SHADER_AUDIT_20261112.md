# FunGuy — Phase 6 D09/D10 Green bounce comparison and shader-lighting audit

**Date:** 2026-11-12 · **Branch:** `Test-Great-Look` · **Saved test scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`.

**Status:** **D09 PARTIAL** (real baked-green-bounce A/B cannot yet be validated in this scene); **D10 complete as a controlled light-path/negative-GI audit**. No new lights or shader controls remain in the saved test scene; all visible Spring foliage, grass, water, sunlight and shadows from D04–D08 remain.

## D09 — three approaches, honest evidence

### 1. Current saved authored Spring tint — baseline winner for now

The existing scene already uses independent emerald/yellow-green vegetation atlas (347 Spring renderer slots), muted matte grass (96), deep teal controlled-reflection water (2), four widened Aspen canopy roots and three stylized warm sunbeams. It keeps neutral rock and the moving frog distinct from saturated green foliage. Source vegetation and terrain prefabs remain unchanged.

This is a **direct material color treatment**; there is no new per-pixel additional light or light bake. The independent 2048² DXT5 vegetation atlas plausibly costs roughly **4 MiB** when resident (inference from format and size, *not actual measured GPU allocation*), plus independent material state/possible batching differences.

### 2. Short-range realtime shadowless green bounce — tested and rejected

At the frozen camera following the **actual right-moving motor** `MushroomRunnerPlayer` near **(X5.627,Y2.867,Z813.028)**, we tested a temporary realtime Point light at (4.0,4.0,815.6), RGB (0.44,0.82,0.56), intensity **1.35**, range **19**, **shadows off**, rendering-light layer1. Matched screenshots under the same PC post-processing and user's sun `(77.647438,90,90)`.

- **Only 0.189% of the 765×499 frame** changed by >=12 levels in any RGB channel.
- Runner/path ROI (x306–436,y214–349): reference brightness **64.53**, light **65.00**; only **0.063% of ROI pixels** changed >=12.
- Neutral right rock-bank ROI (x497–696,y184–419): **140.68→140.92** brightness; **0.019% of ROI pixels** changed >=12.
- Landing-pad ROI: **100.70→101.63**.
- The tiny effect does not justify a new realtime light, even without extra shadow-map cost. Lighting work does have a per-light/fragment impact in principle, but **no valid per-frame GPU impact was measured**, so no numerical GPU cost is asserted.

Evidence: `work/authored-course-phase6-20261112/D09_bounce_20261112/D09_green_light_sidebyside.png` and `D09_moving_runner_neutral_bank_metrics.json`.

### 3. Uniform green ambient fallback — visual stand-in, NOT baked GI, rejected

The saved scene has **0 lightmaps, no active LightProbes** and `RenderSettings.ambientMode=Skybox`; the player uses `BlendProbes` but that alone does not mean it samples an actual baked probe. Historical `Docs/FUNGUY_FULL_COURSE_BAKED_LIGHTING_QA_20261110.md` documents earlier probe host / hybrid experiments, including an initial invalid runtime 0-probe state and suspect later sky-dominated game-camera captures. Those results **cannot** serve as a comparable baked-green-bounce test for this current scene.

Instead, explicitly **labeled as UNBAKED** and used for a quick visual scale check, we temporarily switched ambient to `Flat` with RGB (0.29,0.48,0.37), retaining current warm sun. This affected **15.621%** of the matched image >=12 RGB, but the broad color shift was not localized:
- Neutral right bank changed **23.46%** of ROI pixels and brightness **140.68→138.57**.
- Left reeds/rock changed **27.71%** and brightness **62.88→59.72**.
- Frog/path became cooler, and the intended warm neutral stone/forest-dark contrast looked less natural.

This alternative **does not simulate baked GI correctly** (no spatially varying indirect light, probes, occlusion or bounce color field) and was rejected. Saved scene `Skybox` ambient mode/color/intensity were restored exactly.

Evidence: `D09_ambient_fallback_AB.png`, `D09_saved_ambient_parameters.csv` and `D09_moving_runner_neutral_bank_metrics.json`.

### D09 decision / outstanding

**Keep the currently saved authored Spring color treatment, zero added shadowless green fill, unchanged skybox ambient, and no unverified baked GI.** It offers the best currently *visually verified* frog/neutral-bank separation with no incremental realtime light. This is a **provisional** choice, not a matched three-way validated bake.

**D09 completion check not yet satisfied for the baked candidate**: a real baked/probe-driven green bounce with correct actual runner Light Probe sampling in the authored prototype, moving camera and measured memory/GPU impact would need a separate isolated bake and validated probe setup. Do not mark D09 checked merely based on historical artifacts or the flat ambient stand-in.

| Approach | Scene visuals | Incremental rendering/runtime cost | Setup risk / verification |
|---|---|---|---|
| Current authored materials | Clear, consistent emerald leaves and neutral rock / frog | No additional realtime light; independent DXT5 texture + material, memory/batching not profiled | Implemented in scene and confirmed in moving camera |
| Temporary shadowless green Point light | Extremely weak visible change (0.19% frame) | One additional real-time light, no shadows; actual GPU cost unknown | Tested and rejected, no saved change |
| Temporary flat green ambient | Wide, unlocalized tint; decreased neutral bank contrast | No additional scene light, but different ambient lighting; GPU cost unknown | Tested and rejected; **not baked bounce** |
| True baked / probe green bounce | Not available in the current prototype | Potential lightmap/probe memory and disk size; bake/loading/streaming cost dependent on implementation | **NOT TESTED**; source project historical probe issues; D09 remains pending |

## D10 — actual Lit, outline toon, toon vegetation, and water light-path controls

We created **temporary render-only, collider-disabled spheres** in the *same frozen physical moving-runner view*, bound to an ordinary URP Lit material, source Toon Outline material, Spring Toon Vegetation material, and Spring Toon Water material. We used a stronger **shadowless** local Point RGB (0.54,0.92,0.58), intensity 2.2, range21, and captured matched light on/off views with original PC post-processing. Objects were Play Mode only and deleted.

The complete 765×499 screen changed **0.719%** by >=12 channels. Each control's approximately 48×48 screen crop changed by >=12:

| Material control | Pixels changed >=12 within local crop | Result |
|---|---:|---|
| URP Lit neutral sphere | **0.69%** | Local light response exists, weak at this angle/exposure |
| `Toon/TFF_CustomToonOutline` | **39.54%** | Stronger local-light response visible on toon outline/atlas |
| `Toon/TFF_CustomToonVegetation` | **0.52%** | Barely responds from this test pose |
| `Toon/TFF_ToonWater` | **0.00%** | No noticeable local-light response on the test sphere |

These are *screen crop* estimates including surrounding pixels, not normalized shader radiometry or proof of missing internal functions.

Read-only shader inspection:
- The two custom ToonOutline/Vegetation shader sources contain `#pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS`, `_CLUSTER_LIGHT_LOOP`, `_LIGHT_LAYERS`, `GetAdditionalLightsCount/GetAdditionalLight` and indirect `SAMPLE_GI / SampleSH` paths. They are *coded* to handle additional lights/indirect data; the render results demonstrate material- and angle-dependent contributions, **not necessarily a stripped shader variant**.
- Water `TFF_ToonWater.shader` exposes its own view-angle Fresnel, scrolling reflection, foam and depth terms, but the inspected source did not expose the corresponding URP `GetAdditionalLight` or probe `SAMPLE_GI` code. Its custom reflections should not be mistaken for realtime GI.
- Actual Spring segment5 `WaterBlock` material `_ReflectionsOpacity` temporarily switched **0.82→0.00** on a Play-only copy (original material intact). Across the current camera the effect was **0.062%** of screen pixels >=12, i.e., limited *visible reflection coverage at this pose*; this **does not** prove that reflections are globally nonfunctional.
- The production PC URP asset currently selects Forward+ with per-pixel additional lights enabled, 8-per-object cap, traditional probe system; no source renderer/URP changes were made.
- True *baked* indirect-lighting comparison is still unavailable because current prototype's LightmapSettings has 0 maps and no active probes. The existing skybox ambient source and temporary *flat ambient* trial are not evidence of baked GI.

Evidence: `work/authored-course-phase6-20261112/D09_bounce_20261112/D10_Lit_Toon_Water_AB.png`, `D10_shader_control_local_metrics.json`, `D10_water_reflection_AB.png`, and `D09_ambient_fallback_AB.png`.

## Clean exit / safeguards

- Original water material and renderer restored, temporary green Point light/control sphere group removed, source skybox ambient intensity/color/mode restored and current user-saved sun `(77.647438,90,90)` unchanged.
- Unity left **Play Mode**; saved authored scene `.unity`, source `Other.prefab` and prototype-owned terrain material SHA256 each match the **before-D09** checkpoint exactly.
- The currently saved visible scene changes from D04–D08 remain; no additional light, shader control or global tint was saved.
- No editor restart, player build, material or production quality mutation, or Git commit.

**Next independent work:** D11 real-speed Spring gameplay camera readability review under the most recent D07–D08 material changes. D09 baked GI comparison remains open pending isolated true bake and verified probes / measurement. D10 is a completed shader-path diagnosis, **not** a baked-lightmap proof.
