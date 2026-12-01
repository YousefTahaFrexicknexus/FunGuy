# FunGuy — Camera-dependent scenery and geometry safety rules

**2026-11-11 · Phase 1 C08 · Prototype-only design rules**  
**Owner:** The authored-course prototype (`D:/Work/FunGuy`). **Not authorization to edit production geometry.**

## 1. What the tests actually established

The source gameplay Camera has **200-unit far clipping**, dynamically uses approximately **70–90° vertical FOV**, and follows at a variable distance (approximately **8–10** world units). The current PC main directional-shadow range is **120 units**. In Phase 1, measured scripted real-motor Play Mode trajectories reached up to ~**55 units/s** at the maximum momentum tier across swamp, spring, fall and late swamp, with a total of **six genuine bounce events** over four staged high-speed runs. Normal gameplay / alternate launch / character-selection cameras have different pose or framing. Static offscreen 16:9 captures gave world-point and renderer-frustum projections, **not** real occlusion or GPU profiler data.

Key evidence:
- `Docs/FUNGUY_AUTHORED_COURSE_PHASE1_CAMERA_AUDIT_20261111.md` — full Phase 1 findings
- `work/authored-course-phase1-20261111/C04_fast_pad_readability_summary.csv` and `C04_*_tier4_motor_camera.csv` — real motor, scripted start and input, 1280×720 screenshots
- `C05_C06_static_replay_ab.csv` plus matched-pose before/after images — spring visual blockout, rays to peripheral background and prospective landing
- `C07_pixel_audit.csv`, `C07_special_cameras.csv`, `C07_3d_vs_card_contact_sheet.jpg` — isolated far geometry trial

## 2. Authoring rules, no assumptions

1. **Collision and play surfaces are sacred.** Do not substitute a card/impostor for any actual bounce pad, landing platform, collision-bearing tree, ground collider or meaningful hazard boundary. Keep the next intended landing target and safe/hazard separation visually distinguishable.
2. **Near (0–35 camera-forward units):** retain complete game interaction, pad rim thickness, top surface, depth against adjacent water/gaps, route-related collision and near silhouette. No card substitutes. No inferred hidden-face stripping from one static angle.
3. **Mid (35–80):** preserve landing chain, navigable lane, trail/hazard outline, landmark recognition, and silhouette of any collider that can enter the player's high-speed path. Simplification requires verified 90° FOV view and actual forward/lateral motion.
4. **Far (80–160):** noninteractive trunks, canopy silhouettes and broad terrain mass are valid candidates for LODs, but preserve visible multi-angle volumetric silhouettes and any shadow-making objects inside the 120-unit shadow distance. Prefer low-poly **3D** trees/rock mesh tiers to fixed camera-facing quads.
5. **Distant (160–200):** broad skyline, cliff, bank and canopy continuity; do not rely on hidden faces being invisible under every camera. Billboard cards can be explored only as **isolated background-only** components proven safe from all potential cameras/reflections, and never with an assumption they cast acceptable shadows.
6. **Beyond 200:** the normal gameplay Camera currently clips at 200, but this is **not a deletion license**: bounds, other cameras, reflection passes, sun shadows, camera tweaks, repositioned chunks and material changes can expose geometry. Use lifecycle streaming/LOD decisions rather than destructive stripping.
7. **Plan occluders around the *route*, not just the lens.** Bank/rock/trunk/canopy blockers should hide long peripheral views but leave (i) center route axis, (ii) immediate pad, (iii) next intended bounce, and (iv) emergency lateral correction corridor unblocked. The approved C05/C06 blockout is a **temporary geometry concept** only.
8. **Landmark light must not erase hazards.** Cool shaded water/gaps, brighter pad outlines and a clear central reveal are the baseline art direction. Avoid overblown pad bloom and wide flat fills that erase the rim or obscure depth. A temporary local warm spotlight/emissive beacon is *not* proof of final sunlight/shaft/APV behavior.

## 3. C07 rejection/acceptance decision

The one-sided flat-quad card was rendered at 1280×720 in a temporary scene-owned microstage, under matched baseline/quad/3D proxy cameras.

- Flat card: front-angle visible, but became **edge-on/invisible in oblique side view**, and **top-down shadow comparison detected no meaningful shadow**. **Reject it as a generally safe tree simplification**. A camera-facing version that always rotates to face the player was **not** validated; do not assume it fixes reflections or shadows.
- Low-poly 3D example: three cone-like canopy tiers with 8 segments each (**24 crown triangles**) plus a low-poly trunk primitive, retained a recognizable silhouette in forward, 4° side-steering, ~90° oblique side and mirrored-below-water camera. It also produced a top-down dark mark when rendered in shadow-only mode. **Candidate for prototype far-only tests**, not yet selected for production.
- Reflection: **only a manually mirrored camera** was tested, **not the game's actual toon-water reflection implementation**. Do not call native reflections validated.
- Special cameras: the 3 current camera variants (`Camera`, `SlingShotCamera`, `CharSelectCamera`) were checked for the sandbox test object (x500,z100); **none saw that isolated coordinate**. This cannot prove that cards at the actual course location are hidden from those cameras. Re-evaluate any moved mesh in all live camera paths.
- No stable GPU timing or material LOD cost was measured for either candidate. A 24-triangle crown is geometry complexity, **not** a performance win by itself.

**Decision:** Keep 3D massing for near/mid/most far scenery. Consider carefully scoped far-only 3D meshes. Reject fixed quads for trees that might appear side-on, shadow-cast, or reflect. If cards are revisited, create a new isolated test case with true billboard orientation, both sides/material transparency, reflections, shadow variant and GPU measurements.

## 4. Mandatory camera-change re-review checklist

When any of the following changes, re-run the indicated acceptance checks **before** retaining hidden-face removal, culling, mesh substitution or cards:

| Camera/world change | What breaks or becomes visible | Required re-check |
|---|---|---|
| Vertical/horizontal FOV, aspect ratio, dynamic FOV curve or rendering resolution | Wider lateral edges reveal missing backs/cards; close pad may move offscreen | 16:9 70/90° and all future supported screen ratios; projected pad rectangle, minimum legible area, nearby hazard silhouette |
| Follow distance, shoulder, target offset, damping or game speed | More side parallax and trailing visibility expose stripped backs and abrupt LOD swaps | Live motor + Cinemachine approach/bounce/apex/landing at maximum momentum and strong left/right steering |
| Camera pitch, vertical camera height or jump tuning | Close ground/landing can fall below the frustum or be covered by canopy | High and low camera probes, jump apex, falling recovery, under-branch and close target; at high Y/FOV70, ground 15 units ahead may be outside frame |
| Free-look, orbit, rotation, tilt, death replay, cinematic or photo mode | 2D planes become edge-on/invisible; off-axis backs and sky border become visible | All allowed yaw/pitch extrema, 90° side, rear/top views and continuity of distant banks |
| Character select, intro/slingshot, death/reset screens | Different isolated cameras and view distances expose completely different geometry | Captures from every additional camera in its actual state, including camera blend and overlay transitions |
| Reflection planes, custom toon-water shader, wetness and mirror effect | Card side and UV/backface visible via reflections despite normal gameplay occlusion | **Native water pass** A/B at close/mid/far; simulated mirrored camera alone is inadequate |
| Main sun angle, shadows/cascades, cloud shafts and APV changes | Missing shadows, silhouette gaps, occluder/blocker leaks and wrong indirect lighting | Shadow camera/depth pass, directional-light A/B with 120-unit range and far-LOD casting state; compare conventional probes and later APV sandbox |
| Fog density, post-processing, exposure, color grade, bloom | Pads merge with water or light destroys hazard contrast | Shaded, sunlit, backlit approach/apex/landing, representative PC and low-effect quality modes |
| Environment block authoring, overlap/seams, stream count and route grid | New sightlines across 160-unit blocks and occluders detach from the intended landing trajectory | All 15 authored segments, mid-to-late cross-biome continuity, original finite grid end discrepancy, entire route under real movement |
| LOD distances, cross-fade, culling masks, GPU occlusion, GPU Resident Drawer | Thin/flat silhouettes pop, occluders vanish early, reappearing shadow/reflection draw | Moving A/B on actual GPU build with explicit CPU/GPU timings; debug visualization of hidden faces and per-camera LOD state |

## 5. Every proposed geometry simplification requires an explicit approval record

For every simplified asset, create a ledger entry (later phase) recording:
- Biome, exact environment block/asset GUID and camera-relative distance interval.
- Whether it is interactive/collision-bearing, silhouetted, casts or receives shadows, contributes to reflection/water, and/or is seen from special cameras.
- Original 3D mesh, candidate low-poly mesh/card, material shader/rendering path, collision and shadows unaffected by replacements.
- Matched **1280×720 minimum / final 1920×1080** gameplay A/B at normal and max-speed FOV; left/right steer, apex and falling view.
- Pixel/silhouette/landing readability results and explicit failure/acceptance, not just an attractive static screenshot.
- GPU + CPU timing, draw/triangle and VRAM differences from a user-approved Windows build (or clearly label as Editor-only incomplete).
- Rollback path and the exact prototype-only scene or prefab that contains the experiment.

**No blanket cards, no blind hidden-face deletion, no source-prefab override, no assumption that far distance eliminates shadow/reflection responsibilities.**

## 6. Scope and later gates

Phase 1 defines the camera-safe **planning envelope**; it does not build the finished authored map. Uninterrupted player-driven full course completion, actual custom water reflections, final sun shafts, lighting/profile quality and GPU performance remain tasks in later phases. The first next work item after Phase 1 is the Phase 2 authored-course duplication task (check the main plan for its current pointer).
