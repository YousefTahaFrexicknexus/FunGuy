# FunGuy — current authored-course comparison and measurement index

2026-11-29 | Test-Great-Look. All paths relative to project root. This index catalogs existing files, not new measurements. A/B/A is valid for attribution only within the same frozen generated camera state; READY starts across reset are not pixel-deterministic. Historical settings differ from final P07/P05; no cross-session image difference is treated as a controlled effect.

| Group | Evidence location | Image files | CSV / JSON / status | Use |
|---|---|---:|---:|---|
| Phase 10 grass/coin saved | `work/authored-course-phase10-scene-promote-20261115/` | 1 | 3 | Scene promotion and screenshot checkpoints; historical setup |
| G04 far-proxy | `work/authored-course-phase10-g04-20261117/` | 29 | 10 | Same-view reversible proxy trials; rejected |
| G08 stem/lotus | `work/authored-course-phase10-g08-20261116/continuation-20261117/` | 15 | 19 | Matched renderer-shadow trials; selected source changes |
| P02 cascades | `work/authored-course-phase11-p02-20261117/` | 38 | 30 | Matched frozen camera, separate distance/cascade trials |
| P03 atlas | `work/authored-course-phase11-p03-20261118/` | 32 | 25 | Matched frozen camera 4096/2048/1024 |
| P04 SSAO | `work/authored-course-phase11-p04-20261129/` | 24 | 18 | Matched frozen camera; independent renderer clones |
| P05 tone/bloom | `work/authored-course-phase11-p05-20261129/` | 32 | 24 | Matched frozen camera; one volume parameter |
| P06–P08 | `work/authored-course-phase11-p06-p09-20261129/` | 52 | 39 | Matched frozen camera for fog/water/MSAA/combined rendering quality |
| S11/APV | `work/authored-course-shaft-apv-batch-20261129/` | 8 | 3 | Matched shaft toggle; separate APV grid/candidate proximity CSV |
| X01–X06 | `work/authored-course-phase12-20261129/` | 18 | 10 | READY checkpoints not matched across resets; X06 fog A/B/A same state |
| X07/X08/H08 | `work/authored-course-phase12-final-20261129/` | 5 | 14 | Checkpoint resource inventory and automated regression; not same-state repeat |
| H02–H05 | `work/authored-course-phase13-gameplay-20261129/` | 12 | 16 | H02 matched camera; launch/bounce/seam/death/finale staged motor CSV |
| H06/H07 | `work/authored-course-phase13-handover-20261129/` | 0 | 5 | Warm Editor frame/memory samples; raw timings not valid device benchmark |

Detailed per-file inventory: work/authored-course-phase13-handover-20261129/H12_EvidenceIndex.csv. File names with BEFORE/TRIAL/AFTER or corresponding restored evidence must be read with the ABA JSON and metric record; the index alone does not certify an image pair. Invalid or superseded captures remain in historical folders and are not evidence of a pass.

## Standalone evidence added through 2026-12-01

- work/authored-course-phase13-windows-20261129/First-PlayerData: preliminary player with unsupported shaders; diagnostic only.
- work/authored-course-phase13-windows-20261130-repair/{First,Second}-PlayerData: corrected actual 1080p runs, runtime material audit and four native screenshots each; CorrectedComparison.json and process CSVs.
- work/authored-course-final-lighting-20261130/: final D09/S12 matched trials, S10 actual standalone FinalStress-PlayerData, StressResults.json and six overlap PNGs. Read Docs/FUNGUY_AUTHORED_COURSE_FINAL_STRESS_AND_CLOSEOUT_20261201.md for timing and residual QA. These later files are supplemental to the historical 482-file census, not included in that count.

## Accepted vs retained decisions

| Change | Decision | Evidence |
|---|---|---|
| Grass shadow disable / coin no cast | Saved, no source prefab changes | Phase10 promotion report and G06/G02 |
| Lotus flower / mushroom stem shadows | Saved; preserve leaves and caps | Phase10 G08 reports |
| Distant proxy trees, aggressive LOD, extra decor | Reject / defer | G04, G02, G11 |
| APV 72 cells, bark-only GI | Saved; previous broad bake rejected | Static GI rebake report and A16 native coverage |
| Shadow distance120 / cascades2 / atlas2048 | Saved | P02/P03 |
| Half SSAO, 8 samples/high blur | Saved | P04 |
| Quarter bloom, original tone and grade | Saved | P05 |
| Fog and water general edits | Retained baseline | P06 |
| 2x MSAA + FXAA | Saved | P07 |
| Combined profile | Saved; current geometry unchanged during matched quality switch | P08 Spring514→421/Fall464→388/LateSwamp469→355 draw calls; not GPU ms |
| Shaft Medium16 + Low8/Off | Saved selector | S11 |
| Finale fog multiplier .65 | Saved local component | X06 |
| Gameplay, endpoint, deaths | Development checks completed; separate staged motor samples | H03–H05 |
| Actual GPU/frame pacing, RAM/VRAM | Pending player measurement | H06/H07/L01; earlier 2026-11-10 historical production build is not the current prototype |

Primary final handover: Docs/FUNGUY_AUTHORED_COURSE_FINAL_HANDOVER_20261129.md. Current actual plan: Docs/FUNGUY_AUTHORED_COURSE_IMPLEMENTATION_PLAN.md.
