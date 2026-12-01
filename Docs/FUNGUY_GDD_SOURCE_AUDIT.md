# FunGuy GDD source audit

**Date:** 18 November 2026  
**Companion:** `FUNGUY_WORLD1_VERTICAL_SLICE_GDD.md`, version 1.1  
**Scope:** Documentation review for a pre-production plan. No implementation work or acceptance testing was performed.

## Current revision

**Version 1.1:** The user requested a much shorter, headline-led GDD for experienced specialists. The main GDD now contains a brief scope outline and 18 discipline checklist items. Detailed implementation guidance, task IDs, dependency explanations and acceptance matrices were removed from the main document. This preference supersedes the original prompt's requested level of detail. The source inventory below remains a supporting record. The revised Word document was rendered and both pages visually reviewed; its text matches the Markdown. All 18 checklist items are unchecked.

## 1 Authority and review method

The user's latest clarification establishes that the requested GDD is a plan and that its work has not been made yet. All new GDD implementation tasks therefore remain **Not started**. The supplied final prompt provides the current requirements; both v0.3 drafts provide supporting design content. Historical project documents are background and do not complete tasks in this plan.

The three supplied files were read in full. The Word document's body and tables were extracted in order; no tracked insertions or deletions were present. The drafts substantially agree, with presentation restructuring and some shortened wording in Word. The source Word layout was not treated as a mandatory template.

Project review covered the `D:/Work/FunGuy/Docs` inventory, first-party Markdown/text documentation under `Assets`, and filename searches in `.agents`, `state`, and `Tools`. Searches covered FunGuy/MushroomRunner, GDD, vertical slice, World 1, Woods/Spring/Swamp/Autumn, characters/rigs, Ground Slam/slam, boss/dog, checkpoint/progress, speed/multiplier, UI, environment, level design and unlocks. Prompt-like instructions were screened in planning and technical notes, not only filenames containing “prompt.” Detailed engineering/profiling records were screened for relevance; they were not all audited as implementation evidence.

No `AGENTS.md` was found in the checked project/parent paths or the non-generated project search. No instructions file was created. Generated/cache/build directories, version-control internals, third-party manuals/licenses, and raw experiment outputs were excluded from substantive review. Local source files, Unity state, and historical test artifacts were not revalidated because this delivery establishes a design/production plan and awards no completion credit.

## 2 Sources used

| ID | Path | Purpose and apparent date/version | Treatment |
| --- | --- | --- | --- |
| SRC-01 | `D:/Downloads/FUNGUY_CODEX_FINAL_GDD_PROMPT.md` | Finalization requirements; no explicit document version/date. | Current requested brief. Read in full. |
| SRC-02 | `D:/Downloads/FUNGUY_WORLD1_VERTICAL_SLICE_GDD_WORKING_DRAFT.md` | Working GDD v0.3, 18 November 2026. | Current source draft. Read in full; preserved. |
| SRC-03 | `D:/Downloads/FUNGUY_WORLD1_VERTICAL_SLICE_GDD_WORKING_DRAFT.docx` | Word working GDD v0.3, 18 November 2026. | Companion draft. Full body/table content read; preserved. |
| SRC-04 | Current user message in this chat | 18 November 2026: nothing has been made yet; start working on the GDD as a plan. | Latest scope/status authority. |
| SRC-05 | `D:/Work/FunGuy/Docs/MushroomRunner-Overview.md` | Runner responsibilities, movement, HUD, score and reset; undated in document. | Background reference. Read in full; no runtime claims adopted. |
| SRC-06 | `D:/Work/FunGuy/Docs/MushroomRunner-System-Wiring.md` | Movement, scoring, HUD and reset wiring; undated. | Background reference. Read in full; historic technical details are not final design commitments. |
| SRC-07 | `D:/Work/FunGuy/Docs/Runner-Balance-Lab.md` | Balance-tool and momentum models, opt-in options and tuning examples; undated. | Read as reference. Values and options are not approved World 1 tuning. |
| SRC-08 | `D:/Work/FunGuy/Docs/Level-Generation-Distance.md` | Generator endpoints and separate finish placement; undated. | Read in full. Informs the need to distinguish progress metric, geometry extent and actual finish. |
| SRC-09 | `D:/Work/FunGuy/Docs/MushroomLauncher-Prototype.md` | Prototype launcher, landing quality and speed rules; undated. | Read in full. Historical movement context, not a requirement to adopt every prototype mechanic. |
| SRC-10 | `D:/Work/FunGuy/Docs/Player-Speed-Lines.md` | Speed-feedback presentation and tuning; undated. | Background reference. No numeric defaults adopted. |
| SRC-11 | `D:/Work/FunGuy/Docs/FUNGUY_AUTHORED_COURSE_IMPLEMENTATION_PLAN.md` | Separate authored-course prototype; created 11 November, continuation through 18 November 2026. | Scope/header and relevant passages screened. Not replayed as instructions; old completed tasks do not complete this GDD. |
| SRC-12 | `D:/Work/FunGuy/Docs/FUNGUY_AUTHORED_COURSE_GEOMETRY_CAMERA_SAFETY_RULES.md` | Prototype camera/readability rules, 11 November 2026. | Read in full. Supports motion/camera readability review; prototype distances/FOV/performance not adopted. |
| AUX-01 | `D:/Work/FunGuy/Assets/_Game/Scripts/LevelDesigner/README.md` | Editor utility guide; no fixed World 1 design specification. | Reviewed for relevance; excluded from game-design scope. |
| AUX-02 | `D:/Work/FunGuy/Assets/_Game/Scripts/LevelDesigner/RELEASE_CHECKLIST.md` | Editor utility v0.2 release checks. | Reviewed for relevance; not game acceptance evidence. |

The source working draft was supplied in Downloads. No copy under `D:/Work/FunGuy/Docs` was found in the initial inventory. Sources were not renamed or overwritten.

## 3 Conflicts and handling

| Finding | Resolution in version 1.0 |
| --- | --- |
| User says the new work is not made; project notes contain implementation and completed prototype reports. | All GDD tasks remain not started. Historical reports are retained as separate context; this audit makes no claim about their present runtime validity. |
| Older course documents use mixed/repeated biome sections and “Fall”; current brief requires four levels in a fixed order. | Woods → Spring → Swamp → Autumn governs this GDD. No historical course layout is silently restored. “Autumn” is used throughout the design. |
| Prototype sources describe joystick/dash/bounce controls and several balance models. | Retain requested speed/multiplier systems as design requirements. Final control repertoire and tuning are DEC-05/06/08; no prototype numbers are promoted to approved values. |
| Draft allows limited Frog/Chick slice integration but also requires all-three gameplay-rig validation. | Separate functional rig-contract validation for all three from final character polish/playable slice coverage, resolved through DEC-01. |
| Draft calls bite loss a health point/life unit. | Use “one health unit.” Health-versus-lives model and fatal handling remain DEC-10/11. |
| General slam interactions are TBD, but dog-head slam counter is explicit. | Keep the dog counter confirmed; leave unrelated enemies, switches, breakables and environment interactions open. |
| HUD draft alternates between current distance and farthest reached. | Keep current position and run-best concepts separate; final display and reset semantics remain DEC-08. Dual display is labeled a proposal. |
| Generation notes distinguish world-Z cap, final terrain extent and end prefab, and state that an end prefab alone does not end a run. | Require progress to reference the approved authored finish; do not adopt a world-Z-only metric or assume spawned art creates completion. |
| Existing workstream lists repeat features and omit stable IDs/dependencies. | Replace with GD, 3D and CODE IDs; reference central feature acceptance and milestone gates. |
| Draft mixes authoring constraints into future engineering acceptance. | Keep documentation-only restrictions in the documentation boundary; future gameplay acceptance checks describe observable player/system behavior. |
| Most level detail is not decided. | Provide clearly labeled proposed challenge identities and five-stage outlines; do not invent approved hazards, lengths or tuning. |

## 4 Open decisions

The original version 1.0 grouped open decisions under DEC-01 through DEC-16. Version 1.1 replaces that formal register with a short list of the main decisions; task and decision IDs are no longer used in the main GDD. Priority choices are the slice level and scope, movement/rig contract, selected level's challenge brief, health/checkpoint model and HUD semantics. Boss timing, attack variants, damage/counter values, reward, unlock mapping/threshold, and performance targets remain open.

These decisions remain open for planning. No unresolved value has been presented as approved.

## 5 Original version 1.0 delivery and review status

Version 1.0 adds the production task register, cross-discipline handoffs, boss state outline, reset policy, slice/World 1 gates and source traceability. Markdown is the editable source; the Word edition is the formatted companion. No source C#, scenes, prefabs, models, materials, textures, animations, settings or other implementation assets were changed. No Unity build, branch switch or commit was performed.

Document validation covers content/ID consistency and the generated Word layout. The Markdown and Word body/table content match after formatting normalization. All 50 task/acceptance IDs are unique and unchecked; 16 decision IDs remain open. The Word edition was exported through Microsoft Word, rendered to 21 page images, and every page was visually reviewed after the final layout changes. The standard LibreOffice rendering route was unavailable in this Windows runtime; no installed desktop LibreOffice was used. These checks are not game testing or performance validation.

## 6 Additional project document inventory

The records below were inventoried and keyword-screened as historical/technical context. Their filename dates describe the recorded experiment, not approval of this GDD. They were not individually verified against code, scenes or test artifacts; do not treat this list as acceptance evidence. Full source paths are relative to `D:/Work/FunGuy/Docs/`.

| Document | Apparent date | Screening status |
| --- | --- | --- |
| `FUNGUY_AUTHORED_COURSE_PHASE0_BASELINE_20261111.md` | 20261111 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE1_C04_C08_COMPLETION_20261111.md` | 20261111 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE1_CAMERA_AUDIT_20261111.md` | 20261111 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE10_G01_CONTROLLED_AB_20261113.md` | 20261113 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE10_G01_LIVE_MCP_FRAMEDEBUGGER_20261113.md` | 20261113 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE10_G01_NATIVE_OVERDRAW_OPTIMIZED_20261115.md` | 20261115 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE10_G01_OFFLINE_TRIAGE_20261113.md` | 20261113 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE10_G02_ASPEN_LOD_THRESHOLD_AUDIT_20261115.md` | 20261115 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE10_G02_COIN_SHADOW_LOD_TRIALS_20261115.md` | 20261115 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE10_G02_COIN_SHADOW_PILOT_20261115.md` | 20261115 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE10_G02_G03_G07_LOD_GRD_DIAGNOSIS_20261115.md` | 20261115 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE10_G03_CROSSFADE_REACHABILITY_PILOT_20261116.md` | 20261116 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE10_G03_EXACT_CAMERA_ABA_20261116.md` | 20261116 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE10_G03_G05_G10_GUIDED_PLAY_AND_LIGHTS_20261115.md` | 20261115 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE10_G03_G07_FAST_SWEEP_GRD_AB_20261115.md` | 20261115 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE10_G04_FAR_PROXY_TRIALS_20261117.md` | 20261117 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE10_G06_GRASS_SHADOW_PILOT_20261115.md` | 20261115 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE10_G08_LOTUS_FLOWER_SHADOW_20261117.md` | 20261117 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE10_G08_NATIVE_PASS_PROFILING_20261116.md` | 20261116 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE10_G08_STEM_SHADOW_AND_PASSES_20261117.md` | 20261117 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE10_G09_G10_PARTICLE_OFFSCREEN_COIN_20261116.md` | 20261116 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE10_G09_SHADER_WIND_AUDIT_20261115.md` | 20261115 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE10_G10_READY_GATED_RESET_POOL_MEMORY_20261115.md` | 20261115 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE10_G11_DECORATIVE_BUDGET_TRIALS_20261117.md` | 20261117 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE10_SCENE_OPTIMIZATIONS_APPLIED_20261115.md` | 20261115 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE11_P01_EFFECTIVE_QUALITY_MATRIX_20261117.md` | 20261117 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE11_P02_SHADOW_DISTANCE_CASCADES_20261117.md` | 20261117 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE11_P03_ATLAS_TEST_PREP_20261118.md` | 20261118 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE11_P03_MAIN_SHADOW_ATLAS_20261118.md` | 20261118 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE2_REPORT_20261111.md` | 20261111 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE3_RUNTIME_INTEGRATION_20261111.md` | 20261111 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE4_USER_ACCEPTANCE_20261112.md` | 20261112 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE5_L06_KEEPLOADED_QA_20261112.md` | 20261112 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE5_RESIDENCY_BASELINE_20261112.md` | 20261112 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE6_D04_LIVE_D05_CANOPY_20261112.md` | 20261112 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE6_D04_SUN_TRIAL_20261112.md` | 20261112 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE6_D05_THREE_STATE_CANOPY_AUDIT_20261112.md` | 20261112 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE6_D05_USER_SIDE_SUN_20261112.md` | 20261112 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE6_D06_COOL_FILL_PILOT_20261112.md` | 20261112 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE6_D06_D07_SPRING_FOLIAGE_20261112.md` | 20261112 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE6_D08_MATTE_WET_20261112.md` | 20261112 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE6_D09_D10_GREEN_BOUNCE_SHADER_AUDIT_20261112.md` | 20261112 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE6_D11_SPRING_CAMERA_QA_20261112.md` | 20261112 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE6_SPRING_BASELINE_20261112.md` | 20261112 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE7_S01_S02_20261112.md` | 20261112 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE7_S03_S04_20261112.md` | 20261112 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE7_S04_S06_20261112.md` | 20261112 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE7_S07_S09_20261112.md` | 20261112 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE7_S08_PHASE8_A01_A03_20261112.md` | 20261112 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE8_A02_A08_20261112.md` | 20261112 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE8_A04_APV_BAKE_QA_20261112.md` | 20261112 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE8_A05_A06_20261112.md` | 20261112 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE8_A05_CLOSED_20261113.md` | 20261113 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE8_A05_FRESH_APV_BAKE_20261113.md` | 20261113 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE8_A05_GRASS_GI_REJECTED_20261113.md` | 20261113 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE8_A05_GREEN_CANOPY_STALLED_BAKE_ROLLBACK_20261112.md` | 20261112 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE8_A05_META_PILOT_20261112.md` | 20261112 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE8_A05_RESUME_PREFLIGHT_20261113.md` | 20261113 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE8_A07_DYNAMIC_LOTUS_APV_20261112.md` | 20261112 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE8_A09_META_PREFLIGHT_20261112.md` | 20261112 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE8_A10_VERIFIED_BAKE_RECORD_20261112.md` | 20261112 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE8_A11_PROBE_COVERAGE_20261112.md` | 20261112 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE8_A12_FROG_APV_TOON_20261112.md` | 20261112 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE8_A14_APV_MEMORY_STREAMING_20261112.md` | 20261112 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE8_A15_COMPLETE_20261113.md` | 20261113 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE9_V01_VOLUME_PRECEDENCE_20261112.md` | 20261112 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE9_V02_CAMERA_TRIGGER_20261113.md` | 20261113 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE9_V03_GLOBAL_BEAUTY_20261113.md` | 20261113 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE9_V04_SPRING_GRADE_20261113.md` | 20261113 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE9_V05_SWAMP_GRADE_20261113.md` | 20261113 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE9_V06_FALL_GRADE_20261113.md` | 20261113 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE9_V07_OVERLAP_QA_20261113.md` | 20261113 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_PHASE9_V08_APV_GRADE_INTEGRATION_20261113.md` | 20261113 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_STATIC_GI_APV_REBAKE_AND_G01_BASELINE_20261113.md` | 20261113 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_T01_PLACEMENT_LEDGER_20261111.md` | 20261111 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_AUTHORED_COURSE_T02_DEV_STARTS_20261111.md` | 20261111 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_CPU_PROFILING_20261109.md` | 20261109 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_DEATH_SPIN_TRANSITION_20261108.md` | 20261108 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_FULL_COURSE_BAKED_LIGHTING_QA_20261110.md` | 20261110 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_FULL_COURSE_OPTIMIZATION_20261110.md` | 20261110 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_GPU_TIMING_AND_GRAPHICS_AB_20261110.md` | 20261110 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_HYBRID_FOREST_LIGHTING_PROTOTYPE_20261110.md` | 20261110 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_PC_BEAUTY_BASELINE_AND_ASYNC_LOADING_20261110.md` | 20261110 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_RENDERER_PRELOAD_AB_TEST_20261109.md` | 20261109 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_RUNTIME_FIXES_AND_MEMORY_AUDIT_20261109.md` | 20261109 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_STAGED_GAMEPLAY_LOADING_20261110.md` | 20261110 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_THREE_SWAMP_HYBRID_GPU_AB_20261110.md` | 20261110 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_WINDOWS_FPS_AUDIT_20261109.md` | 20261109 | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_WINDOWS_PC_PROFILING_CHANGELOG.md` | Undated filename | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_WINDOWS_PC_PROFILING_CHECKLIST.md` | Undated filename | Historical technical record; relevant terminology found; not accepted design evidence. |
| `FUNGUY_WINDOWS_PLAYER_1080P_PROFILING_20261110.md` | 20261110 | Historical technical record; relevant terminology found; not accepted design evidence. |
