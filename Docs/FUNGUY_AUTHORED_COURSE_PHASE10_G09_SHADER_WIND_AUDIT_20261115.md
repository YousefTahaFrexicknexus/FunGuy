# FunGuy — Phase 10 G09 shader-driven foliage and interactive animation audit

**Date:** 2026-11-15  
**Scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`  
**Branch:** `Test-Great-Look`  
**Status:** **Foliage wind implementation already meets the main shader-driven/de-Animator objective; G09 remains PARTIAL** for spores/particles and actual offscreen animation CPU cost. **No asset or scene changes are justified by this audit.**

## Sources inspected

- Original authored optimized environment (`AuthoredEnvironment`), directly through Unity MCP in clean Edit Mode after Phase 10 G10 reset QA.
- `Assets/Toon Fantasy Nature/Shaders/TFF_CustomGrass.shader`: `VertexFunction` computes `_WindSpeed * _TimeParameters.x`, samples `_WindNoiseTexture` using `_WindScroll`/`_WindJitter`, and adds `WindScroll68.rgb` to `input.positionOS.xyz` (around lines 378–425).
- `Assets/Toon Fantasy Nature/Shaders/TFF_CustomToonVegetation.shader`: `VertexFunction` computes shared time-dependent wind scroll/jitter/noise and adds `WindScroll68.rgb` to vertices (around lines 362–407).
- `Assets/_Game/Scripts/LaunchPad/LilypadMotion.cs`: nearby player-facing interactive lily pads use DOTween movement/rotation, reaction to landing, OnEnable endpoint reset and OnDisable cleanup.
- `Assets/_Game/Funguy.MushroomRunner/World/MushroomLauncher.cs`: authentic trigger/collider and per-contact launch logic; earlier G03 normal-motor guided gameplay verified real bounce events (seven from Spring→Fall).
- Prior G10 live Play-mode animator/skinned mesh census and repeated restart test report `Docs/FUNGUY_AUTHORED_COURSE_PHASE10_G10_READY_GATED_RESET_POOL_MEMORY_20261115.md`.

## Unity scene inventory

Checked every active `Renderer` under the 15-segment `AuthoredEnvironment` root, using `Renderer.sharedMaterials` (no material instances created or serialized). Counts:

| Shader | Active renderer material slots | Renderer instances with nonzero shader wind |
|---|---:|---:|
| `Toon/TFF_CustomGrass` | 580 | **580** (`_WindSpeed` greater than 0.01) |
| `Toon/TFF_CustomToonVegetation` | 1,471 | **1,471** (`_WindScroll` or `_WindJitter` greater than 0.01) |
| **Total** | **2,051** | **2,051** |

These 2,051 slots used just **six distinct shared materials** in the sampled optimized scene. The census detected **zero directly attached `Animator` components and zero enabled directly attached `MonoBehaviour` components** on these foliage-renderer GameObjects. This does **not** exclude parent-controller scripts or externally controlled shader globals; it supports the narrower statement that a typical grass/leaf renderer is not updated by a dedicated local Animator script.

Earlier G10 Play-mode census of the exact scene showed zero active of two total Animator components and two active skinned mesh renderers with valid bounds and `updateWhenOffscreen=false`; this was from a static Spring start, not an animation performance capture.

## Decision and open gates

**Decision: preserve current shader wind and interactive scripts.** Replacing already GPU vertex-animated grass/trees with new scripts would add CPU cost and risk lighting/culling/visual regressions. Replacing collision-based lily-pad movement/launchers with purely visual shader wind would break gameplay interaction, so they must keep their existing script-based motion and physics.

Do not edit the stock shader source or the six shared foliage materials from this audit. No shader or per-object Animator replacement was applied; there is no measured Editor draw-call or GPU-ms improvement to claim.

**G09 remains OPEN** for full spores/particle animation inventory and representative offscreen scene-script updates/CPU profiler cost. One broad all-particle enumeration timed out during the previous G10 QA and must not be counted as completed analysis. G08 still owns real GPU pass/device timing; G03 owns moving-player silhouette and shadow/reflection acceptance.

## Integrity

Read-only source and Unity MCP inventory. Clean Edit Mode, no changed asset, material, prefab, renderer or hierarchy. Preserved accepted scene grass shadow-off and coin shadow optimizations, 72-cell APV, existing grades and GPU Resident Drawer. No player build, no Git commit.
