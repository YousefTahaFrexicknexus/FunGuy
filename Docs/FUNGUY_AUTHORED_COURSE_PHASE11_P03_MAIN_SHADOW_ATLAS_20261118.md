# FunGuy — Phase 11 P03: Main-shadow atlas resolution

**Date:** 2026-11-18  
**Git branch:** `Test-Great-Look`  
**Scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`  
**Unity:** 6000.3.9f1, Windows Editor DX12, URP Forward+  
**Decision:** **Accepted a 2048 main-shadow atlas as a scene-only development candidate** while retaining shadow distance **120m** and **two cascades**. The existing 4096/two-cascade scene profile and original shared 4096/four-cascade PC quality profile are unchanged. P03 development experiments and saved-scene verification are complete; actual GPU milliseconds, moving-cascade/leaf shimmer, p95/p99 and user/device visual acceptance remain deferred.

## Connection and guarded starting state

At first the Unity MCP HTTP server listened on `127.0.0.1:8090`, but Unity had no active session (`no_unity_session`). We inspected the already-running FunGuy Unity Editor's **MCP for Unity** pane; it showed HTTP Local server running and **No Session**. Used the existing **Connect** control without launching or killing Unity processes. After connection the real native MCP `manage_scene/get_active` returned:
- scene `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`, 18 scene roots and clean `isDirty=false`
- protected authored scene root `AuthoredEnvironment` retained exactly **15** segment children
- Editor initially in Edit Mode, `Time.timeScale=1`, original shared `PC_RPAsset` effective with four cascades
- Play enters with the previously saved `AuthoredCourseRuntimeQualityOverride` applying the **scene-specific 120m/two-cascade/4096** RP asset

The original scene and scene-quality profile were copied byte-for-byte into `work/authored-course-phase11-p03-20261118/` before any changes.

## Controlled runtime A/B/A tests

Each trial occurred inside one frozen real Play session for its named stage. `AuthoredCourseDevStarts` reached READY before measurements; `Time.timeScale=0` and the gameplay Camera remained fixed. Trials cloned the existing **scene-only** URP asset in memory with `HideAndDontSave` and modified **only** its `m_MainLightShadowmapResolution`. `QualitySettings.renderPipeline` temporarily switched to the clone; each test performed real-game-camera baseline/warmup/trial/restored screenshots and 4 native UnityStats snapshots. A Python `finally` block restored the exact original scene-specific asset, destroyed the transient clone, cleared a SessionState ownership ledger and confirmed before/after SHA256 on the scene, shared PC RP, shared renderer, QualitySettings, previous scene RP and production scene. Every trial restored cleanly with all hashes unchanged.

Actual screenshot resolution in this Editor layout: **759×500 RGB**. Pixel differences are percentages of pixels where **at least one RGB channel differs by ≥12/255** against that stage's own frozen baseline; they are not human-rated video quality scores.

| READY gameplay checkpoint | Candidate main-shadow atlas | Pixels significantly changed vs 4096 | Restored baseline |
|---|---:|---:|---|
| SpringMain player Z815 / Camera Z807 | 4096 no-op transient copy | **0.0000%** | **Pixel-identical** |
| SpringMain | **2048** | **0.61133%** | Pixel-identical |
| SpringMain | 1024 | 3.40580% | Pixel-identical |
| FallMain player Z1450 / Camera Z1442 | **2048** | **0.0002635%** | Pixel-identical |
| FallMain | 1024 | 0.004216% | Pixel-identical |
| LateSwampMain player Z1955 / Camera Z1947 | **2048** | **0.313834%** | Pixel-identical |
| LateSwampMain | 1024 | 1.082740% | Pixel-identical |
| BeforeSpring player Z465 / Camera Z457 | **2048** | **0.484058%** | Pixel-identical |

The 4096 no-op cloned control differed only in an insignificant 0.000527% of pixels at the 1/255 threshold; no pixels crossed 12/255. All restored snapshots had **0.000000% differences even at 1/255**. Warmup vs candidate was pixel-identical or had only subthreshold tiny changes, supporting stable render captures.

Spring and Late Swamp with **1024** showed substantially more shadow-detail changes than 2048 at these fixed views. Visual inspection of 2048 captures showed no obvious destruction of mushroom-pad outlines, lane readability, foreground trunk grounding or biome silhouettes, but it is **not** sufficient to claim quality acceptance during movement. The main-shadow atlas has **25% of the texel count** of the 4096 atlas at 2048, a theoretical pixel-capacity reduction, **not proof of memory savings, raster time, GPU milliseconds, thermal behavior or achieved FPS**. At stable samples, draw and SetPass counts remained essentially unchanged for a different atlas resolution; atlas pixel work rather than submissions is the potential optimization. Transitional RP swaps sometimes spiked `UnityStats` above 900/1000 draws and should not be used as real performance comparisons.

Raw scripts, sample logs, capture PNGs and pixel metrics:
`work/authored-course-phase11-p03-20261118/P03_{Spring|Fall|LateSwamp|BeforeSpring}_{4096|2048|1024}_ABA.json`,
`P03_*_PixelMetrics.json`,
`P03_*_{BEFORE,WARMUP,TRIAL,AFTER}.png`,
`P03_TrialAtlas*.cs`,
`P03_RestoreBaseline.cs`,
`P03_RunSameSession.py`,
`P03_CompareImages.py`.
Only supported stage/atlas pairs were produced; no claim is made for BeforeSpring 1024.

## Persistent accepted test-scene implementation

Stopped Play and verified clean baseline. Copied **only the existing test-scene-owned** previous P02 asset to a new, independent rollback-friendly quality variant:

`Assets/_Game/LightingExperiments/AuthoredCourse/SceneOptimizations/P03_PC_RPAsset_TwoCascades_2048Atlas_Authored.asset`

Exact serialized asset diff from the prior P02 scene profile consists of **two changed fields only**:
- `m_Name` updated to the P03 descriptive asset name
- `m_MainLightShadowmapResolution: 4096` → `2048`

No other pipeline/SSAO/anti-aliasing/cascades/soft shadow settings or asset references were changed. Shadow distance remains 120, cascades remain two, all URP renderer-data settings remain intact.

The **existing** `AuthoredCourseRuntimeQualityOverride` component on `AuthoredCourseDevStartController` in `MushroomRunnerAuthoredCoursePrototype.unity` now references the P03 RP asset instead of the P02 RP asset. The component continues to activate **only in Play Mode in this exact authored scene** and restores the prior original PC quality when the session ends. We made **no new GameObjects, no script edits, no source prefab/production scene edits**, kept all existing G08–G11 scene optimization work and protected all 15 environment sections.

### Unrelated TMP serialization cleanup

After the initial Unity scene save, an exact YAML diff showed three unrelated minor TextMeshPro `m_fontSize` serialized override drifts (89.8→89.6; 38.35→38.6; 134.85→135.05). These were **not intended P03 edits**. We backed up that intermediate state and restored only these three values in the clean authored scene file, re-opened the scene from disk in Unity without re-saving, and verified the final diff:

- Existing authored scene → P03 final scene: **exactly one YAML reference line changed** (`authoredScenePipeline` asset GUID); no other line differences.
- Existing P02 copied RP → new P03 copied RP: exactly the descriptive name line and main-shadow atlas line changed.

Final disk reload confirmed clean scene, 18 roots/15 sections, P03 asset field reference, no override applied during Edit Mode and active QualitySettings still using the shared PC four-cascade profile.

### Runtime persistence

Reentered Play from the reloaded saved scene. Actual SpringMain and FallMain READY checks independently returned:
- `AuthoredCourseRuntimeQualityOverride.IsApplied=True`
- active URP `P03_PC_RPAsset_TwoCascades_2048Atlas_Authored`
- **main atlas2048, shadow distance120, cascades2**
- source P02 scene profile **atlas4096**, original shared PC RP **atlas4096**
- fixed authored root children exactly15, scene `isDirty=False`

Stopped Play Mode and audited the effective quality: source `PC_RPAsset` restored with **four cascades, 120m, 4096 atlas**, `Time.timeScale=1`, scene clean, root count18/segments15.

## SHA and rollback

| File | SHA-256 after P03 |
|---|---|
| Authored test scene (intentional reference-only edit) | `67204f6584f47589f6dd84d065bba848a01fb0a627fae3968f6c0e622502c2af` |
| Previous P02 two-cascade 4096 RP asset (untouched) | `c9a1181a4119818d8106c9263b1272d78bca1a4316eef1f3a2d9441a10ea3388` |
| New scene-owned P03 two-cascade 2048 RP asset | `98c4d4fd105b5c9407089400775bf3de919d8dd89ce5fb1886660fd0dcfbd74d` |
| Shared original PC URP asset (untouched) | `62acd88bf1c0f39768c477d0b77bbd46b6a4a15ce023226c57669d68b49c2ffb` |
| Shared PC Renderer (untouched) | `13f85fba57a55e3a68efd59b3016f0c6f2d971b99f5e213ed52a7b84dd679789` |
| ProjectSettings/QualitySettings (untouched) | `cd82d2830f2e39c73ebc0fbf50386eeff04fdb6ba330150ae2fa43f985ad5443` |
| Original gameplay scene (untouched) | `f72a87ee0070b3a794cce445738fa679df2d46b54de291894f4e9bae9716f7ed` |

To revert P03 **without losing other legitimate scene work**, select `AuthoredCourseDevStartController` in the authored test scene and reassign its `AuthoredCourseRuntimeQualityOverride.authoredScenePipeline` field to the existing `P02_PC_RPAsset_TwoCascades_Authored.asset`, then save. The source P02 scene profile remains available and identical. Alternatively compare the `BASELINE_AuthoredScene.unity` backup, but do not overwrite the whole current scene without reconciling subsequent edits.

Other artifacts: `P03_AuditSavedDiff.py`, `P03_AFTER_PROMOTION_BEFORE_TMP_CLEANUP.unity`, `BASELINE_AuthoredScene.unity`, `BASELINE_P02_AuthoredQuality.asset`.

## Status and next task

**P03 [x] — development trial complete and 2048 scene-only variant saved**, in accordance with the user's instruction to skip final manual/device validation gates. This does not mean that actual GPU milliseconds, p95/p99, running-camera shadow aliasing/shimmer, reflection appearance or final visual signoff were measured. The 1024 option was rejected.

**Next independent P04 [ ]:** isolate SSAO downsample/quality variants using a scene-owned renderer-data/profile if tests justify an accepted change, with full screenshot A/B/A and safe rollback. The main shared `PC_Renderer` and original PC asset must not be modified. Continue to reserve a real GPU budget before reopening G11 for additional decor.

No build and no Git commit.
