# FunGuy — Phase 1 camera motion audit (C01/C02)

**Date:** 2026-11-11 · **Project/branch:** `D:/Work/FunGuy` / `Test-Great-Look` · **Unity:** 6000.3.9f1 · **Quality:** PC (render scale 1.0).
**Scope:** Read-only inspection, temporary Editor Play Mode motor/camera diagnostics and captured screenshots. **No authored fixed-course scene exists yet.** These runs are NOT human input-driven continuous course play, a Windows-player benchmark, or proof the complete 2,400-unit route is playable. The original scene, code, quality assets and prefabs were not saved/modified.

## C01 — Real motor and Cinemachine camera envelope

**Evidence:** `work/authored-course-phase1-20261111/C01_scripted_physics_camera_samples.csv` (373 per-frame-ish samples, 22.0 seconds, 8 scripted hammock launches) and `C01_scripted_physics_status.txt`. Normal Camera active in **364** rows; artificial camera changes near reset are included where indicated. Scripted controls use existing `RunnerInputSource.CurrentFrame` and `HammockSlingshot.LaunchImmediately` with real Rigidbody integration, collisions and death/reset callbacks. This is scripted motor input, **not human input**.

| Metric | Observed active normal-Camera range | Interpretation |
|---|---:|---|
| Player world Y | **-4.995 to 16.689** | Lower extreme occurs while falling toward death threshold; not playable ground clearance |
| Camera world Y | **2.002 to 20.983** | Includes rapid descent/death transition; normal viewing range not the same as safe scenery height |
| Player world X | **-0.023 to 5.773** | Motor responded to scripted lateral steer; relative X about 5.8 units |
| Player forward Z | **-0.395 to 30.486** | All early launches reset; no full-course or successful contiguous route |
| Player forward velocity | **14.186–30.0 units/s** | 30 reached briefly during launch, not sustained fast progression |
| Active normal camera FOV | **70.000–87.568°** | Dynamic response to forward speed; not locked to authored 70° |
| Camera pitch | **16.144–18.601°** | Real followed camera, degrees relative to world |
| Camera yaw (signed) | **-2.080 to -1.753°** | Little automatic yaw variation during lateral steer, camera largely forward-facing |
| Camera-to-player Z trailing distance | **~9.73–10.29** in sampled steering rows | Some transition rows have negative transient trail from death/teleport; do not use those as normal offsets |

Of 373 samples, 227 qualified as steering (absolute scripted X input >0.25). During steering: player X -0.023..5.773; camera X 0.434..6.257; camera FOV 78.782..82.175°. Of normal-Camera frames, 92 captured forward velocity >=20 units/s, mostly early launch where forward speed later fell toward ~15. Long, high-speed steer and gameplay reachability are **still open under C04 and H03**. Input was restored after trace.

The serialized/reconfirmed camera setup is `CinemachineThirdPersonFollow` distance **8** (dynamic **8→10**), shoulder **(0.5,1.5,0)**, position damping **(0.1,0.5,0.3)**; `CinemachineRotationComposer` target offset **(0,0,6.75)** and damping **(0.5,0.5)**. `CinemachineSpeedEffect` responds in input speed window **5–25**, FOV **70→90**, intensity smoothing rates **enter 6 / exit 3**, with smoothstep shaping. This explains why static fixed-camera comparisons alone are insufficient.

**Landing/bounce supplement:** In a separate 11s temporary Play Mode test, the motor was **staged** just above an existing early `TFF_Lotus_Leaf_02A` pad at world ~**(2.7, 0, 4.6)** and allowed to fall/collide under physics. The real `MushroomRunnerEvents.PlayerBounced` event fired **once**; a later death/reset event also fired. 181 total samples (`C01_landing_probe_samples.csv`, 32 with normal Camera active); normal-camera active Y 1.316–8.787 and FOV 79.995–80.917° for this short path. This verifies the contact/bounce camera path, **not** a natural jump successfully reaching that pad. No claim of a successful continuous full landing chain.

**Captured evidence:** `work/authored-course-phase1-20261111/captures/C01_actual_motor_{fast,steering,apex,fall}.png` and `C01_staged_pad_actual_{bounce,apex}.png` plus `C01_staged_pad_falling.png`. All 7 captures exist with nontrivial image content; sample CSV contains coordinates, velocity, pitch/yaw/FOV, camera forward, grounded flag and input steering. `C01_actual_motor_fast.png` is speed during launch, not long-run full-speed travel.

**C01 conclusion:** The existing movement motor, camera-follow smoothing, launch/apex/fall/actual bounce event and lateral steering were measured with verifiable runtime data. The first design envelope should include lower camera Y around 2 near failed falls, upper camera Y ~21, varying 70–90° lens allowance and nearly forward-fixed yaw. **Broader player-tested/sustained maximum-speed movement, actual natural landing-chain success and all-biome route coverage are not approved or established**; these belong to C04/T06/H03.

## C02 — Launch, fatal fall, hammock reset and character selection

**Evidence:** `C02_camera_transition_samples.csv` (186 samples across 12 seconds) and `C02_camera_transition_status.txt`: one real launch signal, one death/failure event, one gameplay reset. Normal camera was enabled for **34** recorded rows; hammock camera enabled for **152**. The two cameras did not overlap as enabled during sampled states.

| Transition | Sample elapsed | Enabled camera | Observations |
|---|---:|---|---|
| Holding before launch | 0.012s | `SlingShotCamera` | FOV **85.93°**, original hammock start |
| Launch event / normal camera | 0.545s | `Camera` (Cinemachine Brain) | Normal FOV begins at **70.188°**, increases with speed |
| Fatal fall reported | 2.366s | `Camera` | Player Y **-4.910**, Z **28.942**, FOV ~**79.654°**; death transition covers the scene |
| Reset/holding restored | 2.829s | `SlingShotCamera` | Player ~Y **14.240**, Z **-0.395**, normal camera disabled, FOV **85.93°** on hammock camera |
| Character-select popup (separate Play session) | Not part of 12s trace | `CharSelectCamera` | `UIManager.Open_PopupsAndPanels(UIType.CharacterSelect,true)` enables the special camera, FOV **60°**, located around **(386,253.07,-3.7)**. Closing the panel restored the hammock camera. |

**Captured evidence:** `C02_hammock_before_launch.png`, `C02_normal_camera_after_launch.png`, `C02_fatal_fall_transition.png`, `C02_hammock_restored_after_reset.png`, `C02_character_select_camera.png`; all exist and are nonblank. The death-transition image's luminance variance is significantly lower than normal gameplay, consistent with an obscuring overlay. The character-select camera looks at a different off-course area, so hiding unseen geometry solely based on the gameplay follow-camera frustum is **unsafe** if that other camera may ever see it.

**C02 conclusion:** Actual event-based launch/death/restart camera switching and the separate character-selection camera path were exercised and captured. Any other special gameplay cameras introduced later will require C02 to be rechecked.

## Camera scope and comparison cautions

- Existing Phase 0 storyboard screenshots under `work/authored-course-phase0-20261111/` were **staged static views**, not physically achieved player positions. This Phase 1 report now adds actual motor/camera samples but still lacks full-course traversal.
- Editor Game View captures in this run were **772×504 (aspect ~1.532)**; desired Windows visual framing is **1920×1080 (16:9)**. Do not infer exact 16:9 screen-space occlusion, crop or LOD from these captures alone. Use a matched 16:9 Game View for C03/C04.
- Earlier finite grid endpoint mismatch remains: grid Z2260, launcher center Z2312.5, environment cap Z2360. It does not affect this early-opening camera-motion test but must be resolved before final route approval.
- Baseline graphics, 15 source environmental blocks and original project production files remain untouched. The 41 Phase 0 source SHA256 checks still match, Git tracked diff is empty, and Editor Play Mode was exited after testing.

## C03 — Measured 16:9 frustum, sightline lengths and scenery zones

**2026-11-11 verification: PASS for the geometry/planning task, not full moving-run visibility.**

### Reproducible measurement conditions

- Used a temporary offscreen **1280×720 (16:9)** URP camera, copied from the scene's gameplay `Camera` with its Volume-layer/post-process settings, **not** the Unity Editor's 772×504 Game View. This is pixel-valid 16:9 but *not an actual live Cinemachine movement screenshot*. The temporary camera was destroyed in the same code execution; no asset/scene was saved.
- In Editor Play Mode, staged the existing **15 BlockSpawner linked source placements** through Z2400; inspected **2,601 active renderer components** across those instantiated environment roots. These are potential renderer candidates, **not frame draw calls**.
- Region anchors: early swamp camera **Z285**, spring **Z610**, fall **Z1360**, late swamp **Z1985**; camera **X0.5**, world Y **2, 12, 21**, downward pitch **18°**, yaw **0°**, normal/wide vertical FOV **70° or 90°**. The vertical positions approximate measured C01 high/low camera envelope, not the exact local terrain or runner pose at each biome.
- Source-gameplay-camera **far clip = 200 units**; PC URP main shadow distance **120 units**; PC render scale **1.0**. No extra fog, rendering quality, main sun or probe settings were modified.

**Files (all under `work/authored-course-phase1-20261111/`):** `C03_frustum_captures.csv` (24 exact capture poses), `C03_visibility_by_zone.csv` (120 frustum/zone summaries), `C03_worldpoint_projections.csv` (288 projected terrain and canopy points), `C03_renderer_examples.csv` (80 candidate examples with world/viewport coordinates and shadow-casting flag), `C03_frustum_widths.csv` (exact field-of-view dimension calculations), `C03_runtime_setup.txt`, `C03_capture_visibility_code.txt`, `C03_annotate.py`, `C03_four_biomes_16x9_contact_sheet.png`, and **24 raw + 12 annotated** 16:9 captures in `captures/`. All 24 base screenshots independently validated as 1280×720, nonblack/nonblank and with distinct SHA256 hashes. The annotated screenshots label world-Z distances **+15/+35/+80/+160** projected to ground Y0 and show near/mid/far frustum renderer counts. They are **approximate design guide overlays**, not proof of visible ground through occluders.

### Quantitative perspective envelope

For a vertical-FOV perspective camera with **16:9 aspect**, a plane at forward-camera depth `d` has half-height `d × tan(verticalFOV/2)` and half-width `halfHeight × 16/9`. The following world-space widths are independent of scenery; the ground-plane +Z screen positions vary with camera height and pitch.

| Forward camera depth | 70° view: full width / full height | 90° view: full width / full height |
|---|---:|---:|
| 15 units | 37.34 / 21.01 | 53.33 / 30.00 |
| 35 units | 87.14 / 49.01 | 124.44 / 70.00 |
| 80 units | 199.17 / 112.03 | 284.44 / 160.00 |
| 120 units (shadow distance) | 298.76 / 168.05 | 426.67 / 240.00 |
| 160 units | 398.34 / 224.07 | 568.89 / 320.00 |
| 200 units (far clip) | 497.93 / 280.08 | 711.11 / 400.00 |

**Ground-line proof of framing variation:** in spring, at camera Y12/pitch18/FOV70, Y=0 projected world-point lines at Z+15/+35/+80/+160 have normalized viewport Y **0.231 / 0.488 / 0.619 / 0.674**. At Y21/FOV70, the Z+15 ground is **below the screen (viewport Y -0.028)** while Z+35/+80/+160 are **0.336/0.541/0.633**. At Y21/FOV90, Z+15 ground re-enters at viewport Y **0.131**. Thus camera height + lens can *hide the nearest landing from view* without terrain occlusion. This is a measurable C04 landing-readability risk; not proof it fails normal gameplay.

### Renderers within the camera frustum

Broad-phase `GeometryUtility.TestPlanesAABB` intersections against environment renderers (camera Y12, FOV70); **not depth-occlusion tests, actual draw-call counts or LOD-selected meshes**. Both LOD0/LOD1 renderer components may be counted as candidates and large bounds may fall in an artificially near band. Shadow counts mean `shadowCastingMode != Off`, **not** actual shadow draw calls. The distance band uses approximate **closest bound depth** rather than a renderer's transform pivot:

| Region (camera Z) | Near 0–35 / possible casters | Mid 35–80 / possible casters | Far 80–160 / possible casters | >160 to far clip / possible casters |
|---|---:|---:|---:|---:|
| Early swamp (285) | 155 / 89 | 70 / 46 | 91 / 74 | 32 / 29 |
| Spring (610) | 105 / 65 | 46 / 27 | 109 / 63 | 31 / 16 |
| Fall (1360) | 143 / 61 | 50 / 23 | 92 / 28 | 25 / 8 |
| Late swamp (1985) | 140 / 76 | 82 / 54 | 119 / 79 | 38 / 29 |

The spring camera's far band can contain more candidate renderers than its mid band (**109 vs 46**). Examples include trees, plant LODs and low foreground objects from adjacent 160-unit environment blocks; distant canopy and silhouette continuity remain relevant even at the source scene's modest **200-unit far clip**.

### Camera-constrained scenery-zone rules (first-pass design, to validate with C04–C08)

| Zone | Must retain for clear gameplay | Candidate simplifications and constraints |
|---|---|---|
| **Near: camera depth 0–35** | Gameplay-collision meshes, mushroom/lily pad silhouettes, forward guide contours, landing-vs-hazard color/brightness separation, enough rooted foliage to sell contact | Keep full correct collisions. Remove unseen purely decorative backs only after camera/steering verification. Do not substitute flat cards for gameplay-contact surfaces |
| **Mid: 35–80** | Next jump route and forward landmark readability, trunk/branch breaks for shafts, biome palette continuity, landmark shapes during fast FOV widening | Profile low-priority foliage, reduce unnecessary distant shadows **only with A/B**; keep recognizable architecture and landing cues |
| **Far: 80–160** | Canopy skyline, major terrain banks, tree silhouette rhythm, upcoming section's visual identity; crossing **120** units remains visible even though main realtime shadow distance ends | Coarser meshes/impostors may work for noninteractive scenery, but 90° FOV shows wide peripheral geometry and moving parallax must be validated before replacing assets |
| **Very far: 160–200** | Large sky-border silhouettes and cross-biome occlusion, any visible waterfall/giant terrain outline | Shadow-casting candidates this far do not establish visible realtime main-light shadows when beyond the camera's 120-unit shadow distance. Use LOD/solid blockers before relying on clipping. Never delete geometry just because the follow camera presently misses it |
| **Beyond camera far clip: >200** | Not drawn by this sampled gameplay Camera unless object bounds enter the frustum | Other cameras, shadow/reflection passes, Cinemachine/field-of-view changes and authored route shifts still require explicit review; don't globally strip content from source prefabs |

**Practical design sightline:** use **0–35 units for playable focal clarity**, **35–80 for the next intended landing/landmark**, **80–160 for canopy/tree silhouettes**, and **160–200 for only major distant massing**. The camera's **200** clip limits direct sightline length; shadows are set to **120**, not 200. These are **design classification bands**, not performance/visibility claims about real occlusion or final LOD quality.

### Limitations and disposition

- 16:9 composition and zone math **verified**; direct visibility/occlusion still needs moving-run review. This deliberately does **not** prove the proposed cards, occluders or terrain hiding work (C06–C07).
- Test poses are static surrogates using the exact source camera settings, not natural player-controlled spring/fall motion. Their screenshots cannot approve actual moving landing contrast (C04) or the proposed spring lighting reveal (C05).
- No per-pixel depth occlusion or LODGroup/GPU draw pass measured. Potential caster flags do not equal effective shadows. No player build, APV bake, shader/material edit or production renderer settings change.

## C04–C08: Phase 1 completion and documented restrictions

**Completed research and verified 2026-11-11.** Detailed measurements and explicit task-level checks are in **`Docs/FUNGUY_AUTHORED_COURSE_PHASE1_C04_C08_COMPLETION_20261111.md`**, and the future authoring/LOD/camera guardrails are in **`Docs/FUNGUY_AUTHORED_COURSE_GEOMETRY_CAMERA_SAFETY_RULES.md`**.

- **C04:** 333 real-motor tier-4 scripted/staged samples across swamp, spring, fall, late swamp; six real bounce events, zero failure events, speed up to ~55 units/s and FOV up to 90°. 24 unique 16:9 gameplay camera captures; all 17 early pre-bounce target samples had projected legible bounds. Final human full-course trajectory and native hazard contrast checks still pending later phases.
- **C05:** Spring bank/canopy warm focal concept photographed in matched recorded actual-Cinemachine camera poses (approach, landing, apex and next landing); all selected targets inside the frustum. Warm spot and central marker are temporary conceptual props, **not** real sun shafts or approved art.
- **C06:** Temporary side bank/tree-canopy broad-phase blocker rays hid both peripheral far lines of sight while center path and selected target rays were clear. Matched screenshots documented the change. Actual modeled occluders are later work.
- **C07:** Tested fixed flat card vs a simple low-poly 3D tree in 18 16:9 sandbox views. The flat card vanishes edge-on and loses top-view shadow; **reject it**. 3D tree remains a candidate only; native-water reflection and GPU cost unverified.
- **C08:** Recorded camera/FOV/movement/lighting/LOD/reflection/special-camera re-review rules and per-asset simplification ledger requirements.

**Verification:** `work/authored-course-phase1-20261111/C08_phase1_verification.json` records 19/19 focused automated evidence checks passing. All original production files remained unchanged. Phase 1 covers measured camera constraints and compositional research; it does not deliver a built authored scene. **Next: Phase 2, F01** (checkpoint before independent scene duplication).
