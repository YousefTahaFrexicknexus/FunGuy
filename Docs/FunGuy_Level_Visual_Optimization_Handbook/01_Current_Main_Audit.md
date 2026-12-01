# 01 — Current main audit
[Back to handbook](README.md)

## 1. Snapshot and exact scene selection
Main = 45771b12, November 30 22:26 +03, Level 1 + Level 2 (WIP). The cached origin/main ref matches; no network fetch was performed. Test = 680f9406, final. Inspect main without switching the working directory: `git show main:ProjectSettings/QualitySettings.asset` etc. The audit resolved actual Git LFS scene blobs from the local object store and verified SHA256. It mapped 5,384 main asset GUIDs and audited 72 unique referenced prefab sources (no missing source prefab files). See Evidence. Unity YAML counts are serialized records, not an expanded or culled runtime hierarchy. Nested prefabs and overrides are not fully evaluated; do not call these runtime draw counts.

| Main scene | Environment block prefab placements (excluding Other) | All top-level serialized PrefabInstance records | Scene-local cast-shadow overrides |
|---|---:|---:|---:|
| Level_1.unity | 13 | 18 | 0 |
| Level_2.unity | 18 | 23 | 0 |
| MushroomRunnerGameplay.unity | 0 | 6 | 0 |
| MushroomRunnerGameplay_Infinite.unity | 0 | 6 | 0 |
| Test authored prototype | 15 | 21 | 441 |

The zero in original gameplay scenes is not zero environment in Play: their spawner generates it. The 441 test overrides are serialized fields (364 grass + 77 Lotus flower), not a count of simultaneous visible casters.

### What build actually runs?
Main `Assets/Settings/Build Profiles/Windows Build Profile.asset` has override scene list enabled:
- MainMenuPGC.unity
- MushroomRunnerGameplay.unity
- MushroomRunnerGameplay_Infinite.unity

Neither WIP Level_1 nor Level_2 is included in this saved Windows profile. Global EditorBuildSettings only lists MushroomRunnerGameplay. MainMenu loads configured scene strings and checks Application.CanStreamedLevelBeLoaded. **Before performance comparison, identify the actual executable and scene path at runtime.** If the 40 FPS build uses a locally changed scene list, it may not correspond to the committed profile. Add the intended level in a separate QA build profile, and don't change shipping scene list without review.

## 2. Current main quality mismatch
Project Settings > Quality:
- Mobile tier index0. Standalone default0, PC tier excluded from Standalone as well as Android/iPhone. Actual default Windows = Mobile.
- PC tier index1, LOD bias2; Mobile LOD bias1. Test PC tier included in Standalone, default1, LOD bias2.5. Actual effective URP depends on QualitySettings.renderPipeline; Graphics fallback = Custom_Mobile_RPAssett (not always active).
- `Assets/_Game/Scripts/Gameplay/GameplayManager.cs`: Init calls Set_FrameRate(60), which sets Application.targetFrameRate. GlobalManager contains another 60-setting path whose InitApplicationSettings is currently commented out in Start. Test profiler uses uncapped, no vsync; actual measurement logs verify >60 frame rate. Cap is a comparison difference, not proof why main reaches 40.
- `Assets/_Game/Prefab/Environment/Other.prefab` contains global volume weight .436 and PostProcessingPlatformController. PC/Editor/desktop selects PC_PP_Profile, mobile selects Mobile_PP_Profile. Thus a Windows build can use Mobile URP and PC post-processing at once. Audit actual selected profile, not just the asset assigned in inspector before Play.
- Windows profile requests 1920x1080, DX12 then DX11 serialized graphics API list, development off, frame timings disabled. Actual resolution/API may differ when launched; test specifically forced DX12, 1920x1080 native, scale1, Development.
- Scene cameras both serialized active and enabled (SlingShotCamera/Camera), near .3, far200, FOV85.92956, HDR/MSAA allowed, URP post enabled, FXAA. GameplayManager toggles them on launch/reset. Don't assume both render simultaneously; inspect Frame Debugger in actual gameplay and during transition. 
- Each WIP level direct directional light intensity1.3, warm near-white, shadows None, realtime; Other prefab has mixed directional intensity2 warm RGB(1,.799,.429), soft shadow strength .35, original rotation(90,0,0). Both source light records exist. Check actual enabled state and scene overrides; avoid stacking redundant directionals. Prototype kept warm side sun, disabled secondary light.

## 3. Most urgent investigation: authored plus streamed duplicate environment
Main Level_1 and Level_2 both serialize an enabled active EnvironmentBlockSpawner plus RunFlowCoordinator with initializeRunOnStart true, linked to spawner and grid. Each spawner has six nonempty BlockData sequence entries, preSpawnCount6, spawnAheadDistance200, initialSpawnZ0, maximumDistance2360, despawnBehind20, loopSequence1. Main BlockSpawner.ResetSpawner clears only the tracked spawned instances then creates sequence instances through Instantiate. RunFlowCoordinator claims the generation systems and calls ResetSpawner, EnsureSpawnedThrough, BuildInitialGrid; subsequent UpdateStreaming. It does not recognize manually placed environment roots. Both WIP levels have hand-placed root blocks outside the spawner's empty BlocksParent (transform fileID1133339271). Level_1 has placements at Z0,160,320,480,640,800,960,1120,1280,1440,1760,2080,2400. Level_2 repeats the first five positions with additional Spring prefabs: Z0,160,320,480,640. These may be deliberate variants or editing work. Their runtime enabled state and spatial mesh overlap must be checked; YAML alone cannot prove how many render at once.

**Step-by-step check in main:**
1. Open Level_2 in your own working copy. Duplicate scene as QA if needed. Do not delete prefab variants yet.
2. Play, pause after startup, expand Environmental and the spawner's blocksParent plus all authored roots. Count active authored sections and runtime-generated blocks; check names ending _Z0 etc. Compare world bounds, active state and colliders. Check at Z0–640.
3. In Frame Debugger select the main camera. Look for repeated identical mesh/material batches, repeated shadow draws and ground geometry drawn twice. In Profiler CPU Timeline check Instantiate, Awake, physics and GC; GPU timings check opaque, shadow, transparent costs.
4. Make a reversible QA variant with a single source of environment geometry. If fixed level, keep intended hand-placed blocks and suppress generation by a fixed provider integrated with run flow; don't simply disable spawner GameObject if coordinator requires its interface. If procedural, remove/disable manual placeholders from runtime and use spawner as sole owner. For variants ensure only one block occupies each intended slot. Preserve colliders and surface tags.
5. Repeat identical camera/seed/quality, record 20–30 seconds and moving pass, compare CPU/GPU p50/p95/p99, memory and actual visible image. Only then call this a measured cause of 40 FPS.

The previous prototype's fixed provider was implemented specifically to avoid this class of problem. It is a design principle you can independently implement in current levels; copying our old scripts into your changed gameplay branch is not recommended.

## 4. What is NOT known
The current main's actual 40-FPS frame CPU/GPU profile, active WIP variants, exact player build revision and live render configuration were not captured. Main Mobile URP is already cheaper on paper than selected PC for several features. So don't blame SSAO on Windows default Mobile (its renderer has no SSAO), don't claim GRD is disabled on every main platform, don't treat cap removal as eliminating 20ms workload, and don't add individual historical ms savings. Chapter 07 gives the measurement plan to determine the real limiting system.
