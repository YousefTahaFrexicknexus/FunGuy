# FunGuy — D05 Spring canopy gap: three real movement states and safe A/B toggle

**Date:** 2026-11-12. **Status:** D05 visual completion check **PASS** for an **optional Play Mode geometry experiment**, **not** a permanent or artist-approved tree placement.  
**Workspace:** `D:/Work/FunGuy`, authored fixed-course prototype scene.

## What the user selected

User-set effective directional sun is **Unity Euler (77.647438, 90, 90)**, pointing down and toward +X. This is the authoritative lighting baseline. The test used the *unchanged normal* PC post-processing profile, warm active sun and original game camera; **neither X40 nor X90 was substituted**.

The tested opening is a physical geometry move, not artificial shadow disabling:
- Spring segment 5, `TFF_Aspen_Tree_03C`: (−15.860, 1.850, 814.956) → (−20.860, 1.850, 814.956)
- Spring segment 5, `TFF_Aspen_Tree_02D`: (−17.670, 1.820, 823.669) → (−22.670, 1.820, 823.669)

Both instances have LODGroup renderers, **zero colliders**, and original material, shadow and LOD settings. They were moved **only in Editor Play Mode**. The default authored scene remains unchanged.

## Actual A/B camera evidence

Recorded six screenshots: original vs the same two Spring trees moved −5 X, across **three physical gameplay states**. Each pair used the exact same frozen player/camera position and the current user sunlight. The original trees were restored after every pair.

| State | Movement evidence | Game View resolution | Fraction of changed pixels (channel delta ≥12) | Central lane brightness change |
|---|---|---|---:|---:|
| Descending approach | Real Rigidbody moving toward first Spring lily pad; player approximately (3.8, 3.709, 812.658) | 765×499 | **14.338%** | **+4.39** grayscale luma |
| Post-bounce apex | Real `PlayerBounced` event; first post-bounce positive→negative vertical velocity at (3.8, 1.650, 816.689) | 1902×870 | **17.514%** | **+4.39** |
| Landing contact replay | Separate real physical landing on same pad with one `PlayerBounced`, one `OnMushroomLanding`, zero failures; (3.8, 1.085, 814.252) | 1902×870 | **18.663%** | **+6.68** |

**Visual inspection:** all six views show the current and next lily-pad landing surfaces. The shift opens a brighter strip on the bank and subtly increases lane brightness while retaining foliage shade, tree silhouettes, and depth. The jump/landing HUD remains readable. This satisfies **D05's discrete moving-camera *approach/apex/landing readability* check** for an isolated trial.

**Evidence and limitations:** The original and shifted image inside each state are at identical resolution, but Unity's Game View changed size/aspect *between* the approach and the later apex/contact states (765×499 vs 1902×870); therefore **only within-state pixel percentages are controlled A/B comparisons**. This is real physics-based checkpoint evidence, not a continuous recorded video, volumetric shaft simulation, player-side GPU benchmark, final 1080p signed-off art pass or a complete course traversal. The landing-contact phase was **separately replayed** rather than continuously following the first apex.

Saved files:
- `work/authored-course-phase6-20261112/D05_three_stage_20261112/D05_three_state_original_vs_tree_gap.png`
- `.../D05_three_state_diff_montage.png`
- `.../D05_three_state_comparison_metrics.json`
- `.../D05_approach_original.png` / `D05_approach_shifted.png`
- `.../D05_apex_original.png` / `D05_apex_shifted.png`
- `.../D05_landing_original.png` / `D05_landing_shifted.png`
- `work/authored-course-phase6-20261112/D05_three_stage_apex_status.txt` and `D05_three_stage_landing_status.txt`

## Opt-in, reversible editor control

Added `Assets/Editor/FunGuyAuthoredCourse/FunGuySpringCanopyExperimentMenu.cs`.

Open the **separate authored prototype**, enter Play Mode, then choose:

**Tools → FunGuy → Authored Course → Spring Canopy → 01 Apply Two-Tree Opening (Play Mode)**

Use **02 Restore Original Tree Positions (Play Mode)** to revert. Leaving Play Mode also restores the source tree positions. This is an Editor-only menu, not a runtime/player feature and not a saved scene override. It refuses nonprototype scenes, refuses to move unexpected objects, verifies that both tree roots have original expected positions and no colliders, leaves their shading/shadows enabled, and avoids overwriting any changes made by another system while Play is running.

**Validation:**
- Unity imported the script and completed compilation without error; menu class loaded from Assembly-CSharp-Editor and received a distinct Unity GUID.
- In an actual Play Mode test, `EditorApplication.ExecuteMenuItem` returned true for Apply and Restore; both original world coordinates were restored exactly.
- In a second test, Apply was left active until exiting Play Mode. Upon return to Edit Mode, both trees matched their original coordinates; the scene was clean and the **saved .unity file SHA256 remained identical to its pre-test checkpoint**.
- All 15 authored environment roots, actual user sun angle and source material/prefab assets were unchanged; there were zero additional gameplay colliders.

## Decision

**D05 completed for safe Spring canopy experiment and landing readability**, while **retaining the original trees as the default authored layout**. The experimental opening is reproducible on demand and its measurable effect is recorded. No source scene or tree prefab was edited, and the alternative X40 sunlight was not activated.

The **D04 volumetric warm shaft route** is still pending: no volumetric shafts/light cookies have been installed; moving geometry alone doesn't constitute shafts. Next executable item **D06** is a restrained cool fill on the player and landing, with the user sun intact. Keep D05 offset opt-in; do not silently persist it as default.
