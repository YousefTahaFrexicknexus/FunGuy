# FunGuy — Authored Course Phase 0 Baseline and Dependencies

**Date:** 2026-11-11 · **Project:** `D:/Work/FunGuy` · **Branch:** `Test-Great-Look` at `7bfce2e` before this audit.

**Scope and evidence types.** This is Phase 0 *discovery*, not an implemented fixed course. Evidence combines Unity Editor source/asset inspection, temporary Editor Play Mode observations, controlled staged gameplay-camera frames, and **archived** 2026-11-10 Windows-player benchmarks. Do not equate staged views, short launch tests, or historical player timings with continuous new-prototype gameplay. No Windows player build, new bake, production quality change, scene save, or source code edits were performed.

## Runtime light, Volume stack, and scene loading (B06)

- In original `Assets/_Game/Scenes/MushroomRunnerGameplay.unity`, the scene-level `Directional Light` is inactive; do **not** use its saved rotation/intensity as the effective sun.
- The enabled `Directional Light` from `Assets/_Game/Prefab/Environment/Other.prefab` is the active `RenderSettings.sun` in Play Mode: intensity **2.0**, warm amber color, rotation **X90°, Y0°, Z0°**, soft realtime shadows at **0.35** strength. Other inspected point lights were inactive/zero intensity.
- `Other.prefab` holds one active global `Post-Processing Volume`: **priority 0, weight 0.436, blend distance 0**. In Edit Mode its serialized shared profile is `Mobile_PP_Profile`. `PostProcessingPlatformController.Awake` switches to `PC_PP_Profile` on Editor/Windows, **confirmed in Play Mode**: `Assets/Toon Fantasy Nature/Post Processing/Used profiles/PC_PP_Profile.asset`.
- The gameplay Camera's URP Volume layer mask includes layer 0; post-processing is enabled. Effective sampled Volume stack in the running Editor: Bloom **active/intensity ~0.786**, ColorAdjustments exposure **0** and saturation **0**, Tonemapping **None** at the inspected moment. There was **one active scene Volume** at that instant, though pipeline defaults still layer underneath.
- Menu-to-game handoff uses `FunGuySceneLoadingTransition` with `SceneManager.LoadSceneAsync(..., Single)`, then `RunFlowCoordinator` stages/warmups world and marks readiness. The existing hybrid-lighting additive loader is a **separate development experiment**, not the scene's baseline loading mode.

## Quality and rendering control conditions (B02/B03/B09)

| Category | Verified starting value |
|---|---|
| Editor / URP | Unity **6000.3.9f1**, URP **17.3.0** |
| Quality | Windows Standalone default **PC**; Windows player prior test **DirectX12**, RTX 3060 |
| Resolution / render scale | Previous player **1920×1080** at native **1.0**; active Editor PC render scale **1.0** |
| Render path | URP **Forward+**, HDR on, **4× MSAA** |
| Shadows | Main-light atlas **4096**, distance **120**, **4 cascades** |
| Rendering | SRP Batcher on, GPU Resident Drawer enabled, renderer SSAO active, depth and opaque textures on |
| Probes | Production uses traditional Light Probes; **APV off**, APV GPU/disk streaming off |
| Measurement | Renderer baseline from `Assets/Settings/PC_RPAsset.asset`, `PC_Renderer.asset`, `ProjectSettings/QualitySettings.asset`; live PC tier also checked in Unity Play Mode |

### Archived Windows-PC frame-time baseline (not freshly measured on authored prototype)

FrameTimingManager CSV `C:/Users/USER/AppData/LocalLow/One More Game/FunGuy/FunGuyProfiling/20261110-103448/frame-timing-gpu.csv`, filtered to `MushroomRunnerGameplay`, PC 120/4096/4 shadows, 4×MSAA, SSAO/HDR enabled and render scale 1.000. Stationary `ab_case=-1`/`manual` samples at **player Z=-0.40**, no moving Z:

| Measure | CPU frame ms | GPU frame ms |
|---|---:|---:|
| Valid/frame rows | 33,858 rows | 33,780 valid GPU samples |
| p50 | 7.600 | 7.549 |
| p95 | 8.802 | 8.731 |
| p99 | 9.445 | 9.308 |
| Over 16.7 ms | 4 frames | 0 valid frames |
| Maximum recorded | 48.175 | 10.122 |

Additional archived `20261110-233106` PC baseline-settings window spans player Z **-2.84 to 1117.72** (not a fixed-view A/B): 19,597 rows/19,457 valid GPU, CPU p50/p95/p99 **8.239/10.750/12.163 ms**, GPU **7.977/10.437/11.769 ms**, CPU/GPU frames over 16.7 ms **22/5**. It can indicate mixed traversal spikes, **not** a same-pose comparison and **not** complete course traversal. First-use/activation spike notes are in `Docs/FUNGUY_CPU_PROFILING_20261109.md`; do not ascribe them all to rendering.

Memory reference: `Docs/FUNGUY_RUNTIME_FIXES_AND_MEMORY_AUDIT_20261109.md` recorded ~**492.7 MiB tracked Unity native-object memory** during each of two short **Editor** Play snapshots. This is **not** total Windows-player RSS, native allocator memory or GPU VRAM. Prior RTX3060 12,113 MB and machine 31,849 MB are hardware capacities, **not memory use**. Valid peak player RAM and peak GPU VRAM **are unavailable** from this Phase 0 evidence; measure them during Phase 5 L01 and Phase 13 H07. All new-prototype timings remain pending.

## Gameplay camera and framing (B07)

- Cinemachine Brain on `Camera`, virtual camera `CinemachineCamera` follows and looks at `CameraFollowTarget`. `SlingShotCamera` is enabled during the hammock view; after a launch `GameplayManager.OnSlingShotLaunched` activates the normal Camera and disables the SlingShotCamera's GameObject; reset restores the launch view.
- Serialized `CinemachineThirdPersonFollow`: camera distance **8** normal, shoulder offset **(0.5,1.5,0)**, XYZ damping **(0.1,0.5,0.3)**. `CinemachineRotationComposer` target offset **(0,0,6.75)**, damping **(0.5,0.5)**. `CinemachineBrain` default blend about **2 sec**.
- Speed effect normal FOV **70°**, maximum **90°**, speed effect range **5–25**, normal follow distance **8**→**10**, maximum camera shake/noise amplitude **0.35** (frequency **1.5**). Actual speed-dependent lens can vary in Play Mode.
- Play Mode observed initial active launcher view (player approx **(0,14.254,-0.423)**, SlingShotCamera FOV **85.93°**, normal Camera disabled). A short, real Rigidbody/motor launch via existing `HammockSlingshot.LaunchImmediately` observed player around **(-0.154,8.024,22.106)** and normal Camera at **(0.41,14.12,12.19)**, rotation approximately **(16.23°,358.07°,0°)** and FOV **79.7°**. Subsequent natural death/reset returned player to near original pose and restored launch camera.
- These confirm the launch/normal/reset camera paths. **Full lateral steering, highest/lowest *actual* normal jumps and continuous full-speed viewing envelope remain C01/C02**, not proved by synthetic poses.

## Screenshots: 12 controlled staged views, not real traversals (B08)

Files: `work/authored-course-phase0-20261111/captures/phase0-{swamp,spring,fall}-{approach,apex,landing,dense}-staged.png`. Unity MCP captured the normal gameplay `Camera` using deliberately positioned **static viewpoints** with original 15 environment blocks staged temporarily in Play Mode, **not actual player movement or intended landing physics**.

| Biome | Approach XYZ / pitch | Apex-height XYZ / pitch | Landing-height XYZ / pitch | Dense XYZ / pitch |
|---|---|---|---|---|
| Swamp | (0,11,65) / 20° | (0,16,117) / 16° | (0,10,200) / 20° | (2,11,350) / 19° |
| Spring | (0,11,590) / 20° | (0,16,670) / 16° | (0,10,750) / 20° | (3,11,930) / 19° |
| Fall | (0,11,1170) / 20° | (0,16,1340) / 16° | (0,10,1480) / 20° | (3,11,1610) / 19° |

All positions are **camera world coordinates**, not player spawn locations. Yaw was 0° for staged captures, quality PC, scale 1.0, normal static lens nominally 70°; exact resolved speed-dependent FOV during each snapshot was **not individually logged**. Separate `phase0-launch-hammock.png` and `phase0-swamp-launch-jump-natural.png` show a short real launch but **not** dense/spring/fall play. Manifest with paths and checksums: `work/authored-course-phase0-20261111/phase0_capture_manifest.csv`. Generated `phase0_staged_camera_contact_sheet.png` at the work folder. All twelve file bytes verified (>10KB), nonblank by Pillow luminance variance and unique hashes. Visual gameplay readability **still requires Phase 1 moving-run review**.

## Full source BlockData route (B11)

Inspected `SerializedObject(BlockSpawner)` in Unity and independently cross-checked the scene's 15 GUIDs against exact BlockData and prefab .meta sources in `work/authored-course-phase0-20261111/phase0_course_inventory.tsv`. Each entry length **160**, none null, 15 placements/14 distinct source prefabs, sequence starts Z0 and ends Z2400. The finite spawner caps gameplay at **Z2360**, preserving the whole final block. Reused prefab at **indices 10 and 14**:

| Index | World Z | Biome group | Exact linked source prefab file |
|---:|---:|---|---|
| 0 | 0–160 | early swamp | `Block_1_1 - FantasyForrest Easy.prefab` |
| 1 | 160–320 | early swamp | `Block_1_2 - FantasyForrest Easy.prefab` |
| 2 | 320–480 | early swamp | `Block_1_3- FantasyForrest Easy.prefab` |
| 3 | 480–640 | spring | `Block_1_1 - FantasyForrest.prefab` |
| 4 | 640–800 | spring | `Block_1_2 - FantasyForrest.prefab` |
| 5 | 800–960 | spring | `Block_1_3- FantasyForrest.prefab` |
| 6 | 960–1120 | spring | `Block_1_4- FantasyForrest 1.prefab` |
| 7 | 1120–1280 | fall/connector | `Block_1_1 - FantasyForrest.prefab` |
| 8 | 1280–1440 | fall/connector | `Block_1_2 - FantasyForrest.prefab` |
| 9 | 1440–1600 | fall/connector | `Block_1_3- FantasyForrest.prefab` |
| 10 | 1600–1760 | fall/connector | `Block_1_4- FantasyForrest 2.prefab` |
| 11 | 1760–1920 | late swamp | `Block_1_1 - FantasyForrest.prefab` |
| 12 | 1920–2080 | late swamp | `Block_1_2 - FantasyForrest.prefab` |
| 13 | 2080–2240 | late swamp | `Block_1_3- FantasyForrest.prefab` |
| 14 | 2240–2400 | late swamp | `Block_1_4- FantasyForrest 2.prefab` |

The underlying spawner behavior skips null/invalid prefab, zero/negative/nonfinite lengths, advances Z only for valid entries, and has looping sequence enabled but a finite max distance. New placement tooling must match that behavior and respect the final whole block.

## Grid generation, bounce, finish, Infinite safeguards (B12)

- **Important discrepancy** in present finite source: `BlockSpawner.maximumDistance=2360` but its assigned `GridCourseGenerationProfile.asset` has **`maximumDistance=2260`**. Grid rows stop earlier than the environment. `GridCourseStreamer` places the `MushroomLauncher 2` end prefab at Z = **2260 + (10+0.5)×5 = 2312.5** (center of the middle cell). These are three distinct Zs: grid **2260**, intended launcher **2312.5**, environment cap **2360**. **Do not silently reconcile**. Make an explicit final route/goal decision in **T05/F04/R10** before approving reachability.
- Grid profile: cell dimensions width **10**, height **5**, forward **5**, **48** visible slices; random generation enabled (record seed **1337** if seeded mode selected); surface ray mask bits **115**, configured start height **-1** means computed half-cell above random point; ray reaches **100 units downward**, includes trigger colliders. The closest surface collider's tag is used against per-mushroom allowed/blocked surface rules. `Physics.SyncTransforms` precedes first raycast in a generation batch. **Fixed scene colliders must be ready before grid builds.**
- Config: 1–3 mushrooms per nonempty bottom slice; empty mushroom row chance ~5%→35% (difficulty-dependent), up to 2 consecutive empty rows; coin chance 1%, obstacles up to 25%. Interactive `MushroomLauncher` uses contact-trigger launch rules; `LilypadMotion` must remain active, along with collectibles, movement physics, death/reset events and scoring.
- `BalancedMomentum.asset`: 15 controllable forward baseline, staged caps **15/30/45/60**, flight-shaper maximum planar speed **30**, base jump force **10**, dash force **7.5**; hammock initial launch speed **15–40** at nominal **12°** pitch. These are source settings, **not verified reachability** of every generated gap.
- Infinite path `MushroomRunnerGameplay_Infinite.unity` has environment maximum distance **0** and a separate profile `GridCourseGenerationProfile_Infinite.asset` with grid maximum distance **0** (unbounded). Shared coordinator/spawner changes must preserve both modes.
- Existing baseline Play Mode logged two known convex mesh warnings for mushroom hulls over PhysX polygon limit; retained as a collider accuracy risk rather than changed in this phase.

## Shader and material control (B10)

| Material/shader | What source inspection demonstrates | Important limitation |
|---|---|---|
| `TFF_CustomGrass`, `TFF_CustomToonVegetation`, `TFF_CustomToon` | Custom URP forward lighting, main shadow variants, some additional-light loops, lightmap `SAMPLE_GI`, traditional `SampleSH`, `SampleProbeVolumePixel` APV branches | Custom ramps, root/tip shading and final per-renderer GI response need paired visual/material-specific validation |
| `TFF_ToonWater` | Transparent ForwardOnly pass, **ZWrite Off**, scene-depth foam, scrolling normal/reflective *look* and sun-based shading; ShadowCaster pass declared | No demonstrated `GetAdditionalLight` / GI path in examined water forward shader; no automatic guarantee of local lights, real reflections, transparent depth occlusion or APV |
| `Universal Render Pipeline/Lit` | Material assigned to a temporary runtime control sphere | Serves as control only; no evidence custom toon shaders match its lighting |

A temporary Lit sphere, toon-grass sphere, transparent-water plane and disabled/enabled shadowless point light were created **only during Editor Play Mode** and removed before exit; no scene/assets saved. Captures `phase0-lit-toon-water-local-light-off.png`/`-on.png`; composite `work/authored-course-phase0-20261111/phase0_lit_toon_water_ab.png`. Same-view image difference measured mean RGB delta **(15.2,11.0,8.66)**; ~31% of downsampled pixels changed by >20 in at least one channel. This proves the *composite view* changes when the light toggles, **not that water/custom materials individually sample the light**. Material-specific A/B and APV visual confirmation belong to D10/A12.

## Source preservation and isolated prototype scope (B13)

Future separate scene: `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`. Preferred prototype-owned assets: `Assets/_Game/LightingExperiments/AuthoredCourse/`; Editor tooling: `Assets/Editor/FunGuyAuthoredCourse/`; optional runtime adapter under appropriate `Assets/_Game/Funguy.MushroomRunner/` assembly after instructions check. Captures, inventory, checksum manifest and reference analysis: `work/authored-course-phase0-20261111/`.

At close of audit, **41 original source/prefab/BlockData SHA256 files** were recorded in `phase0_source_hashes_sha256.txt` and all rechecked with **zero mismatches**. Git tracked diff empty and original Unity scene reported **dirty=False** before Play Mode exit. Temporary runtime components removed, Time.timeScale restored to 1, and the Editor exited Play Mode. Only this document and the implementation plan are new Docs files; work/capture folder is generated QA evidence. No original prefab, material, project quality asset, scene, level script, player build, commit or baked lighting change.

## Decisions and remaining verification work

**Phase 0 decision:** The existing route/quality/camera/lighting dependencies are sufficiently documented to begin **Phase 1 C01**. Do not conflate this documentation milestone with a full working authored-course prototype.

**Known issue to resolve later:** finite grid endpoint Z2260 / launcher center Z2312.5 / environment cap Z2360 differ; design acceptance is pending for the intended playable finish.

**Not validated yet:** actual highest/lowest/sidestep camera envelope and full-speed spring/fall readability, complete end-to-end playtest, per-material custom shader local-light/volumetric/APV response, representative dense-view performance of the *new* authored scene, and true player peak process RAM/VRAM. These are deliberately scheduled in later phases; they are **not grounds to claim those later tasks complete**.

**Next task:** C01 — capture high/low and heading envelope during normal real gameplay, including steering, apex, landing and fast travel. Use the staged capture baseline only as a comparison.
