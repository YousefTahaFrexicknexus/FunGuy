# FunGuy — Phase 10 continued: G03 guided gameplay, G05 local lights, G10 reset/pooling

**Date:** 2026-11-15  
**Branch:** Test-Great-Look  
**Test scene:** Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity  
**Unity:** 6000.3.9f1, Windows DX12, URP Forward+, GPU Resident Drawer already enabled.

## Outcome

- **G03 remains OPEN but coverage improved substantially.** Real player, Rigidbody, MushroomLauncher trigger/bounce, momentum, RunnerLandingAssist, input frame and Cinemachine camera were exercised continuously for ~22.3 seconds with a guided synthetic steering controller, reaching Z1460.71 from the Spring dev start at Z815. Seven real launcher bounces; maximum sampled forward speed 48.82 world units/s. A natural missed landing/reset ended the run. The movement profile's top cap is 60, which was not sustained. This is automated input, not a human-controlled full course or definitive LOD popping/reflection acceptance.
- **G05 passes its local-light overlap/shadow inventory for the current optimized PC test scene.** One active mixed shadowed main directional light; Holy Mushroom point lights spawn via runtime prefabs, range 4, all shadowless. Spring sample had three separated point lights, zero overlapping influence spheres (minimum separation 34.28 > combined range 8). Spring start and an additional closer Spring Z951 camera A/B/A with 3 lights ON/OFF/RESTORED were byte-identical screenshots and had unchanged Editor draw/SetPass/triangles. No permanent disable: preserve art/effects. This is not a valid GPU milliseconds or universal no-cost conclusion.
- **G10 remains OPEN (partial reset/pool smoke test).** Repeated developer stage/return tests held authored root at 15 children, grid at 48 slices, APV loaded, no per-scene dirty state, cumulative generated instances 96→98 after changing biome and back, no destroyed instances, rising pool hits/stores. Several snapshots occurred while reset was preparing, and the final repeat naturally returned to hammock; these are NOT a long-duration leak, offscreen culling, repeated natural death and reset certification.
- All Play-only input, camera, point-light and scene changes were reverted. Original scene/APV/PC pipeline/Quality settings preserved; exited Play to clean Edit Mode with 18 scene roots and zero Console errors/warnings. No build or commit.

## G03 real guided gameplay evidence

**Motivation:** Previous plain straight-forward input caused a 1.67 s reset: Spring dev start player at world X0,Z815; upcoming landing mushrooms are split across lateral X values roughly -11 to +12. In this test, a bounded diagnostic controller selected a forward reachable MushroomLauncher trigger using current player position, velocity and predicted descending trajectory, then submitted a conventional MovementInputFrame through RunnerInputSource.CurrentFrame. Only in Play Mode, RunnerInputSource.enabled was temporarily false, maximum momentum tier selected via SetMultiplierForDebug(4), and Rigidbody received one initial forward speed of 25. No immortal player, collision exclusion, spawned helper platform, scene or production movement edit. On all callback exits, CurrentFrame was reset to Empty and input source re-enabled.

| Trial | Start | Continuous duration | Max reached Z | Max sampled forward speed | Real bounce events | Termination |
|---|---|---:|---:|---:|---:|---|
| Spring exploratory guided | Z815 | 8.00 s | ~1055 | ~35 | 3 | Timed / still alive |
| Spring deterministic guided | Z815 | 15.29 s | 1292.18 | 48.82 | 6 | Timed / still alive |
| Exact same player/motor continued | Z1292.18 | 7.00 s | 1460.71 | 37.29 | 1 additional | Natural missed landing; later reset |
| Fall independent dev start | Z1450 | 4.45 s | 1513.93 | 22.63 | 1 | Natural reset |
| Late Swamp independent dev start | Z1955 | 1.70 s | 1986.63 | 22.63 | 0 | Natural reset |

Across Spring + continuation, total uninterrupted guided duration was ~22.3 seconds, furthest player Z1460.71, seven bounces in total, ~646 world units longitudinal advance from initial Z815. The second segment was resumed without teleport, velocity injection or reselecting momentum. In captured CSVs, all logged samples have APV=true and protected authored root childCount=15; zero runtime errors were observed in the bounded trial callbacks.

Last continuation samples showed player position near X9.31,Y-3.34,Z1460.71, speed decaying to zero and status 'No reachable landing'; it was a gameplay route failure, not a Unity exception. The Fall and Late Swamp independent starts also failed to sustain an entire route with this simple steering heuristic. Do not make art changes or label G03 complete solely on this evidence. Fast camera-only visual sweeps at 60 world units/s were recorded separately in the previous G03/G07 report, but those are not normal gameplay.

**Evidence:**
- work/authored-course-phase10-g03-guided-20261115/G03_SpringGuided_NormalPhysics_8sec.csv
- work/authored-course-phase10-g03-guided-20261115/G03_SpringGuided_Extended_15sec.csv
- work/authored-course-phase10-g03-guided-20261115/G03_Guided_Continuation_20sec.csv
- work/authored-course-phase10-g03-guided-20261115/G03_FallGuided_FromDevStart.csv
- work/authored-course-phase10-g03-guided-20261115/G03_LateSwampGuided_FromDevStart.csv
- work/authored-course-phase10-g03-guided-20261115/G03_GuidedB_Gameplay_Contact.jpg and G03_GuidedC_Gameplay_Contact.jpg
- Individual camera screenshots in the same evidence folder. Captures show a normal gameplay HUD and recognisable Spring/Fall progression; discrete screenshots do not rule out momentary LOD popping or shadow/reflection discontinuities between frames.

**Remaining G03 gate:** sustained high-speed actual playable traversal through all biomes (including Late Swamp), frame-continuous LOD cross-fade and shadow/reflection popping inspection, and automated guidance robust enough not to miss landings, or manual player input review. No evidence yet to persist a new LOD optimization into the test scene.

## G05 local-light and additional-shadow audit

Edit Mode scene authored lights: two Directional lights, one active Mixed/Soft-shadow sun and one inactive presentation directional. There were no active scene-local spot/point/rectangle lights in Edit Mode. Runtime generated mushroom prefabs can spawn additional Point Lights; therefore only checking saved scene Edit Mode would miss them.

| Active dev start | Active directional | Active point | Active local shadow lights | APV | Root children |
|---|---:|---:|---:|---|---:|
| BeforeSpring Z465 | 1 | 0 | 0 | loaded | 15 |
| Spring Z815 | 1 | 3 | 0 | loaded | 15 |
| Fall Z1450 | 1 | 1 | 0 | loaded | 15 |
| Late Swamp Z1955 | 1 | 1 | 0 | loaded | 15 |

Spring source of the local lights: spawned Holy Mushroom (Clone)/CFXR3 LightGlow Mushroom/Point Light. Runtime Spring active point positions near Z960.80, Z1005.77 and Z1034.94, all Y4.39, with range 4 world units and shadows None. Closest pair centers separated 34.28 world units; combined light range 8 => **zero sphere overlap**. This means there is no clustered point-light overlap or extra point-light shadow map to optimize among the sampled set. Their visual impact at other view positions, shader-specific use and performance costs in GPU milliseconds remain unmeasured.

**Reversible A/B/A:**
- Game camera Spring Z807: active lights ON 535 draws/242 SetPass/859,958 submitted tris; temporarily disabled all three active local lights, same counts; original and disabled screenshot pixel-identical; all restored from instance-ID ledger.
- Closer gameplay camera Z951 with unchanged X/Y/FOV, CinemachineBrain disabled temporarily in Play Mode: ON 373 draws/162 SetPass/614,512 triangles; OFF 373/162; restored 373/162. Image ON/OFF/RESTORED pixel-identical, including pixels changed >=12/255 or >=32/255 = **0%**.
- After the closer test, all 3 lights were explicitly restored, gameplay camera was returned to original Z807 and brain enabled; all restoration keys cleared, scene not dirty. Effect light assets and source prefabs were not touched.

**Decision:** Complete G05's practical local-light overlap and shadowless-fill criterion as an inventory check **[x]** for the current PC test scene. Do not disable these effects or modify PC RP light settings from this evidence. Any precise GPU time impact belongs to pending G08; an 'unchanged UnityStats draw count' does not prove zero GPU fragment/lighting cost.

Evidence under work/authored-course-phase10-g05-lights-20261115/: original/disabled/restored Spring and Z951 PNGs, analysis scripts, metrics JSON and contact sheets. Both comparisons were pixel-identical at the captured static views.

## G10 preliminary repeated-start and pooling safety check

During active Play, sampled GridCourseStreamer and authored root on Spring and repeated developer starts across Spring, Fall, Late Swamp and return to Spring. Baseline Spring snapshot: root 15, active grid slices 48, cached runtime instances 96, cumulative created 96, 0 destroyed, 121 active launchers and 46 inactive, pool hits 1,539. Later snapshots after biome changes show cumulative created instances only 98, no destroyed objects, pool hits rising to 2,855 and stores to 2,945, protected root 15 and APV loaded. Because some of these reads happened during stage preparation or after a natural hammock reset, exact active/pooled counts are transient; **do not label stable resident memory, culling correctness or leak freedom verified**.

**Remaining G10:** repeat genuine loss→restart cycles with gameplay fully ready at each checkpoint, compare pooled/active counts after full cycle completion and memory/profiler snapshots, validate animated bounds/culling near camera edges and check spawned objects recover from recycled/disabled states. The observed small created count increase (+2) across different biome asset needs is not itself proof of either leak or no leak.

## Integrity and next action

Saved scene optimized grass casters and scene-owned coin prefab remained as previously applied; no new G03, G05 or G10 setting was promoted because no new safe measurable scene optimization passed all cost+visual checks. Final Unity Editor: Play stopped, authored scene clean, 18 roots, zero errors/warnings. Phase G07 remains previously complete; G02/G03/G08/G10 remain open. Next: G03 robust actual course traversal with landing steering/visual QA or G10 repeat reset/culling test with stable memory/instance diagnostics, while keeping genuine GPU timing under G08.
