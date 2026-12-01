# FunGuy — Phase 10 G01 live Unity MCP Frame Debugger captures

**Date:** 2026-11-13  
**Project:** D:/Work/FunGuy, branch Test-Great-Look  
**Scene:** Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity  
**State:** **Four native gameplay-camera Frame Debugger captures PASS; G01 still PARTIAL** pending reliable transparent-overdraw, group-isolation and GPU timing. No build, rebake, shader/material/RP/postprocessing changes or Git commit.

## Correct existing MCP connection

The active Unity project uses **MCP for Unity** (UI package version v10.3.0), **HTTP Local at http://127.0.0.1:8090**, session `FunGuy@4c74fdf52ee2a695`. This is not the separate `chatgpt-use` operator bridge on port 3847. Initialized MCP successfully with protocol 2025-06-18; server identifies as `mcp-for-unity-server` version 3.4.11. Read `mcpforunity://instances`, `mcpforunity://editor/state`, `mcpforunity://project/info`, `mcpforunity://custom-tools`, and `mcpforunity://tool-groups` before running probes. Enabled the MCP **profiling** and **scripting_ext** groups for this session, no project package edits.

Native Unity before testing: correct authored scene open, **isDirty=false**, Edit Mode, no compilation, 0 console errors/warnings. The previous 111-GI / 72-cell optimized APV bake was **already finished**, so **no rebake was performed**.

## How the capture was made

1. Enabled native `manage_profiler` and standard Unity Play in the isolated authored scene.
2. An initial correct Frame Debugger operation captured 201 events, **but those belonged to SlingShotCamera** during the pre-run state. This is NOT counted below as a gameplay-camera sample.
3. Read the source of the existing Editor-only `AuthoredCourseDevStarts.RequestStart(Point)` API. Used it during Play only; no serialized startup toggles. Each requested point caused its existing game reset, grid preparation, standard hammock launch, player positioning and Cinemachine target warp.
4. Registered a temporary **self-removing, max-600-tick EditorApplication.update callback** to pause the game as soon as `dev.IsReady` became true. This was necessary because an earlier unobserved Spring test naturally fell and reset before inspection. Verified the exact `dev.LastStatus`, player Z, `EditorApplication.isPaused=true`, and **Camera active / SlingShotCamera inactive** before each capture.
5. Enabled Frame Debugger only while paused, called `frame_debugger_get_events` in pages of 50, and saved **every named event with its index** to CSV. The MCP tool's initial enable response reported `event_count=0`, but the subsequent real event retrieval consistently returned nonzero events; only actual fetched events are counted.
6. Verified during Play that `ProbeReferenceVolume.instance.DataHasBeenLoaded()=true` in the BeforeSpring snapshot. The earlier completed static GI/APV report independently verified 72/72 cells loaded during authored-scene Play. The APV loaded status was **not sampled individually at all four poses in this new pass**.

## Native gameplay-camera Frame Debugger results

These are **single paused PC Editor render-graph snapshots at four different dev-start viewpoints**, not paired GPU benchmark measurements. Event counts can include SRP-batched or compute events and **are not equivalent to `UnityStats.drawCalls`**. The camera positions do not match the four locations in the previous 192-frame UnityStats baseline.

| Event category | BeforeSpring Z465 (Swamp border) | SpringMain Z815 | FallMain Z1450 | LateSwampMain Z1955 |
|---|---:|---:|---:|---:|
| Main light shadowmap | 29 | **35** | 18 | 23 |
| Depth/normals prepass | 12 | **18** | 15 | 11 |
| Opaque rendering | 120 | **147** | 140 | 127 |
| Transparent rendering | 4 | **9** | 8 | 6 |
| Bloom | 16 | 16 | 16 | 16 |
| SSAO (including resolve) | 5 | 5 | 5 | 5 |
| Screen-space UI | 21 | 19 | 19 | 19 |
| Other (GPU skinning, LUT, skybox, copy, post, final) | 8 | 8 | 8 | 8 |
| **Total fetched events** | **215** | **257** | **229** | **215** |

The present Spring test has the highest snapshot event count, **42 events above LateSwampMain**. Its excess includes +20 opaque, +12 main shadow, +7 depth, +3 transparency, while Bloom and SSAO event counts remain unchanged. This is a **pass-count/hotspot clue only**; neither shader pixel cost nor GPU milliseconds follow from count alone. Per-object attributions and blending/overdraw have not yet been extracted.

**Raw event CSVs:**
- `work/authored-course-static-gi-rebake-20261113/G01_FrameDebugger_Live_BeforeSpring_Z465_20261113.csv`
- `work/authored-course-static-gi-rebake-20261113/G01_FrameDebugger_Live_SpringMain_Z815_20261113.csv`
- `work/authored-course-static-gi-rebake-20261113/G01_FrameDebugger_Live_FallMain_Z1450_20261113.csv`
- `work/authored-course-static-gi-rebake-20261113/G01_FrameDebugger_Live_LateSwampMain_Z1955_20261113.csv`

**Historical independent baseline:** The earlier `G01_UnityStats_4biomes.csv` holds 192 actual Editor GameView frames at Z235/Z800/Z1360/Z1980, all with APV loaded, draw-call medians 594/694/548/547 and SetPass medians 229/279/225/215. These values must not be directly subtracted from this new Frame Debugger event count.

## Timing limitation

Native `manage_profiler` enabled CPU/GPU/Rendering areas; an earlier `get_frame_timing` query during a play transition returned an available CPU sample but **gpu_frame_time_ms=0.0**, which does **not** establish a valid zero-cost GPU. No reliable per-pass GPU timings or standalone hardware results were captured. Do not report mobile FPS or device VRAM from these Editor event counts.

## Cleanup and follow-up

**Native closeout:** `frame_debugger_disable` success, `profiler_stop` success, `manage_editor.stop` success, active original authored scene `isDirty=false`, loaded root count 18, **0 Unity console warnings/errors**. No changes to scene/bake, quality, original grades, runtime shaders, or original gameplay scene; no player build or commit.

**G01 remaining work:**
- Record valid **per-pass GPU frame times** at matched camera poses if Editor GPU Profiler supports them, otherwise leave this as a device/player profiling gate.
- Quantify **water/foliage transparent overdraw** with a supported visualization or controlled Play-only A/B (pixels/frag cost), not merely nine Spring transparent event names.
- Use controlled, reversible Play-only group toggles with fixed camera to separate **interactive**, **near fixed vegetation/rock**, and **distant/background** passes, and collect actual frame submissions + visual changes.
- Later measure moving runner LOD/shadow transition, and test any geometry change one at a time. Leave all art grading/green bounce decisions unchanged until separate user feedback.

**Conclusion:** The correct existing MCP connection is verified and usable; the G01 Frame Debugger event capture blocker is **resolved**. **G01 stays unchecked** because total rendering cost isolation and true overdraw/GPU evidence are not yet established.

