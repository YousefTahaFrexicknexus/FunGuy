# FunGuy — Phase 1 completion evidence: C04–C08

**11 November 2026 · Workspace `D:/Work/FunGuy` · branch `Test-Great-Look`**  
**Status:** All five camera/composition/geometry research tasks complete with documented limits. Source game scene, URP settings, source prefabs and project shaders are unchanged; no player build.

## C04: Real high-speed landing / runner readability

Four isolated Editor Play Mode approaches used the existing `RunnerMovementMotor`, `MushroomLauncher`, `MomentumSystem.SetMultiplierForDebug(4)`, dynamic Cinemachine camera and live collision events. Each run was **staged 22 units before an existing pad** and given an initial impulse; motor velocity, camera FOV, projected target bounds and bounce events were captured as genuine physics simulation, **not manual or continuous full-course gameplay**.

| Region / pad Z | Actual-motor samples | Max observed forward speed | Genuine bounce count | Death count | Early pre-bounce samples with visible target bounds >=24×12 px |
|---|---:|---:|---:|---:|---:|
| Swamp / 200.40 | 84 | 49.49 units/s | 2 | 0 | 3/3 |
| Spring / 811.62 | 83 | 50.00 units/s | 2 | 0 | 4/4 |
| Fall / 1450.72 | 80 | 55.00 units/s initial, ~46.47 after acceleration cap | 1 | 0 | 5/5 |
| Late swamp / 1958.60 | 86 | 46.47 units/s | 1 | 0 | 5/5 |

**Totals:** 333 camera/motor samples; **six** genuine bounce events; **zero** failure events; **24 unique nonblank 1280×720 (16:9) captures**. Maximum recorded camera FOV reached **90° in all four runs**. The bright pads and dark water/terrain gaps have visually distinct silhouettes in representative screenshots; the numerical projection checks confirm target presence but **do not certify per-pixel occlusion**. Sampled patch brightness is inconsistent enough that no arbitrary luminance contrast threshold is imposed as a universal pass gate.

**Gameplay-safe composition criteria for the next authored prototype:** On representative 16:9 approaches and while the target is the next actionable landing, show its center and at least **24×12 pixels of projected pad bounds** at 1280×720 in multiple successive frames. Preserve clear body/pad/hazard silhouettes, visible rim thickness and a trajectory corridor. Recheck under the final supported aspect ratios, all relevant hazard types, lateral steering and genuine long-run routes. Approve geometry only on *actual rendered silhouette*, not collider AABB alone. The selected pad may leave view after passing it; the next pad must replace it.

**Evidence:** `work/authored-course-phase1-20261111/C04_{swamp,spring,fall,late_swamp}_tier4_motor_camera.csv`, `C04_fast_pad_readability_summary.csv`, `C04_fast_motor_contact_sheet.jpg`, `captures/C04_*tier4_motor_t*_16x9.png`, `captures/C04_*_ANNOTATED_approach.png`, related run scripts/status.

## C05: Spring light reveal and landing composition

A **temporary conceptual** four-object side-bank/canopy blockout with a glowing central focal marker and a temporary warm spotlight was placed in Editor Play Mode near spring Z~909–941. No permanent tree/rock, sun, shadow, fog, APV, postprocess or prefab configuration was changed.

The concept was assessed from four **recorded real-Cinemachine camera poses** (approach, first landing, apex and next landing), then replayed at **matched, identical offscreen 16:9 camera poses** with/without the concept. These are camera-pose replays, not simultaneous live render frames; reproducibility was verified by matched pose/FOV CSV.

| Spring follow-camera pose | Target viewport (x,y) | Projected target in frame | Difference vs baseline |
|---|---|---|---|
| Approach | ~(.503,.471) | Yes | ~6,923 pixels changed luminance >20 |
| First landing | ~(.500,.460) | Yes | ~8,029 changed |
| Apex | ~(.402,.226) | Yes | ~74,120 changed |
| Next landing | ~(.612,.426) | Yes | Minimal: concept is largely behind the runner |

**Result:** Central landing/next pad retained in view while side canopy and a warm vertical focal area create a visually identifiable opening. **The primitive spheres/cubes and beacon are NOT accepted final art.** A warm local spotlight is **not** proof of the requested real diagonal sun shaft; final actual sun/shafts/shadow quality remains for later D04–D06 and shaft phases.

**Evidence:** `C05_C06_spring_follow_composition.csv`, `C05_C06_static_replay_ab.csv`, `C05_C06_matching_pose_contact_sheet.jpg`, 8 `captures/C05_C06_STATIC_*16x9.png`, sandbox code and status.

## C06: Conceal distant scenery while protecting the route

The matched A/B render from C05 additionally tested **two peripheral far rays** plus a route-center ray and a target-pad ray from each sampled pose. With temporary bank/canopy proxies enabled:
- Approach and first landing **both** left and right far rays became blocked by side geometry.
- **Center forward ray remained clear** during those approach/landing views.
- **Landing-pad target ray remained clear in all four** replayed camera poses; target's projected center stayed inside 16:9 frustum.
- Matched screenshot pairs visibly changed the peripheral background and apex massing; the changed pixels were **not** a misleading camera pose difference.

**Plan:** In the authored course, arrange actual rock/ground banks and taller tree/trunk/canopy masses outside player collision corridors, open a central spring canopy/landmark gap, use multi-depth silhouettes from ~35–160 camera depth, and retain just meaningful large mass at 160–200. Reject blockers that obscure landing and emergency steering margin. **Concept A/B passes sightline-placement testing, not finished modeled/animated foliage, occlusion-culling performance, or all-biome traversal.**

## C07: Far-scene impostor vs 3D geometry test

A separate temporary microstage used a fixed one-sided **quad card** versus a simplified 3-tier **24-crown-triangle 3D tree with a trunk**, all with URP Lit. Six matched viewpoints each: forward, two slightly steered, 90° side, simulated mirrored-below-plane camera and top/shadow-only. **18 16:9 screenshots.**

| View | Flat card vs empty: changed pixels | Low-poly 3D vs empty: changed pixels | Decision |
|---|---:|---:|---|
| Front | 2,312 | 1,178 | Both front-on candidates visible |
| Oblique side 90° | **0** | **7,245** | **Reject flat card**; disappears edge-on |
| Simulated reflection angle | 1,505 | 802 | Both can be exposed in mirror views |
| Shadow/top view | **0** | **3,604** | Card cannot provide useful tested shadow/top silhouette |

The source sun was nearly vertical. Top-view mark is a controlled sandbox test, not GPU shadow map analysis. The simulated mirror is **NOT native toon-water reflection**. Original `Camera`, `SlingShotCamera`, `CharSelectCamera` were all checked against the isolated sandbox coordinate, but their lack of visibility there cannot establish that they'd miss a card placed elsewhere in the real course.

**Decision:** **Do not adopt fixed 2D cards for general trees/canopy.** A low-poly 3D mesh remains a *far-only candidate* for later production-quality A/B and GPU benchmarking. No unmeasured FPS savings claimed. If camera-facing billboards are explored in future, test their actual orientation shader and shadows/reflections/LOD crossfade separately.

**Evidence:** `C07_proxy_views.csv`, `C07_pixel_audit.csv`, `C07_special_cameras.csv`, `C07_status.txt`, `C07_3d_vs_card_contact_sheet.jpg`, `captures/C07_{baseline,flat_card,low_poly_3d}_*16x9.png`.

## C08: Permanent camera-dependency restrictions

Full safety and revalidation matrix is in:

**`Docs/FUNGUY_AUTHORED_COURSE_GEOMETRY_CAMERA_SAFETY_RULES.md`**

It prohibits contact-surface impostors and blind hidden-face deletion; controls 0–35/35–80/80–160/160–200 depth zones; records special-camera, high-speed FOV, apex, steering, shadow, real-water reflection and APV/shaft implications; identifies events that force a new camera-angle review; and requires per-asset GUID, visual/performance A/B and rollback metadata.

## Final verification and scope

`work/authored-course-phase1-20261111/C08_phase1_verification.json`: **19/19 focused assertions passed** covering all four max-tier regions, 24 PNG captures, spring composition / target clearance, matched-image difference, ray occlusion, flat-card failure, 3D retention, reflected-view comparison and the restrictions file. All tests ran in isolated Editor runtime/source documentation without touching production tracked assets.

**Scope:** This completes Phase 1's **camera envelope, staging and material/geometry selection research**, not the finished playable authored level. A continuous player-driven run, real water shaders, final light treatment, baked APV, actual performance of simplified geometry, grid/launcher endpoint discrepancy and production build remain later phases. The next task in the main plan is **F01**, a safety checkpoint before creating the separate authored environment scene.
