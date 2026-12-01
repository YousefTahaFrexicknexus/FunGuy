# FunGuy — T01 authored course placement ledger

**11 November 2026 — source-linked scene and lighting/gameplay readiness overview.**

This document distinguishes **existing, actually linked environment source meshes and launcher pads** from **approved focal landmarks, route jumps and lighting tasks still pending**. It does not invent a complete authored path or assert continuous player-driven completion.

**Source of truth:** Unity scene `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`, its 15-entry `MushroomRunnerAuthoredCourseManifest.json`, Phase0 `phase0_course_inventory.tsv`, Phase2 `F09_seam_audit_summary.csv`, and Phase4 `T01_scene_features.tsv`.

## Verified course totals

- 15 placements, 14 distinct source prefab GUIDs, Z0–2400 in exact 160-unit segments.
- 81 prefab-linked launchers; 375 prefab collider components; 2645 renderers; 11 WaterBlock components. The **generated grid** separately adds procedural gameplay objects in Play Mode.
- Biome/source mismatch at indices **10 and 14**: Fall-labeled BlockData refers to a **Spring source prefab**. Both reuse the same underlying source prefab GUID; they are two different linked scene instances. Do not automatically normalize them.
- No final authored color-grade transitions, new volumetric sunshafts or APV probe setup is present in this workflow. Existing production conventional Light Probes remain the lighting baseline, not a verified per-segment APV bake.

## Placement-by-placement overview

| ID | Z start–end | Phase0 area / actual source prefab | Source-object landmark candidates (not approved) | Existing pad launchers | Grade transition planning | Shafts | APV |
|---|---:|---|---|---:|---|---|---|
| `00` | 0–160 | early swamp / Swamp | water: WaterBlock; lily: LilyPad_LaunchPad | 13 | Pending; Course entry / initial early swamp | Not authored | Not authored |
| `01` | 160–320 | early swamp / Swamp | water: WaterBlock; lily: LilyPad_LaunchPad | 16 | Pending | Not authored | Not authored |
| `02` | 320–480 | early swamp / Swamp | rock: TFF_Rock_Large_04A (3); water: WaterBlock | 13 | Pending | Not authored | Not authored |
| `03` | 480–640 | spring / Spring | rock: TFF_Rock_Large_03A (1); tree: TFF_Tree_Log_02A | 0 | Pending; Z480: early swamp → spring | Not authored | Not authored |
| `04` | 640–800 | spring / Spring | rock: TFF_Rock_Large_03A (1); tree: TFF_Tree_Log_02A | 0 | Pending | Not authored | Not authored |
| `05` | 800–960 | spring / Spring | lily: LilyPad_LaunchPad; flower: TFF_Lotus_Flower_02B | 6 | Pending | Not authored | Not authored |
| `06` | 960–1120 | spring / Spring | rock: TFF_Rock_Large_06A_LOD2; water: WaterBlock | 0 | Pending | Not authored | Not authored |
| `07` | 1120–1280 | fall/connector / Fall | rock: TFF_Rock_Large_03A (1); tree: TFF_Tree_Log_02A | 0 | Pending; Z1120: spring → fall | Not authored | Not authored |
| `08` | 1280–1440 | fall/connector / Fall | rock: TFF_Rock_Large_03A (1); tree: TFF_Tree_Log_02A | 0 | Pending | Not authored | Not authored |
| `09` | 1440–1600 | fall/connector / Fall | flower: TFF_Lotus_Flower_02C; rock: TFF_Rock_Large_04A (1) | 8 | Pending | Not authored | Not authored |
| `10` | 1600–1760 | fall/connector / Spring **SOURCE MISMATCH** | rock: TFF_Rock_Large_06A_LOD2; water: WaterBlock | 0 | Pending; Z1600: fall block sequence switches to Spring prefab under Fall-labeled BlockData | Not authored | Not authored |
| `11` | 1760–1920 | late swamp / Swamp | water: WaterBlock; lily: LilyPad_LaunchPad | 7 | Pending; Z1760: Spring prefab connector → late swamp | Not authored | Not authored |
| `12` | 1920–2080 | late swamp / Swamp | water: WaterBlock; lily: LilyPad_LaunchPad | 9 | Pending | Not authored | Not authored |
| `13` | 2080–2240 | late swamp / Swamp | rock: TFF_Rock_Large_04A (3); water: WaterBlock | 9 | Pending | Not authored | Not authored |
| `14` | 2240–2400 | late swamp / Spring **SOURCE MISMATCH** | rock: TFF_Rock_Large_06A_LOD2; water: WaterBlock | 0 | Pending; Z2240: late swamp → reused Spring prefab under Fall-labeled BlockData | Not authored | Not authored |

## Exact source links, incoming joins, and jump evidence

The stable ID, full BlockData and source prefab paths, GUIDs, component counts, source pad Z bounds, candidate object names, incoming seam classification and coverage flags are all retained in the reusable JSON ledger `Docs\FUNGUY_AUTHORED_COURSE_T01_PLACEMENT_LEDGER_20261111.json` (15 complete records).

| Index and stable placement ID | Exact BlockData source | Exact prefab source | Jump / physical evidence and entry seam |
|---|---|---|---|
| `00` `ACSEG_000_SRC_00_Z0000000_0000160` | `Assets/_Game/Scripts/Blocks/EasyBlocks/Block_1_1 - Forrest swamp Easy.asset` | `Assets/_Game/Prefab/Environment/Fantasy forrest - Swamp/160x160/Block_1_1 - FantasyForrest Easy.prefab` | Linked pads 13, Z12.3–146.2; Initial start; no incoming seam |
| `01` `ACSEG_001_SRC_01_Z0000160_0000320` | `Assets/_Game/Scripts/Blocks/EasyBlocks/Block_1_2 - Forrest swamp Easy.asset` | `Assets/_Game/Prefab/Environment/Fantasy forrest - Swamp/160x160/Block_1_2 - FantasyForrest Easy.prefab` | Linked pads 16, Z166.8–315.0; one real pad collision PASS at Z200.4; water_exactly_continuous |
| `02` `ACSEG_002_SRC_02_Z0000320_0000480` | `Assets/_Game/Scripts/Blocks/EasyBlocks/Block_1_3 - Forrest swamp Easy.asset` | `Assets/_Game/Prefab/Environment/Fantasy forrest - Swamp/160x160/Block_1_3- FantasyForrest Easy.prefab` | Linked pads 13, Z326.6–459.6; water_exactly_continuous |
| `03` `ACSEG_003_SRC_03_Z0000480_0000640` | `Assets/_Game/Scripts/Blocks/Fantasy forrest - Spring/Block_1_1 - Forrest spring.asset` | `Assets/_Game/Prefab/Environment/Fantasy forrest - Spring/160x160/Block_1_1 - FantasyForrest.prefab` | No source-pad launchers; staged seam reset PASS only; land_water_terrain_transition_one_or_both_waterblock_absent |
| `04` `ACSEG_004_SRC_04_Z0000640_0000800` | `Assets/_Game/Scripts/Blocks/Fantasy forrest - Spring/Block_1_2 - Forrest spring.asset` | `Assets/_Game/Prefab/Environment/Fantasy forrest - Spring/160x160/Block_1_2 - FantasyForrest.prefab` | No source-pad launchers; land_water_terrain_transition_one_or_both_waterblock_absent |
| `05` `ACSEG_005_SRC_05_Z0000800_0000960` | `Assets/_Game/Scripts/Blocks/Fantasy forrest - Spring/Block_1_3 - Forrest spring.asset` | `Assets/_Game/Prefab/Environment/Fantasy forrest - Spring/160x160/Block_1_3- FantasyForrest.prefab` | Linked pads 6, Z815.5–925.4; land_water_terrain_transition_one_or_both_waterblock_absent |
| `06` `ACSEG_006_SRC_06_Z0000960_0001120` | `Assets/_Game/Scripts/Blocks/Fantasy forrest - Spring/Block_1_4 - Forrest spring.asset` | `Assets/_Game/Prefab/Environment/Fantasy forrest - Spring/160x160/Block_1_4- FantasyForrest 1.prefab` | No source-pad launchers; source_water_footprint_transition_visible_bank (gap 13.53 units) |
| `07` `ACSEG_007_SRC_07_Z0001120_0001280` | `Assets/_Game/Scripts/Blocks/Fantasy forrest - Fall/Block_1_1 - Forrest fall.asset` | `Assets/_Game/Prefab/Environment/Fantasy forrest - Fall/160x160/Block_1_1 - FantasyForrest.prefab` | No source-pad launchers; staged seam reset PASS only; land_water_terrain_transition_one_or_both_waterblock_absent |
| `08` `ACSEG_008_SRC_08_Z0001280_0001440` | `Assets/_Game/Scripts/Blocks/Fantasy forrest - Fall/Block_1_2 - Forrest fall.asset` | `Assets/_Game/Prefab/Environment/Fantasy forrest - Fall/160x160/Block_1_2 - FantasyForrest.prefab` | No source-pad launchers; land_water_terrain_transition_one_or_both_waterblock_absent |
| `09` `ACSEG_009_SRC_09_Z0001440_0001600` | `Assets/_Game/Scripts/Blocks/Fantasy forrest - Fall/Block_1_3 - Forrest fall.asset` | `Assets/_Game/Prefab/Environment/Fantasy forrest - Fall/160x160/Block_1_3- FantasyForrest.prefab` | Linked pads 8, Z1450.7–1584.0; land_water_terrain_transition_one_or_both_waterblock_absent |
| `10` `ACSEG_010_SRC_10_Z0001600_0001760` | `Assets/_Game/Scripts/Blocks/Fantasy forrest - Fall/Block_1_4 - Forrest fall 1.asset` | `Assets/_Game/Prefab/Environment/Fantasy forrest - Spring/160x160/Block_1_4- FantasyForrest 2.prefab` | No source-pad launchers; source_water_footprint_transition_visible_bank (gap 13.53 units) |
| `11` `ACSEG_011_SRC_11_Z0001760_0001920` | `Assets/_Game/Scripts/Blocks/Fantasy forrest - Swamp/Block_1_1 - Forrest swamp.asset` | `Assets/_Game/Prefab/Environment/Fantasy forrest - Swamp/160x160/Block_1_1 - FantasyForrest.prefab` | Linked pads 7, Z1768.0–1900.8; staged seam reset PASS only; source_water_footprint_transition_visible_bank (gap 14.86 units) |
| `12` `ACSEG_012_SRC_12_Z0001920_0002080` | `Assets/_Game/Scripts/Blocks/Fantasy forrest - Swamp/Block_1_2 - Forrest swamp.asset` | `Assets/_Game/Prefab/Environment/Fantasy forrest - Swamp/160x160/Block_1_2 - FantasyForrest.prefab` | Linked pads 9, Z1928.0–2064.0; water_exactly_continuous |
| `13` `ACSEG_013_SRC_13_Z0002080_0002240` | `Assets/_Game/Scripts/Blocks/Fantasy forrest - Swamp/Block_1_3 - Forrest swamp.asset` | `Assets/_Game/Prefab/Environment/Fantasy forrest - Swamp/160x160/Block_1_3- FantasyForrest.prefab` | Linked pads 9, Z2086.2–2226.2; water_exactly_continuous |
| `14` `ACSEG_014_SRC_14_Z0002240_0002400` | `Assets/_Game/Scripts/Blocks/Fantasy forrest - Fall/Block_1_4 - Forrest fall 1.asset` | `Assets/_Game/Prefab/Environment/Fantasy forrest - Spring/160x160/Block_1_4- FantasyForrest 2.prefab` | No source-pad launchers; staged finale near Z2400 PASS; source_water_footprint_transition_visible_bank (gap 10.35 units) |

## Critical design / gameplay distinctions

**Source mesh is not a selected landmark.** The landscape names shown above are the first matching tree/rock/lily/flower/water GameObjects discovered inside each linked source prefab; none is an approved focal composition. Confirm art direction and specific focal object in later T02–T06/lighting passes.

**Embedded launcher does not prove playable jump.** Existing prefab launchers include 81 components; the **generated grid** supplies other gameplay mushrooms and coins. T03–T10 must determine paths, landing margin, velocities and what should become authored versus procedural. A segment with zero embedded launchers can still have dynamically generated mushrooms.

**Boundary and water facts:** Phase2 checked exact placement Z joins with no duplicate cross-instance collider volumes. Some original source WaterBlock bounds end short at joins near Z960, 1600, 1760 and 2240, but adjacent bank/ground geometry exists. Never assume these are physical gaps without individual Play Mode collision and hazard traversal. Major intended area transitions: Z480 early swamp→spring, Z1120 spring→fall, Z1760 Spring connector→late swamp. Z1600 and Z2240 are source-asset biome anomalies.

**End controls remain separate:** Grid generation maximum Z2260, final generated launcher at Z2312.5, source environment generation cap Z2360, authored geometry through Z2400, and finale collider near Z2403.1. R10 passed a staged real-motor final approach; continuous full-course reachability and final design decisions remain T05/T10.

**Grade transitions / shafts / APV:** Each row explicitly shows these as NOT AUTHORED. Preview creative choices must be tested in isolated prototype settings and backed by actual per-biome lighting/gpu evidence in later phases. No new lightmap or APV bake was performed during T01.

**Next task:** T02 — prototype-only reproducible biome development starts that reuse the same fixed colliders, grid, player/camera and reset events. No player build authorized.
