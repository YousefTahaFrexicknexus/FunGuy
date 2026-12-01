## Update — persistent Spring lighting applied (2026-11-12)

The user explicitly authorized direct edits in the **test scene/test branch**, rather than more temporary experiment menus. The previous Play Mode-only two-tree −5 X toggle was retired; this update **supersedes** the earlier report's statement that the canopy change is not saved.

**Saved test scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity` (not the production `MushroomRunnerGameplay.unity`).

**Applied directly to saved scene:**
- **Four existing colliderless, source-linked Spring Aspen tree instances** were shifted left via scene prefab-instance Transform overrides only. Originals (X → final X):
  - `TFF_Aspen_Tree_03C` at Z814.956: **−15.86 → −30.86** (−15)
  - `TFF_Aspen_Tree_02D` at Z823.669: **−17.67 → −32.67** (−15)
  - `TFF_Aspen_Tree_01A` at Z830.94: **−16.66 → −29.66** (−13)
  - `TFF_Aspen_Tree_02D` at Z804.83: **−18.49 → −30.49** (−12)
- New **`SpringSideSunbeams`** scene root holding **three always-visible, stylized transparent warm shafts** at Z834, Z863 and Z900, aligned with the user's slight +X sun tilt. They use **one** original prototype-only URP shader `FunGuy/Prototype/SoftSpringSunshaft`, **one** warm additive material `SpringSideSunbeam_WarmAdditive.mat`, and **three** persistent mesh assets under `Assets/_Game/LightingExperiments/AuthoredCourse/Meshes/`. Two crossed soft-edged ribbons per shaft; **576 triangles per shaft, 1728 total**, no colliders or active shadow casters.
- No optional Play Mode menu remains: old `FunGuySpringCanopyExperimentMenu.cs` and its meta were removed because the scene itself now shows the treatment.

**Evidence from real Unity Game view:**
- `work/authored-course-phase6-20261112/D05_persistent_spring_20261112/spring_before_persistent_change.png` — original user-sun baseline.
- `.../spring_four_trees_open.png` — after four-tree widening, about **19.2%** of pixels changed (same frozen Spring camera); the left-side opening became visible, but the lane still dark.
- `.../spring_wide_open_with_sunshafts.png` — saved four-tree opening **plus visible shafts**; about **38.2%** pixels changed versus the original baseline; central-crop luma **91.24 → 102.21**. These are Editor screenshot metrics, **not** GPU cost or proof of physically volumetric scattering.
- `.../spring_persisted_three_phases.png` — **three actual gameplay-camera states:** physical descending approach, real `PlayerBounced` apex, separately replayed real `OnMushroomLanding` contact. The three shafts and the next lily pad remain readable under the normal PC volume. No course collider was added.
- The source scene remained clean after saving and after Play Mode exit; the effective original sun remains **`(77.647438, 90, 90)`**. All 15 authored-section instances remain present. The source `Other.prefab` hash matched the pre-D01 source checkpoint **SHA256 917f7c…a5dcf**, and there is no tracked prefab diff. The existing `BlockSpawner.cs` tracked change is unrelated.

**Scope caveat:** These are **stylized additive light shafts**, not true URP volumetric fog/ray-marching, not baked GI/APV, and they have **not** been standalone Windows-player GPU-profiled. Later Phase 7 volumetric/performance work still applies. D04's **visible warm shaft route/landing camera composition** is satisfied in this test scene, while advanced volumetric realism is explicitly **not** claimed. D06 selective cool fill remains open; earlier 0.55/1.6 point-light trials were too subtle to retain.

**How to view the actual change:** Open `MushroomRunnerAuthoredCoursePrototype.unity` in Unity, enter Play Mode, use the existing SpringMain Z815 dev start (or play through normally). The trees and beam root are now **saved and active by default**; no toggle is required. Backups of the pre-change prototype and plan live under `work/authored-course-phase6-20261112/D05_persistent_spring_20261112/`.

---

# FunGuy — Phase 6 D05: User-side sun and Spring canopy-light experiments

**Date:** 2026-11-12.  
**Workspace:** `D:/Work/FunGuy`. **Unity:** Editor only.  
**Status:** D04 and D05 **PARTIAL**; user's authored sun baseline preserved. No source prefab or production quality change, no player build, no commit.

## User's authoritative sun direction

The user explicitly changed the effective Spring scene directional light to **Unity Euler `Vector3(77.647438, 90, 90)`**, wanting sunlight slightly from the side and through trees.

Unity Editor inspection **before and after all probes** confirmed:
- Effective `RenderSettings.sun`: enabled `Directional Light` instance sourced from `Assets/_Game/Prefab/Environment/Other.prefab`, in the saved authored prototype scene.
- Saved global/local Euler: **(77.6474, 90, 90)**. `transform.forward` ≈ **(+0.21393, −0.97685, 0.00000)**. This is sunlight toward +X and downward, tilted about 12.35° from vertical; the light arrives laterally from the −X/left-bank side.
- Source amber color `(1.000, 0.799, 0.429)`, intensity 2.0, Soft shadows strength 0.35.
- This is **now the user's preferred baseline**, superseding our earlier X40/Y0 candidate. Do **not** automatically restore X90/Y0 or overwrite this saved scene light.
- `Assets/_Game/Prefab/Environment/Other.prefab` source asset is **unchanged**. The authored prototype scene checksum differs from the older pre-D01 checkpoint because the **user intentionally changed and saved the sun rotation**. Never label this an unexpected dirty scene or revert it without permission.
- To provide a reproducible alternative safely, created the **independent disabled prefab** `Assets/_Game/LightingExperiments/AuthoredCourse/Spring_TrialLightingRig_UserSide_77p647_90_90_DISABLED.prefab`, with a distinct GUID, exact 0° angular delta from the user sun, Light and Volume disabled, profile linked to independent `PC_PP_SpringTrial`; **not instantiated** in the playable scene. The old X40 trial rig remains another disabled alternative, **not** the active lighting decision.

## Read-only shadow-source projection around the first Spring pads

Ray-to-AABB candidate analysis, **not actual per-leaf GPU visibility**, sampled seven positions at Spring pads:
- First target: X3.80, Z815.47, 5 points around it.
- Next targets: X−4.93, Z834.08 and X3.57, Z852.25.

For light rays aimed upward from these targets, the user's angle intersects 10 candidate renderer bounds across 5 parent groups, compared to 21/6 with an *exploratory* side70 Euler and 30/11 with the previous X40 Euler. The actual visible/shadowing geometry may be much smaller than those large tree bounds.

Source evidence: `work/authored-course-phase6-20261112/D05_user_angle_sunray_bound_candidates.csv` and `D05_Aspen_shadow_roots.csv`.

## Controlled single-camera Editor Play experiments with **normal PC post-processing**

All A/B captures used the existing gameplay camera in `SpringMain` (camera about X0.49, Y20.22, Z809.5), paused at a matched viewpoint with actual user sunlight, normal PC_PP_Profile and existing bloom. Images are **765×499** Unity Editor Game View screenshots, **not** a Windows-player 1920×1080 rendering or GPU benchmark.

| Test | Shadow/geometry manipulation (Play Mode only) | Pixels altered by ≥12 RGB levels | Central lane mean luma | Decision |
|---|---|---:|---|---|
| Individual tree shadow | Switch shadow casting off for one LOD0 renderer of left Aspen X−24.94, Z802.72 | **0.123%** | 90.045 → 90.045 | Ineffective, reject |
| Whole Spring Aspen shadow group | Temporarily turn off shadow casting for 37 LOD renderers, leaving tree geometry on | **75.09%** | 90.045 → 120.840 | Too broad: flattens shade, reject |
| Four targeted left-bank tree shadows | Turn shadow casting off for 4 Aspen LOD0 renderers near X−15 to −21, Z804.83–823.67 | **3.62%** | 90.045 → 90.192 | Useful region, but do not commit fake shadow-only gap |
| **Real canopy geometry gap trial** | Temporarily shift two source-linked, **colliderless** Aspen LODGroup roots **5 world units left**, preserving visible leaves, shadows and LODs | **11.10%** | 89.876 → 90.295 | More promising silhouette opening, but final camera-motion review not complete |

The broad shadow test proves the user's angle does produce a prominent natural forest-shade pattern. The single-tree bounds hit had almost no visible effect, demonstrating why shadow-space AABB intersections **must not be mistaken for actual leaf shading**.

For the **real geometry** trial, the exact source-linked trees were:
- `TFF_Aspen_Tree_03C`, Spring authored segment 5, initial **(X−15.860, Y1.850, Z814.956)** → temporary **X−20.860**.
- `TFF_Aspen_Tree_02D`, Spring authored segment 5, initial **(X−17.670, Y1.820, Z823.669)** → temporary **X−22.670**.

Both tree root groups had **0 collider components** and retained full renderer/LOD/shadow settings. Both original positions were restored **2/2** after screenshots. The full 37 Aspen renderer shadow modes were restored **37/37**, and the separate selected four restored **4/4**. No changes were saved into scene or original prefabs.

### Visual evidence

- `work/authored-course-phase6-20261112/captures/D05_user_side_angle_tree_shadow_AB.png` — individually disabled shadow (negative).
- `.../captures/D05_user_sun_broad_Aspen_shadow_AB.png` — all 37 Aspen shadows off (too flat).
- `.../captures/D05_user_sun_local_left_4_AB.png` — limited shadow-only region (not saved).
- `.../captures/D05_userSun_two_trees_shift_AB.png` — **actual geometry opening candidate**, original / two trees shifted / difference.
- `work/authored-course-phase6-20261112/D05_two_tree_real_gap_AB_metrics.json`, `D05_user_sun_local_left_4_AB_metrics.json`, `D05_user_side_broad_Aspen_analysis.json` — numeric A/B analysis.
- `D05_side_sun_tree_shift_restore.csv` — exact reversible positions; `D05_local_left_Aspen_restore.csv` and `D05_spring_broad_aspen_shadow_restore.csv` — restored shader-shadow states.

### Safety / status / next work

After the tests, Unity returned to **Edit Mode**, `scene.isDirty=false`, `Time.timeScale=1`, `Application.runInBackground=false`, original **user-set sun** rotation (77.647438,90,90) still effective; 15 authored environment sections intact. Seven checkpointed production prefab/profile/material files stayed byte-for-byte unchanged; the plan document is intentionally updated, and the authored scene's new sun angle was the user's saved change. The only existing tracked source diff remains the previously approved opt-in `BlockSpawner.cs` integration.

**D05 remains unchecked.** The two-tree gap's *single still camera* shows a meaningful silhouette change but does **not** yet verify the same opening over moving approach, bounce apex and landing, nor a final warm volumetric shaft route. User approval of any saved canopy repositioning remains outstanding; **do not persist tree changes by inference**.

**Next executable step:** Use the user's exact saved sun and the recorded **two-tree −5 X offset** inside a temporary Play Mode comparison through approach → bounce/apex → landing, compare next-pad readability and dappled shadows against the unmodified state. If it is visually beneficial, create a prototype-only reversible instance-override/configuration for an optional longer trial—without modifying original environment prefabs. Actual volumetric shafts are a later task and must not be claimed from tree shadows alone.