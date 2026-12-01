# FunGuy — D06 initial selective cool fill A/B (partial)

**Date:** 2026-11-12. **Scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`. **Status:** **D06 pending**; two selective light intensities tested and discarded as too subtle.

## User-locked baseline

Effective sun rotation **(77.647438, 90, 90)**, warm intensity 2, soft shadows strength 0.35. The source `PC_PP_Profile` was active and unchanged. Existing Spring source prefabs, pads, scene and materials were not edited or saved.

## Controlled Editor Play test

Started from the real Spring gameplay motor's falling approach near world **(3.8, 3.69, 812.66)**. Paused at a fixed gameplay camera and captured an original/unchanged view.

Temporarily added a **shadowless, blue/cool Point Light** at (3.8,4.7,815.47), range 11, RGB (0.58,0.80,1.00). The temporary light had only `renderingLayerMask=128` and **four actual target mesh renderers** (two active frog skinned meshes and two lily-pad surfaces) received the matching additional rendering-layer bit. Nearby foliage kept its original rendering layer and was not explicitly lit. Renderer masks were captured in `D06_20261112/renderer_masks_before.csv` before manipulation.

Two intensities on the **same paused pose/camera** were tested:

| Light intensity | Fraction of image pixels changed (RGB >=12) | Central player ROI mean luma | Outcome |
|---|---:|---:|---|
| No fill | Reference | 69.65 | Existing |
| Cool fill **0.55** | **0.261%** | **69.76** | Too subtle |
| Cool fill **1.6** | **0.286%** | **69.96** | Still too subtle |

At 0.55, lower landing crop luma increased +0.20, left foliage +0.01 and right foliage +0.02; this is useful isolation but not a meaningful readability improvement. Higher 1.6 also produced a very limited response.

Read-only shader inspection of `Assets/Toon Fantasy Nature/Shaders/TFF_CustomToonOutline.shader` confirms additional-light and light-layer shader paths exist (`_ADDITIONAL_LIGHTS`, `GetAdditionalLightsCount`, `GetAdditionalLight`, `_LIGHT_LAYERS`). The minimal visual response **does not prove that custom toon shaders lack light support**; shader variants, attenuation, material and active renderer selections warrant further diagnosis.

## Evidence

- `work/authored-course-phase6-20261112/D06_20261112/D06_approach_no_fill.png`
- `.../D06_approach_cool_fill_055.png` and `D06_approach_cool_fill_160.png`
- `.../D06_approach_cool_fill_AB.png`
- `.../D06_approach_fill_metrics.json`
- `.../renderer_masks_before.csv`

No standalone GPU/frame cost measured, no screenwide quality change, and **no fill was retained**. Before exiting Play Mode, the exact four original renderer rendering-layer masks were restored, the temporary light was disabled and destroyed, Unity `Time.timeScale=1`, `Application.runInBackground=false`; the user's effective sun remained at 77.647438/90/90. Saved scene SHA256 matched its checkpoint.

**Next D06:** If a fill is still desired, verify actual additional-light pipeline inclusion on the selected frog/pad materials using a focused, well-grounded light-layer probe and compare against a prototype-only material-side cool bounce/emission treatment; inspect player/landing readability during lateral and apex motion rather than endlessly increasing a low-effect light's intensity. Do not check D06 complete based only on a static image or claimed GPU cost.
