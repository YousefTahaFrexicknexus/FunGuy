# FunGuy — Phase 11 P03: atlas comparison preparation and live-bridge blocker

**Date:** 2026-11-18  
**Branch:** `Test-Great-Look`  
**Scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`  
**Current task status:** **P03 [ ] BLOCKED / NOT TESTED.** No main-shadow atlas resolution has been changed or accepted. No scene, shared URP asset, copied scene RP asset, prefab, lighting, project settings, or build was modified in this session.

## Confirmed source state (disk, not live Unity rendering)

The existing saved scene-specific profile is `Assets/_Game/LightingExperiments/AuthoredCourse/SceneOptimizations/P02_PC_RPAsset_TwoCascades_Authored.asset`. Previous P02 verified 120m shadow distance / 2 cascades / **4096 main atlas** in Play via the `AuthoredCourseRuntimeQualityOverride` script on the scene's `AuthoredCourseDevStartController`, restoring the shared PC profile with 4 cascades when Play stops.

Read-only source integrity on Nov 18:
- Existing saved authored scene SHA256: `caae2ee35d69797cb7abbf71ef2411ceb0d09939c197c5150b54f16d942cd07a`
- Scene-owned two-cascade RP asset SHA256: `c9a1181a4119818d8106c9263b1272d78bca1a4316eef1f3a2d9441a10ea3388`
- Shared PC RP asset SHA256 (from P02): `62acd88bf1c0f39768c477d0b77bbd46b6a4a15ce023226c57669d68b49c2ffb`
- Original QualitySettings hash recorded at P02: `cd82d2830f2e39c73ebc0fbf50386eeff04fdb6ba330150ae2fa43f985ad5443`
- Byte-for-byte backup copies of **the two scene-owned baseline files** were placed at `work/authored-course-phase11-p03-20261118/BASELINE_AuthoredScene.unity` and `.../BASELINE_P02_AuthoredQuality.asset`. The copies' SHA256 checks match the source hashes above.

## Connection diagnosis and restoration attempted

- Unity 6000.3.9f1 running and its visible main window title confirms FunGuy is open on `MushroomRunnerAuthoredCoursePrototype`. Multiple Unity asset import workers are normal for that project; no extra Editor was launched, no Unity process was terminated.
- At first, **neither loopback TCP 8090 nor 8080 accepted connections**; no active `mcp-for-unity` HTTP server process existed. The Unity MCP plugin is installed at `Library/PackageCache/com.coplaydev.unity-mcp@8fb1cb72a1f3` (v10.3.0).
- The exact cached, **offline** server executable was found in uv: `uvx --offline --from mcpforunityserver==10.3.0 mcp-for-unity`. An external local-only server was started with `--transport http --http-url http://127.0.0.1:8090 --project-scoped-tools`. Its stdout/stderr logs are under the work folder. Port8090 is again listening and JSONRPC initialization/listing of tools works.
- **Blocking problem:** Even with the HTTP server running, its response to native `manage_scene get_active` is `Unity session not available; please retry`, `reason=no_unity_session`. The Unity Editor's plugin bridge has not connected or auto-registered to the server. A working HTTP endpoint does **not** prove live Unity control.
- The installed Unity package's documented normal step is **Unity menu → Window → MCP for Unity → Start Bridge** (in some plugin versions labelled `Start Bridge` or `Connect`). The task cannot proceed in live Play until Unity connects; we did not change EditorPrefs or inject an always-on bridge helper. Attempts to use desktop keyboard/mouse controls did not establish a session; no in-Editor visual changes were asserted.

## P03 scripts staged safely; zero scene quality changes

Scripts under `work/authored-course-phase11-p03-20261118/`:
- `P03_CheckBaseline.cs` — rejects wrong/dirty scene, wrong root count, no Play, unready DevStarts, un-frozen Camera, wrong active quality, wrong scene-specific 120m/2 cascades/atlas4096 or wrong original shared four-cascade profile.
- `P03_TrialAtlas4096.cs` — no-op transient clone to check RP-swap artifacts.
- `P03_TrialAtlas2048.cs` — isolated 2048 main shadow atlas experiment (all other settings fixed).
- `P03_TrialAtlas1024.cs` — isolated 1024 main shadow atlas stress test (all other settings fixed).
- `P03_RestoreBaseline.cs` — restores the precise scene-owned 4096 asset, destroys the unsaved clone, erases the Editor SessionState ledger.
- `P03_RunSameSession.py` — exact Play-stage and SHA checks, reads the C# scripts, records four native status samples and real Camera screenshot baseline/warmup/trial/restored, **restores the original in finally**, verifies source hashes after each run.
- `P03_CompareImages.py` — screenshot RGB pixel comparison with >=1, >=12 and >=32 thresholds, emphasizing leaf/ground shadow edge pixel changes.

Both Python scripts passed `python -m py_compile`. The installed Pillow version supports `get_flattened_data` for comparisons. **No C# script was executed in Unity this session, so it would be inaccurate to claim Unity compilation, runtime swap behavior, GPU pass costs or visual correctness.** The baseline restore script's behavior is proposed/inspectable source, not yet independently run live.

When the Unity bridge attaches: verify the exact authored scene in clean Edit Mode; enter Play, use existing G08 `G08_StageSpringAutoFreeze_20261117.cs` to reach READY SpringMain Z815/Camera807 with `Time.timeScale=0`; run `python work/authored-course-phase11-p03-20261118/P03_RunSameSession.py Spring 4096` as control, then `... Spring 2048` and `... Spring 1024`. Next stage FallMain and LateSwampMain and repeat only plausible candidates, inspecting leaf-shadow definition, ground-pad anchoring, spring shadow edges and any changes in submission counts. Each trial must be separate with a matching pre/post baseline; do not use captures from different Play sessions as controlled image comparisons. **Do not invent GPU milliseconds.** User has deferred final moving-gameplay/device acceptance.

## Next decision

Leave **P03 [ ]** pending until genuine in-Editor MCP is restored and native reversible A/B/A evidence exists. Preserve the P02 4096 two-cascade scene-owned RP asset intact. Don't mark unrun tests complete or apply 2048 to the scene based solely on expected shadowmap memory cost. Once tested, use the user's instruction to accept and save appropriate scene-owned quality changes with clear risk/rollback documentation; original shared PC quality settings remain protected.

No build, no commit, no accepted new atlas setting.
