# FunGuy — Phase 6 D11 Spring gameplay-camera art direction acceptance

**Date:** 2026-11-12 · **Scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity` · **Branch:** `Test-Great-Look`.

**Status:** D11 gameplay-camera **checkpoint review PASS** on real motor/event states under current saved Spring foliage/grass/water/shaft assets, with limitations. This is an internal technical/visual approval of the three frames, **not** a video of one uninterrupted full route, user art sign-off or standalone Windows GPU test.

## Exact captured stages

All images captured **765×499 Unity Editor Game View**, existing PC post-processing `PC_PP_Profile`, no extra D09 point light, original Skybox ambient and user directional sun Euler **(77.647438,90,90)**. All 15 scene-linked environment sections, 3 stylized warm shafts, 347 emerald leaf slots, 96 matte grass slots and 2 river slots persisted.

| Capture | Source | Gameplay result | Fixed central crop mean grayscale brightness | Fraction near-white (max RGB >=248) |
|---|---|---|---:|---:|
| Descending first-pad approach | True Rigidbody motor from Spring dev start until Y<=3.85 | Active runner at (3.800,3.726,812.655), velocity (0,−12.316,2.960); no bad state | **92.03** | **5.03%** |
| True bounce apex | Continuation from the captured approach, event-driven `PlayerBounced` | **1 bounce, 0 failures**, runner (3.800,1.650,816.704); vertical speed crossed positive to negative | **78.14** | **3.20%** |
| Contact/landing | **Separate replay** using real motor/collider and the measured first-pad approach pose | **1 PlayerBounced, 1 OnMushroomLanding, 0 failures**, runner (3.800,1.092,814.267) | **86.79** | **4.12%** |

**Visual assessment:** Main runner silhouette and next mushroom pads are readable in each frame; bright central shaft is localized, the warm riverbank remains bright without clipping the neutral slab and the darker bounce-apex camera does not make the course unusable. Score/momentum UI remain readable, including the `Perfect` bounce banner at apex/contact. Fractions of near-black central pixels were approximately 0%, 0%, 0.02%. The center scene brightness does vary between **78–92** as camera/composition changes; this is not identical-pixel exposure metering but it is not an unexplained all-white/black exposure failure.

**Evidence:** `work/authored-course-phase6-20261112/D11_final_spring_qa/D11_spring_approach_apex_landing_contact_sheet.png`, three original `D11_spring_{approach,apex,landing}.png` frames, `D11_spring_exposure_metrics.json`, `D11_approach_status.txt`, `D11_apex_status.txt`, `D11_landing_status.txt` and `D11_approach_to_apex_trace.csv`.

**Limitations:** Screenshots freeze only at discrete true simulation milestones, contact is separately replayed; continuous route/art direction review and optional user's aesthetic sign-off are future QA. Bloom/shafts and center crop vary naturally with camera movement. Screen 765×499 is not target PC 1920×1080; FPS numbers from Editor overlay are not validated GPU frame timing.

**Cleanup:** `Time.timeScale` restored to 1, `Application.runInBackground=false`; Unity exited Play Mode with scene clean, original frog start position, saved user sun angle and original prototype source file unchanged. No build/commit/source asset edit.

**Next phase:** Phase 7 S01 inspection of installed volumetric sunshaft renderer/Editor menu integration; existing three transparent stylized sun ribbons are a separate earlier layer and **not true volume-rendered light scattering**. Do not confuse their cost with S07–S10 volumetric sampling experiments.
