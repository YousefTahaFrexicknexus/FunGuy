# FunGuy — Phase 10 G03 60-unit/s camera sweep and G07 paired GPU Resident Drawer submission benchmark

**Date:** 2026-11-15
**Branch:** `Test-Great-Look`
**Unity:** 6000.3.9f1 / Windows Editor DX12, URP Forward+, SRP Batcher on
**Test scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`

**Outcome:**
- **G07 DONE for its stated Editor draw-submission / batching validation criterion.** Two-biome native fixed-camera GRD On → Off → On A/B/A showed a large, repeatable, reversible reduction in draw submissions when GRD was enabled. It was already enabled on the project's current PC pipeline; **no additional permanent setting change was needed**.
- **G03 PARTIAL.** Two 60 world-unit/second sweeps using the actual Game Camera covered 720 units total across Spring and Fall/Late Swamp, captured screenshots and renderer statistics. These are controlled *camera-only* render/LOD/culling probes, not real player maximum-speed traversal. An additional movement-motor input test failed to sustain maximum speed because normal gameplay reset at 1.67 seconds. G03's full input-driven fast traversal/LOD-shadow popping acceptance remains open.
- **No new artwork or scene changes were accepted.** Existing saved grass- and coin-shadow optimizations remain in the prototype. Scene, APV baking set, PC pipeline asset and QualitySettings files remain byte-for-byte unchanged.

## Preconditions

Read `Docs/FUNGUY_AUTHORED_COURSE_IMPLEMENTATION_PLAN.md`, the previous `Docs/FUNGUY_AUTHORED_COURSE_PHASE10_G02_G03_G07_LOD_GRD_DIAGNOSIS_20261115.md`, and `AuthoredCourseDevStarts.cs`, `RunnerMovementMotor.cs`, `MushroomRunnerPlayer.cs`, `RunnerInputSource.cs`, `MomentumSystem.cs`, `MovementTuningProfile.cs`.

Confirmed correct live MCP for Unity at HTTP Local `127.0.0.1:8090`, clean authored test scene in Edit Mode with 18 roots and the protected `AuthoredEnvironment` root fixed at 15 children. Existing saved grass shadow suppression: 580 active grass renderers, 0 grass shadow casters; optimized scene-specific coin profile/prefab still assigned. The 72-cell APV bake was not regenerated.

Original file hashes before testing:
- Scene: `fa29c91f85e5266ea2d555aefe519fed4fb35122f0d91ea982ce061ca136e3b0`.
- APV Baking Set: `fed338dbf1ef4a991773aea4c48db3ad4d7bf2dcd23d31696c9b9652bb621ac3`.
- PC render pipeline asset: `62acd88bf1c0f39768c477d0b77bbd46b6a4a15ce023226c57669d68b49c2ffb`.
- Quality Settings: `cd82d2830f2e39c73ebc0fbf50386eeff04fdb6ba330150ae2fa43f985ad5443`.

## G03: maximum-speed benchmark target

The actual `MovementTuningProfile` assigned to the player exposes soft maximum forward speeds by momentum tier of **15, 30, 45, 60 world units per second** (`MomentumTier.Low/Medium/High/Maximum`). Thus the repeatable visual movement sweep used **60 units/s**, without claiming it was achieved by normal real gameplay.

### G03 — camera-only simulated high-speed visual/culling sweep

Using the existing Play-only `AuthoredCourseDevStarts.RequestStart` to load real gameplay, then freezing game simulation at `Time.timeScale=0`, temporarily disabled **only** the Game Camera's `CinemachineBrain` in Play Mode. Moved the real Camera's unchanged X, Y, rotation and FOV along world Z at **60 units/s** using a bounded `EditorApplication.update` callback for six real-time seconds, requesting seven normal GameView screenshots via `ScreenCapture.CaptureScreenshot` at approximately one-second intervals. Called `EditorApplication.QueuePlayerLoopUpdate` to refresh the view. No authored object, collider, prefab, renderer, camera prefab or production scene was changed.

| Biome region | Camera sweep | Duration | Native Editor samples | Requested/saved screenshots | Result |
|---|---|---:|---:|---:|---|
| Spring→Before Fall | Z807→Z1167 | 6.01 s | 23 | 7/7 | APV loaded in all samples; fixed root 15; actual GRD Game Camera instances/primitives/commands recorded |
| Fall→Late Swamp | Z1442→Z1802 | 6.00 s | 24 | 7/7 | APV loaded in all samples; fixed root 15 |

Actual Spring camera culler examples: at Z823 approximately 219 visible GPU-resident instances/42 commands; at Z968 approximately 150/35; at Z1158 approximately 164/34. Native `UnityEditor.UnityStats` submissions and GRD culler statistics naturally varied with the camera's view; these numbers indicate movement-responsive culling, **not guaranteed per-object LOD levels, GPU milliseconds or FPS gains**.

Visually reviewed contact sheets `G03_60ups_Spring_Contact.jpg` and `G03_60ups_Fall_Contact.jpg`. Both showed continuously recognizable course scenery, but one-second screenshots cannot prove every interframe LOD blend, shadow reflection, or fast pop did not occur. **Do not mark G03 complete based on this camera-only visual sweep.**

Raw traces and 14 full-resolution 766×511 frames:
- `work/authored-course-phase10-g03-fastcam-20261115/G03_Spring_60ups_CameraSweep.csv`
- `work/authored-course-phase10-g03-fastcam-20261115/G03_Fall_60ups_CameraSweep.csv`
- `work/authored-course-phase10-g03-fastcam-20261115/G03_60ups_Spring_Contact.jpg`
- `work/authored-course-phase10-g03-fastcam-20261115/G03_60ups_Fall_Contact.jpg`.

After each sweep, restored the precise original gameplay Camera position and `CinemachineBrain.enabled=true`, confirmed no scene dirtiness, and proceeded with ordinary dev start/reset. The camera-only sweep intentionally leaves the playable character and game physics paused.

### G03 — additional real movement motor test (partial)

Staged SpringMain at player Z815. In Play Mode only:
- Queried the actual `RunnerMovementMotor`, its assigned `MovementTuningProfile` and `MomentumSystem`.
- Temporarily disabled the `RunnerInputSource` update (not GameObject) but fed a **normal full-forward `MovementInputFrame`** through its public `CurrentFrame`, so `MushroomRunnerPlayer.Update` continued to use the actual `RunnerMovementMotor`.
- Used `MomentumSystem.SetMultiplierForDebug(4)` to select maximum tier and a one-time initial `Rigidbody.linearVelocity=(0,2,60)`. This was **synthetic input and initialization**, not a person pressing keyboard, and is not a valid full gameplay acceptance run.
- Observed the real moving body and Cinemachine camera with physics active and no invulnerability or automated mushroom landing assistance.

The real motor quickly limited observed Z velocity to **~33.13→32.91 units/s**, despite tier4 maximum cap **60**; tier4 momenta gradually decayed from ~97.57 to ~87.93. The player advanced from Z~827 to Z~868, camera from Z~817 to Z~856 before the **normal run reset at 1.67s**. Eight time samples and two gameplay screenshots were recorded. Root child count 15 and APV loaded at each sample; **zero runtime errors**.

**Interpretation:** The configured tier cap is a *soft limit*, not evidence of a reliably attainable 60-unit/s motion on this sampled route. This run did not traverse a complete segment or sustain fastest gameplay speed. Do not confuse the 60-unit/s **camera-only** visual sweep with 60-unit/s real motor travel. The injected input source was restored to enabled with `MovementInputFrame.Empty` before exiting Play Mode.

Evidence: `work/authored-course-phase10-g03-fastcam-20261115/G03_RealMotorHighTier_Spring_Partial.csv` and two `G03_RealMotor60_Spring_t*.png` screenshots.

**G03 still OPEN:** A maintainable input/landing path that truly sustains near-maximum player speed while visually verifying consecutive LOD/LOD-shadow/near-reflection transitions and actual player camera behavior remains missing.

## G07: direct GPU Resident Drawer On/Off/On A/B/A (two biomes)

Previously confirmed the **actual** GPU Resident Drawer is enabled, Forward+ selected, SRP Batcher active, and `GPUResidentDrawer.IsEnabled()` is true; the live game camera used 223 GPU-resident instances / 43 grouped commands in Spring (see previous report).

To prove real submission benefit rather than checkbox state:
1. Backed up pre-existing user-modified `Assets/Settings/PC_RPAsset.asset` and `ProjectSettings/QualitySettings.asset` byte-for-byte under `work/authored-course-phase10-g07-grd-ab-20261115/PRETEST_*.asset`.
2. In actual Play Mode, created a **temporary unsaved runtime clone** of the current `PC_RPAsset`, `HideAndDontSave`, with only `gpuResidentDrawerMode=Disabled`. The shared source pipeline asset was never modified.
3. Temporarily assigned the cloned pipeline to `QualitySettings.renderPipeline` for a fixed Spring or Fall gameplay camera with `Time.timeScale=0`, then reassigned the **original** pipeline in the same bounded Editor callback. Each sequence collected about 23–25 native Editor UnityStats samples and A/B/A screenshots. Excluded the transitional frame immediately after pipeline switching from stable comparisons.
4. Verified `QualitySettings.renderPipeline` and `GraphicsSettings.currentRenderPipeline` returned to the original `PC_RPAsset`, with InstancedDrawing active. Destroyed the runtime clone; source hashes later verified unchanged.

| Actual camera | GRD enabled draws / SetPass | Temporary GRD disabled | Re-enabled | Draw reduction from GRD | SetPass reduction |
|---|---:|---:|---:|---:|---:|
| Spring Z807 | **540 / 242** | 1264 / 492 | **540 / 242** | **724 fewer (57.3%)** | **250 fewer (50.8%)** |
| Fall Z1442 | **488 / 211** | 1106 / 444 | **488 / 211** | **618 fewer (55.9%)** | **233 fewer (52.5%)** |

Additional native submitted triangle totals: Spring GRD On 859,668 vs Off 853,556; Fall On 786,402 vs Off 773,550. Pipeline choice changes render submission path and culling details; triangle values alone are not GPU time or visual-loss claims.

**Visual QA:** At 766×511, pixel-difference ≥12 in any RGB channel:
- Spring original On→Off 0.9228%; original On→Restored On 0.1208% (temporal drift).
- Fall original On→Off 0.1027%; original On→Restored On 0.0769% (temporal drift).

The contacts show the same overall authored composition. Do not claim pixel-identical pipelines or zero LOD visual impact from these screenshots; moving-gameplay QA is still separate. The A/B/A restoration confirms the large submission deltas repeat with the same camera and scene.

**G07 completion check: PASS for GPU Resident Drawer *actual batching/submission benefit***, on the project's saved optimized scene, in two representative biomes. **Mark G07 [x].** The user already has this desired optimization enabled in the PC RP Asset: **no scene or RP change is necessary and no profiling toggle is needed to retain the benefit**. G08 remains open for defensible GPU milliseconds/device performance and any future cross-platform GPU Resident Drawer compatibility certification.

Evidence:
- `work/authored-course-phase10-g07-grd-ab-20261115/G07_Spring_TripleState_UnityStats.csv`
- `work/authored-course-phase10-g07-grd-ab-20261115/G07_Fall_TripleState_UnityStats.csv`
- `work/authored-course-phase10-g07-grd-ab-20261115/G07_TwoBiome_VisualComparisons.json`
- `work/authored-course-phase10-g07-grd-ab-20261115/G07_Spring_Triplet_Contact.jpg` and `G07_Fall_Triplet_Contact.jpg`
- A/B/A full-resolution PNGs and `analyze_both.py`.

## Final integrity / rollback

Closed all temporary Editor callbacks, restored `CinemachineBrain`, disabled any temporary GRD statistics, restored source input component, quality pipeline reference and time scale, and exited Play.

Unity Scene Manager: `MushroomRunnerAuthoredCoursePrototype`, **clean Edit Mode**, **18 roots**, protected fixed environment **15 children**, no Inspector/save changes. Console: **zero errors/warnings**.

Hashes remain identical to pretest:
- Scene SHA `fa29c91f85e5266ea2d555aefe519fed4fb35122f0d91ea982ce061ca136e3b0`.
- APV SHA `fed338dbf1ef4a991773aea4c48db3ad4d7bf2dcd23d31696c9b9652bb621ac3`.
- RP SHA `62acd88bf1c0f39768c477d0b77bbd46b6a4a15ce023226c57669d68b49c2ffb`.
- QualitySettings SHA `cd82d2830f2e39c73ebc0fbf50386eeff04fdb6ba330150ae2fa43f985ad5443`.
- Already accepted scene-specific optimized coin prefab SHA `b1ed93d8653aa106a24714320c65c8a1aa50865c31d8cdcf5e6b6a81e9971291`.

No player build, production shader/asset edit, APV rebake, or Git commit.

**Next resume:** G03 remains open for a genuinely input-driven continuous fastest-run and camera LOD/shadow/reflection popping acceptance; G02 remains open for visually acceptable geometry optimizations; G08 remains open for real GPU-pass timing. G07 is now completed for the defined PC Editor batching/submission criterion. Keep existing saved grass and coin shadow optimizations, and the active GPU Resident Drawer, as current scene baseline.
