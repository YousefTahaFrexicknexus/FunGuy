# FunGuy — Phase 10 G06 Grass Shadow A/B, Editor Pilot, and Guard QA

**Date:** 2026-11-15  
**Project / branch:** `D:/Work/FunGuy` / `Test-Great-Look` · Unity 6000.3.9f1, Windows Editor DX12  
**Scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`  
**MCP:** Existing MCP for Unity, HTTP Local `127.0.0.1:8090`  
**Status:** **Four-view Editor submission + visual A/B PASS; opt-in Editor pilot PASS; G06 remains PARTIAL because GPU-time and full playable-course shadow-grounding acceptance are not verified.** No permanent source scene, RP/quality, baked APV, source prefab/material, or post-processing changes; no player build or Git commit.

## Scope and method

Read the implementation plan, the previous G01 controlled A/B report, and the existing G02 coin-shadow Editor pilot. Verified the authored prototype was open in clean Edit Mode on `Test-Great-Look` before entering Play.

For each camera viewpoint, used the existing `AuthoredCourseDevStarts.RequestStart(Point)` method in the isolated authored course, then froze simulation with **Play-only `Time.timeScale=0`**; enabled **Play-only `Application.runInBackground=true`** so the unfocused GameView continued submitting frames. APV was confirmed loaded, the real `Camera`/Cinemachine view was used, and no user camera/grade/postprocess adjustments were made.

The selected group is all active, enabled grass-named or grass-shader renderer components under `AuthoredEnvironment`, excluding renderers whose `shadowCastingMode` was already Off. In this scene the group had **580 active grass renderers** with **364 existing shadow casters**. Each manual A/B saved the 364 original casting modes by instance ID to temporary Editor SessionState, toggled only `Renderer.shadowCastingMode=Off`, measured **three Unity Editor UnityStats snapshots per state**, captured matched `Camera` screenshots, and restored **364/364** shadow modes with no missing IDs before advancing to the next pose. The scene remained `isDirty=false`.

The snapshots are PC Editor draw submission counts, not per-pass GPU timings, and not mobile/standalone FPS. Even with game simulation paused, Editor effects/particle submissions can vary slightly over time. Report **medians of three snapshots** per state, not claims of an exact constant cost.

## Four-biome native Editor A/B (real gameplay Camera)

| Developer start | Camera Z | Grass casters disabled | Candidate caster bounds in camera frustum | Median draws original -> shadows Off | Median SetPass original -> Off | Pixels changed >=12/255 RGB |
|---|---:|---:|---:|---:|---:|---:|
| BeforeSpring player Z465 | 457 | 364 | 48 | **596 -> 550 (-46)** | **207 -> 203 (-4)** | **0.2389%** |
| SpringMain player Z815 | 807 | 364 | 60 | **612 -> 564 (-48)** | **250 -> 246 (-4)** | **0.3781%** |
| FallMain player Z1450 | 1442 | 364 | 28 | **571 -> 526 (-45)** | **219 -> 215 (-4)** | **0.0000%** |
| LateSwampMain player Z1955 | 1947 | 364 | 30 | **511 -> 508 (-3)** | **205 -> 203 (-2)** | **0.0000%** |

The notably smaller Late Swamp draw-call saving is real in this sampled view and **must not** be replaced by the larger Spring expectation. Different camera frusta/light-shadow culling produce different effects. An object with frustum-bounds overlap is not necessarily drawn, and the distance/caster counts are candidates, not guaranteed real shadow-map draws.

**Image method:** 766 x 511 actual `manage_camera.screenshot(capture_source=game_view,camera=Camera)` RGB images with no HUD, using the same frozen camera and original scene grading. `baseline -> shadows-Off` differences measured at 12/255 or greater in **any RGB channel**. Every **baseline -> fully restored** screenshot pair was **pixel-identical** (0.0000% even at 1/255 threshold). Fall's Off image was pixel-identical to baseline; Late Swamp had only extremely small RGB changes below 12/255. Spring and BeforeSpring exceeded the threshold only in tiny fractions of image pixels, supporting further **pilot** evaluation without proving aesthetics in all moving views.

**Raw captures:**
- `work/authored-course-phase10-g06-20261115/G06_CrossBiome_ShadowOnly_RenderStats.csv`
- `work/authored-course-phase10-g06-20261115/G06_CrossBiome_ShadowOnly_ImageDiff.json`
- `work/authored-course-phase10-g06-20261115/G06_FourBiome_AB_Contact.jpg`
- 12 `G06_<pose>_<BASELINE|GRASS_SHADOW_OFF|RESTORED>.png` screenshots and reproducible `analyze_g06.py`

## New default-off Editor-only grass-shadow pilot

Created Unity-imported files:
- `Assets/Editor/FunGuyAuthoredCourse/FunGuyAuthoredGrassShadowPilot.cs`
- `Assets/Editor/FunGuyAuthoredCourse/FunGuyAuthoredGrassShadowPilot.cs.meta`

**Play Mode menu:** `Tools > FunGuy > Authored Course > Profiling > Enable Grass Shadow Pilot`.

The pilot:
- Is compiled only for the Editor, off by default each Play session, and refuses to run outside the exact isolated prototype scene.
- Temporarily sets only matched grass renderers' `shadowCastingMode` Off; **grass geometry and materials remain visible and unchanged**. Original per-renderer shadow enum modes are stored in an in-memory dictionary.
- Scans the authored root at most once every 0.35 seconds for newly active grass renderers. It does **not** instantiate/destroy/reparent authored objects or alter APV proxies.
- Restores surviving renderers on manual off-toggle, Play exit and assembly reload; prunes destroyed references. Original renderer settings are never saved to the scene or source prefab.
- Provides `GetStatus()` for QA with enabled flag, tracked count, total changed, active grass and active grass casters.

Imported via full Unity AssetDatabase refresh, compiled to `Assembly-CSharp-Editor`, with **zero compiler errors**. Standard script validator emitted two broad static warnings about `GameObject.Find`/string concatenation in an Update path; this is a throttled Editor-only diagnostic, not a production update loop.

**Pilot-menu live Spring test:** before toggle: `enabled=False, tracked=0, activeGrass=580, activeGrassCasters=364`, approximately 614 draws / 248 SetPass in one individual unaveraged snapshot. After menu toggle: `enabled=True, tracked=364, activeGrass=580, activeGrassCasters=0`, approximately 562 draws / 246 SetPass. No scene serialization changed. The three-sample manual results above are the recommended comparative figures rather than these unrelated one-off snapshots.

## Runtime movement, activation and restoration QA

With the pilot enabled and no gameplay input:
- **Spring:** Eight-second Editor Play observer recorded 16 samples. Camera moved Z811.0 -> Z829.8 while Frog moved Z820.1 -> Z837.8, then the natural run reset to camera Z-8.4 at about 4.6s. All samples recorded `activeGrass=580 activeGrassCasters=0 tracked=364`.
- **Fall:** Another eight-second 16-sample observer recorded camera Z1442.0 -> Z1464.5 before the natural no-input run reset to Z-8.4; all samples still recorded `activeGrassCasters=0`.
- **Dynamic activation smoke test:** One **temporary Play-only** synthetic grass-named MeshRenderer was activated; the scanner detected it and set casting Off, tracked count 364 -> 365. Destroying that temporary renderer caused tracked count to prune back 365 -> 364. No persistent scene asset or prefab was saved.
- Off-toggle restored the original **364 active grass casters** and returned tracked count to 0.
- Later, exiting Play while the pilot was **On** automatically yielded `enabled=False tracked=0` in clean Edit Mode; no original shadow mode was intentionally persisted.

**Motion logs:** `G06_Spring_Z815_MovingPilot_8s.txt`, `G06_Fall_Z1450_MovingPilot_8s.txt`. Both represent a few seconds of genuine movement followed by the normal no-input course reset, **not an uninterrupted full-course playthrough, a moving shadow-grounding cinematic acceptance, or device benchmarking**.

## Important guard error during QA and verified recovery

While testing new-renderer activation, the temporary synthetic grass object was initially added as a **direct child of the protected `AuthoredEnvironment` root**. This violated the actual `AuthoredFixedEnvironmentProvider` invariant: its `EnsureReadyThrough` method rejects `authoredRoot.childCount != expectedSegmentCount` (15). The Unity console logged multiple `InvalidOperationException: [AuthoredFixedEnvironmentProvider] Fixed root mutated while playing.` **These were caused by the temporary QA fixture, not observed from grass-shadow casting changes alone.** This was a **test-harness mistake**, not a valid user gameplay action.

The synthetic object was destroyed in Play Mode, and the source scene stayed unchanged. To verify recovery **without clearing historical console errors**, started a fresh Play session, attached a temporary `Application.logMessageReceived` callback counting only new Error/Exception/Assert entries, enabled the grass pilot, and staged FallMain with the normal developer start. A seven-second **14-sample** follow-up recorded:
- `AuthoredEnvironment.transform.childCount == 15` in **every** sample, including through a normal no-input reset.
- `activeGrass=580 activeGrassCasters=0 tracked=364` in every sample.
- **Zero newly captured errors/exceptions/asserts**. The callback was unsubscribed after the test.
- Restored game timescale/background setting and exited Play Mode while pilot On; post-exit state `enabled=False tracked=0`, authored scene clean Edit Mode with 18 scene roots.

**Rule for future QA:** Never insert even temporary GameObjects as direct children of `AuthoredEnvironment`; it is a fixed 15-segment root. Run temporary test fixtures under an independent runtime QA root, or avoid new hierarchy objects entirely.

**Clean retest evidence:** `G06_Fall_GuardCleanRegression_7s.txt`.

## GPU timing: rejected as invalid

Attempted native MCP `manage_profiler.get_frame_timing` with CPU/GPU/Rendering profiler areas enabled in the same Spring camera, alternating **pilot Off -> On -> Off**. The Editor returned `available=true` but values were inconsistent: roughly **0.060–0.072 ms GPU** on most states, with occasional **~1.41–1.46 ms** spikes when Off that **did not reappear after toggling Off again**. The unusually small readings continued while all 364 grass casters were restored. This is not a defensible GPU performance comparison, and must **not be presented as a ~1.4 ms saving**.

Raw rejected timing values and explanation: `G06_Editor_GPU_FrameTiming_REJECTED.json`. **G06's actual per-pass GPU timing and visual grounding in longer uninterrupted gameplay remain open.** A supported RenderDoc/Unity GPU Profiler capture on an appropriate player/device should be performed only after build/device authorization.

## Final safety verification

- Original authored scene SHA-256 unchanged: `7da9f6c5fc61674107dc0f013d477635afaa654532a74783d1147d8cb8b23096`.
- Original APV Baking Set SHA-256 unchanged: `fed338dbf1ef4a991773aea4c48db3ad4d7bf2dcd23d31696c9b9652bb621ac3`.
- Retained accepted 72-cell optimized APV / 111 GI contributors, bark-only EditorOnly tree proxies, existing lighting and all grading/post-processing settings. The APV was loaded throughout sampled Play starts.
- Profiler stopped; Play exited; `Time.timeScale=1` and `Application.runInBackground=false` were restored. Editor in original authored scene, `isDirty=false`. No player builds or Git commits. Existing unrelated working-tree changes were preserved.
- New permanent files only: the **default-off Editor-only pilot script and Unity meta**, plus this report, CSVs, screenshots, logs and analysis script under `work/`.

**Decision:** Accept the reversible, opt-in **G06 grass-shadow Editor pilot** and four-view PC Editor evidence. **Do not disable production grass shadows globally yet.** Leave Phase 10 **G06 unchecked** until reliable GPU timing and an approved visual grounding/playable-course review are obtained. G01 genuine GPU/overdraw and G02 accepted geometry LOD items remain separate, open tasks.
